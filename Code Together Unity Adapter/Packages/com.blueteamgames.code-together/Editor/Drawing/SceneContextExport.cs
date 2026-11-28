using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BlueTeamGames.CodeTogether
{
    [InitializeOnLoad]
    internal static class SceneContextExport
    {
        private const string SnapshotName = "scene-context.json";
        private static readonly string DirectoryPath = Path.GetFullPath(Path.Combine(Application.dataPath, "../Library/CodeTogether"));
        private static readonly SharedProfileStore Storage = new(DirectoryPath);
        private static readonly string ControlPath = Path.Combine(DirectoryPath, "controls");
        private static readonly SharedProfileStore Controls = new(ControlPath);
        private static bool _handlingControl;
        private static readonly int ProcessId = System.Diagnostics.Process.GetCurrentProcess().Id;
        private static string _scene;
        private static string _path;
        private static int _revision;
        private static int _objectsRevision;
        private static ScenePingMessage? _ping;
        private static double _nextPublish;

        static SceneContextExport() => EditorApplication.update += Publish;

        private static void Publish()
        {
            if (AdapterScreenshotPreview.Client != null) return;
            double now = EditorApplication.timeSinceStartup;
            if (now < _nextPublish) return;
            _nextPublish = now + 0.25;

            string scene = SceneGuideOverlay.GetSceneId();
            string path = scene.Length != 0 ? SceneManager.GetActiveScene().path : null;
            int revision = scene.Length != 0 ? SceneGuideOverlay.GuideRevision : 0;
            int objectsRevision = PreferredSceneObjects.Revision;
            ReadControl(scene);
            ScenePingMessage? ping = ScenePingOverlay.LastPing;
            if (ping?.Scene != scene) ping = null;
            if (scene == _scene && path == _path && revision == _revision && objectsRevision == _objectsRevision && Nullable.Equals(ping, _ping)) return;
            var snapshot = SceneContextSnapshot.Capture(scene, path, ProcessId, SceneGuideOverlay.Guides, ping);
            snapshot.preferredObjects = PreferredSceneObjects.ForScene(scene);
            if (!Storage.TryWrite(SnapshotName, LocalCoordinatorProtocol.Write(snapshot))) return;
            _scene = scene;
            _path = path;
            _revision = revision;
            _objectsRevision = objectsRevision;
            _ping = ping;
        }

        private static void ReadControl(string scene)
        {
            if (_handlingControl || !Directory.Exists(ControlPath)) return;
            try
            {
                using var requests = Directory.EnumerateFiles(ControlPath, "*.request").GetEnumerator();
                while (requests.MoveNext())
                {
                    string path = requests.Current;
                    string file = Path.GetFileName(path);
                    string id = Path.GetFileNameWithoutExtension(file);
                    if (!Guid.TryParseExact(id, "N", out _)) continue;
                    string json = Controls.Read(file);
                    if (json == null) continue;
                    File.Delete(path);
                    SceneControlRequest request = LocalCoordinatorProtocol.Read<SceneControlRequest>(json);
                    if (request?.version != 1 || request.editorProcessId != ProcessId || request.expiresAt < DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) continue;
                    ExecuteControl(id, scene, request);
                    return;
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is SerializationException || error is System.Xml.XmlException) { }
        }

        private static async void ExecuteControl(string id, string scene, SceneControlRequest request)
        {
            _handlingControl = true;
            var result = new SceneControlResult();
            try
            {
                switch (request.command)
                {
                    case "reping":
                        if (string.IsNullOrEmpty(scene) || scene != request.sceneId || !ScenePingOverlay.TryReping(scene, out Vector3 position))
                            result.error = "The last ping is no longer available in the active scene.";
                        else result.position = new[] { position.x, position.y, position.z };
                        break;
                    case "set-model":
                        result.error = await DrawingSettingsWindow.ChangeAgentModel(request.agent, request.model);
                        break;
                    default:
                        result.error = "This editor does not support the requested control.";
                        break;
                }
            }
            catch (Exception error) { result.error = error.Message; }
            finally
            {
                Controls.TryWrite(id + ".result", LocalCoordinatorProtocol.Write(result));
                _handlingControl = false;
            }
        }

        [DataContract]
        private sealed class SceneControlRequest
        {
            [DataMember] internal int version = 0, editorProcessId = 0;
            [DataMember] internal long expiresAt = 0;
            [DataMember] internal string command = null, sceneId = null, agent = null, model = null;
        }

        [DataContract]
        private sealed class SceneControlResult
        {
            [DataMember(EmitDefaultValue = false)] internal string error;
            [DataMember(EmitDefaultValue = false)] internal float[] position;
        }
    }

    [DataContract]
    internal sealed class SceneContextSnapshot
    {
        [DataMember] internal int version = 1;
        [DataMember] internal int controlVersion = 1;
        [DataMember] internal string adapter = "unity";
        [DataMember] internal int editorProcessId;
        [DataMember] internal string sceneId, scenePath, updatedAt;
        [DataMember] internal SceneContextGuide[] guides;
        [DataMember] internal SceneContextPing lastPing;
        [DataMember] internal PreferredObjectInfo[] preferredObjects = Array.Empty<PreferredObjectInfo>();

        internal static SceneContextSnapshot Capture(string scene, string path, int processId, IReadOnlyList<SceneGuide> guides, ScenePingMessage? ping)
        {
            var snapshot = new SceneContextSnapshot
            {
                editorProcessId = processId, sceneId = string.IsNullOrEmpty(scene) ? null : scene, scenePath = path,
                updatedAt = DateTime.UtcNow.ToString("O")
            };
            var exported = new List<SceneContextGuide>();
            if (snapshot.sceneId != null)
            {
                for (int i = 0; i < guides.Count; i++)
                {
                    SceneGuide guide = guides[i];
                    if (guide.SceneId != scene) continue;
                    var points = new float[guide.Path.Length][];
                    for (int j = 0; j < points.Length; j++) points[j] = Point(guide.Path[j]);
                    exported.Add(new SceneContextGuide { id = guide.Id, ownerId = guide.OwnerId, points = points });
                }
                if (ping.HasValue && ping.Value.Scene == scene)
                    snapshot.lastPing = new SceneContextPing { userId = ping.Value.UserId, position = Point(ping.Value.Position) };
            }
            snapshot.guides = exported.ToArray();
            return snapshot;
        }

        private static float[] Point(Vector3 value) => new[] { value.x, value.y, value.z };
    }

    [DataContract]
    internal sealed class SceneContextGuide
    {
        [DataMember] internal string id, ownerId;
        [DataMember] internal float[][] points;
    }

    [DataContract]
    internal sealed class SceneContextPing
    {
        [DataMember] internal uint userId;
        [DataMember] internal float[] position;
    }
}
