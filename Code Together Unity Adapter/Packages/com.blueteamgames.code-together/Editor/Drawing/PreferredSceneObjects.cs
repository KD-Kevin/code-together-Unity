using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using UnityEditor;
using UnityEngine;

namespace BlueTeamGames.CodeTogether
{
    [InitializeOnLoad]
    internal static class PreferredSceneObjects
    {
        private static readonly string Key = "CodeTogether.PreferredObjects." + Hash128.Compute(Application.dataPath);
        private static List<PreferredObjectInfo> _entries;
        internal static int Revision { get; private set; }
        internal static IReadOnlyList<PreferredObjectInfo> Entries => _entries ??= Load();

        static PreferredSceneObjects()
        {
            EditorApplication.hierarchyChanged += MarkChanged;
            EditorApplication.projectChanged += MarkChanged;
        }

        private static void MarkChanged() => Revision++;

        internal static string Add(UnityEngine.Object value)
        {
            if (value == null) return "Choose a GameObject, prefab, or project folder.";
            string path = AssetDatabase.GetAssetPath(value);
            bool folder = AssetDatabase.IsValidFolder(path);
            if (!folder && value is not GameObject) return "Choose a GameObject, prefab, or project folder.";
            PreferredObjectInfo entry;
            if (folder || EditorUtility.IsPersistent(value))
            {
                string guid = AssetDatabase.AssetPathToGUID(path);
                if (string.IsNullOrEmpty(guid)) return "Choose an asset in the project.";
                entry = new PreferredObjectInfo { id = guid, kind = folder ? "folder" : "prefab", path = path };
            }
            else
            {
                var gameObject = (GameObject)value;
                string scenePath = gameObject.scene.path;
                var id = GlobalObjectId.GetGlobalObjectIdSlow(gameObject);
                if (string.IsNullOrEmpty(scenePath) || id.targetObjectId == 0)
                    return "Save the scene before adding this GameObject.";
                entry = new PreferredObjectInfo { id = id.ToString(), kind = "sceneObject", path = HierarchyPath(gameObject), scenePath = scenePath };
            }
            var list = new List<PreferredObjectInfo>(Entries);
            if (list.Exists(item => item.id == entry.id)) return "This item is already preferred.";
            list.Add(entry);
            Save(list);
            return null;
        }

        internal static void Remove(string id)
        {
            var list = new List<PreferredObjectInfo>(Entries);
            if (list.RemoveAll(item => item.id == id) != 0) Save(list);
        }

        internal static PreferredObjectInfo[] ForScene(string sceneId)
        {
            var results = new List<PreferredObjectInfo>();
            IReadOnlyList<PreferredObjectInfo> entries = Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                PreferredObjectInfo entry = entries[i];
                if (entry.kind != "sceneObject")
                {
                    string assetPath = AssetDatabase.GUIDToAssetPath(entry.id);
                    if (!string.IsNullOrEmpty(assetPath))
                        results.Add(new PreferredObjectInfo { id = entry.id, kind = entry.kind, path = assetPath });
                }
                else if (GlobalObjectId.TryParse(entry.id, out GlobalObjectId id) && id.assetGUID.ToString() == sceneId &&
                    GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) is GameObject gameObject)
                {
                    results.Add(new PreferredObjectInfo
                    {
                        id = entry.id, kind = entry.kind, path = HierarchyPath(gameObject), scenePath = gameObject.scene.path
                    });
                }
            }
            return results.ToArray();
        }

        private static string HierarchyPath(GameObject gameObject)
        {
            string path = gameObject.name;
            Transform parent = gameObject.transform.parent;
            while (parent != null)
            {
                path = parent.name + "/" + path;
                parent = parent.parent;
            }
            return path;
        }

        private static List<PreferredObjectInfo> Load()
        {
            try
            {
                return LocalCoordinatorProtocol.Read<List<PreferredObjectInfo>>(EditorPrefs.GetString(Key, "[]")) ?? new();
            }
            catch (Exception error) when (error is SerializationException || error is System.Xml.XmlException || error is IOException)
            {
                return new();
            }
        }

        private static void Save(List<PreferredObjectInfo> entries)
        {
            EditorPrefs.SetString(Key, LocalCoordinatorProtocol.Write(entries));
            _entries = entries;
            Revision++;
        }
    }

    [DataContract]
    internal sealed class PreferredObjectInfo
    {
        [DataMember] internal string id, kind, path;
        [DataMember(EmitDefaultValue = false)] internal string scenePath;
    }
}
