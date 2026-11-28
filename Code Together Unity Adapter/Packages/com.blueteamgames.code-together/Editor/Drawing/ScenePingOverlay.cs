using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace BlueTeamGames.CodeTogether
{
    [InitializeOnLoad]
    internal static class ScenePingOverlay
    {
        private const string Prefix = "BlueTeamGames.CodeTogether.Ping.";
        private const string DefaultBinding = "Middle Click";
        private enum PingModifier { None, Shift, Control, Alt }
        private static readonly List<Marker> Markers = new List<Marker>();
        private static readonly Vector3[] Corners = new Vector3[8];
        private static readonly Vector3[] Face = new Vector3[4];
        private static readonly int[,] Faces = { { 0, 4, 6, 2 }, { 1, 3, 7, 5 }, { 0, 1, 5, 4 }, { 2, 6, 7, 3 }, { 0, 2, 3, 1 }, { 4, 5, 7, 6 } };
        private static readonly Quaternion DiamondRotation = Quaternion.FromToRotation(Vector3.one.normalized, Vector3.up);
        private static readonly GUIContent PingLabel = new GUIContent();
        private static string _binding = SharedAdapterSettings.Read("code-together.ping.binding", Prefix + "Binding", DefaultBinding);
        private static PingModifier _modifier = (PingModifier)Mathf.Clamp(SharedAdapterSettings.Read("code-together.ping.modifier-index", Prefix + "Modifier", 0), 0, (int)PingModifier.Alt);
        private static float _duration = SharedAdapterSettings.Read("code-together.ping.duration-seconds", Prefix + "Duration", 5f);
        private static float _size = SharedAdapterSettings.Read("code-together.ping.size", Prefix + "Size", 1f);
        private static bool _reducedMotion = SharedAdapterSettings.Read("code-together.ping.reduced-motion", Prefix + "ReducedMotion", false);
        private static int _surfaceLayers = EditorPrefs.GetInt(Prefix + "SurfaceLayers", -1);
        private static string _scene = string.Empty;
        internal static ScenePingMessage? LastPing { get; private set; }
        private static string _announced;
        private static string _session;
        private static double _nextRepaint;
        private static double _nextPing;
        private static SceneView _pressedView;
        private static SceneView _pendingView;
        private static SceneView _keyView;
        private static Vector2 _pressPosition;
        private static Vector2 _pendingPosition;
        private static bool _dragged;
        private static double _pressTime;
        private static double _pendingUntil, _nextPreferenceRead;
        private static bool _pendingCanPlace;
        private static CoordinatorParticipant[] _markerRoster;

        private readonly struct Marker
        {
            internal readonly ScenePingMessage Ping;
            internal readonly double Time;
            internal readonly double Expires;

            internal Marker(ScenePingMessage ping, double now)
            {
                Ping = ping;
                Time = now;
                Expires = now + _duration;
            }
        }

        static ScenePingOverlay()
        {
            SceneView.beforeSceneGui += CaptureSceneInput;
            SceneView.duringSceneGui += OnSceneGUI;
            EditorApplication.update += Update;
        }

        internal static void BuildSettings(VisualElement card, Toggle reducedMotion)
        {
            var choices = new List<string> { DefaultBinding, "Left Click", "Right Click", "Mouse Back", "Mouse Forward", "Space" };
            for (Key key = Key.A; key <= Key.Z; key++) choices.Add(key.ToString());
            for (Key key = Key.F1; key <= Key.F12; key++) choices.Add(key.ToString());
            var binding = new DropdownField("Ping Binding", choices, Math.Max(0, choices.IndexOf(_binding))) { name = "ping-binding" };
            binding.RegisterValueChangedCallback(evt =>
            {
                _pressedView = _pendingView = _keyView = null;
                SharedAdapterSettings.Write("code-together.ping.binding", _binding = evt.newValue);
            });
            card.Add(binding);
            var modifier = new DropdownField("Modifier", new List<string>(Enum.GetNames(typeof(PingModifier))), (int)_modifier) { name = "ping-modifier" };
            modifier.RegisterValueChangedCallback(_ =>
            {
                _pressedView = _pendingView = _keyView = null;
                _modifier = (PingModifier)modifier.index;
                SharedAdapterSettings.Write("code-together.ping.modifier-index", (int)_modifier);
            });
            card.Add(modifier);
            var layers = new LayerMaskField("Surface Layers", _surfaceLayers) { name = "ping-surface-layers", tooltip = "Layers used when placing a ping on a collider." };
            layers.RegisterValueChangedCallback(evt => EditorPrefs.SetInt(Prefix + "SurfaceLayers", _surfaceLayers = evt.newValue));
            card.Add(layers);
            AddFloat(card, "Duration (s)", "code-together.ping.duration-seconds", () => _duration, 0.5f, 30f, value => _duration = value);
            AddFloat(card, "Size", "code-together.ping.size", () => _size, 0.25f, 3f, value =>
            {
                _size = value;
                if (Markers.Count > 0) SceneViewInvalidation.Request();
            });
            reducedMotion.value = _reducedMotion;
            reducedMotion.RegisterValueChangedCallback(evt =>
            {
                SharedAdapterSettings.Write("code-together.ping.reduced-motion", _reducedMotion = evt.newValue);
                if (Markers.Count > 0) SceneViewInvalidation.Request();
            });
            card.Add(reducedMotion);
            card.schedule.Execute(() =>
            {
                binding.SetValueWithoutNotify(_binding);
                modifier.SetValueWithoutNotify(modifier.choices[(int)_modifier]);
                reducedMotion.SetValueWithoutNotify(_reducedMotion);
                reducedMotion.EnableInClassList("ct-switch-on", _reducedMotion);
            }).Every(500);
        }

        private static void AddFloat(VisualElement card, string label, string key, Func<float> read, float min, float max, Action<float> set)
        {
            var field = new FloatField(label) { value = read(), isDelayed = true };
            field.RegisterValueChangedCallback(evt =>
            {
                float value = float.IsNaN(evt.newValue) ? read() : Mathf.Clamp(evt.newValue, min, max);
                field.SetValueWithoutNotify(value);
                set(value);
                SharedAdapterSettings.Write(key, value);
            });
            card.Add(field);
            field.schedule.Execute(() =>
            {
                if (field.focusController?.focusedElement is not VisualElement focused || (focused != field && !field.Contains(focused)))
                    field.SetValueWithoutNotify(read());
            }).Every(500);
        }

        private static void CaptureSceneInput(SceneView view)
        {
            Event input = Event.current;
            EventType type = input.type;
            if (type != EventType.MouseDown && type != EventType.MouseDrag && type != EventType.MouseUp &&
                type != EventType.KeyDown && type != EventType.KeyUp) return;

            if (SceneGuideOverlay.GetSceneId().Length == 0) return;
            double now = EditorApplication.timeSinceStartup;
            int button = _binding switch { "Left Click" => 0, "Right Click" => 1, DefaultBinding => 2, "Mouse Back" => 3, "Mouse Forward" => 4, _ => -1 };
            if (button >= 0 && input.button == button)
            {
                if (type == EventType.MouseDown && GUIUtility.hotControl == 0 && MatchesModifier(input.modifiers))
                {
                    _pressedView = view;
                    _pressPosition = input.mousePosition;
                    _pressTime = now;
                    _dragged = false;
                    input.Use();
                }
                else if (_pressedView == view && (type == EventType.MouseDrag || type == EventType.MouseUp))
                {
                    _dragged |= (input.mousePosition - _pressPosition).sqrMagnitude >= 36f;
                    if (type == EventType.MouseUp)
                    {
                        if (!_dragged && now - _pressTime < 0.6) QueuePing(view, input.mousePosition, now);
                        _pressedView = null;
                    }
                    input.Use();
                }
                return;
            }

            if (!Enum.TryParse(_binding, out KeyCode key) || input.keyCode != key) return;
            if (type == EventType.KeyUp && _keyView == view)
            {
                _keyView = null;
                input.Use();
            }
            else if (type == EventType.KeyDown && EditorWindow.focusedWindow == view && !EditorGUIUtility.editingTextField && MatchesModifier(input.modifiers))
            {
                if (_keyView != view) QueuePing(view, input.mousePosition, now);
                _keyView = view;
                input.Use();
            }
        }

        private static bool MatchesModifier(EventModifiers modifiers)
        {
            EventModifiers expected = _modifier switch
            {
                PingModifier.Shift => EventModifiers.Shift,
                PingModifier.Control => EventModifiers.Control,
                PingModifier.Alt => EventModifiers.Alt,
                _ => EventModifiers.None
            };
            return (modifiers & (EventModifiers.Shift | EventModifiers.Control | EventModifiers.Alt | EventModifiers.Command)) == expected;
        }

        private static void QueuePing(SceneView view, Vector2 position, double now)
        {
            _pendingView = view;
            _pendingPosition = position;
            _pendingUntil = now + 0.4;
            _pendingCanPlace = false;
            view.Repaint();
        }

        private static void Update()
        {
            double now = EditorApplication.timeSinceStartup;
            if (now >= _nextPreferenceRead)
            {
                _nextPreferenceRead = now + 1;
                ReadPreferences();
            }
            LocalCoordinatorClient client = DrawingSettingsWindow.ExistingCoordinator;
            string session = client?.SupportsScenePing == true ? client.State?.server?.sessionId : null;
            string scene = SceneGuideOverlay.GetSceneId();
            if (_keyView != null && EditorWindow.focusedWindow != _keyView) _keyView = null;
            if (session != _session || scene != _scene)
            {
                if (session != _session) _announced = null;
                _session = session;
                _scene = scene;
                _pendingView = _pressedView = _keyView = null;
                LastPing = null;
                if (Markers.Count > 0)
                {
                    Markers.Clear();
                    SceneViewInvalidation.Request();
                }
            }
            if (session != null && scene != _announced && client.TrySendMessage(new CoordinatorSessionMessage
                { type = ScenePingMessage.SceneEvent, data = new CoordinatorSessionPayload { scene = scene } })) _announced = scene;

            if (_pendingView != null)
            {
                if (now > _pendingUntil || now < _nextPing) _pendingView = null;
                else
                {
                    bool ready = _session == null || (_announced == _scene && client != null && !client.Busy);
                    if (ready && !_pendingCanPlace) _pendingView.Repaint();
                    _pendingCanPlace = ready;
                }
            }
            while (client != null && client.TryReadScenePing(out ScenePingMessage ping))
            {
                if (session != null && ping.Scene == scene && ping.UserId != client.LocalUserId) ShowPing(ping, now);
            }
            if (Markers.Count == 0) return;
            bool needsAnimation = false, removed = false;
            for (int i = Markers.Count - 1; i >= 0; i--)
            {
                double remaining = Markers[i].Expires - now;
                if (remaining <= 0)
                {
                    Markers.RemoveAt(i);
                    removed = true;
                }
                else if (!_reducedMotion || remaining < 0.5) needsAnimation = true;
            }
            CoordinatorParticipant[] roster = client?.Participants;
            if (removed || MarkerAppearanceChanged(roster)) SceneViewInvalidation.Request();
            _markerRoster = roster;
            if (needsAnimation && now >= _nextRepaint)
            {
                _nextRepaint = now + 1d / 30;
                SceneViewInvalidation.Request();
            }
        }

        private static void ReadPreferences()
        {
            string binding = SharedAdapterSettings.Read("code-together.ping.binding", Prefix + "Binding", DefaultBinding) ?? DefaultBinding;
            var modifier = (PingModifier)Mathf.Clamp(SharedAdapterSettings.Read("code-together.ping.modifier-index", Prefix + "Modifier", 0), 0, (int)PingModifier.Alt);
            if (_binding != binding || _modifier != modifier)
            {
                _pressedView = _pendingView = _keyView = null;
                _binding = binding;
                _modifier = modifier;
            }
            _duration = Mathf.Clamp(SharedAdapterSettings.Read("code-together.ping.duration-seconds", Prefix + "Duration", 5f), 0.5f, 30f);
            float size = Mathf.Clamp(SharedAdapterSettings.Read("code-together.ping.size", Prefix + "Size", 1f), 0.25f, 3f);
            bool reduce = SharedAdapterSettings.Read("code-together.ping.reduced-motion", Prefix + "ReducedMotion", false);
            if ((reduce != _reducedMotion || size != _size) && Markers.Count > 0) SceneViewInvalidation.Request();
            _reducedMotion = reduce;
            _size = size;
        }

        private static bool MarkerAppearanceChanged(CoordinatorParticipant[] roster)
        {
            if (roster == _markerRoster) return false;
            for (int i = 0; i < Markers.Count; i++)
            {
                uint userId = Markers[i].Ping.UserId;
                CoordinatorParticipant before = FindParticipant(_markerRoster, userId);
                CoordinatorParticipant after = FindParticipant(roster, userId);
                if (before?.color != after?.color || before?.username != after?.username) return true;
            }
            return false;
        }

        private static CoordinatorParticipant FindParticipant(CoordinatorParticipant[] roster, uint userId)
        {
            for (int i = 0; roster != null && i < roster.Length; i++)
                if (roster[i]?.userId == userId) return roster[i];
            return null;
        }

        private static void OnSceneGUI(SceneView view)
        {
            if (_scene.Length == 0 || _scene != SceneGuideOverlay.GetSceneId() || Event.current.type != EventType.Repaint) return;
            double now = EditorApplication.timeSinceStartup;
            if (_pendingView == view)
            {
                LocalCoordinatorClient client = DrawingSettingsWindow.ExistingCoordinator;
                if (now > _pendingUntil || now < _nextPing) _pendingView = null;
                else if (_session == null || _announced == _scene && client != null && !client.Busy)
                {
                    _pendingView = null;
                    PlacePing(client, view, _pendingPosition, now);
                }
            }
            for (int i = 0; i < Markers.Count; i++)
                if (now < Markers[i].Expires) DrawMarker(view, Markers[i], now);
        }

        private static void PlacePing(LocalCoordinatorClient client, SceneView view, Vector2 point, double now)
        {
            Ray ray = HandleUtility.GUIPointToWorldRay(point);
            Vector3 world;
            if (SceneManager.GetActiveScene().GetPhysicsScene().Raycast(ray.origin, ray.direction, out RaycastHit hit, Mathf.Infinity, _surfaceLayers, QueryTriggerInteraction.Ignore))
                world = hit.point;
            else
            {
                var plane = new Plane(view.camera.transform.forward, view.pivot);
                world = plane.Raycast(ray, out float distance) ? ray.GetPoint(distance) : view.pivot;
            }
            PlaceWorldPing(client, world, now);
        }

        internal static bool TryReping(string scene, out Vector3 position)
        {
            position = default;
            if (scene != _scene || LastPing is not ScenePingMessage ping || ping.Scene != scene) return false;
            position = ping.Position;
            PlaceWorldPing(DrawingSettingsWindow.ExistingCoordinator, position, EditorApplication.timeSinceStartup);
            return true;
        }

        private static void PlaceWorldPing(LocalCoordinatorClient client, Vector3 world, double now)
        {
            uint userId = client?.LocalUserId ?? 0;
            if (_session != null && userId != 0) client.TrySendMessage(new CoordinatorSessionMessage
            {
                type = ScenePingMessage.Event, route = "others", data = new CoordinatorSessionPayload { scene = _scene, x = world.x, y = world.y, z = world.z }
            });
            _nextPing = now + 0.4;
            ShowPing(new ScenePingMessage(userId, _scene, world), now);
        }

        internal static void ShowScreenshotPing(Vector3 position, uint userId)
        {
            if (AdapterScreenshotPreview.Client == null) return;
            string scene = SceneGuideOverlay.GetSceneId();
            if (scene.Length > 0) ShowPing(new ScenePingMessage(userId, scene, position), EditorApplication.timeSinceStartup);
        }

        private static void ShowPing(ScenePingMessage ping, double now)
        {
            LastPing = ping;
            if (Markers.Count == 32) Markers.RemoveAt(0);
            Markers.Add(new Marker(ping, now));
            SceneViewInvalidation.Request();
            if (AdapterScreenshotPreview.Client == null) AdapterAudio.Play(AdapterSound.Ping);
        }

        private static void DrawMarker(SceneView view, Marker marker, double now)
        {
            LocalCoordinatorClient client = DrawingSettingsWindow.ExistingCoordinator;
            uint userId = marker.Ping.UserId;
            Color color = userId == 0 || userId == client?.LocalUserId ? SceneGuideOverlay.LocalGuideColor : Color.white;
            string username = null;
            CoordinatorParticipant[] people = client?.Participants;
            for (int i = 0; people != null && i < people.Length; i++)
            {
                if (people[i]?.userId != userId) continue;
                username = people[i].username;
                if (!string.IsNullOrEmpty(people[i].color) && ColorUtility.TryParseHtmlString(people[i].color, out Color participantColor)) color = participantColor;
                break;
            }

            Vector3 point = marker.Ping.Position;
            float size = HandleUtility.GetHandleSize(point) * 0.19f * _size;
            float age = (float)(now - marker.Time);
            float fade = Mathf.Clamp01((float)(marker.Expires - now) / 0.5f);
            float bob = _reducedMotion ? 0f : Mathf.Abs(Mathf.Sin(age * 5f)) * size * 0.24f;
            Vector3 up = view.in2DMode ? view.camera.transform.up : Vector3.up;
            Quaternion rotation = Quaternion.AngleAxis(_reducedMotion ? 0f : age * 95f, up) *
                Quaternion.FromToRotation(Vector3.up, up) * DiamondRotation;
            Vector3 center = point + up * (size * 0.9f + bob);
            for (int i = 0; i < Corners.Length; i++)
                Corners[i] = center + rotation * new Vector3((i & 1) - 0.5f, ((i >> 1) & 1) - 0.5f, ((i >> 2) & 1) - 0.5f) * size;
            color.a = 0.46f * fade;
            Color outline = Color.Lerp(color, Color.white, 0.45f);
            outline.a = 0.86f * fade;
            for (int face = 0; face < Faces.GetLength(0); face++)
            {
                for (int corner = 0; corner < 4; corner++) Face[corner] = Corners[Faces[face, corner]];
                Vector3 towardCamera = view.camera.orthographic ? -view.camera.transform.forward : view.camera.transform.position - Face[0];
                if (Vector3.Dot(Vector3.Cross(Face[1] - Face[0], Face[2] - Face[0]), towardCamera) > 0f)
                    Handles.DrawSolidRectangleWithOutline(Face, color, outline);
            }
            if (string.IsNullOrEmpty(username)) return;
            PingLabel.text = username;
            Handles.Label(center + up * size, PingLabel);
        }

    }
}
