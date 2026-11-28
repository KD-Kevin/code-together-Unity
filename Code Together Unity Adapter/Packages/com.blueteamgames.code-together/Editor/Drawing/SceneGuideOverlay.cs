using Unity.Profiling;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BlueTeamGames.CodeTogether
{
    [InitializeOnLoad]
    internal static class SceneGuideOverlay
    {
        private const string LocalOwner = "local";
        private static readonly SceneGuideStore OfflineStore = new SceneGuideStore();
        private static SceneGuideStore Store => AdapterScreenshotPreview.Guides ?? UnityGuideSync.ActiveStore ?? OfflineStore;
        private static SceneGuideStore _contextStore;
        private static int _contextStoreRevision, _contextRevision;
        private static readonly List<Vector2> Points = new List<Vector2>();
        private static readonly List<Vector2> Path = new List<Vector2>();
        private static readonly string[] ToolLabels = { "Select", "Line", "Pencil", "Spline", "Oval", "Rectangle", "Erase Brush" };
        private static readonly List<Vector3> WorldPath = new List<Vector3>();
        private static readonly System.Func<Vector2, Vector3> ProjectSample = ProjectSurface;
        private static Color _guideColor = new Color(0.7f, 0.48f, 1f);
        internal static Color LocalGuideColor => UnityGuideSync.LocalColor(_guideColor);
        internal static IReadOnlyList<SceneGuide> Guides => Store.Guides;
        internal static int GuideRevision
        {
            get
            {
                SceneGuideStore store = Store;
                if (_contextStore != store || _contextStoreRevision != store.Revision)
                {
                    _contextStore = store;
                    _contextStoreRevision = store.Revision;
                    _contextRevision++;
                }
                return _contextRevision;
            }
        }
        private static string _favoriteColorName;
        private static double _nextColorRefresh;
        private static bool _sceneIdValid;
        private static int _sceneHandle;
        private static string _sceneId = string.Empty;
        internal static bool HasPreview => _previewCount > 1;
        private static readonly int ControlHint = "CodeTogetherSceneGuides".GetHashCode();
        private static GuideTool _tool;
        private static SceneGuide _selected;
        private static SceneView _inputView;
        private static string _inputScene;
        private static Vector3[] _preview = System.Array.Empty<Vector3>();
        private static readonly List<Vector2> ProjectedPath = new List<Vector2>();
        private static readonly List<int> ProjectionOffsets = new List<int>();
        private static int _previewCount;
        private static bool _previewConstrained;
        private static bool _expanded;
        private static bool _sampling;
        private static int _dragControl;
        private static GuidePlane _strokePlane;
        private static float _strokeHeight;
        private static float _strokeSnap;
        private static float _eraserRadius = 20f;
        private static Vector2 _previousErasePosition;
        private static bool _eraseOrthographic;
        private static readonly Vector3[] EraserRing = new Vector3[49];
        private static readonly System.Func<Vector3, Vector3> ProjectForEraser = ProjectEraserPoint;
        private static Vector3 _cameraOrigin, _cameraPosition, _cameraRight, _cameraUp, _cameraForward;
        private static float _nearDistance, _farDistance;
        private static bool _orthographic, _strokeFollowSurfaces;
        private static int _strokeMask;

        static SceneGuideOverlay()
        {
            SceneView.duringSceneGui += OnSceneGUI;
            EditorApplication.update += RefreshGuideColor;
            EditorApplication.projectChanged += InvalidateSceneId;
            EditorSceneManager.sceneSaved += _ => InvalidateSceneId();
        }

        private static void RefreshGuideColor()
        {
            double now = EditorApplication.timeSinceStartup;
            if (now < _nextColorRefresh)
                return;
            _nextColorRefresh = now + 1;
            string name = LocalFavoriteColor.Load(ParticipantPalette.DefaultName);
            if (name == _favoriteColorName)
                return;

            for (int i = 0; i < ParticipantPalette.Presets.Length; i++)
            {
                if (ParticipantPalette.Presets[i].Name != name)
                    continue;

                _favoriteColorName = name;
                _guideColor = ParticipantPalette.Presets[i].Color;
                if (Store.Guides.Count != 0 || HasPreview) SceneViewInvalidation.Request();
                return;
            }
        }

        internal static void BeginHeightSample()
        {
            _sampling = true;
            CancelStroke();
            if (SceneView.lastActiveSceneView != null)
                SceneView.lastActiveSceneView.Focus();
            SceneViewInvalidation.Request();
        }

        internal static void DeleteAll()
        {
            if (Store.DeleteAll(GetSceneId(), LocalOwner) == 0) return;
            _selected = null;
            SceneViewInvalidation.Request();
        }

        internal static void ConfirmDeleteAll()
        {
            if (EditorUtility.DisplayDialog("Erase Guides", "Erase your guides in the active scene?", "Erase", "Cancel"))
                DeleteAll();
        }

        internal static string GetSceneId()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage() != null)
                return string.Empty;

            Scene scene = SceneManager.GetActiveScene();
            if (!_sceneIdValid || _sceneHandle != scene.handle)
            {
                _sceneHandle = scene.handle;
                string path = scene.path;
                _sceneId = string.IsNullOrEmpty(path) ? string.Empty : AssetDatabase.AssetPathToGUID(path);
                _sceneIdValid = true;
            }
            return _sceneId;
        }

        private static void InvalidateSceneId() => _sceneIdValid = false;

        private static void OnSceneGUI(SceneView view)
        {
            string sceneId = GetSceneId();
            if (_inputView == view && _inputScene != sceneId)
                CancelStroke(view);

            int control = GUIUtility.GetControlID(ControlHint, FocusType.Passive);
            Event current = Event.current;
            bool canDraw = sceneId.Length > 0;
            Rect toolbar = DrawToolbar(view, canDraw, sceneId);
            if (!canDraw)
                return;

            if (current.type == EventType.Repaint)
                RenderGuides(sceneId, view);

            if (current.type == EventType.KeyDown && current.keyCode == KeyCode.Escape && (_sampling || Points.Count > 0))
            {
                _sampling = false;
                CancelStroke(view);
                current.Use();
                view.Repaint();
                return;
            }

            if (!_sampling && !_expanded)
                return;

            bool overToolbar = toolbar.Contains(current.mousePosition);
            if (current.type == EventType.Layout && !current.alt && !overToolbar && (_sampling || _tool != GuideTool.Select || FindGuide(sceneId, current.mousePosition) != null))
                HandleUtility.AddDefaultControl(control);

            if (current.alt || overToolbar)
            {
                if (_inputView == view && _dragControl != 0 && current.rawType == EventType.MouseUp && current.button == 0)
                    CancelStroke(view);
                return;
            }

            if (_sampling)
            {
                if (current.type == EventType.MouseDown && current.button == 0)
                {
                    Ray ray = HandleUtility.GUIPointToWorldRay(current.mousePosition);
                    if (SceneManager.GetActiveScene().GetPhysicsScene().Raycast(ray.origin, ray.direction, out RaycastHit hit, Mathf.Infinity, DrawingSettingsWindow.HeightMask, QueryTriggerInteraction.Ignore))
                    {
                        _sampling = false;
                        DrawingSettingsWindow.SetHeight(hit.point.y);
                        view.ShowNotification(new GUIContent($"Drawing height: {hit.point.y:0.##} m"));
                    }
                    else
                    {
                        view.ShowNotification(new GUIContent("No matching surface on the height layers"));
                    }

                    current.Use();
                }

                return;
            }

            if (_tool == GuideTool.EraseBrush)
            {
                HandleEraser(view, sceneId, current, control);
                return;
            }

            if (_tool == GuideTool.Select)
            {
                if (current.type == EventType.MouseDown && current.button == 0)
                {
                    SceneGuide selected = FindGuide(sceneId, current.mousePosition);
                    if (selected != null) current.Use();
                    if (_selected != selected)
                    {
                        _selected = selected;
                        view.Repaint();
                    }
                }

                return;
            }

            if (_tool == GuideTool.Spline && _inputView == view && current.type == EventType.KeyDown &&
                (current.keyCode == KeyCode.Return || current.keyCode == KeyCode.KeypadEnter))
            {
                FinishStroke(view, false);
                current.Use();
                return;
            }

            if (current.type != EventType.MouseDown && current.type != EventType.MouseUp && current.type != EventType.MouseMove && current.type != EventType.MouseDrag)
                return;

            if (current.type == EventType.MouseDown && current.button == 0 && Points.Count == 0)
            {
                _strokePlane = DrawingSettingsWindow.Plane;
                _strokeHeight = DrawingSettingsWindow.Height;
                Camera camera = view.camera;
                Transform transform = camera.transform;
                _cameraPosition = transform.position;
                _cameraRight = transform.right;
                _cameraUp = transform.up;
                _cameraForward = transform.forward;
                _orthographic = camera.orthographic;
                _nearDistance = camera.nearClipPlane;
                _farDistance = camera.farClipPlane;
                float depth = Mathf.Max(_nearDistance + 0.1f, Vector3.Dot(view.pivot - _cameraPosition, _cameraForward));
                _cameraOrigin = _cameraPosition + _cameraForward * depth;
                _strokeFollowSurfaces = DrawingSettingsWindow.FollowSurfaces;
                _strokeMask = DrawingSettingsWindow.HeightMask;
                _strokeSnap = _tool == GuideTool.Pencil && !DrawingSettingsWindow.PencilSnap ? 0f : DrawingSettingsWindow.Snap;
            }

            Ray cursor = HandleUtility.GUIPointToWorldRay(current.mousePosition);
            bool projected = _strokePlane == GuidePlane.Camera
                ? GuideGeometry.TryProject(cursor, _cameraOrigin, _cameraRight, _cameraUp, _strokeSnap, out Vector2 point)
                : GuideGeometry.TryProject(cursor, _strokePlane, _strokeHeight, _strokeSnap, out point);
            if (!projected)
            {
                if (_inputView == view && current.type == EventType.MouseUp && current.button == 0 && _tool != GuideTool.Spline)
                    CancelStroke(view);
                return;
            }

            if (_tool == GuideTool.Spline)
                HandleSpline(current, view, sceneId, point);
            else
                HandleDrag(current, view, sceneId, point, control);
        }

        private static void HandleEraser(SceneView view, string sceneId, Event current, int control)
        {
            Vector2 position = current.mousePosition;
            if (current.type == EventType.Repaint)
            {
                Handles.BeginGUI();
                try
                {
                    for (int i = 0; i < EraserRing.Length; i++)
                    {
                        float angle = i * (2f * Mathf.PI / (EraserRing.Length - 1));
                        EraserRing[i] = position + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * _eraserRadius;
                    }
                    using (new Handles.DrawingScope(Color.black))
                        Handles.DrawAAPolyLine(3f, EraserRing);
                    using (new Handles.DrawingScope(Color.white))
                        Handles.DrawAAPolyLine(1.5f, EraserRing);
                }
                finally
                {
                    Handles.EndGUI();
                }
                return;
            }

            if (current.type == EventType.MouseMove)
            {
                view.Repaint();
                return;
            }

            if (current.type == EventType.ScrollWheel)
                _eraserRadius = Mathf.Clamp(_eraserRadius - current.delta.y * 3f, 5f, 160f);
            else if (current.type == EventType.MouseDown && current.button == 0)
            {
                _inputView = view;
                _inputScene = sceneId;
                _dragControl = control;
                GUIUtility.hotControl = control;
                _previousErasePosition = position;
                EraseTo(view, sceneId, position);
            }
            else if (_inputView == view && _dragControl == control && (current.type == EventType.MouseDrag || (current.type == EventType.MouseUp && current.button == 0)))
            {
                EraseTo(view, sceneId, position);
                if (current.type == EventType.MouseUp)
                    CancelStroke(view);
            }
            else
                return;

            current.Use();
            view.Repaint();
        }

        private static void EraseTo(SceneView view, string sceneId, Vector2 position)
        {
            _eraseOrthographic = view.camera.orthographic;
            int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(_previousErasePosition, position) / (_eraserRadius * 0.5f)));
            for (int i = 1; i <= steps; i++)
            {
                Vector2 center = Vector2.Lerp(_previousErasePosition, position, (float)i / steps);
                if (Store.EraseBrush(sceneId, LocalOwner, center, _eraserRadius, ProjectForEraser))
                    _selected = null;
            }
            _previousErasePosition = position;
        }

        private static Vector3 ProjectEraserPoint(Vector3 point)
        {
            Vector3 projected = HandleUtility.WorldToGUIPointWithDepth(point);
            if (_eraseOrthographic && projected.z > 0f)
                projected.z = 1f;
            return projected;
        }

        private static Rect DrawToolbar(SceneView view, bool canDraw, string sceneId)
        {
            Rect rect = DrawingToolbarLayout.GetRect(view.position.width, _expanded);
            Handles.BeginGUI();
            try
            {
                using (new EditorGUI.DisabledScope(!canDraw))
                {
                    if (_expanded)
                    {
                        if (GUI.Button(DrawingToolbarLayout.GetButtonRect(rect, 0), "»", EditorStyles.miniButton))
                        {
                            _expanded = false;
                            CancelStroke(view);
                        }

                        for (int i = 0; i < ToolLabels.Length; i++)
                        {
                            if (GUI.Toggle(DrawingToolbarLayout.GetButtonRect(rect, i + 1), (int)_tool == i, ToolLabels[i], EditorStyles.miniButton) &&
                                i != (int)_tool)
                            {
                                CancelStroke(view);
                                _tool = (GuideTool)i;
                            }
                        }

                        using (new EditorGUI.DisabledScope(_selected == null || _selected.SceneId != sceneId || _selected.OwnerId != LocalOwner))
                        {
                            if (GUI.Button(DrawingToolbarLayout.GetButtonRect(rect, DrawingToolbarLayout.DeleteSelected), "Delete Selected", EditorStyles.miniButton))
                            {
                                Store.Delete(sceneId, LocalOwner, _selected);
                                _selected = null;
                                view.Repaint();
                            }
                        }

                        if (GUI.Button(DrawingToolbarLayout.GetButtonRect(rect, DrawingToolbarLayout.DeleteAll), "Delete All Mine", EditorStyles.miniButton))
                            ConfirmDeleteAll();
                    }
                    else if (GUI.Button(rect, "Drawing Tools", EditorStyles.miniButton))
                    {
                        _expanded = true;
                        _tool = GuideTool.Select;
                    }
                }
            }
            finally
            {
                Handles.EndGUI();
            }

            return rect;
        }

        private static void HandleSpline(Event current, SceneView view, string sceneId, Vector2 point)
        {
            if (current.type == EventType.MouseDown && current.button == 0)
            {
                if (Points.Count > 0 && _inputView != view)
                    return;

                _inputView = view;
                _inputScene = sceneId;
                if (current.clickCount == 2 && Points.Count >= 2)
                    FinishStroke(view, false);
                else
                {
                    GuideGeometry.TryAddPencilPoint(Points, point, 0f);
                    UpdatePreview(false);
                }

                current.Use();
                view.Repaint();
            }
            else if (_inputView == view && current.type == EventType.MouseMove && Points.Count > 0)
            {
                bool addedPreviewPoint = GuideGeometry.TryAddPencilPoint(Points, point, 0f);
                UpdatePreview(false);
                if (addedPreviewPoint)
                    Points.RemoveAt(Points.Count - 1);
                view.Repaint();
            }
        }

        private static void HandleDrag(Event current, SceneView view, string sceneId, Vector2 point, int control)
        {
            if (_tool == GuideTool.Spline && _inputView == view && current.type == EventType.KeyDown &&
                (current.keyCode == KeyCode.Return || current.keyCode == KeyCode.KeypadEnter))
            {
                FinishStroke(view, false);
                current.Use();
                return;
            }

            if (current.type != EventType.MouseDown && current.type != EventType.MouseUp && current.type != EventType.MouseMove && current.type != EventType.MouseDrag)
                return;

            if (current.type == EventType.MouseDown && current.button == 0 && Points.Count == 0)
            {
                _inputView = view;
                _inputScene = sceneId;
                Points.Add(point);
                _dragControl = control;
                GUIUtility.hotControl = control;
                current.Use();
            }
            else if (_inputView == view && GUIUtility.hotControl == control && (current.type == EventType.MouseDrag || (current.type == EventType.MouseUp && current.button == 0)))
            {
                bool changed = true;
                if (_tool == GuideTool.Pencil)
                    changed = GuideGeometry.TryAddPencilPoint(Points, point, DrawingSettingsWindow.MinSegment);
                else if (Points.Count == 1)
                    Points.Add(point);
                else
                {
                    changed = !Points[1].Equals(point);
                    Points[1] = point;
                }

                bool constrained = current.shift && (_tool == GuideTool.Oval || _tool == GuideTool.Rectangle);
                if (current.type == EventType.MouseUp) FinishStroke(view, constrained);
                else if (changed || constrained != _previewConstrained)
                {
                    _previewConstrained = constrained;
                    UpdatePreview(constrained);
                    view.Repaint();
                }
                current.Use();
            }
        }

        private static readonly ProfilerMarker PerformanceMarker = new ProfilerMarker("CodeTogether.Drawing.Preview");

        private static void UpdatePreview(bool constrained)
        {
            using var sample = PerformanceMarker.Auto();
            GuideGeometry.BuildPath(_tool, Points, constrained, DrawingSettingsWindow.Smoothing, Path);
            GuideGeometry.RefreshSamples(Path, _strokeFollowSurfaces, ProjectSample, ProjectedPath, ProjectionOffsets, WorldPath);
            _previewCount = WorldPath.Count;
            if (_preview.Length < _previewCount) _preview = new Vector3[Mathf.Max(_previewCount, Mathf.Max(64, _preview.Length * 2))];
            WorldPath.CopyTo(_preview);
        }

        private static Vector3 ProjectSurface(Vector2 point)
        {
            Vector3 fallback = _strokePlane == GuidePlane.Camera
                ? _cameraOrigin + _cameraRight * point.x + _cameraUp * point.y
                : GuideGeometry.ToWorld(point, _strokePlane, _strokeHeight);
            if (!_strokeFollowSurfaces)
                return fallback;

            Vector3 fromCamera = fallback - _cameraPosition;
            float depth = Vector3.Dot(fromCamera, _cameraForward);
            Vector3 direction = _orthographic ? _cameraForward : fromCamera.normalized;
            float alignment = Vector3.Dot(direction, _cameraForward);
            if (depth <= 0f || alignment < 0.00001f)
                return fallback;

            Vector3 origin = _orthographic
                ? fallback - _cameraForward * (depth - _nearDistance)
                : _cameraPosition + direction * (_nearDistance / alignment);
            float distance = (_farDistance - _nearDistance) / alignment;
            var physics = SceneManager.GetActiveScene().GetPhysicsScene();
            return physics.Raycast(origin, direction, out RaycastHit hit, distance, _strokeMask, QueryTriggerInteraction.Ignore) ? hit.point : fallback;
        }

        private static void FinishStroke(SceneView view, bool constrained)
        {
            GuideGeometry.BuildPath(_tool, Points, constrained, DrawingSettingsWindow.Smoothing, Path);
            if (Path.Count >= 2 && (Path.Count > 2 || (Path[1] - Path[0]).sqrMagnitude > 0.000001f))
            {
                // Reproject once against the current scene, even if the draft reused unchanged samples.
                GuideGeometry.SamplePath(Path, _strokeFollowSurfaces, ProjectSample, WorldPath);
                _selected = Store.Add(new SceneGuide(_inputScene, LocalOwner, WorldPath.ToArray()));
            }

            CancelStroke(view);
            SceneViewInvalidation.Request();
        }

        private static void CancelStroke(SceneView view = null)
        {
            if (view != null && _inputView == view && _dragControl != 0 && GUIUtility.hotControl == _dragControl)
                GUIUtility.hotControl = 0;

            _dragControl = 0;
            Points.Clear();
            Path.Clear();
            _previewCount = 0;
            _previewConstrained = false;
            ProjectedPath.Clear();
            ProjectionOffsets.Clear();
            WorldPath.Clear();
            _inputView = null;
            _inputScene = null;
        }

        private static SceneGuide FindGuide(string sceneId, Vector2 position)
        {
            SceneGuide nearest = null;
            float distance = 9f;
            for (int i = 0; i < Store.Guides.Count; i++)
            {
                SceneGuide guide = Store.Guides[i];
                if (guide.SceneId != sceneId)
                    continue;

                for (int j = 1; j < guide.Path.Length; j++)
                {
                    Vector2 a = HandleUtility.WorldToGUIPoint(guide.Path[j - 1]);
                    Vector2 b = HandleUtility.WorldToGUIPoint(guide.Path[j]);
                    float candidate = HandleUtility.DistancePointToLineSegment(position, a, b);
                    if (candidate >= distance)
                        continue;

                    nearest = guide;
                    distance = candidate;
                }
            }

            return nearest;
        }

        private static void RenderGuides(string sceneId, SceneView view)
        {
            float width = DrawingSettingsWindow.Width;
            IReadOnlyList<SceneGuide> guides = Store.Guides;
            for (int i = 0; i < guides.Count; i++)
            {
                SceneGuide guide = guides[i];
                if (guide.SceneId != sceneId) continue;
                using (new Handles.DrawingScope(UnityGuideSync.GuideColor(guide, _guideColor)))
                    Handles.DrawAAPolyLine(guide == _selected ? width + 1f : width, guide.Path);
            }

            if (_inputView == view && HasPreview)
            {
                using (new Handles.DrawingScope(LocalGuideColor))
                    Handles.DrawAAPolyLine(width, _previewCount, _preview);
            }
        }
    }

    internal static class DrawingToolbarLayout
    {
        private const float LeftInset = 44f;
        private const float TopInset = 8f;
        private const float MinGizmoInset = 100f;
        private const float GizmoInset = 112f;
        private const float BelowGizmoInset = 102f;
        private const float ButtonHeight = 19f;
        private const float Gap = 2f;
        private static readonly float[] Widths = { 24f, 48f, 38f, 48f, 48f, 40f, 66f, 78f, 101f, 98f };
        internal const int DeleteSelected = 8;
        internal const int DeleteAll = 9;

        internal static Rect GetRect(float viewWidth, bool expanded)
        {
            float spaceBesideToolbar = viewWidth - LeftInset - 105f;
            bool fitsBesideGizmo = spaceBesideToolbar >= MinGizmoInset;
            float rightInset = fitsBesideGizmo ? Mathf.Min(GizmoInset, spaceBesideToolbar) : 8f;
            float rightEdge = Mathf.Max(LeftInset, viewWidth - rightInset);
            float width = Mathf.Min(rightEdge - LeftInset, expanded ? 607f : 105f);
            var area = new Rect(rightEdge - width, fitsBesideGizmo ? TopInset : BelowGizmoInset, width, ButtonHeight);
            if (expanded) area.yMax = GetButtonRect(area, DeleteAll).yMax;
            return area;
        }

        internal static Rect GetButtonRect(Rect area, int index)
        {
            float rowWidth = 0f;
            float buttonOffset = 0f;
            float y = area.yMin;
            for (int i = 0; i < Widths.Length; i++)
            {
                float width = Mathf.Min(Widths[i], area.width);
                float offset = rowWidth > 0f ? rowWidth + Gap : 0f;
                if (offset + width > area.width)
                {
                    if (i > index) break;
                    offset = 0f;
                    y += ButtonHeight + Gap;
                }
                if (i == index) buttonOffset = offset;
                rowWidth = offset + width;
            }
            return new Rect(area.xMax - rowWidth + buttonOffset, y, Mathf.Min(Widths[index], area.width), ButtonHeight);
        }
    }
}
