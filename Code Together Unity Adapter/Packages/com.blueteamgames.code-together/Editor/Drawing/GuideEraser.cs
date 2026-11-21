using System;
using System.Collections.Generic;
using UnityEngine;

namespace BlueTeamGames.CodeTogether
{
    internal static class GuideEraser
    {
        internal static bool Clip(Vector3[] path, Vector2 center, float radius, Func<Vector3, Vector3> project, List<Vector3[]> remaining)
        {
            remaining.Clear();
            List<Vector3> piece = null;
            Vector3 screenA = project(path[0]);
            for (int i = 1; i < path.Length; i++)
            {
                Vector3 screenB = project(path[i]);
                if (InsideBrush(screenA, screenB, center, radius, out float start, out float end))
                {
                    if (piece == null)
                    {
                        piece = new List<Vector3>();
                        for (int j = 0; j < i; j++)
                            piece.Add(path[j]);
                    }

                    if (start > 0f)
                    {
                        if (piece.Count == 0)
                            piece.Add(path[i - 1]);
                        piece.Add(WorldPoint(path[i - 1], path[i], screenA.z, screenB.z, start));
                    }
                    if (piece.Count >= 2)
                        remaining.Add(piece.ToArray());
                    piece.Clear();

                    if (end < 1f)
                    {
                        piece.Add(WorldPoint(path[i - 1], path[i], screenA.z, screenB.z, end));
                        piece.Add(path[i]);
                    }
                }
                else if (piece != null)
                {
                    if (piece.Count == 0)
                        piece.Add(path[i - 1]);
                    piece.Add(path[i]);
                }
                screenA = screenB;
            }

            if (piece?.Count >= 2)
                remaining.Add(piece.ToArray());
            return piece != null;
        }

        private static bool InsideBrush(Vector3 a, Vector3 b, Vector2 center, float radius, out float start, out float end)
        {
            start = 0f;
            end = 1f;
            if (a.z <= 0f || b.z <= 0f)
                return false;

            Vector2 offset = new Vector2(a.x, a.y) - center;
            Vector2 direction = new Vector2(b.x - a.x, b.y - a.y);
            float lengthSquared = direction.sqrMagnitude;
            if (lengthSquared < 0.00001f)
                return offset.sqrMagnitude < radius * radius;

            float closest = -Vector2.Dot(offset, direction) / lengthSquared;
            float remaining = radius * radius - (offset + closest * direction).sqrMagnitude;
            if (remaining <= 0f)
                return false;

            float half = Mathf.Sqrt(remaining / lengthSquared);
            start = Mathf.Clamp01(closest - half);
            end = Mathf.Clamp01(closest + half);
            return end > start + 0.00001f;
        }

        private static Vector3 WorldPoint(Vector3 a, Vector3 b, float depthA, float depthB, float fraction)
        {
            // Screen interpolation needs a depth correction before it is used in world space.
            return Vector3.LerpUnclamped(a, b, fraction * depthA / Mathf.Lerp(depthB, depthA, fraction));
        }
    }
}
