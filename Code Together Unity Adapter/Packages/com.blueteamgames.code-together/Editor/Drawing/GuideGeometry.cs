using System.Collections.Generic;
using UnityEngine;

namespace BlueTeamGames.CodeTogether
{
    internal enum GuidePlane
    {
        [InspectorName("Ground (XZ)")] GroundXZ,
        [InspectorName("Scene (XY)")] SceneXY,
        Camera
    }
    internal enum GuideTool { Select, Line, Pencil, Spline, Oval, Rectangle, EraseBrush }

    internal static class GuideGeometry
    {
        internal static Vector3 ToWorld(Vector2 point, GuidePlane plane, float height)
        {
            return plane == GuidePlane.GroundXZ ? new Vector3(point.x, height, point.y) : new Vector3(point.x, point.y, height);
        }

        internal static bool TryProject(Ray ray, GuidePlane plane, float height, float snap, out Vector2 point)
        {
            Vector3 right = Vector3.right;
            Vector3 up = plane == GuidePlane.GroundXZ ? Vector3.forward : Vector3.up;
            return TryProject(ray, ToWorld(Vector2.zero, plane, height), right, up, snap, out point);
        }

        internal static bool TryProject(Ray ray, Vector3 origin, Vector3 right, Vector3 up, float snap, out Vector2 point)
        {
            Vector3 normal = Vector3.Cross(right, up);
            float rayAngle = Vector3.Dot(ray.direction, normal);
            point = default;
            if (Mathf.Abs(rayAngle) < 0.00001f)
                return false;

            float distance = Vector3.Dot(origin - ray.origin, normal) / rayAngle;
            if (distance < 0f)
                return false;

            Vector3 local = ray.GetPoint(distance) - origin;
            point = new Vector2(Vector3.Dot(local, right), Vector3.Dot(local, up));
            if (snap > 0f)
                point = new Vector2(Mathf.Round(point.x / snap), Mathf.Round(point.y / snap)) * snap;
            return true;
        }

        internal static void SamplePath(IReadOnlyList<Vector2> path, bool followSurfaces, System.Func<Vector2, Vector3> project, List<Vector3> samples)
        {
            samples.Clear();
            if (path.Count == 0)
                return;

            samples.Add(project(path[0]));
            for (int i = 1; i < path.Count; i++)
            {
                Vector2 start = path[i - 1];
                Vector2 end = path[i];
                int steps = followSurfaces ? Mathf.Clamp(Mathf.CeilToInt(Vector2.Distance(start, end) / 0.25f), 1, 128) : 1;
                for (int j = 1; j <= steps; j++)
                    samples.Add(project(Vector2.Lerp(start, end, (float)j / steps)));
            }
        }

        internal static bool TryAddPencilPoint(List<Vector2> points, Vector2 point, float minLength)
        {
            if (points.Count > 0 && (points[points.Count - 1] - point).sqrMagnitude <= minLength * minLength)
                return false;

            points.Add(point);
            return true;
        }

        internal static void BuildPath(GuideTool tool, IReadOnlyList<Vector2> points, bool constrain, float smoothing, List<Vector2> path)
        {
            path.Clear();
            if (points.Count < 2)
                return;

            Vector2 start = points[0];
            Vector2 end = points[points.Count - 1];
            switch (tool)
            {
                case GuideTool.Line:
                    path.Add(start);
                    path.Add(end);
                    break;
                case GuideTool.Pencil:
                    path.Add(start);
                    for (int i = 1; i < points.Count - 1; i++)
                        path.Add(Vector2.Lerp(points[i], (points[i - 1] + points[i + 1]) * 0.5f, smoothing));
                    path.Add(end);
                    break;
                case GuideTool.Spline:
                    AppendSpline(points, path);
                    break;
                case GuideTool.Rectangle:
                case GuideTool.Oval:
                    if (constrain)
                    {
                        Vector2 delta = end - start;
                        float size = Mathf.Max(Mathf.Abs(delta.x), Mathf.Abs(delta.y));
                        end = start + new Vector2(Mathf.Sign(delta.x), Mathf.Sign(delta.y)) * size;
                    }
                    AppendShape(tool, start, end, path);
                    break;
            }
        }

        private static void AppendShape(GuideTool tool, Vector2 start, Vector2 end, List<Vector2> path)
        {
            if (Mathf.Approximately(start.x, end.x) || Mathf.Approximately(start.y, end.y))
                return;

            if (tool == GuideTool.Rectangle)
            {
                path.Add(start);
                path.Add(new Vector2(end.x, start.y));
                path.Add(end);
                path.Add(new Vector2(start.x, end.y));
            }
            else
            {
                Vector2 center = (start + end) * 0.5f;
                Vector2 radii = (end - start) * 0.5f;
                const int segments = 48;
                for (int i = 0; i < segments; i++)
                {
                    float angle = 2f * Mathf.PI * i / segments;
                    path.Add(center + new Vector2(Mathf.Cos(angle) * radii.x, Mathf.Sin(angle) * radii.y));
                }
            }

            path.Add(path[0]);
        }

        private static void AppendSpline(IReadOnlyList<Vector2> points, List<Vector2> path)
        {
            path.Add(points[0]);
            const int segments = 12;
            for (int i = 0; i < points.Count - 1; i++)
            {
                Vector2 a = points[Mathf.Max(0, i - 1)];
                Vector2 b = points[i];
                Vector2 c = points[i + 1];
                Vector2 d = points[Mathf.Min(i + 2, points.Count - 1)];
                for (int j = 1; j <= segments; j++)
                {
                    float t = (float)j / segments;
                    float squared = t * t;
                    path.Add(0.5f * (2f * b + (c - a) * t + (2f * a - 5f * b + 4f * c - d) * squared + (-a + 3f * b - 3f * c + d) * squared * t));
                }
            }
        }
    }
}
