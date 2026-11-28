using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BlueTeamGames.CodeTogether
{
    internal sealed class AdapterScreenshotPreview : EditorWindow
    {
        internal enum Connection { Offline, RuntimeMissing, JoinFailed, Available, Joining, Attaching, Joined, Reconnecting, Leaving }
        internal enum Role { Owner, Admin, Member }
        internal enum Sync { Unsupported, Ready, InProgress, Review }
        internal enum Agent { Setup, Off, Ready }

        private static readonly string[] Names = { "Alex", "Morgan", "Sam", "Casey", "Taylor", "Jordan" };
        private static readonly string[] Colors = { "#AD80F5", "#6AB4FF", "#19B16C", "#F39A23", "#EF7F97", "#00DCF4" };
        private static readonly string[] Activities = { "engine", "ide", "chatting", "idle", "away", "gamestyle" };
        private static readonly string[] ActivityLabels = { "Engine", "IDE", "Chatting", "Idle", "Away", "Game-Style" };
        internal static LocalCoordinatorClient Client { get; private set; }
        internal static Sync SyncState { get; private set; }
        internal static Agent AgentState { get; private set; }
        internal static bool ShowOverlay { get; private set; }
        internal static bool CompactPresence { get; set; }
        internal static bool RuntimeMissing { get; private set; }
        internal static float Progress { get; private set; }
        internal static SceneGuideStore Guides { get; private set; }
        private static int _scenePeers;
        private static string _placedScene;

        private Connection _connection = Connection.Joined;
        private Role _role = Role.Owner;
        private Sync _sync = Sync.Ready;
        private Agent _agent;
        private bool _showOverlay;
        private bool _compactPresence;
        private bool _chat = true;
        private int _participants = 4;
        private int _sceneParticipants = 3;
        private float _progress = 0.58f;
        private readonly int[] _activities = { 0, 1, 2, 3, 4, 5 };

        [MenuItem("Tools/Blue Team Games/Code Together/Screenshot Preview")]
        private static void Open() => GetWindow<AdapterScreenshotPreview>(false, "Screenshot Preview");

        private void OnGUI()
        {
            EditorGUILayout.HelpBox("Stage example states in the Code Together panel. Open a saved scene to place preview robots.", MessageType.Info);
            EditorGUI.BeginChangeCheck();
            _connection = (Connection)EditorGUILayout.EnumPopup("Connection", _connection);
            _role = (Role)EditorGUILayout.EnumPopup("Local Role", _role);
            _participants = EditorGUILayout.IntSlider("Participants", _participants, 1, Names.Length);
            _sceneParticipants = EditorGUILayout.IntSlider("Teammates in This Scene", Mathf.Min(_sceneParticipants, _participants - 1), 0, _participants - 1);
            for (int i = 0; i < _participants; i++) _activities[i] = EditorGUILayout.Popup(Names[i] + " Activity", _activities[i], ActivityLabels);
            _sync = (Sync)EditorGUILayout.EnumPopup("Scene Sync", _sync);
            if (_sync == Sync.InProgress) _progress = EditorGUILayout.Slider("Transfer Progress", _progress, 0f, 1f);
            _agent = (Agent)EditorGUILayout.EnumPopup("AI Agent", _agent);
            _chat = EditorGUILayout.Toggle("Example Chat", _chat);
            _showOverlay = EditorGUILayout.Toggle("Scene Chat / Request", _showOverlay);
            _compactPresence = EditorGUILayout.Toggle("Compact Presence", _compactPresence);
            if (EditorGUI.EndChangeCheck() && Client != null) Apply();
            if (Client == null)
            {
                if (GUILayout.Button("Start Preview")) StartPreview();
                return;
            }
            if (GUILayout.Button("Place Robots in View")) PlaceRobots(true);
            if (GUILayout.Button("Ping Scene View Pivot") && SceneView.lastActiveSceneView is SceneView view)
                ScenePingOverlay.ShowScreenshotPing(view.pivot, (uint)(_scenePeers > 0 ? 2 : 1));
            if (GUILayout.Button("Stop Preview")) StopPreview();
        }

        private void StartPreview()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            string phase = DrawingSettingsWindow.ExistingCoordinatorState?.phase;
            if (phase != null && phase != "idle")
            {
                EditorUtility.DisplayDialog("Screenshot Preview", "Leave the live session before starting the screenshot preview.", "OK");
                return;
            }
            Guides = new SceneGuideStore();
            Client = new LocalCoordinatorClient();
            EditorApplication.update += UpdatePreview;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            Apply();
            GetWindow<DrawingSettingsWindow>().CreateGUI();
            Focus();
        }

        private static void StopPreview()
        {
            if (Client == null) return;
            EditorApplication.update -= UpdatePreview;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            Client.Dispose();
            Client = null;
            Guides = null;
            _placedScene = null;
            SceneViewChatOverlay.RefreshPreview();
            if (HasOpenInstances<DrawingSettingsWindow>()) GetWindow<DrawingSettingsWindow>().CreateGUI();
            SceneView.RepaintAll();
        }

        private void OnDisable()
        {
            if (!EditorApplication.isCompiling) StopPreview();
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode) StopPreview();
        }

        private void Apply()
        {
            SyncState = _sync;
            AgentState = _agent;
            ShowOverlay = _showOverlay;
            CompactPresence = _compactPresence;
            RuntimeMissing = _connection == Connection.RuntimeMissing;
            Progress = _progress;
            _scenePeers = _sceneParticipants;
            _placedScene = null;
            var people = new CoordinatorParticipant[_participants];
            var members = new CoordinatorModerationMember[_participants];
            for (int i = 0; i < people.Length; i++)
            {
                uint id = (uint)i + 1;
                var unity = new CoordinatorParticipantApp { ownerApp = "unity", clientId = id };
                var ide = new CoordinatorParticipantApp { ownerApp = "visualstudio", clientId = id + 10 };
                people[i] = new CoordinatorParticipant
                {
                    userId = id, username = Names[i], color = Colors[i], activity = Activities[_activities[i]],
                    clients = i <= _sceneParticipants ? i == 0 ? new[] { unity, ide } : new[] { unity } : new[] { ide }
                };
                members[i] = new CoordinatorModerationMember
                {
                    memberId = "preview-" + id, name = Names[i], isLocal = i == 0,
                    role = i == 0 ? _role.ToString().ToLowerInvariant() : i == 1 && _role != Role.Owner ? "owner" : "member"
                };
            }
            var moderation = new CoordinatorSessionPayload
            {
                mode = "hosted", hasOwner = true, role = members[0].role, members = members, allowList = members,
                denyList = new[]
                {
                    new CoordinatorModerationMember { memberId = "preview-denied-jamie", name = "Jamie" },
                    new CoordinatorModerationMember { memberId = "preview-denied-rowan", name = "Rowan" }
                },
                bans = new[]
                {
                    new CoordinatorModerationMember { memberId = "preview-banned-drew", name = "Drew", expiresAt = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds() },
                    new CoordinatorModerationMember { memberId = "preview-banned-jules", name = "Jules", expiresAt = DateTimeOffset.UtcNow.AddDays(7).ToUnixTimeMilliseconds() }
                }
            };
            var server = new CoordinatorServer { sessionId = Guid.NewGuid().ToString("D"), name = "Code Together Demo" };
            var state = _connection switch
            {
                Connection.Offline or Connection.RuntimeMissing or Connection.JoinFailed => new CoordinatorState { phase = "idle", app = "idle" },
                Connection.Joining => new CoordinatorState { phase = "joining", app = "joining", server = server },
                Connection.Leaving => new CoordinatorState { phase = "leaving", app = "joined", server = server },
                _ => new CoordinatorState
                {
                    phase = "active", server = server,
                    app = _connection == Connection.Available ? "idle" : _connection == Connection.Attaching ? "joining" :
                        _connection == Connection.Reconnecting ? "reconnecting" : "joined"
                }
            };
            SessionChatLine[] messages = _chat ? new[]
            {
                new SessionChatLine(2, Names[1], Colors[1], "I’m at the entrance. Can you check the sightline from here?"),
                new SessionChatLine(1, Names[0], Colors[0], "I’ll mark the spot in the Scene view.")
            } : Array.Empty<SessionChatLine>();
            Client.SetScreenshotState(state, people, moderation, messages, _sync != Sync.Unsupported,
                _connection == Connection.JoinFailed ? "The server refused the connection password." : null);
            SceneViewChatOverlay.RefreshPreview();
            SceneView.RepaintAll();
        }

        internal static string SceneFor(CoordinatorParticipant person) =>
            person.userId > _scenePeers + 1 ? "No scene reported" :
                SceneGuideOverlay.GetSceneId().Length == 0 ? "No saved scene" : SceneManager.GetActiveScene().name;

        internal static uint AuthorityUserId => Client?.Moderation?.role == "owner" || _scenePeers == 0 ? 1u : 2u;

        private static void UpdatePreview() => PlaceRobots(false);

        private static void PlaceRobots(bool force)
        {
            if (Client?.LocalUserId == null) return;
            SceneView view = SceneView.lastActiveSceneView;
            if (view == null || view.camera == null) return;
            string scene = SceneGuideOverlay.GetSceneId();
            if (scene.Length == 0 || (!force && scene == _placedScene)) return;
            _placedScene = scene;
            Vector3 right = Vector3.ProjectOnPlane(view.camera.transform.right, Vector3.up).normalized;
            float spacing = Mathf.Max(0.8f, view.size * 0.19f);
            for (int i = 0; i < _scenePeers; i++)
            {
                uint id = (uint)i + 2;
                Vector3 position = view.pivot + right * ((i - (_scenePeers - 1) * 0.5f) * spacing);
                SceneViewPose pose = new SceneViewPose(id, id, scene, false, position, view.camera.transform.rotation);
                Client.AddScreenshotPose(pose);
            }
            SceneView.RepaintAll();
        }
    }
}
