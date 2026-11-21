using UnityEditor;
using UnityEngine;

namespace BlueTeamGames.CodeTogether
{
    internal sealed partial class DrawingSettingsWindow : EditorWindow
    {
        private const string Prefix = "BlueTeamGames.CodeTogether.Drawing.";
        internal static GuidePlane Plane => (GuidePlane)EditorPrefs.GetInt(Prefix + "Plane", (int)GuidePlane.Camera);
        internal static bool FollowSurfaces => EditorPrefs.GetBool(Prefix + "FollowSurfaces", true);
        internal static float Height => EditorPrefs.GetFloat(Prefix + "Height", 0f);
        internal static float Snap => EditorPrefs.GetFloat(Prefix + "Snap", 0.5f);
        internal static float Width => EditorPrefs.GetFloat(Prefix + "Width", 2f);
        internal static int HeightMask => EditorPrefs.GetInt(Prefix + "HeightMask", ~0);
        internal static float MinSegment => EditorPrefs.GetFloat(Prefix + "MinSegment", 0.05f);
        internal static float Smoothing => EditorPrefs.GetFloat(Prefix + "Smoothing", 0.2f);
        internal static bool PencilSnap => EditorPrefs.GetBool(Prefix + "PencilSnap");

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
                EditorPrefs.SetInt(Prefix + "Plane", (int)plane);
                SetHeight(height);
                EditorPrefs.SetBool(Prefix + "FollowSurfaces", follow);
                EditorPrefs.SetInt(Prefix + "HeightMask", UnityEditorInternal.InternalEditorUtility.ConcatenatedLayersMaskToLayerMask(mask.value));
                EditorPrefs.SetFloat(Prefix + "Snap", snap);
                EditorPrefs.SetFloat(Prefix + "Width", width);
                SceneView.RepaintAll();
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
                EditorPrefs.SetFloat(Prefix + "MinSegment", minSegment);
                EditorPrefs.SetFloat(Prefix + "Smoothing", smoothing);
                EditorPrefs.SetBool(Prefix + "PencilSnap", pencilSnap);
            }

            EditorGUILayout.Space();
            if (GUILayout.Button("Erase All My Guides") && EditorUtility.DisplayDialog("Erase Guides", "Erase your guides in the active scene?", "Erase", "Cancel"))
                SceneGuideOverlay.DeleteAll();
        }
    }
}
