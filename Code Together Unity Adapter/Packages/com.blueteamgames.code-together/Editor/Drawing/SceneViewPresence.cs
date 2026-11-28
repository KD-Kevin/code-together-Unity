using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace BlueTeamGames.CodeTogether
{
    [InitializeOnLoad]
    internal static class SceneViewPresence
    {
        private const string PrefabPath = "Packages/com.blueteamgames.code-together/Runtime/UserRobot/CodeTogetherUserRobot.prefab";
        private const string EnabledKey = "code-together.scene-presence.enabled";
        private const string PositionKey = "code-together.scene-presence.position-lerp";
        private const string RotationKey = "code-together.scene-presence.rotation-lerp";
        private const float DefaultPositionRate = 14f;
        private const float DefaultRotationRate = 18f;
        private static readonly SharedConnectionPreferences Preferences = SharedConnectionPreferences.Current;
        private static readonly List<SceneViewPose> Incoming = new List<SceneViewPose>();
        private static readonly Dictionary<uint, SceneViewPose> Peers = new Dictionary<uint, SceneViewPose>();
        private static readonly Dictionary<uint, SceneViewPose> Visible = new Dictionary<uint, SceneViewPose>();
        private static readonly Dictionary<uint, UserRobotTint> Robots = new Dictionary<uint, UserRobotTint>();
        private static readonly List<uint> Removed = new List<uint>();
        private static readonly Dictionary<uint, Color> Colors = new Dictionary<uint, Color>();
        private static CoordinatorParticipant[] _roster;
        private static bool _interpolating;
        private static GameObject _prefab;
        private static LocalCoordinatorClient _connection;
        private static string _session;
        private static string _scene = string.Empty;
        private static string _published = string.Empty;
        private static Vector3 _lastPosition;
        private static Quaternion _lastRotation;
        private static double _nextSend;
        private static double _nextPreferences;
        private static double _lastUpdate;
        private static bool _enabled;
        private static float _positionRate;
        private static float _rotationRate;

        static SceneViewPresence()
        {
            ReadSettings();
            EditorApplication.update += Update;
            EditorApplication.playModeStateChanged += change =>
            {
                if (change == PlayModeStateChange.ExitingEditMode) Clear();
            };
            AssemblyReloadEvents.beforeAssemblyReload += Clear;
            EditorApplication.quitting += Clear;
        }

        internal static void BuildSettings(VisualElement card, Toggle enabled)
        {
            enabled.value = _enabled;
            enabled.RegisterValueChangedCallback(evt =>
            {
                if (Preferences.WriteJson(EnabledKey, evt.newValue ? "true" : "false")) _enabled = evt.newValue;
            });
            card.Add(enabled);
            FloatField position = AddRate(card, "Position Lerp", PositionKey, _positionRate);
            FloatField rotation = AddRate(card, "Rotation Lerp", RotationKey, _rotationRate);
            card.schedule.Execute(() =>
            {
                enabled.SetValueWithoutNotify(_enabled);
                RefreshRate(position, _positionRate);
                RefreshRate(rotation, _rotationRate);
            }).Every(500);
        }

        private static FloatField AddRate(VisualElement card, string label, string key, float initial)
        {
            var field = new FloatField(label) { value = initial, isDelayed = true, tooltip = "Higher values follow the remote camera faster. Zero snaps to the latest pose." };
            field.RegisterValueChangedCallback(evt =>
            {
                float value = float.IsNaN(evt.newValue) ? evt.previousValue : Mathf.Clamp(evt.newValue, 0f, 100f);
                if (Preferences.WriteJson(key, value.ToString("R", CultureInfo.InvariantCulture))) ReadSettings();
                field.SetValueWithoutNotify(key == PositionKey ? _positionRate : _rotationRate);
            });
            card.Add(field);
            return field;
        }

        private static void RefreshRate(FloatField field, float value)
        {
            VisualElement focused = field.focusController?.focusedElement as VisualElement;
            if (focused != field && (focused == null || !field.Contains(focused))) field.SetValueWithoutNotify(value);
        }

        private static void ReadSettings()
        {
            _enabled = Preferences.ReadJson(EnabledKey) != "false";
            _positionRate = ReadRate(PositionKey, DefaultPositionRate);
            _rotationRate = ReadRate(RotationKey, DefaultRotationRate);
        }

        private static float ReadRate(string key, float fallback)
        {
            return float.TryParse(Preferences.ReadJson(key), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) &&
                value >= 0f && value <= 100f ? value : fallback;
        }

        private static void Update()
        {
            double now = EditorApplication.timeSinceStartup;
            float delta = (float)(now - _lastUpdate);
            _lastUpdate = now;
            if (now >= _nextPreferences)
            {
                ReadSettings();
                _nextPreferences = now + 0.5;
            }

            LocalCoordinatorClient connection = DrawingSettingsWindow.ExistingCoordinator;
            CoordinatorState state = connection?.State;
            uint? ownId = connection?.LocalUserId;
            string session = state?.phase == "active" && ownId.HasValue && connection.SupportsSceneViewPresence ? state.server?.sessionId : null;
            if (_connection != connection || _session != session)
            {
                Clear();
                _published = string.Empty;
                _connection = connection;
                _session = session;
                _nextSend = 0;
            }
            if (session == null) return;

            SceneView view = SceneView.lastActiveSceneView;
            Camera camera = (_enabled || connection.IsScreenshotPreview) && view != null ? view.camera : null;
            string scene = camera != null ? SceneGuideOverlay.GetSceneId() : string.Empty;
            if (_scene != scene)
            {
                Clear();
                _scene = scene;
            }
            if (!connection.IsScreenshotPreview) Publish(connection, camera, scene, now);
            connection.TakeSceneViews(Incoming);
            if (scene.Length == 0) return;
            bool changed = false;
            for (int i = 0; i < Incoming.Count; i++)
            {
                SceneViewPose pose = Incoming[i];
                if (pose.UserId == ownId || pose.Scene != scene) continue;
                if (pose.Removed) changed |= Peers.Remove(pose.ClientId);
                else if (!Peers.TryGetValue(pose.ClientId, out SceneViewPose previous) || !previous.Matches(pose.Position, pose.Rotation))
                {
                    Peers[pose.ClientId] = pose;
                    changed = true;
                }
            }
            if (changed)
            {
                Visible.Clear();
                var peers = Peers.Values.GetEnumerator();
                while (peers.MoveNext())
                {
                    SceneViewPose pose = peers.Current;
                    if (!Visible.TryGetValue(pose.UserId, out SceneViewPose current) || pose.ClientId < current.ClientId) Visible[pose.UserId] = pose;
                }
            }
            if (Visible.Count == 0 && Robots.Count == 0) return;
            CoordinatorParticipant[] roster = connection.Participants;
            if (_roster != roster)
            {
                _roster = roster;
                Colors.Clear();
                for (int i = 0; roster != null && i < roster.Length; i++)
                {
                    CoordinatorParticipant person = roster[i];
                    if (person != null && ColorUtility.TryParseHtmlString(person.color, out Color color)) Colors[person.userId] = color;
                }
                changed = true;
            }
            if (changed || _interpolating) UpdateRobots(changed, delta);
        }

        private static void Publish(LocalCoordinatorClient connection, Camera camera, string scene, double now)
        {
            if (now < _nextSend || (scene.Length == 0 && _published.Length == 0)) return;
            _nextSend = now + 0.1;
            Vector3 position = default;
            Quaternion rotation = Quaternion.identity;
            if (scene.Length != 0) camera.transform.GetPositionAndRotation(out position, out rotation);
            if (_published == scene && (position - _lastPosition).sqrMagnitude < 0.000001f && Quaternion.Angle(rotation, _lastRotation) < 0.05f) return;
            if (!connection.TrySendMessage(SceneViewPose.Publish(scene, position, rotation))) return;
            _published = scene;
            _lastPosition = position;
            _lastRotation = rotation;
        }

        private static void UpdateRobots(bool rosterOrPoseChanged, float delta)
        {
            _interpolating = false;
            bool repaint = false;
            if (rosterOrPoseChanged)
            {
                var robots = Robots.Keys.GetEnumerator();
                while (robots.MoveNext())
                    if (!Visible.ContainsKey(robots.Current)) Removed.Add(robots.Current);
                for (int i = 0; i < Removed.Count; i++)
                {
                    UserRobotTint robot = Robots[Removed[i]];
                    if (robot != null) Object.DestroyImmediate(robot.gameObject);
                    Robots.Remove(Removed[i]);
                    repaint = true;
                }
                Removed.Clear();
            }

            var peers = Visible.Values.GetEnumerator();
            while (peers.MoveNext())
            {
                SceneViewPose pose = peers.Current;
                if (rosterOrPoseChanged)
                {
                    bool hasColor = Colors.TryGetValue(pose.UserId, out Color color);
                    if (!Robots.TryGetValue(pose.UserId, out UserRobotTint existing) || existing == null)
                    {
                        if (!hasColor) continue;
                        existing = CreateRobot(pose);
                        if (existing == null) continue;
                        Robots[pose.UserId] = existing;
                        repaint = true;
                    }
                    if (hasColor && existing.CurrentColor != color)
                    {
                        existing.SetColor(color);
                        repaint = true;
                    }
                }
                if (!Robots.TryGetValue(pose.UserId, out UserRobotTint robot) || robot == null) continue;
                Transform transform = robot.transform;
                transform.GetPositionAndRotation(out Vector3 position, out Quaternion rotation);
                if (pose.Matches(position, rotation)) continue;
                Vector3 nextPosition = (position - pose.Position).sqrMagnitude < 0.000001f ? pose.Position :
                    Vector3.Lerp(position, pose.Position, SceneViewPose.LerpWeight(_positionRate, delta));
                Quaternion nextRotation = Mathf.Abs(Quaternion.Dot(rotation, pose.Rotation)) >= 0.9999999f ? pose.Rotation :
                    Quaternion.Slerp(rotation, pose.Rotation, SceneViewPose.LerpWeight(_rotationRate, delta));
                _interpolating |= !pose.Matches(nextPosition, nextRotation);
                if (position.Equals(nextPosition) && rotation.Equals(nextRotation)) continue;
                transform.SetPositionAndRotation(nextPosition, nextRotation);
                repaint = true;
            }
            if (repaint) SceneViewInvalidation.Request();
        }

        internal static UserRobotTint CreateRobot(SceneViewPose pose)
        {
            if (_prefab == null) _prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (_prefab == null || !_prefab.TryGetComponent(out UserRobotTint _)) return null;
            GameObject robot = Object.Instantiate(_prefab, pose.Position, pose.Rotation);
            HideRobot(robot.transform);
            return robot.GetComponent<UserRobotTint>();
        }

        private static void HideRobot(Transform transform)
        {
            transform.gameObject.hideFlags = HideFlags.HideAndDontSave | HideFlags.NotEditable;
            for (int i = 0; i < transform.childCount; i++) HideRobot(transform.GetChild(i));
        }

        private static void Clear()
        {
            var robots = Robots.Values.GetEnumerator();
            while (robots.MoveNext())
            {
                if (robots.Current != null) Object.DestroyImmediate(robots.Current.gameObject);
            }
            if (Robots.Count != 0) SceneViewInvalidation.Request();
            Robots.Clear();
            Peers.Clear();
            Visible.Clear();
            Colors.Clear();
            _roster = null;
            _interpolating = false;
            _scene = string.Empty;
        }
    }
}
