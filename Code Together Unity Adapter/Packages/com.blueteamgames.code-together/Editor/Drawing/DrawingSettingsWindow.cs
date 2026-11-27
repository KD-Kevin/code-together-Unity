using UnityEditor;
using UnityEngine;

namespace BlueTeamGames.CodeTogether
{
    internal sealed partial class DrawingSettingsWindow : EditorWindow
    {
        private const string Prefix = "BlueTeamGames.CodeTogether.Drawing.";
        internal static GuidePlane Plane => (GuidePlane)Mathf.Clamp(SharedAdapterSettings.Read("code-together.drawing.placement-plane", Prefix + "Plane", (int)GuidePlane.Camera), 0, 2);
        internal static bool FollowSurfaces => SharedAdapterSettings.Read("code-together.drawing.follow-surfaces", Prefix + "FollowSurfaces", true);
        internal static float Height => EditorPrefs.GetFloat(Prefix + "Height", 0f);
        internal static float Snap => SharedAdapterSettings.Read("code-together.drawing.snap-meters", Prefix + "Snap", 0.5f);
        internal static float Width => SharedAdapterSettings.Read("code-together.drawing.line-width", Prefix + "Width", 2f);
        internal static int HeightMask => EditorPrefs.GetInt(Prefix + "HeightMask", ~0);
        internal static float MinSegment => SharedAdapterSettings.Read("code-together.drawing.pencil-min-segment-meters", Prefix + "MinSegment", 0.05f);
        internal static float Smoothing => SharedAdapterSettings.Read("code-together.drawing.pencil-smoothing", Prefix + "Smoothing", 0.2f);
        internal static bool PencilSnap => SharedAdapterSettings.Read("code-together.drawing.pencil-snap", Prefix + "PencilSnap", false);

        [MenuItem("Tools/Blue Team Games/Code Together/Adapter")]
        private static void Open()
        {
            GetWindow<DrawingSettingsWindow>("Code Together");
        }

        internal static void SetHeight(float height)
        {
            EditorPrefs.SetFloat(Prefix + "Height", height);
        }

        private void DrawDrawingSettings()
        {
            EditorGUI.BeginChangeCheck();
            GuidePlane plane = (GuidePlane)EditorGUILayout.EnumPopup("Plane", Plane);
            float height;
            using (new EditorGUI.DisabledScope(plane == GuidePlane.Camera))
                height = EditorGUILayout.FloatField("Fixed Height", Height);
            bool follow = EditorGUILayout.Toggle("Follow Surfaces", FollowSurfaces);
            LayerMask mask = EditorGUILayout.MaskField("Height Layer Mask", UnityEditorInternal.InternalEditorUtility.LayerMaskToConcatenatedLayersMask(HeightMask), UnityEditorInternal.InternalEditorUtility.layers);
            float snap = Mathf.Max(0f, EditorGUILayout.FloatField("Snap", Snap));
            float width = EditorGUILayout.Slider("Line Width", Width, 1f, 8f);
            if (EditorGUI.EndChangeCheck())
            {
                SharedAdapterSettings.Write("code-together.drawing.placement-plane", (int)plane);
                SetHeight(height);
                SharedAdapterSettings.Write("code-together.drawing.follow-surfaces", follow);
                EditorPrefs.SetInt(Prefix + "HeightMask", UnityEditorInternal.InternalEditorUtility.ConcatenatedLayersMaskToLayerMask(mask.value));
                SharedAdapterSettings.Write("code-together.drawing.snap-meters", snap);
                SharedAdapterSettings.Write("code-together.drawing.line-width", width);
                SceneViewInvalidation.Request();
            }

            using (new EditorGUI.DisabledScope(plane != GuidePlane.GroundXZ))
            {
                if (GUILayout.Button("Sample Height"))
                    SceneGuideOverlay.BeginHeightSample();
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Pencil", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            float minSegment = Mathf.Max(0.001f, EditorGUILayout.FloatField("Minimum Segment Length", MinSegment));
            float smoothing = EditorGUILayout.Slider("Smoothing", Smoothing, 0f, 1f);
            bool pencilSnap = EditorGUILayout.Toggle("Snap to Grid", PencilSnap);
            if (EditorGUI.EndChangeCheck())
            {
                SharedAdapterSettings.Write("code-together.drawing.pencil-min-segment-meters", minSegment);
                SharedAdapterSettings.Write("code-together.drawing.pencil-smoothing", smoothing);
                SharedAdapterSettings.Write("code-together.drawing.pencil-snap", pencilSnap);
            }

            EditorGUILayout.Space();
            if (GUILayout.Button("Erase All My Guides"))
                SceneGuideOverlay.ConfirmDeleteAll();
        }
    }
}
