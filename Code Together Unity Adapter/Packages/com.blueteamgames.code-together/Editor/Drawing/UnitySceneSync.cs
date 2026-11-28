using Unity.Profiling;
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BlueTeamGames.CodeTogether
{
    internal enum SceneSyncMode { Active, Discrete, Join, Off }

    [InitializeOnLoad]
    internal static class UnitySceneSync
    {
        internal const string Event = "code-together.scene-sync";
        private const string ModeKey = "CodeTogether.SceneSync.Mode";
        private const string RateKey = "CodeTogether.SceneSync.Seconds";
        private const string ReviewKey = "CodeTogether.SceneSync.Review";
        private static readonly Dictionary<uint, CoordinatorSessionMessage> Locations = new();
        private static readonly HashSet<uint> Admins = new();
        private static SceneSyncMode _mode;
        private static float _seconds;
        private static string _session, _scene, _announced, _revision, _notice;
        private static byte[] _baseline, _localBaseline;
        private static Upload _upload;
        private static Download _download;
        private static bool _capturing, _saved, _pull, _manual, _waiting;
        private static string _receipt;
        private static bool _receiptOk;
        private static double _deadline, _nextTick, _nextAttempt, _nextProgressRepaint;
        private static bool _progressDrawn, _publishMerge;
        private static int _lastProgressPercent, _sceneRevision, _capturedRevision;
        private static string _lastProgressStatus;
        private static double _nextSafetyScan;
        private static uint? _authority;
        private static string _role;
        private static System.Threading.Tasks.Task<string> _hostClaim;
        private static int _hostAttempts;
        private static double _nextHostClaim;
        private static (byte[] Bytes, string Proposal) _pending;
        internal static int LocationRevision { get; private set; }
        internal static string Status { get; private set; }
        internal static float Progress { get; private set; }
        private static bool Preview => AdapterScreenshotPreview.Client != null;
        internal static bool Busy => Preview ? HasScene && AdapterScreenshotPreview.SyncState == AdapterScreenshotPreview.Sync.InProgress :
            _upload != null || _download != null || _waiting || _pull || _receipt != null;
        internal static bool HasScene => Preview ? AdapterScreenshotPreview.Client.SupportsSceneSync && SceneGuideOverlay.GetSceneId().Length != 0 :
            !string.IsNullOrEmpty(_scene) && _announced == _scene;
        internal static SceneSyncMode Mode => _mode;
        internal static float Seconds => _seconds;
        internal static bool IsAuthority => Preview ? AdapterScreenshotPreview.AuthorityUserId == 1 :
            _authority.HasValue && _authority == DrawingSettingsWindow.ExistingCoordinator?.LocalClientId;
        internal static bool CanAssign => IsHost || (Preview ? AdapterScreenshotPreview.Client.Moderation?.role == "admin" : _role == "admin");
        internal static bool IsHost => Preview ? AdapterScreenshotPreview.Client.Moderation?.role == "owner" : _role == "host";
        internal static bool PendingReview => Preview ? HasScene && AdapterScreenshotPreview.SyncState == AdapterScreenshotPreview.Sync.Review : _pending.Bytes != null;
        internal static bool Review { get; private set; }

        static UnitySceneSync()
        {
            _mode = (SceneSyncMode)Mathf.Clamp(SharedAdapterSettings.Read("code-together.scene-sync.mode", ModeKey, (int)SceneSyncMode.Discrete), 0, 3);
            _seconds = Mathf.Clamp(SharedAdapterSettings.Read("code-together.scene-sync.interval-seconds", RateKey, 5f), 1, 60);
            Review = SharedAdapterSettings.Read("code-together.scene-sync.review-overrides", ReviewKey, false);
            EditorApplication.update += Update;
            EditorSceneManager.sceneSaved += OnSaved;
            EditorSceneManager.sceneDirtied += OnSceneDirtied;
            ObjectChangeEvents.changesPublished += OnObjectChanges;
            SceneView.duringSceneGui += DrawProgress;
        }

        internal static void SetMode(SceneSyncMode mode)
        {
            if (Busy || _mode == mode || !SharedAdapterSettings.Write("code-together.scene-sync.mode", (int)mode)) return;
            ApplyMode(mode);
        }

        private static void ApplyMode(SceneSyncMode mode)
        {
            _mode = mode;
            if (mode == SceneSyncMode.Active) _capturedRevision = -1;
            _announced = null;
            if (mode == SceneSyncMode.Join && !string.IsNullOrEmpty(_scene))
            {
                _pull = true;
                Status = "Looking for scene updates";
                Progress = 0;
            }
            _saved = false;
            _nextAttempt = EditorApplication.timeSinceStartup + _seconds;
        }

        internal static void SetReview(bool review)
        {
            if (SharedAdapterSettings.Write("code-together.scene-sync.review-overrides", review)) Review = review;
        }

        internal static bool IsAuthorityFor(CoordinatorParticipant person) =>
            Preview ? HasScene && person.userId == AdapterScreenshotPreview.AuthorityUserId : _authority.HasValue && ClientFor(person) == _authority;

        internal static uint? ClientFor(CoordinatorParticipant person)
        {
            for (int i = 0; person.clients != null && i < person.clients.Length; i++)
            {
                CoordinatorParticipantApp app = person.clients[i];
                if (app?.ownerApp != "unity") continue;
                if (Preview || person.userId == DrawingSettingsWindow.ExistingCoordinator?.LocalUserId || Locations.ContainsKey(app.clientId)) return app.clientId;
            }
            return null;
        }

        internal static bool IsAdmin(uint clientId) => Admins.Contains(clientId);

        internal static void ManageAuthority(uint clientId, bool admin)
        {
            if (Preview) return;
            LocalCoordinatorClient client = DrawingSettingsWindow.ExistingCoordinator;
            if (client == null || (admin ? !IsHost : !CanAssign)) return;
            if (!Send(client, new CoordinatorSessionPayload { state = admin ? "admin" : "assign", clientId = clientId, mode = admin && IsAdmin(clientId) ? "revoke" : "grant" }))
                Status = "Wait for the current session action to finish.";
        }

        internal static void PushChanges()
        {
            if (Preview) return;
            if (Busy || !HasScene || DrawingSettingsWindow.ExistingCoordinator?.SupportsSceneSync != true ||
                SceneGuideOverlay.GetSceneId() != _scene) return;
            if (IsAuthority) { StartUpload(true); return; }
            string proposal = SceneSyncOwnership.Contribution(SceneManager.GetActiveScene());
            if (proposal == null) { Status = "No personally created objects to push."; return; }
            if (proposal.Length > 10000) { Status = "The contribution has too many object paths. Push fewer objects at once."; return; }
            StartUpload(true, proposal);
        }

        internal static void ReviewPending(bool apply)
        {
            if (Preview) return;
            if (!PendingReview || Busy) return;
            var pending = _pending;
            _pending = default;
            if (!apply) { Status = "Scene update dismissed."; return; }
            if (pending.Proposal != null && !IsAuthority) { Status = "Scene authority changed. Ask the current authority to merge this update."; return; }
            Commit(pending.Bytes, pending.Proposal);
        }

        internal static void SetSeconds(float seconds)
        {
            _seconds = Mathf.Clamp(seconds, 1, 60);
            SharedAdapterSettings.Write("code-together.scene-sync.interval-seconds", _seconds);
            _nextAttempt = EditorApplication.timeSinceStartup + _seconds;
        }

        internal static string SceneFor(CoordinatorParticipant person)
        {
            if (Preview) return AdapterScreenshotPreview.SceneFor(person);
            for (int i = 0; person.clients != null && i < person.clients.Length; i++)
            {
                CoordinatorParticipantApp app = person.clients[i];
                if (app?.ownerApp != "unity") continue;
                if (person.userId == DrawingSettingsWindow.ExistingCoordinator?.LocalUserId)
                    return string.IsNullOrEmpty(SceneGuideOverlay.GetSceneId()) ? "No saved scene" : SceneManager.GetActiveScene().name;
                if (Locations.TryGetValue(app.clientId, out CoordinatorSessionMessage entry)) return entry.data.text;
            }
            return "No scene reported";
        }

        internal static void SyncNow()
        {
            if (Preview) return;
            LocalCoordinatorClient client = DrawingSettingsWindow.ExistingCoordinator;
            if (Busy || !HasScene || client?.SupportsSceneSync != true || SceneGuideOverlay.GetSceneId() != _scene) return;
            _notice = null;
            if (IsAuthority && SceneManager.GetActiveScene().isDirty) StartUpload(true);
            else
            {
                _manual = true;
                _pull = true;
                Status = "Looking for scene updates";
                Progress = 0;
            }
        }

        private static void OnSaved(Scene scene)
        {
            OnSceneDirtied(scene);
            if (IsAuthority && !Busy && !_capturing && _mode == SceneSyncMode.Discrete && HasScene && scene == SceneManager.GetActiveScene()) _saved = true;
        }

        private static void OnSceneDirtied(Scene scene)
        {
            if (!_capturing && _mode == SceneSyncMode.Active && HasScene && scene == SceneManager.GetActiveScene()) _sceneRevision++;
        }

        private static void OnObjectChanges(ref ObjectChangeEventStream changes)
        {
            if (_capturing || _mode != SceneSyncMode.Active || !HasScene || !IsAuthority) return;
            Scene scene = SceneManager.GetActiveScene();
            for (int i = 0; i < changes.length; i++)
            {
                ObjectChangeKind kind = changes.GetEventType(i);
                if (kind == ObjectChangeKind.ChangeGameObjectOrComponentProperties)
                {
                    changes.GetChangeGameObjectOrComponentPropertiesEvent(i, out var entry);
                    UnityEngine.Object changed = EditorUtility.EntityIdToObject((EntityId)entry.instanceId);
                    GameObject gameObject = changed is Component component ? component.gameObject : changed as GameObject;
                    if (gameObject == null || gameObject.scene != scene || (gameObject.hideFlags & HideFlags.DontSaveInEditor) != 0) continue;
                }
                else if (kind is ObjectChangeKind.None or ObjectChangeKind.ChangeAssetObjectProperties or
                    ObjectChangeKind.CreateAssetObject or ObjectChangeKind.DestroyAssetObject) continue;
                _sceneRevision++;
                return;
            }
        }

        private static bool ShowProgress => Busy && (_receipt == null || _download != null || _upload != null);

        private static void Update()
        {
            if (Preview) return;
            double now = EditorApplication.timeSinceStartup;
            if (now < _nextTick) return;
            _nextTick = now + 0.035;
            if (!Busy)
            {
                var mode = (SceneSyncMode)Mathf.Clamp(SharedAdapterSettings.Read("code-together.scene-sync.mode", ModeKey, (int)SceneSyncMode.Discrete), 0, 3);
                if (_mode != mode) ApplyMode(mode);
                float seconds = Mathf.Clamp(SharedAdapterSettings.Read("code-together.scene-sync.interval-seconds", RateKey, 5f), 1, 60);
                if (!float.IsNaN(seconds) && _seconds != seconds)
                {
                    _seconds = seconds;
                    _nextAttempt = now + seconds;
                }
            }
            Review = SharedAdapterSettings.Read("code-together.scene-sync.review-overrides", ReviewKey, false);
            bool showProgress = ShowProgress;
            int percent = (int)(Progress * 100);
            if (now >= _nextProgressRepaint && (showProgress != _progressDrawn ||
                (showProgress && (_lastProgressPercent != percent || _lastProgressStatus != Status))))
            {
                _nextProgressRepaint = now + 0.1;
                _progressDrawn = showProgress;
                _lastProgressPercent = percent;
                _lastProgressStatus = Status;
                SceneViewInvalidation.Request();
            }
            LocalCoordinatorClient client = DrawingSettingsWindow.ExistingCoordinator;
            string session = client?.SupportsSceneSync == true ? client.State?.server?.sessionId : null;
            string scene = session != null ? SceneGuideOverlay.GetSceneId() : "";
            if (_session != session)
            {
                _session = session;
                _role = null;
                _hostClaim = null;
                _hostAttempts = 0;
                _nextHostClaim = now;
                Locations.Clear();
                Admins.Clear();
                LocationRevision++;
                _scene = null;
            }
            if (_scene != scene)
            {
                _scene = scene;
                _announced = _revision = _receipt = _notice = null;
                _baseline = _localBaseline = null;
                _sceneRevision = 0;
                _capturedRevision = -1;
                _nextSafetyScan = 0;
                _upload = null;
                _download = null;
                _authority = null;
                _pending = default;
                _manual = _saved = _waiting = _publishMerge = false;
                _pull = !string.IsNullOrEmpty(scene) && _mode != SceneSyncMode.Off;
                _nextAttempt = now + _seconds;
                Status = _pull ? "Looking for scene updates" : "";
                Progress = 0;
                LocationRevision++;
            }
            if (session == null) return;
            if (_role != "host" && _hostAttempts < 3 && now >= _nextHostClaim && client.LocalClientId.HasValue &&
                (_hostClaim == null || _hostClaim.IsCompleted))
            {
                _nextHostClaim = now + 2;
                _hostAttempts++;
                _hostClaim = new ManagedServerCatalog(LocalCoordinatorProtocol.FindProfileDirectory()).ClaimSceneHost(client.State.server, client.LocalClientId.Value);
            }

            for (int i = 0; i < 6 && client.TryReadSceneSync(out CoordinatorSessionMessage message); i++) Receive(client, message);
            if (_announced != _scene)
            {
                string name = string.IsNullOrEmpty(_scene) ? "No saved scene" : SceneManager.GetActiveScene().name;
                if (Send(client, new CoordinatorSessionPayload { state = "location", mode = _mode.ToString().ToLowerInvariant(),
                    text = name.Length <= 240 ? name : name.Substring(0, 240) })) _announced = _scene;
                return;
            }
            if (!HasScene) return;
            if (_receipt != null)
            {
                if (Send(client, new CoordinatorSessionPayload { state = "done", revision = _receipt, mode = _receiptOk ? "ok" : "failed" }))
                    _receipt = null;
                return;
            }
            if (_pull)
            {
                if (!Send(client, new CoordinatorSessionPayload { state = "pull" })) return;
                _pull = false;
                _waiting = true;
                _deadline = now + 18;
                return;
            }
            if (_waiting || _download != null || _upload != null)
            {
                if (now >= _deadline)
                {
                    if (_download != null) Acknowledge(_download.Id, false);
                    _waiting = _manual = false;
                    _upload = null;
                    _download = null;
                    Status = "Scene sync timed out.";
                }
                else if (_upload != null) SendUpload(client);
                else if (_download?.Complete == true)
                {
                    if (Progress < 0.95f)
                    {
                        Progress = 0.95f;
                        Status = "Applying scene update";
                        SceneViewInvalidation.Request();
                    }
                    else ApplyDownload();
                }
                else if (_download != null && _download.Part == _download.Requested &&
                    Send(client, new CoordinatorSessionPayload { state = "next", revision = _download.Id, part = _download.Part }))
                    _download.Requested = Math.Min(_download.Parts, _download.Part + 8);
                return;
            }
            if (_publishMerge)
            {
                _publishMerge = false;
                if (IsAuthority) StartUpload(true);
                return;
            }
            bool activeScan = _mode == SceneSyncMode.Active && now >= _nextAttempt &&
                (_sceneRevision != _capturedRevision || now >= _nextSafetyScan);
            if (IsAuthority && (_saved || activeScan))
            {
                _saved = false;
                _nextAttempt = now + _seconds;
                StartUpload(false);
            }
        }

        private static bool Send(LocalCoordinatorClient client, CoordinatorSessionPayload payload)
        {
            payload.scene = _scene;
            return client.TrySendMessage(new CoordinatorSessionMessage { type = Event, data = payload });
        }

        private static readonly ProfilerMarker PerformanceMarker = new ProfilerMarker("CodeTogether.SceneSync.Capture");

        private static byte[] Capture()
        {
            using var sample = PerformanceMarker.Auto();
            _capturing = true;
            try { return SceneSyncSnapshot.Read(SceneManager.GetActiveScene()); }
            finally { _capturing = false; }
        }

        private static void StartUpload(bool force, string proposal = null)
        {
            try
            {
                byte[] bytes = Capture();
                if (!force && _localBaseline != null && bytes.AsSpan().SequenceEqual(_localBaseline))
                {
                    NoteCaptured(_sceneRevision);
                    return;
                }
                (int prefix, int suffix) = _baseline == null || proposal != null ? (0, 0) : SceneSyncSnapshot.Difference(_baseline, bytes);
                if (prefix == 0 && suffix == 0 && _baseline != null && !force && bytes.AsSpan().SequenceEqual(_baseline))
                {
                    NoteCaptured(_sceneRevision);
                    return;
                }
                _upload = new Upload(bytes, prefix + suffix > 0 ? _revision : null, prefix, suffix)
                { Proposal = proposal, SceneRevision = _sceneRevision };
                _deadline = EditorApplication.timeSinceStartup + 45;
                Progress = 0;
                Status = "Sending scene update";
            }
            catch (Exception error) { Status = error.Message; }
        }

        private static void NoteCaptured(int revision)
        {
            _capturedRevision = revision;
            // Keep a slower check for edits made by tools outside Unity's change notifications.
            _nextSafetyScan = EditorApplication.timeSinceStartup + 60;
        }

        private static void SendUpload(LocalCoordinatorClient client)
        {
            Upload upload = _upload;
            if (EditorApplication.timeSinceStartup < upload.DelayUntil) return;
            if (!upload.Started)
            {
                upload.Started = Send(client, new CoordinatorSessionPayload { state = "begin", transfer = upload.Id, @base = upload.Base,
                    size = upload.Length, parts = upload.Parts, prefix = upload.Prefix, suffix = upload.Suffix,
                    mode = upload.Proposal == null ? null : "proposal", text = upload.Proposal });
                return;
            }
            if (upload.Part >= upload.Parts) return;
            int offset = upload.Part * SceneSyncSnapshot.ChunkSize;
            upload.Chunk ??= Convert.ToBase64String(upload.Bytes, upload.Prefix + offset, Math.Min(SceneSyncSnapshot.ChunkSize, upload.Length - offset));
            if (!Send(client, new CoordinatorSessionPayload { state = "chunk", transfer = upload.Id, part = upload.Part, text = upload.Chunk })) return;
            upload.Chunk = null;
            upload.Part++;
            Progress = 0.9f * upload.Part / upload.Parts;
        }

        private static void Receive(LocalCoordinatorClient client, CoordinatorSessionMessage message)
        {
            CoordinatorSessionPayload data = message.data;
            if (data.state == "permission")
            {
                _role = data.mode;
                LocationRevision++;
                return;
            }
            if (data.state == "admin-status" && message.sourceClientId.HasValue)
            {
                if (data.mode == "admin") Admins.Add(message.sourceClientId.Value);
                else Admins.Remove(message.sourceClientId.Value);
                LocationRevision++;
                return;
            }
            if (data.state == "location" && message.sourceClientId.HasValue)
            {
                uint id = message.sourceClientId.Value;
                if (string.IsNullOrEmpty(data.text))
                {
                    Locations.Remove(id);
                    Admins.Remove(id);
                }
                else Locations[id] = message;
                LocationRevision++;
                return;
            }
            if (!HasScene || data.scene != _scene) return;
            switch (data.state)
            {
                case "authority":
                    _authority = data.clientId;
                    LocationRevision++;
                    break;
                case "seed":
                    if (IsAuthority && !Busy && (_mode == SceneSyncMode.Active || _mode == SceneSyncMode.Discrete)) StartUpload(true);
                    break;
                case "empty":
                    _waiting = false;
                    if (_manual && IsAuthority) StartUpload(true);
                    else Status = "No scene update available.";
                    _manual = false;
                    break;
                case "sent" when _upload != null && data.transfer == _upload.Id:
                    if (_upload.Proposal == null)
                    {
                        _baseline = _localBaseline = _upload.Bytes;
                        NoteCaptured(_upload.SceneRevision);
                        _revision = data.revision;
                        Status = "Scene update sent.";
                    }
                    else Status = "Additions sent to the scene authority.";
                    _upload = null;
                    Progress = 1;
                    break;
                case "rejected" when _upload != null && data.transfer == _upload.Id:
                    _upload = null;
                    Status = data.text;
                    break;
                case "retry" when _upload != null && data.transfer == _upload.Id:
                    if (_upload.Base != null)
                    {
                        _upload = new Upload(_upload.Bytes, null, 0, 0) { SceneRevision = _upload.SceneRevision };
                        _upload.DelayUntil = EditorApplication.timeSinceStartup + 0.6;
                    }
                    else
                    {
                        _upload = null;
                        Status = "The scene is busy. Try syncing again.";
                    }
                    break;
                case "receive":
                    bool proposal = data.mode == "proposal";
                    if (_upload != null || _download != null || (proposal ? !IsAuthority || _pending.Proposal != null :
                        !_waiting && _mode != SceneSyncMode.Active && _mode != SceneSyncMode.Discrete))
                    {
                        Acknowledge(data.revision, false);
                        return;
                    }
                    _manual = _waiting = false;
                    if (data.@base != null && (_baseline == null || data.@base != _revision))
                    {
                        Acknowledge(data.revision, false);
                        _pull = true;
                        return;
                    }
                    if (!Download.TryCreate(data, out _download))
                    {
                        Acknowledge(data.revision, false);
                        return;
                    }
                    string owner = "Developer";
                    CoordinatorParticipant[] people = client.Participants;
                    for (int i = 0; people != null && i < people.Length; i++)
                    {
                        if (people[i]?.userId != message.sourceUserId) continue;
                        owner = people[i].username;
                        break;
                    }
                    _notice = owner + (proposal ? " proposed scene additions." : " shared a scene update.");
                    if (data.mode == "discrete" || _mode == SceneSyncMode.Discrete || Review || proposal) client.AddLocalChat(_notice);
                    Progress = 0;
                    Status = "Receiving scene update";
                    _deadline = EditorApplication.timeSinceStartup + 30;
                    break;
                case "chunk" when _download != null && data.transfer == _download.Id:
                    if (!_download.Append(data.part, data.text))
                    {
                        Acknowledge(_download.Id, false);
                        _download = null;
                        Status = "The scene update was incomplete.";
                    }
                    else
                    {
                        Progress = 0.9f * _download.Part / _download.Parts;
                        _deadline = EditorApplication.timeSinceStartup + 30;
                    }
                    break;
            }
        }

        private static void ApplyDownload()
        {
            Download download = _download;
            _download = null;
            bool received = false;
            try
            {
                if (SceneGuideOverlay.GetSceneId() != _scene) return;
                Scene scene = SceneManager.GetActiveScene();
                byte[] bytes = SceneSyncSnapshot.ApplyDifference(_baseline, download.Bytes, download.Prefix, download.Suffix);
                if (download.Proposal == null)
                {
                    _baseline = bytes;
                    _revision = download.Id;
                }
                received = true;
                bool needsReview = Review || (download.Proposal != null ? _mode == SceneSyncMode.Off :
                    _saved || (scene.isDirty && (_localBaseline == null || !Capture().AsSpan().SequenceEqual(_localBaseline))));
                if (needsReview)
                {
                    if (_pending.Proposal == null || download.Proposal != null) _pending = (bytes, download.Proposal);
                    Status = _notice + " Review the update in the Session tab.";
                    return;
                }
                Commit(bytes, download.Proposal);
            }
            catch (Exception error) { Status = error.Message; }
            finally { Acknowledge(download.Id, received); }
        }

        private static void Commit(byte[] bytes, string proposal)
        {
            try
            {
                if (SceneGuideOverlay.GetSceneId() != _scene) return;
                int count = SceneSyncSnapshot.Apply(SceneManager.GetActiveScene(), bytes, proposal);
                if (proposal == null)
                {
                    _localBaseline = Capture();
                    NoteCaptured(_sceneRevision);
                    _saved = false;
                    Status = count == 0 ? "Scene synchronized." : $"Scene synchronized. {count} protected or incompatible hierarchies skipped.";
                }
                else
                {
                    _publishMerge = count > 0;
                    Status = count == 0 ? "No additions merged. Check for objects at the same hierarchy path or missing dependencies." : $"Merged {count} scene additions.";
                }
                Progress = 1;
            }
            catch (Exception error) { Status = error.Message; }
        }

        private static void Acknowledge(string id, bool ok)
        {
            _receipt = id;
            _receiptOk = ok;
        }

        private static void DrawProgress(SceneView view)
        {
            if (Preview ? !Busy : !ShowProgress) return;
            if (UnityEngine.Event.current.type != EventType.Repaint) return;
            Handles.BeginGUI();
            float width = Mathf.Min(340, view.position.width - 32);
            if (width > 40)
                EditorGUI.ProgressBar(new Rect((view.position.width - width) * 0.5f, 31, width, 21),
                    Preview ? AdapterScreenshotPreview.Progress : Progress, Preview ? "Receiving scene update" : Status);
            Handles.EndGUI();
        }

        private sealed class Upload
        {
            internal readonly byte[] Bytes;
            internal readonly string Id = Guid.NewGuid().ToString("N");
            internal readonly string Base;
            internal readonly int Prefix, Suffix, Length, Parts;
            internal bool Started;
            internal int Part, SceneRevision;
            internal string Chunk, Proposal;
            internal double DelayUntil;

            internal Upload(byte[] bytes, string baseline, int prefix, int suffix)
            {
                Bytes = bytes;
                Base = baseline;
                Prefix = baseline == null ? 0 : prefix;
                Suffix = baseline == null ? 0 : suffix;
                Length = bytes.Length - Prefix - Suffix;
                Parts = (Length + SceneSyncSnapshot.ChunkSize - 1) / SceneSyncSnapshot.ChunkSize;
            }
        }

        private sealed class Download
        {
            internal string Id, Proposal;
            internal byte[] Bytes;
            internal int Prefix, Suffix, Part, Parts, Requested;
            internal bool Complete => Part == Parts;

            internal static bool TryCreate(CoordinatorSessionPayload data, out Download download)
            {
                download = null;
                if (!Guid.TryParseExact(data.revision, "N", out _) || !data.size.HasValue || data.size < 0 || data.size > SceneSyncSnapshot.MaxBytes ||
                    data.parts != (data.size + SceneSyncSnapshot.ChunkSize - 1) / SceneSyncSnapshot.ChunkSize ||
                    !data.prefix.HasValue || !data.suffix.HasValue || data.prefix < 0 || data.suffix < 0) return false;
                download = new Download { Id = data.revision, Bytes = new byte[data.size.Value], Parts = data.parts.Value,
                    Prefix = data.prefix.Value, Suffix = data.suffix.Value, Proposal = data.mode == "proposal" ? data.text : null };
                return true;
            }

            internal bool Append(int? part, string text)
            {
                if (part != Part || Part >= Parts || text == null || text.Length > 32768) return false;
                int offset = Part * SceneSyncSnapshot.ChunkSize;
                if (!Convert.TryFromBase64String(text, Bytes.AsSpan(offset), out int decoded) ||
                    decoded != Math.Min(SceneSyncSnapshot.ChunkSize, Bytes.Length - offset)) return false;
                Part++;
                return true;
            }
        }
    }
}

