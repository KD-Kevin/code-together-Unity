using Unity.Profiling;
using UnityEditor;

namespace BlueTeamGames.CodeTogether
{
    internal static class SceneViewInvalidation
    {
        private static bool _pending;

        internal static void Request()
        {
            if (_pending) return;
            _pending = true;
            EditorApplication.delayCall += Flush;
        }

        private static readonly ProfilerMarker PerformanceMarker = new ProfilerMarker("CodeTogether.SceneView.Repaint");

        private static void Flush()
        {
            _pending = false;
            if (SceneView.sceneViews.Count == 0) return;
            using var sample = PerformanceMarker.Auto();
            SceneView.RepaintAll();
        }
    }
}

