using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BlueTeamGames.CodeTogether
{
    internal static class SceneSyncSnapshot
    {
        internal const int ChunkSize = 24576;
        internal const int MaxBytes = 16 * 1024 * 1024;

        internal static byte[] Read(Scene scene)
        {
            const string directory = "Library/CodeTogether/SceneSync";
            const string path = directory + "/capture.unity";
            string absolute = Path.Combine(Directory.GetParent(Application.dataPath).FullName, path);
            Directory.CreateDirectory(Path.GetDirectoryName(absolute));
            try
            {
                if (!EditorSceneManager.SaveScene(scene, path, true)) throw new IOException("Unity could not capture the scene.");
                if (new FileInfo(absolute).Length > MaxBytes) throw new IOException("Scene snapshots are limited to 16 MB.");
                return File.ReadAllBytes(absolute);
            }
            finally { if (File.Exists(absolute)) File.Delete(absolute); }
        }

        internal static (int Prefix, int Suffix) Difference(byte[] previous, byte[] next)
        {
            int limit = Math.Min(previous.Length, next.Length);
            int prefix = 0, suffix = 0;
            while (prefix < limit && previous[prefix] == next[prefix]) prefix++;
            while (suffix < limit - prefix && previous[previous.Length - 1 - suffix] == next[next.Length - 1 - suffix]) suffix++;
            return (prefix, suffix);
        }

        internal static byte[] ApplyDifference(byte[] previous, byte[] insert, int prefix, int suffix)
        {
            if (prefix == 0 && suffix == 0) return insert;
            if (previous == null || prefix < 0 || suffix < 0 || (long)prefix + suffix > previous.Length ||
                (long)prefix + suffix + insert.Length > MaxBytes) throw new InvalidDataException("Scene sync baseline is invalid.");
            byte[] result = new byte[prefix + insert.Length + suffix];
            Buffer.BlockCopy(previous, 0, result, 0, prefix);
            Buffer.BlockCopy(insert, 0, result, prefix, insert.Length);
            Buffer.BlockCopy(previous, previous.Length - suffix, result, prefix + insert.Length, suffix);
            return result;
        }

        internal static int Apply(Scene target, byte[] bytes, string proposal = null)
        {
            string file = "CodeTogetherSceneSync_" + Guid.NewGuid().ToString("N") + ".unity";
            string path = "Assets/" + file;
            string absolute = Path.Combine(Application.dataPath, file);
            Scene staged = default;
            bool crossScene = EditorSceneManager.preventCrossSceneReferences;
            int undo = -1;
            try
            {
                File.WriteAllBytes(absolute, bytes);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                staged = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                if (!staged.IsValid() || !staged.isLoaded) throw new IOException("Unity could not read the scene update.");
                if (proposal != null) return ApplyAdditions(staged, target, proposal);
                GameObject[] incoming = staged.GetRootGameObjects();
                GameObject[] existing = target.GetRootGameObjects();
                var skipped = new HashSet<GameObject>();
                HashSet<GameObject> protectedRoots = SceneSyncOwnership.ProtectedRoots(target);
                foreach (GameObject protectedRoot in protectedRoots)
                {
                    Transform incomingMatch = SceneObjectPath.From(protectedRoot.transform).Find(staged, 1);
                    if (incomingMatch != null) skipped.Add(incomingMatch.gameObject);
                }
                var dependencies = new HashSet<GameObject>[incoming.Length];
                for (int i = 0; i < incoming.Length; i++)
                {
                    dependencies[i] = new HashSet<GameObject>();
                    if (!IsCompatible(incoming[i], dependencies[i])) skipped.Add(incoming[i]);
                }
                int previousCount;
                do
                {
                    previousCount = skipped.Count;
                    for (int i = 0; i < incoming.Length; i++)
                        if (!skipped.Contains(incoming[i]) && dependencies[i].Overlaps(skipped)) skipped.Add(incoming[i]);
                } while (skipped.Count != previousCount);

                // Scene copies preserve serialized root IDs. Names are a fallback for unsaved roots.
                var skippedIds = new HashSet<(ulong Object, ulong Prefab)>();
                var names = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < incoming.Length; i++)
                {
                    if (!skipped.Contains(incoming[i])) continue;
                    GlobalObjectId id = GlobalObjectId.GetGlobalObjectIdSlow(incoming[i]);
                    if (id.targetObjectId != 0) skippedIds.Add((id.targetObjectId, id.targetPrefabId));
                    else names.Add(incoming[i].name);
                }

                Undo.IncrementCurrentGroup();
                undo = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName("Sync Scene");
                EditorSceneManager.preventCrossSceneReferences = false;
                for (int i = 0; i < existing.Length; i++)
                {
                    GameObject root = existing[i];
                    GlobalObjectId id = GlobalObjectId.GetGlobalObjectIdSlow(root);
                    if (IsTransient(root) || protectedRoots.Contains(root) || skippedIds.Contains((id.targetObjectId, id.targetPrefabId)) ||
                        names.Contains(root.name) || !IsCompatible(root, null)) continue;
                    Undo.DestroyObjectImmediate(root);
                }
                for (int i = 0; i < incoming.Length; i++)
                {
                    if (skipped.Contains(incoming[i])) continue;
                    GameObject root = incoming[i];
                    SceneSyncOwnership.NoteImport(root);
                    SceneManager.MoveGameObjectToScene(root, target);
                    Undo.RegisterCreatedObjectUndo(root, "Sync Scene");
                    root.transform.SetSiblingIndex(i);
                }
                Undo.CollapseUndoOperations(undo);
                undo = -1;
                EditorSceneManager.MarkSceneDirty(target);
                return skipped.Count;
            }
            catch
            {
                if (undo >= 0) Undo.RevertAllDownToGroup(undo);
                throw;
            }
            finally
            {
                EditorSceneManager.preventCrossSceneReferences = crossScene;
                if (staged.IsValid() && staged.isLoaded) EditorSceneManager.CloseScene(staged, true);
                if (target.IsValid() && target.isLoaded && SceneManager.GetActiveScene() != target) SceneManager.SetActiveScene(target);
                if (!AssetDatabase.DeleteAsset(path))
                {
                    if (File.Exists(absolute)) File.Delete(absolute);
                    if (File.Exists(absolute + ".meta")) File.Delete(absolute + ".meta");
                }
            }
        }

        private static int ApplyAdditions(Scene staged, Scene target, string proposal)
        {
            var paths = LocalCoordinatorProtocol.Read<SceneObjectPath[]>(proposal);
            if (paths == null) throw new InvalidDataException("The scene contribution has no object paths.");
            Undo.IncrementCurrentGroup();
            int undo = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Merge Scene Additions");
            int merged = 0;
            try
            {
                for (int i = 0; i < paths.Length; i++)
                {
                    SceneObjectPath path = paths[i];
                    if (path?.IsValid != true) continue;
                    Transform item = path.Find(staged, path.names.Length);
                    Transform parent = path.Find(target, path.names.Length - 1);
                    if (item == null || (path.names.Length > 1 && parent == null) || path.Find(target, path.names.Length) != null ||
                        !IsCompatible(item.gameObject, null, true)) continue;
                    Vector3 position = item.localPosition;
                    Quaternion rotation = item.localRotation;
                    Vector3 scale = item.localScale;
                    SceneSyncOwnership.NoteImport(item.gameObject);
                    if (item.parent != null) item.SetParent(null, false);
                    SceneManager.MoveGameObjectToScene(item.gameObject, target);
                    Undo.RegisterCreatedObjectUndo(item.gameObject, "Merge Scene Additions");
                    if (parent != null) Undo.SetTransformParent(item, parent, "Merge Scene Additions");
                    item.SetLocalPositionAndRotation(position, rotation);
                    item.localScale = scale;
                    merged++;
                }
                Undo.CollapseUndoOperations(undo);
                if (merged > 0) EditorSceneManager.MarkSceneDirty(target);
                return merged;
            }
            catch
            {
                Undo.RevertAllDownToGroup(undo);
                throw;
            }
        }

        private static bool IsTransient(GameObject root) => (root.hideFlags & HideFlags.DontSaveInEditor) != 0;

        private static bool IsCompatible(GameObject root, HashSet<GameObject> dependencies, bool contribution = false)
        {
            if (IsTransient(root)) return false;
            Transform[] hierarchy = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < hierarchy.Length; i++)
            {
                GameObject go = hierarchy[i].gameObject;
                if (PrefabUtility.IsPrefabAssetMissing(go) || GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(go) > 0) return false;
                Component[] components = go.GetComponents<Component>();
                for (int j = 0; j < components.Length; j++)
                {
                    if (components[j] == null) return false;
                    using var serialized = new SerializedObject(components[j]);
                    using SerializedProperty property = serialized.GetIterator();
                    HashSet<long> visited = null;
                    bool enterChildren = true;
                    while (property.Next(enterChildren))
                    {
                        enterChildren = true;
                        if (property.propertyType == SerializedPropertyType.ManagedReference)
                        {
                            visited ??= new HashSet<long>();
                            enterChildren = visited.Add(property.managedReferenceId);
                        }
                        if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                        UnityEngine.Object reference = property.objectReferenceValue;
                        if (reference == null && property.objectReferenceInstanceIDValue != 0) return false;
                        if (reference == null || (!contribution && dependencies == null)) continue;
                        GameObject other = reference is Component component ? component.gameObject : reference as GameObject;
                        if (other == null || other.scene != root.scene) continue;
                        if (contribution)
                        {
                            if (components[j] is Transform && property.name == "m_Father") continue;
                            if (other != root && !other.transform.IsChildOf(root.transform)) return false;
                        }
                        else if (other.transform.root.gameObject != root) dependencies.Add(other.transform.root.gameObject);
                    }
                }
            }
            return true;
        }
    }
}

