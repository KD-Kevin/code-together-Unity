using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace BlueTeamGames.CodeTogether.Tests
{
    public sealed class SceneGuideTests
    {
        [Test]
        public void GroundRayProjectsToFixedHeightAndSnapsOnlyPlanarCoordinates()
        {
            Ray ray = new Ray(new Vector3(1.26f, 8f, -1.76f), Vector3.down);

            Assert.That(GuideGeometry.TryProject(ray, GuidePlane.GroundXZ, 3.25f, 0.5f, out Vector2 point), Is.True);
            Assert.That(GuideGeometry.ToWorld(point, GuidePlane.GroundXZ, 3.25f), Is.EqualTo(new Vector3(1.5f, 3.25f, -2f)));
        }

        [Test]
        public void SceneXYUsesZAsDepthAndRejectsParallelOrBackwardsRays()
        {
            Assert.That(GuideGeometry.TryProject(new Ray(new Vector3(2f, 4f, -10f), Vector3.forward), GuidePlane.SceneXY, 2f, 0f, out Vector2 point), Is.True);
            Assert.That(GuideGeometry.ToWorld(point, GuidePlane.SceneXY, 2f), Is.EqualTo(new Vector3(2f, 4f, 2f)));
            Assert.That(GuideGeometry.TryProject(new Ray(Vector3.zero, Vector3.right), GuidePlane.SceneXY, 2f, 0f, out _), Is.False);
            Assert.That(GuideGeometry.TryProject(new Ray(Vector3.zero, Vector3.back), GuidePlane.SceneXY, 2f, 0f, out _), Is.False);
        }

        [Test]
        public void StraightLineUsesOnlyItsFirstAndLastPoints()
        {
            Vector2[] points = { Vector2.zero, new Vector2(2f, 9f), new Vector2(5f, 1f) };
            List<Vector2> path = new List<Vector2>();

            GuideGeometry.BuildPath(GuideTool.Line, points, false, 0f, path);

            Assert.That(path, Is.EqualTo(new[] { points[0], points[2] }));
        }

        [Test]
        public void PencilSkipsShortSegmentsAndSmoothingPreservesEndpoints()
        {
            List<Vector2> points = new List<Vector2>();
            List<Vector2> path = new List<Vector2>();
            Assert.That(GuideGeometry.TryAddPencilPoint(points, Vector2.zero, 0.25f), Is.True);
            Assert.That(GuideGeometry.TryAddPencilPoint(points, new Vector2(0.1f, 0f), 0.25f), Is.False);
            Assert.That(GuideGeometry.TryAddPencilPoint(points, new Vector2(1f, 1f), 0.25f), Is.True);
            Assert.That(GuideGeometry.TryAddPencilPoint(points, new Vector2(2f, 0f), 0.25f), Is.True);

            GuideGeometry.BuildPath(GuideTool.Pencil, points, false, 0.5f, path);

            Assert.That(path, Is.EqualTo(new[] { Vector2.zero, new Vector2(1f, 0.5f), new Vector2(2f, 0f) }));
        }

        [TestCase(false, 5)]
        [TestCase(true, 49)]
        public void ConstrainedShapeHasEqualExtentsAndCloses(bool oval, int pointCount)
        {
            List<Vector2> path = new List<Vector2>();
            GuideGeometry.BuildPath(oval ? GuideTool.Oval : GuideTool.Rectangle, new[] { Vector2.zero, new Vector2(2f, -1f) }, true, 0f, path);

            Assert.That(path.Count, Is.EqualTo(pointCount));
            Assert.That(path[path.Count - 1], Is.EqualTo(path[0]));
            Vector2 minimum = Vector2.positiveInfinity;
            Vector2 maximum = Vector2.negativeInfinity;
            for (int i = 0; i < path.Count; i++)
            {
                minimum = Vector2.Min(minimum, path[i]);
                maximum = Vector2.Max(maximum, path[i]);
            }
            Assert.That(maximum.x - minimum.x, Is.EqualTo(maximum.y - minimum.y).Within(0.0001f));
        }

        [Test]
        public void SplineIntersectsItsControlPointsInOrder()
        {
            Vector2[] points = { Vector2.zero, new Vector2(1f, 4f), new Vector2(8f, 1f) };
            List<Vector2> path = new List<Vector2>();
            GuideGeometry.BuildPath(GuideTool.Spline, points, false, 0f, path);

            Assert.That(path[0], Is.EqualTo(points[0]));
            Assert.That(path[12], Is.EqualTo(points[1]));
            Assert.That(path[path.Count - 1], Is.EqualTo(points[2]));
        }

        [Test]
        public void DeleteAndClearOnlyAffectGuidesOwnedByCallerInCurrentScene()
        {
            SceneGuideStore store = new SceneGuideStore();
            SceneGuide mine = MakeGuide("Courtyard", "Mina");
            SceneGuide teammate = MakeGuide("Courtyard", "Alex");
            SceneGuide elsewhere = MakeGuide("Warehouse", "Mina");
            store.Add(mine);
            store.Add(teammate);
            store.Add(elsewhere);

            Assert.That(store.Delete("Courtyard", "Mina", teammate), Is.False);
            Assert.That(store.Delete("Courtyard", "Mina", elsewhere), Is.False);
            Assert.That(store.Delete("Courtyard", "Mina", mine), Is.True);
            store.Add(mine);
            Assert.That(store.DeleteAll("Courtyard", "Mina"), Is.EqualTo(1));
            Assert.That(store.Guides, Is.EqualTo(new[] { teammate, elsewhere }));
        }

        [TestCase(800f, false, 105f)]
        [TestCase(800f, true, 472f)]
        [TestCase(160f, false, 32f)]
        [TestCase(250f, true, 122f)]
        public void ToolbarStaysRightAnchoredWithRoomForSceneGizmo(float viewWidth, bool expanded, float expectedWidth)
        {
            Rect toolbar = DrawingToolbarLayout.GetRect(viewWidth, expanded);

            Assert.That(toolbar.width, Is.EqualTo(expectedWidth));
            Assert.That(toolbar.xMax, Is.EqualTo(viewWidth - 120f));
        }

        [Test]
        public void CameraPlaneUsesItsOwnRightAndUpAxes()
        {
            Vector3 origin = new Vector3(4f, 0f, 0f);
            Ray ray = new Ray(new Vector3(0f, 2f, 3f), Vector3.right);

            Assert.That(GuideGeometry.TryProject(ray, origin, Vector3.forward, Vector3.up, 0f, out Vector2 point), Is.True);
            Assert.That(point, Is.EqualTo(new Vector2(3f, 2f)));
        }

        [Test]
        public void SurfaceSamplingIncludesIntermediatePointsAndKeepsEndpoints()
        {
            Vector2[] path = { Vector2.zero, Vector2.right };
            List<Vector3> samples = new List<Vector3>();

            GuideGeometry.SamplePath(path, true, point => new Vector3(point.x, point.x == 0.5f ? 2f : 0f, 0f), samples);
            Assert.That(samples.Count, Is.EqualTo(5));
            Assert.That(samples[2], Is.EqualTo(new Vector3(0.5f, 2f, 0f)));
            Assert.That(samples[0], Is.EqualTo(Vector3.zero));
            Assert.That(samples[4], Is.EqualTo(Vector3.right));
        }

        [Test]
        public void EraseBrushSplitsLineAndPreservesUnownedGuides()
        {
            SceneGuideStore store = new SceneGuideStore();
            Vector3[] path = { new Vector3(-5f, 0f, 1f), new Vector3(5f, 0f, 1f) };
            SceneGuide teammate = new SceneGuide("scene", "other", path);
            store.Add(new SceneGuide("scene", "local", path));
            store.Add(teammate);

            Assert.That(store.EraseBrush("scene", "local", Vector2.zero, 2f, point => point), Is.True);
            Assert.That(store.Guides.Count, Is.EqualTo(3));
            Assert.That(store.Guides[0].Path[1].x, Is.EqualTo(-2f).Within(0.0001f));
            Assert.That(store.Guides[1].Path[0].x, Is.EqualTo(2f).Within(0.0001f));
            Assert.That(store.Guides[2], Is.SameAs(teammate));
        }

        [Test]
        public void EraseBrushCanRemoveEntireGuideOrMissIt()
        {
            Vector3[] path = { new Vector3(-1f, 0f, 1f), new Vector3(1f, 0f, 1f) };
            List<Vector3[]> remaining = new List<Vector3[]>();

            Assert.That(GuideEraser.Clip(path, new Vector2(0f, 3f), 1f, point => point, remaining), Is.False);
            Assert.That(GuideEraser.Clip(path, Vector2.zero, 2f, point => point, remaining), Is.True);
            Assert.That(remaining, Is.Empty);
        }

        private static SceneGuide MakeGuide(string scene, string owner)
        {
            return new SceneGuide(scene, owner, new[] { Vector2.zero, Vector2.one }, GuidePlane.GroundXZ, 0f);
        }
    }
}
