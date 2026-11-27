using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BlueTeamGames.CodeTogether
{
    [InitializeOnLoad]
    internal static class SceneSyncOwnership
    {
        private const string Prefix = "CodeTogether.SceneSync.Created.";
        private static readonly HashSet<int> Created = new();
        private static readonly HashSet<int> Imported = new();
        private static string _scene;

        static SceneSyncOwnership() => ObjectChangeEvents.changesPublished += OnChanges;

        private static void OnChanges(ref ObjectChangeEventStream changes)
        {
            string scene = SceneGuideOverlay.GetSceneId();
            if (string.IsNullOrEmpty(scene)) return;
            Load(scene);
            bool changed = false;
            Scene active = SceneManager.GetActiveScene();
            for (int i = 0; i < changes.length; i++)
            {
                if (changes.GetEventType(i) != ObjectChangeKind.CreateGameObjectHierarchy) continue;
                changes.GetCreateGameObjectHierarchyEvent(i, out var entry);
                GameObject go = EditorUtility.EntityIdToObject((EntityId)entry.instanceId) as GameObject;
                if (go == null || go.scene != active || Imported.Remove(entry.instanceId) ||
                    (go.hideFlags & HideFlags.DontSaveInEditor) != 0) continue;
                changed |= Created.Add(entry.instanceId);
            }
            if (changed) Save();
            Imported.Clear();
        }

        internal static void NoteImport(GameObject root)
        {
            Transform[] objects = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < objects.Length; i++) Imported.Add(objects[i].gameObject.GetInstanceID());
        }

        internal static HashSet<GameObject> ProtectedRoots(Scene scene)
        {
            Load(AssetDatabase.AssetPathToGUID(scene.path));
            var roots = new HashSet<GameObject>();
            foreach (int id in Created)
                if (EditorUtility.EntityIdToObject((EntityId)id) is GameObject go && go.scene == scene) roots.Add(go.transform.root.gameObject);
            return roots;
        }

        internal static string Contribution(Scene scene)
        {
            Load(AssetDatabase.AssetPathToGUID(scene.path));
            var paths = new List<SceneObjectPath>();
            foreach (int id in Created)
            {
                if (EditorUtility.EntityIdToObject((EntityId)id) is not GameObject go || go.scene != scene) continue;
                Transform parent = go.transform.parent;
                while (parent != null && !Created.Contains(parent.gameObject.GetInstanceID())) parent = parent.parent;
                if (parent == null) paths.Add(SceneObjectPath.From(go.transform));
            }
            return paths.Count == 0 ? null : LocalCoordinatorProtocol.Write(paths.ToArray());
        }

        private static void Load(string scene)
        {
            if (scene == _scene) return;
            _scene = scene;
            Created.Clear();
            int[] ids = SessionState.GetIntArray(Prefix + scene, Array.Empty<int>());
            for (int i = 0; i < ids.Length; i++)
                if (EditorUtility.EntityIdToObject((EntityId)ids[i]) != null) Created.Add(ids[i]);
        }

        private static void Save()
        {
            int[] ids = new int[Created.Count];
            Created.CopyTo(ids);
            SessionState.SetIntArray(Prefix + _scene, ids);
        }
    }

    [DataContract]
    internal sealed class SceneObjectPath
    {
        [DataMember] internal string[] names;
        [DataMember] internal int[] occurrences;

        internal static SceneObjectPath From(Transform transform)
        {
            var levels = new List<Transform>();
            for (Transform level = transform; level != null; level = level.parent) levels.Add(level);
            var path = new SceneObjectPath { names = new string[levels.Count], occurrences = new int[levels.Count] };
            for (int i = 0; i < levels.Count; i++)
            {
                Transform level = levels[levels.Count - 1 - i];
                path.names[i] = level.name;
                int before = 0;
                if (level.parent == null)
                {
                    GameObject[] roots = level.gameObject.scene.GetRootGameObjects();
                    for (int j = 0; j < roots.Length && roots[j].transform != level; j++)
                        if (roots[j].name == level.name && (roots[j].hideFlags & HideFlags.DontSaveInEditor) == 0) before++;
                }
                else
                {
                    for (int j = 0; j < level.GetSiblingIndex(); j++)
                        if (level.parent.GetChild(j).name == level.name) before++;
                }
                path.occurrences[i] = before;
            }
            return path;
        }

        internal bool IsValid => names != null && occurrences != null && names.Length > 0 && names.Length <= 128 && names.Length == occurrences.Length;

        internal Transform Find(Scene scene, int depth)
        {
            Transform parent = null;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < depth; i++)
            {
                Transform found = null;
                int seen = 0;
                int count = parent == null ? roots.Length : parent.childCount;
                for (int j = 0; j < count; j++)
                {
                    Transform current = parent == null ? roots[j].transform : parent.GetChild(j);
                    if (current.name != names[i] || (current.gameObject.hideFlags & HideFlags.DontSaveInEditor) != 0) continue;
                    if (seen++ != occurrences[i]) continue;
                    found = current;
                    break;
                }
                if (found == null) return null;
                parent = found;
            }
            return parent;
        }
    }
}

