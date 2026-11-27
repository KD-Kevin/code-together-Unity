using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BlueTeamGames.CodeTogether.Tests
{
    public sealed class SceneGuideTests
    {
        [Test]
        public void GuidePreviewReprojectsOnlyChangedSuffix()
        {
            var path = new List<Vector2> { new Vector2(0, 0), new Vector2(1, 0), new Vector2(2, 0) };
            var previous = new List<Vector2>();
            var offsets = new List<int>();
            var samples = new List<Vector3>();
            var fresh = new List<Vector3>();
            int projections = 0;
            Vector3 Project(Vector2 point) { projections++; return new Vector3(point.x, 4, point.y); }

            GuideGeometry.RefreshSamples(path, true, Project, previous, offsets, samples);
            Assert.That(projections, Is.EqualTo(9));
            projections = 0;
            GuideGeometry.RefreshSamples(path, true, Project, previous, offsets, samples);
            Assert.That(projections, Is.Zero);

            path[2] = new Vector2(3, 0);
            GuideGeometry.RefreshSamples(path, true, Project, previous, offsets, samples);
            Assert.That(projections, Is.EqualTo(8));
            GuideGeometry.SamplePath(path, true, Project, fresh);
            Assert.That(samples, Is.EqualTo(fresh));
        }

        [Test]
        public void SharedGuidePointsRoundTripAndLongStrokesPreserveContinuity()
        {
            var points = new Vector3[UnityGuideSync.MaxPoints + 2];
            for (int i = 0; i < points.Length; i++) points[i] = new Vector3(i, -1.25f, 3.5f);
            var store = new SceneGuideStore(pointLimit: UnityGuideSync.MaxPoints);
            store.Add(new SceneGuide("scene", UnityGuideSync.LocalOwner, points));
            Assert.That(store.Guides.Count, Is.EqualTo(2));
            Assert.That(store.Guides[0].Path[UnityGuideSync.MaxPoints - 1], Is.EqualTo(store.Guides[1].Path[0]));
            for (int i = 0; i < store.Guides.Count; i++)
            {
                Vector3[] stroke = store.Guides[i].Path;
                Assert.That(UnityGuideSync.TryDecode(UnityGuideSync.Encode(stroke), out Vector3[] decoded), Is.True);
                Assert.That(decoded, Is.EqualTo(stroke));
            }
            Assert.That(UnityGuideSync.TryDecode("not base64", out _), Is.False);
        }

        [Test]
        public void SceneDeltaReconstructsInsertionDeletionAndReplacement()
        {
            byte[] before = { 1, 2, 3, 4 };
            byte[][] cases = { new byte[] { 1, 9, 2, 3, 4 }, new byte[] { 1, 4 }, new byte[] { 1, 8, 9, 4 }, before };
            for (int i = 0; i < cases.Length; i++)
            {
                byte[] after = cases[i];
                (int prefix, int suffix) = SceneSyncSnapshot.Difference(before, after);
                var inserted = new byte[after.Length - prefix - suffix];
                System.Array.Copy(after, prefix, inserted, 0, inserted.Length);
                Assert.That(SceneSyncSnapshot.ApplyDifference(before, inserted, prefix, suffix), Is.EqualTo(after));
            }
        }

        [Test]
        public void SceneSyncAppliesHierarchyAndKeepsTransientObjectsLocal()
        {
            Scene original = SceneManager.GetActiveScene();
            Scene source = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            Scene target = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            string path = "Assets/CodeTogetherSceneSyncTest_" + System.Guid.NewGuid().ToString("N") + ".unity";
            try
            {
                var root = new GameObject("Synchronized");
                SceneManager.MoveGameObjectToScene(root, source);
                var child = new GameObject("Child", typeof(BoxCollider));
                SceneManager.MoveGameObjectToScene(child, source);
                child.transform.SetParent(root.transform, false);
                child.transform.localPosition = new Vector3(3, 2, 1);
                child.GetComponent<BoxCollider>().size = new Vector3(2, 3, 4);
                var senderPresence = new GameObject("Sender Presence");
                SceneManager.MoveGameObjectToScene(senderPresence, source);
                senderPresence.hideFlags = HideFlags.HideAndDontSave;
                var previous = new GameObject("Replaced");
                SceneManager.MoveGameObjectToScene(previous, target);
                var receiverPresence = new GameObject("Receiver Presence");
                SceneManager.MoveGameObjectToScene(receiverPresence, target);
                receiverPresence.hideFlags = HideFlags.HideAndDontSave;
                Assert.That(EditorSceneManager.SaveScene(target, path), Is.True);
                SceneManager.SetActiveScene(target);

                Assert.That(SceneSyncSnapshot.Apply(target, SceneSyncSnapshot.Read(source)), Is.Zero);
                Assert.That(previous == null, Is.True);
                Assert.That(receiverPresence.scene, Is.EqualTo(target));
                GameObject[] roots = target.GetRootGameObjects();
                Assert.That(System.Array.Find(roots, item => item.name == "Sender Presence"), Is.Null);
                GameObject synchronized = System.Array.Find(roots, item => item.name == root.name);
                Assert.That(synchronized, Is.Not.Null);
                Transform syncedChild = synchronized.transform.GetChild(0);
                Assert.That(syncedChild.localPosition, Is.EqualTo(child.transform.localPosition));
                Assert.That(syncedChild.GetComponent<BoxCollider>().size, Is.EqualTo(child.GetComponent<BoxCollider>().size));
            }
            finally
            {
                if (original.IsValid() && original.isLoaded) SceneManager.SetActiveScene(original);
                if (target.IsValid() && target.isLoaded) EditorSceneManager.CloseScene(target, true);
                if (source.IsValid() && source.isLoaded) EditorSceneManager.CloseScene(source, true);
                AssetDatabase.DeleteAsset(path);
            }
        }

        [Test]
        public void ContextSnapshotOnlySerializesTheActiveScenesGuidesAndPing()
        {
            var guide = new SceneGuide("active", "local", new[] { new Vector3(1, 2, 3), new Vector3(4, 5, 6) });
            var other = new SceneGuide("other", "remote", new[] { new Vector3(7, 8, 9) });
            var ping = new ScenePingMessage(42, "active", new Vector3(-1, 0, 2));
            SceneContextSnapshot exported = SceneContextSnapshot.Capture("active", "Assets/First.unity", 123, new[] { guide, other }, ping);
            exported.preferredObjects = new[] {
                new PreferredObjectInfo { kind = "folder", path = "Assets/Props" },
                new PreferredObjectInfo { kind = "sceneObject", path = "Bridge/Gate", scenePath = "Assets/First.unity" }
            };
            exported = LocalCoordinatorProtocol.Read<SceneContextSnapshot>(LocalCoordinatorProtocol.Write(exported));
            Assert.That(exported.version, Is.EqualTo(1));
            Assert.That(exported.scenePath, Is.EqualTo("Assets/First.unity"));
            Assert.That(exported.guides.Length, Is.EqualTo(1));
            Assert.That(exported.guides[0].id, Is.EqualTo(guide.Id));
            Assert.That(exported.guides[0].points[0], Is.EqualTo(new[] { 1f, 2f, 3f }));
            Assert.That(exported.lastPing.userId, Is.EqualTo(42));
            Assert.That(exported.lastPing.position, Is.EqualTo(new[] { -1f, 0f, 2f }));
            Assert.That(exported.preferredObjects[0].path, Is.EqualTo("Assets/Props"));
            Assert.That(exported.preferredObjects[1].scenePath, Is.EqualTo("Assets/First.unity"));
            Assert.That(SceneContextSnapshot.Capture("other", "Assets/Other.unity", 123, new[] { guide }, ping).lastPing, Is.Null);
        }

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

        [TestCase(1356f, false, 105f, 112f, 8f, false)]
        [TestCase(800f, true, 607f, 112f, 8f, false)]
        [TestCase(586f, true, 430f, 112f, 8f, true)]
        [TestCase(250f, true, 105f, 101f, 8f, true)]
        [TestCase(180f, true, 128f, 8f, 102f, true)]
        public void ToolbarStaysRightAnchoredAndKeepsEveryControlVisible(float viewWidth, bool expanded, float expectedWidth, float rightInset, float topInset, bool wraps)
        {
            Rect toolbar = DrawingToolbarLayout.GetRect(viewWidth, expanded);

            Assert.That(toolbar.width, Is.EqualTo(expectedWidth));
            Assert.That(toolbar.xMin, Is.GreaterThanOrEqualTo(44f));
            Assert.That(toolbar.xMax, Is.EqualTo(viewWidth - rightInset));
            Assert.That(toolbar.yMin, Is.EqualTo(topInset));
            if (!expanded) return;
            for (int i = 0; i <= DrawingToolbarLayout.DeleteAll; i++)
            {
                Rect button = DrawingToolbarLayout.GetButtonRect(toolbar, i);
                Assert.That(button.xMin, Is.GreaterThanOrEqualTo(toolbar.xMin));
                Assert.That(button.xMax, Is.LessThanOrEqualTo(toolbar.xMax));
                Assert.That(button.yMax, Is.LessThanOrEqualTo(toolbar.yMax));
                if (i == DrawingToolbarLayout.DeleteAll) continue;
                Rect next = DrawingToolbarLayout.GetButtonRect(toolbar, i + 1);
                Assert.That(button.Overlaps(next), Is.False);
                if (next.yMin > button.yMin) Assert.That(button.xMax, Is.EqualTo(toolbar.xMax));
            }
            Rect deleteAll = DrawingToolbarLayout.GetButtonRect(toolbar, DrawingToolbarLayout.DeleteAll);
            Assert.That(deleteAll.xMax, Is.EqualTo(toolbar.xMax));
            Assert.That(deleteAll.yMax, Is.EqualTo(toolbar.yMax));
            Assert.That(deleteAll.yMin > toolbar.yMin, Is.EqualTo(wraps));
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
