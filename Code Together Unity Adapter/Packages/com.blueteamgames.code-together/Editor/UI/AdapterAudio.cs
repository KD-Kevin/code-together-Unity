using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace BlueTeamGames.CodeTogether
{
    internal sealed class NotificationSession
    {
        internal string Id { get; private set; }

        internal NotificationSession(string resumedSession) => Id = resumedSession;

        internal bool Observe(CoordinatorState state, bool resuming, out bool joined, out bool left)
        {
            joined = left = false;
            if (state == null || state.app == "reconnecting") return false;
            string next = state.phase == "active" && state.app == "joined" ? state.server?.sessionId : null;
            if (resuming && next == null) return false;
            if (Id != next)
            {
                joined = next != null;
                left = Id != null;
                Id = next;
            }
            return true;
        }
    }

    [InitializeOnLoad]
    internal static class AdapterAudio
    {
        private const string SoundsPath = "Packages/com.blueteamgames.code-together/Editor/Sounds";
        private const string OldPingVolume = "BlueTeamGames.CodeTogether.Ping.Volume";
        private static readonly SharedAudioPreferences Preferences = new SharedAudioPreferences(SharedConnectionPreferences.Current);
        private static readonly Type AudioUtil = typeof(AudioImporter).Assembly.GetType("UnityEditor.AudioUtil");
        private static readonly Action<AudioClip, int, bool> PlayPreview = AudioUtil?.GetMethod("PlayPreviewClip", BindingFlags.Public | BindingFlags.Static)
            ?.CreateDelegate(typeof(Action<AudioClip, int, bool>)) as Action<AudioClip, int, bool>;
        private static readonly Action StopPreview = AudioUtil?.GetMethod("StopAllPreviewClips", BindingFlags.Public | BindingFlags.Static)
            ?.CreateDelegate(typeof(Action)) as Action;
        private static readonly Func<bool> IsPreviewPlaying = AudioUtil?.GetMethod("IsPreviewClipPlaying", BindingFlags.Public | BindingFlags.Static)
            ?.CreateDelegate(typeof(Func<bool>)) as Func<bool>;
        private static readonly Dictionary<AdapterSound, (AudioClip source, float volume, AudioClip preview)> PreviewClips = new();
        private static readonly Dictionary<AdapterSound, (string path, float volume, byte[] wave)> DesktopClips = new();
        private static readonly HashSet<uint> PreviousUsers = new HashSet<uint>();
        private static readonly HashSet<uint> CurrentUsers = new HashSet<uint>();
        private static CoordinatorParticipant[] _lastRoster;
        private static readonly NotificationSession Session = new(ReloadSessionKeeper.PendingSessionId);
        private static double _nextPresenceCheck;
        private static AudioClip _playing;
        private static AudioSource _engineSource;
        private static double _previewEnds;
        private static double _pingEnds;
        private static volatile bool _audioDeviceChanged;

        static AdapterAudio()
        {
            if (EditorPrefs.HasKey(OldPingVolume) && Preferences.SaveVolume(AdapterSound.Ping, EditorPrefs.GetFloat(OldPingVolume), false))
                EditorPrefs.DeleteKey(OldPingVolume);
            EditorApplication.update += CheckPresence;
            AudioSettings.OnAudioConfigurationChanged += changed => { if (changed) _audioDeviceChanged = true; };
            AssemblyReloadEvents.beforeAssemblyReload += Cleanup;
            EditorApplication.quitting += Cleanup;
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.ExitingEditMode || state == PlayModeStateChange.ExitingPlayMode) Cleanup();
            };
        }

        internal static void BuildSettings(VisualElement card)
        {
            AddSoundSettings(card, AdapterSound.Join);
            AddSoundSettings(card, AdapterSound.Disconnect);
            AddSoundSettings(card, AdapterSound.Ping);
        }

        private static List<string> Clips(AdapterSound sound)
        {
            var names = new List<string>();
            string root = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(SoundsPath)?.resolvedPath;
            string folder = root == null ? Path.GetFullPath(SoundsPath + "/" + sound) : Path.Combine(root, "Editor", "Sounds", sound.ToString());
            if (!Directory.Exists(folder)) return names;
            string[] files = Directory.GetFiles(folder);
            for (int i = 0; i < files.Length; i++)
            {
                string extension = Path.GetExtension(files[i]).ToLowerInvariant();
                if (extension == ".ogg" || extension == ".wav" || extension == ".mp3" || extension == ".aiff") names.Add(Path.GetFileName(files[i]));
            }
            names.Sort(StringComparer.Ordinal);
            return names;
        }

        private static int SelectedIndex(List<string> choices, string preferred)
        {
            int index = choices.IndexOf(preferred);
            return index >= 0 ? index : Math.Max(0, choices.IndexOf(Path.ChangeExtension(preferred, ".ogg")));
        }

        private static void AddSoundSettings(VisualElement card, AdapterSound sound)
        {
            List<string> choices = Clips(sound);
            var dropdown = new DropdownField(sound + " Sound", choices, choices.Count == 0 ? -1 : SelectedIndex(choices, Preferences.Clip(sound)))
                { name = "audio-" + sound.ToString().ToLowerInvariant() + "-clip" };
            var volume = new Slider(sound + " Volume", 0f, 1f) { value = Preferences.Volume(sound), showInputField = true };
            dropdown.SetEnabled(choices.Count > 0);
            dropdown.RegisterValueChangedCallback(evt => Preferences.SaveClip(sound, evt.newValue));
            volume.RegisterValueChangedCallback(evt => Preferences.SaveVolume(sound, evt.newValue));
            card.Add(dropdown);
            card.Add(volume);
            var feedback = new Label { pickingMode = PickingMode.Ignore };
            feedback.style.display = DisplayStyle.None;
            var preview = new Button(() =>
            {
                feedback.text = PlaySound(sound, dropdown.value, volume.value) ?? string.Empty;
                feedback.style.display = feedback.text.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
            }) { text = "Preview " + sound, name = "audio-" + sound.ToString().ToLowerInvariant() + "-preview" };
            preview.SetEnabled(choices.Count > 0);
            card.Add(preview);
            card.Add(feedback);

            void Refresh()
            {
                if (choices.Count > 0) dropdown.SetValueWithoutNotify(choices[SelectedIndex(choices, Preferences.Clip(sound))]);
                if (volume.focusController?.focusedElement is not VisualElement focused || (focused != volume && !volume.Contains(focused)))
                    volume.SetValueWithoutNotify(Preferences.Volume(sound));
            }

            card.schedule.Execute(Refresh).Every(1000);
        }

        internal static void Play(AdapterSound sound)
        {
            float volume = Preferences.Volume(sound);
            if (volume <= 0f) return;
            List<string> choices = Clips(sound);
            if (choices.Count == 0) return;
            string filename = choices[SelectedIndex(choices, Preferences.Clip(sound))];
            PlaySound(sound, filename, volume);
        }

        private static string PlaySound(AdapterSound sound, string filename, float volume)
        {
            if (volume <= 0f) return sound + " volume is muted.";
            string path = SoundsPath + "/" + sound + "/" + filename;
            bool windows = Application.platform == RuntimePlatform.WindowsEditor;
            AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (clip != null && clip.loadState == AudioDataLoadState.Unloaded) clip.LoadAudioData();
            // In Edit Mode, Unity can report a playing source even when its editor mix is silent.
            bool desktopFirst = windows && !EditorApplication.isPlaying;
            if (desktopFirst && TryPlayDesktop(sound, path, volume, clip)) return null;
            if (sound == AdapterSound.Ping && EditorApplication.timeSinceStartup < _pingEnds) return null;
            if (clip != null && TryPlayInScene(clip, volume))
            {
                if (sound == AdapterSound.Ping) _pingEnds = EditorApplication.timeSinceStartup + clip.length;
                return null;
            }
            if (clip != null && TryPlayPreview(sound, clip, volume)) return null;
            if (windows && !desktopFirst && TryPlayDesktop(sound, path, volume, clip)) return null;
            return clip == null ? "Unity could not load this sound." : "Could not play this sound on the current audio output.";
        }

        private static bool TryPlayInScene(AudioClip clip, float volume)
        {
            if (EditorApplication.isPlaying)
            {
                AudioListener[] listeners = UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None);
                if (!Array.Exists(listeners, listener => listener.isActiveAndEnabled)) return false;
            }
            else if (SceneView.lastActiveSceneView == null || !SceneView.lastActiveSceneView.audioPlay) return false;

            if (_engineSource == null)
            {
                var audio = new GameObject("Code Together Notifications") { hideFlags = HideFlags.HideAndDontSave };
                _engineSource = audio.AddComponent<AudioSource>();
                _engineSource.playOnAwake = false;
                _engineSource.spatialBlend = 0f;
                _engineSource.dopplerLevel = 0f;
                _engineSource.ignoreListenerPause = true;
            }
            _engineSource.PlayOneShot(clip, volume);
            return _engineSource.isPlaying;
        }

        private static bool TryPlayPreview(AdapterSound sound, AudioClip clip, float volume)
        {
            if (PlayPreview == null) return false;
            if (!PreviewClips.TryGetValue(sound, out var entry) || entry.source != clip || entry.volume != volume)
            {
                AudioClip preview = clip;
                if (volume < 1f)
                {
                    var samples = new float[clip.samples * clip.channels];
                    if (!clip.GetData(samples, 0)) return false;
                    for (int i = 0; i < samples.Length; i++) samples[i] *= volume;
                    preview = AudioClip.Create(clip.name, clip.samples, clip.channels, clip.frequency, false);
                    preview.hideFlags = HideFlags.HideAndDontSave;
                    preview.SetData(samples, 0);
                }
                ReleasePreview(entry.source, entry.preview);
                PreviewClips[sound] = entry = (clip, volume, preview);
            }

            // The editor preview player works without an AudioListener in the open scene.
            PlayPreview(entry.preview, 0, false);
            if (IsPreviewPlaying?.Invoke() == false)
            {
                StopPreview?.Invoke();
                return false;
            }
            _playing = entry.preview;
            _previewEnds = EditorApplication.timeSinceStartup + entry.preview.length;
            if (sound == AdapterSound.Ping) _pingEnds = _previewEnds;
            return true;
        }

        private static bool TryPlayDesktop(AdapterSound sound, string path, float volume, AudioClip clip)
        {
            if (!DesktopClips.TryGetValue(sound, out var entry) || entry.path != path || entry.volume != volume)
            {
                TextAsset pcm = AssetDatabase.LoadAssetAtPath<TextAsset>(Path.ChangeExtension(path, ".wav.bytes"));
                byte[] wave;
                if (pcm != null) wave = WindowsNotificationAudio.ScaleWave(pcm.bytes, volume);
                else
                {
                    if (clip == null || clip.loadState != AudioDataLoadState.Loaded) return false;
                    var samples = new float[clip.samples * clip.channels];
                    if (!clip.GetData(samples, 0)) return false;
                    wave = WindowsNotificationAudio.EncodeWave(samples, clip.channels, clip.frequency, volume);
                }
                DesktopClips[sound] = entry = (path, volume, wave);
            }
            return sound == AdapterSound.Ping ? WindowsNotificationAudio.TryPlayPing(entry.wave) : WindowsNotificationAudio.TryPlay(entry.wave);
        }

        private static void CheckPresence()
        {
            double now = EditorApplication.timeSinceStartup;
            if (now < _nextPresenceCheck) return;
            _nextPresenceCheck = now + 0.25;
            if (_audioDeviceChanged)
            {
                _audioDeviceChanged = false;
                WindowsNotificationAudio.ResetPing();
            }
            WindowsNotificationAudio.CollectFinished();
            LocalCoordinatorClient client = DrawingSettingsWindow.ExistingCoordinator;
            if (client?.IsScreenshotPreview == true) return;
            CoordinatorState state = client?.State;
            if (!Session.Observe(state, ReloadSessionKeeper.IsResuming, out bool joined, out bool left)) return;
            CoordinatorParticipant[] roster = Session.Id != null ? client.Participants : null;
            if (joined || left)
            {
                if (left) Play(AdapterSound.Disconnect);
                if (joined) Play(AdapterSound.Join);
                PreviousUsers.Clear();
                _lastRoster = null;
            }
            if (roster == null || ReferenceEquals(roster, _lastRoster)) return;

            CurrentUsers.Clear();
            for (int i = 0; i < roster.Length; i++)
                if (roster[i] != null) CurrentUsers.Add(roster[i].userId);
            if (_lastRoster != null)
            {
                if (!PreviousUsers.IsSupersetOf(CurrentUsers)) Play(AdapterSound.Join);
                if (!CurrentUsers.IsSupersetOf(PreviousUsers)) Play(AdapterSound.Disconnect);
            }
            PreviousUsers.Clear();
            PreviousUsers.UnionWith(CurrentUsers);
            _lastRoster = roster;
        }

        private static void Cleanup()
        {
            if (_engineSource != null) UnityEngine.Object.DestroyImmediate(_engineSource.gameObject);
            _engineSource = null;
            _pingEnds = 0;
            WindowsNotificationAudio.Stop();
            DesktopClips.Clear();
            if (_playing != null && EditorApplication.timeSinceStartup < _previewEnds) StopPreview?.Invoke();
            _playing = null;
            for (AdapterSound sound = AdapterSound.Join; sound <= AdapterSound.Ping; sound++)
                if (PreviewClips.TryGetValue(sound, out var entry)) ReleasePreview(entry.source, entry.preview);
            PreviewClips.Clear();
        }

        private static void ReleasePreview(AudioClip source, AudioClip preview)
        {
            if (preview == null || preview == source) return;
            if (preview == _playing && EditorApplication.timeSinceStartup < _previewEnds) StopPreview?.Invoke();
            UnityEngine.Object.DestroyImmediate(preview);
        }
    }
}
