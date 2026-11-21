using System;
using System.Collections.Generic;
using UnityEngine;

namespace BlueTeamGames.CodeTogether
{
    internal sealed class SceneGuide
    {
        internal readonly string SceneId;
        internal readonly string OwnerId;
        internal readonly Vector3[] Path;

        internal SceneGuide(string sceneId, string ownerId, Vector3[] path)
        {
            SceneId = sceneId;
            OwnerId = ownerId;
            Path = path;
        }

        internal SceneGuide(string sceneId, string ownerId, IReadOnlyList<Vector2> path, GuidePlane plane, float height)
        {
            SceneId = sceneId;
            OwnerId = ownerId;
            Path = new Vector3[path.Count];
            for (int i = 0; i < path.Count; i++)
                Path[i] = GuideGeometry.ToWorld(path[i], plane, height);
        }
    }

    internal sealed class SceneGuideStore
    {
        private readonly List<SceneGuide> _guides = new List<SceneGuide>();
        private readonly List<Vector3[]> _remaining = new List<Vector3[]>();
        internal IReadOnlyList<SceneGuide> Guides => _guides;

        internal void Add(SceneGuide guide) => _guides.Add(guide);

        internal bool Delete(string sceneId, string ownerId, SceneGuide guide)
        {
            return guide != null && CanDelete(sceneId, ownerId, guide) && _guides.Remove(guide);
        }

        internal int DeleteAll(string sceneId, string ownerId)
        {
            int removed = 0;
            for (int i = _guides.Count - 1; i >= 0; i--)
            {
                if (!CanDelete(sceneId, ownerId, _guides[i]))
                    continue;

                _guides.RemoveAt(i);
                removed++;
            }

            return removed;
        }

        internal bool EraseBrush(string sceneId, string ownerId, Vector2 center, float radius, Func<Vector3, Vector3> project)
        {
            bool changed = false;
            for (int i = _guides.Count - 1; i >= 0; i--)
            {
                SceneGuide guide = _guides[i];
                if (!CanDelete(sceneId, ownerId, guide) || guide.Path.Length < 2 || !GuideEraser.Clip(guide.Path, center, radius, project, _remaining))
                    continue;

                _guides.RemoveAt(i);
                for (int j = 0; j < _remaining.Count; j++)
                    _guides.Insert(i + j, new SceneGuide(sceneId, ownerId, _remaining[j]));
                changed = true;
            }
            _remaining.Clear();
            return changed;
        }

        private static bool CanDelete(string sceneId, string ownerId, SceneGuide guide)
        {
            return string.Equals(sceneId, guide.SceneId, StringComparison.Ordinal) && string.Equals(ownerId, guide.OwnerId, StringComparison.Ordinal);
        }
    }
}
