using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace BlueTeamGames.CodeTogether
{
    internal sealed partial class DrawingSettingsWindow
    {
        internal static void BuildPresence(VisualElement presence, LocalCoordinatorClient coordinator)
        {
            var header = new VisualElement();
            header.AddToClassList("ct-presence-header");
            presence.Add(header);
            var status = new Label("No session connected") { name = "presence-status", enableRichText = false };
            status.AddToClassList("ct-presence-status");
            header.Add(status);
            var minimize = new Button { name = "presence-minimize" };
            minimize.AddToClassList("ct-presence-minimize");
            header.Add(minimize);

            var people = new ScrollView(ScrollViewMode.Horizontal) { name = "presence-users" };
            people.AddToClassList("ct-presence-users");
            people.horizontalScrollerVisibility = ScrollerVisibility.Auto;
            people.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            people.contentContainer.AddToClassList("ct-presence-row");
            presence.Add(people);

            var avatars = new Dictionary<uint, PresenceAvatar>();
            var avatarOrder = new List<uint>();
            var rosterIds = new HashSet<uint>();
            var companions = new AiCompanionPresence();
            var preferences = SharedConnectionPreferences.Current;
            bool dots = preferences.Read(SharedConnectionPreferences.PresenceDots) == "true";
            CoordinatorParticipant[] rendered = null;
            uint? renderedLocalUser = null;
            double nextPreferenceRead = 0;
            double nextFrame = 0;
            double nextRefresh = 0;

            void Tick()
            {
                double now = EditorApplication.timeSinceStartup;
                if (now >= nextRefresh)
                {
                    nextRefresh = now + 0.25;
                    Refresh(now);
                }
                if (dots || avatarOrder.Count == 0 || now < nextFrame) return;
                nextFrame = now + 0.016;
                float left = people.scrollOffset.x;
                float width = people.contentViewport.layout.width;
                for (int i = 0; i < avatarOrder.Count; i++)
                {
                    PresenceAvatar avatar = avatars[avatarOrder[i]];
                    Rect layout = avatar.layout;
                    if (width > 0 && layout.width > 0 && (layout.xMax <= left || layout.xMin >= left + width)) continue;
                    avatar.DrawFrame(now);
                }
                companions.Draw(now);
            }

            void ShowMode()
            {
                minimize.text = dots ? "Expand" : "Minimize";
                minimize.tooltip = dots ? "Show participant animations" : "Show compact participant status dots";
                presence.EnableInClassList("ct-presence-minimized", dots);
                double now = EditorApplication.timeSinceStartup;
                for (int i = 0; i < avatarOrder.Count; i++) avatars[avatarOrder[i]].ShowMode(dots, now);
                companions.ShowMode(dots, now);
            }

            minimize.clicked += () =>
            {
                bool next = !dots;
                if (coordinator?.IsScreenshotPreview == true) AdapterScreenshotPreview.CompactPresence = next;
                else if (!preferences.Write(SharedConnectionPreferences.PresenceDots, next ? "true" : "false")) return;
                dots = next;
                ShowMode();
            };

            void Refresh(double now)
            {
                if (now >= nextPreferenceRead)
                {
                    nextPreferenceRead = now + 1;
                    bool saved = coordinator?.IsScreenshotPreview == true ? AdapterScreenshotPreview.CompactPresence :
                        preferences.Read(SharedConnectionPreferences.PresenceDots) == "true";
                    if (dots != saved)
                    {
                        dots = saved;
                        ShowMode();
                    }
                }

                CoordinatorState state = coordinator?.State;
                bool joined = state?.phase == "active" && state.app == "joined";
                status.text = state?.phase switch
                {
                    "active" when joined => state.server?.name ?? "Connected",
                    "active" when state.app == "reconnecting" => "Reconnecting.",
                    "active" when state.app == "joining" => "Joining session.",
                    "active" => "Session available · Join in Unity",
                    "joining" => "Joining session.",
                    "leaving" => "Leaving session.",
                    _ => ReloadSessionKeeper.IsResuming ? "Reconnecting after script reload." : "No session connected"
                };
                status.tooltip = status.text;
                minimize.style.display = joined ? DisplayStyle.Flex : DisplayStyle.None;
                CoordinatorParticipant[] participants = joined ? coordinator.Participants : null;
                uint? localUser = joined ? coordinator.LocalUserId : null;
                people.style.display = participants?.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                if (rendered == participants && renderedLocalUser == localUser)
                {
                    for (int i = 0; i < avatarOrder.Count; i++) avatars[avatarOrder[i]].RefreshPose(dots, now);
                    RefreshCompanions(localUser, now);
                    return;
                }
                rendered = participants;
                renderedLocalUser = localUser;

                rosterIds.Clear();
                for (int i = 0; participants != null && i < participants.Length; i++)
                {
                    CoordinatorParticipant person = participants[i];
                    if (person == null || !rosterIds.Add(person.userId)) continue;
                    if (!avatars.TryGetValue(person.userId, out PresenceAvatar avatar))
                    {
                        avatar = new PresenceAvatar();
                        avatars.Add(person.userId, avatar);
                        avatarOrder.Add(person.userId);
                        people.Add(avatar);
                    }
                    avatar.UpdatePerson(person, localUser, dots, now);
                }
                for (int i = avatarOrder.Count - 1; i >= 0; i--)
                {
                    uint id = avatarOrder[i];
                    if (rosterIds.Contains(id)) continue;
                    avatars[id].RemoveFromHierarchy();
                    avatars.Remove(id);
                    avatarOrder.RemoveAt(i);
                }
                RefreshCompanions(localUser, now);
                ShowMode();
            }

            void RefreshCompanions(uint? localUser, double now)
            {
                PresenceAvatar localAvatar = localUser.HasValue && avatars.TryGetValue(localUser.Value, out PresenceAvatar avatar) ? avatar : null;
                companions.Refresh(coordinator, people.contentContainer, localAvatar, dots, now);
            }

            ShowMode();
            Refresh(EditorApplication.timeSinceStartup);
            if (coordinator != null)
            {
                presence.RegisterCallback<AttachToPanelEvent>(evt =>
                {
                    if (evt.target == presence) EditorApplication.update += Tick;
                });
                presence.RegisterCallback<DetachFromPanelEvent>(evt =>
                {
                    if (evt.target == presence) EditorApplication.update -= Tick;
                });
                if (presence.panel != null) EditorApplication.update += Tick;
            }
        }

        internal sealed class PresenceAvatar : VisualElement
        {
            private readonly Image _image;
            private readonly VisualElement _dot;
            private readonly Label _name;
            private readonly Label _activity;
            private readonly PresencePoseClock _poseClock = new PresencePoseClock();
            private readonly PresencePlayback _playback = new PresencePlayback();
            private string _reportedActivity;
            private bool _isLocal;
            private string _apps;
            private PresencePose _reportedPose;
            private PresenceAnimation _displayedClip;
            private int _frame = -1;

            internal PresenceAvatar()
            {
                AddToClassList("ct-presence-chip");
                _image = new Image { scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
                _image.AddToClassList("ct-presence-avatar");
                _image.style.display = DisplayStyle.None;
                Add(_image);
                _dot = new VisualElement { pickingMode = PickingMode.Ignore };
                _dot.AddToClassList("ct-presence-swatch");
                Add(_dot);
                var caption = new VisualElement();
                caption.AddToClassList("ct-presence-caption");
                Add(caption);
                _name = new Label { enableRichText = false };
                _name.AddToClassList("ct-presence-name");
                caption.Add(_name);
                _activity = new Label { enableRichText = false };
                _activity.AddToClassList("ct-presence-activity");
                caption.Add(_activity);
            }

            internal void UpdatePerson(CoordinatorParticipant person, uint? localUser, bool dots, double now)
            {
                string name = string.IsNullOrWhiteSpace(person.username) ? "Participant" : person.username;
                _isLocal = person.userId == localUser;
                if (_isLocal) name += " (You)";
                _name.text = name;
                _reportedActivity = person.activity;
                _apps = FormatParticipantApps(person.clients);
                _reportedPose = PresenceAnimation.ResolvePose(person.activity, person.clients);
                if (_playback.Pose == PresencePose.Idle) _activity.text = ParticipantActivityLabel(person.activity);
                Color tint = !string.IsNullOrEmpty(person.color) && ColorUtility.TryParseHtmlString(person.color, out Color assigned) ? assigned : Color.white;
                _image.tintColor = tint;
                EnableInClassList("ct-presence-dark-avatar", Mathf.Max(tint.r, Mathf.Max(tint.g, tint.b)) < 0.35f);
                RefreshPose(dots, now);
                RefreshTooltip();
            }

            internal void RefreshPose(bool dots, double now)
            {
                bool localChat = _isLocal && UnitySessionPresence.IsChatting;
                PresencePose pose = _poseClock.Update(localChat ? PresencePose.Chatting : _reportedPose, !localChat && _reportedActivity == "idle", now);
                if (_playback.Pose == pose) return;
                _activity.text = pose switch
                {
                    PresencePose.Ide => "In IDE",
                    PresencePose.Engine => "In Engine",
                    PresencePose.GameStyle => "Game-Style",
                    PresencePose.Away => "Away",
                    PresencePose.Chatting => "Chatting",
                    _ => ParticipantActivityLabel(_reportedActivity)
                };
                RefreshTooltip();
                Color32 stateColor = pose switch
                {
                    PresencePose.Ide => new Color32(180, 153, 255, 255),
                    PresencePose.Engine => new Color32(101, 190, 245, 255),
                    PresencePose.GameStyle => new Color32(255, 168, 112, 255),
                    PresencePose.Away => new Color32(242, 206, 112, 255),
                    PresencePose.Chatting => new Color32(109, 219, 157, 255),
                    _ => new Color32(160, 177, 200, 255)
                };
                _dot.style.backgroundColor = (Color)stateColor;
                _playback.SetPose(pose, dots, now);
                ShowMode(dots, now);
            }

            private void RefreshTooltip() => tooltip = _name.text + " · " + _activity.text + " · " + _apps;

            internal void ShowMode(bool dots, double now)
            {
                _playback.ShowMode(dots, now);
                DrawFrame(now);
            }

            internal void DrawFrame(double now)
            {
                int next = _playback.Advance(now);
                PresenceAnimation clip = _playback.Clip;
                if (_displayedClip != clip)
                {
                    _displayedClip = clip;
                    _image.image = clip?.Texture;
                    _image.style.display = clip != null ? DisplayStyle.Flex : DisplayStyle.None;
                    _dot.style.display = clip != null ? DisplayStyle.None : DisplayStyle.Flex;
                    _frame = -1;
                }
                if (clip == null || _frame == next) return;
                _frame = next;
                _image.sourceRect = clip.Sheet.SourceRect(next);
                // UI Toolkit changes the crop coordinates without invalidating the cached image mesh.
                _image.MarkDirtyRepaint();
            }
        }
    }
}
