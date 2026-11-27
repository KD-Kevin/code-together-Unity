using System;
using System.Collections.Generic;
using UnityEngine;

namespace BlueTeamGames.CodeTogether
{
    internal sealed class SceneGuide
    {
        internal readonly string SceneId;
        internal readonly string Id;
        internal readonly uint? UserId;
        internal readonly string LastColor;
        internal readonly string OwnerId;
        internal readonly Vector3[] Path;

        internal SceneGuide(string sceneId, string ownerId, Vector3[] path, string id = null, uint? userId = null, string lastColor = null)
        {
            SceneId = sceneId;
            OwnerId = ownerId;
            Path = path;
            Id = id ?? Guid.NewGuid().ToString("N");
            UserId = userId;
            LastColor = lastColor;
        }

        internal SceneGuide(string sceneId, string ownerId, IReadOnlyList<Vector2> path, GuidePlane plane, float height)
            : this(sceneId, ownerId, new Vector3[path.Count])
        {
            for (int i = 0; i < path.Count; i++)
                Path[i] = GuideGeometry.ToWorld(path[i], plane, height);
        }
    }

    internal sealed class SceneGuideStore
    {
        private readonly List<SceneGuide> _guides = new List<SceneGuide>();
        private readonly List<Vector3[]> _remaining = new List<Vector3[]>();
        internal IReadOnlyList<SceneGuide> Guides => _guides;
        internal int Revision { get; private set; }

        private readonly Action<SceneGuide, bool> _changed;
        private readonly int _pointLimit;

        internal SceneGuideStore(Action<SceneGuide, bool> changed = null, int pointLimit = int.MaxValue)
        {
            _changed = changed;
            _pointLimit = pointLimit;
        }

        internal SceneGuide Add(SceneGuide guide)
        {
            Revision++;
            return Insert(guide, _guides.Count);
        }

        private SceneGuide Insert(SceneGuide guide, int index)
        {
            if (guide.Path.Length <= _pointLimit)
            {
                _guides.Insert(index, guide);
                _changed?.Invoke(guide, false);
                return guide;
            }

            SceneGuide first = null;
            for (int offset = 0; offset < guide.Path.Length - 1; offset += _pointLimit - 1)
            {
                var points = new Vector3[Math.Min(_pointLimit, guide.Path.Length - offset)];
                Array.Copy(guide.Path, offset, points, 0, points.Length);
                var part = new SceneGuide(guide.SceneId, guide.OwnerId, points);
                first ??= part;
                _guides.Insert(index++, part);
                _changed?.Invoke(part, false);
            }
            return first;
        }

        internal void Apply(string scene, string id, SceneGuide guide)
        {
            for (int i = 0; i < _guides.Count; i++)
            {
                if (_guides[i].Id != id || _guides[i].SceneId != scene) continue;
                if (guide == null) _guides.RemoveAt(i);
                else _guides[i] = guide;
                Revision++;
                return;
            }
            if (guide != null)
            {
                _guides.Add(guide);
                Revision++;
            }
        }

        internal void Clear(string scene = null, Predicate<SceneGuide> keep = null)
        {
            if (_guides.RemoveAll(guide => (scene == null || scene == guide.SceneId) && keep?.Invoke(guide) != true) != 0) Revision++;
        }

        internal bool Delete(string sceneId, string ownerId, SceneGuide guide)
        {
            if (guide == null || !CanDelete(sceneId, ownerId, guide) || !_guides.Remove(guide)) return false;
            _changed?.Invoke(guide, true);
            Revision++;
            return true;
        }

        internal int DeleteAll(string sceneId, string ownerId)
        {
            int removed = 0;
            for (int i = _guides.Count - 1; i >= 0; i--)
            {
                if (!CanDelete(sceneId, ownerId, _guides[i]))
                    continue;

                SceneGuide guide = _guides[i];
                _guides.RemoveAt(i);
                _changed?.Invoke(guide, true);
                removed++;
            }

            if (removed != 0) Revision++;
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
                _changed?.Invoke(guide, true);
                for (int j = _remaining.Count - 1; j >= 0; j--)
                    Insert(new SceneGuide(sceneId, ownerId, _remaining[j]), i);
                changed = true;
            }
            _remaining.Clear();
            if (changed) Revision++;
            return changed;
        }

        private static bool CanDelete(string sceneId, string ownerId, SceneGuide guide)
        {
            return string.Equals(sceneId, guide.SceneId, StringComparison.Ordinal) && string.Equals(ownerId, guide.OwnerId, StringComparison.Ordinal);
        }
    }
}
