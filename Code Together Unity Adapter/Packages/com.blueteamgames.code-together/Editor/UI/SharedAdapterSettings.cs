using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using UnityEditor;

namespace BlueTeamGames.CodeTogether
{
    // Portable preference keys use scalar JSON and are polled across editor processes.
    internal static class SharedAdapterSettings
    {
        private static readonly SharedConnectionPreferences Preferences = SharedConnectionPreferences.Current;
        private static readonly Dictionary<string, (object Value, double NextRead)> Cache = new(StringComparer.Ordinal);

        internal static T Read<T>(string key, string legacy, T fallback)
        {
            double now = EditorApplication.timeSinceStartup;
            if (Cache.TryGetValue(key, out var cached) && now < cached.NextRead) return (T)cached.Value;
            string json = Preferences.ReadJson(key);
            T value = fallback;
            if (json != null)
            {
                try { value = LocalCoordinatorProtocol.Read<T>(json); }
                catch (Exception error) when (error is SerializationException || error is System.Xml.XmlException) { }
            }
            else if (legacy != null && EditorPrefs.HasKey(legacy))
            {
                object old = fallback switch
                {
                    int number => EditorPrefs.GetInt(legacy, number),
                    float number => EditorPrefs.GetFloat(legacy, number),
                    bool enabled => EditorPrefs.GetBool(legacy, enabled),
                    string text => EditorPrefs.GetString(legacy, text),
                    _ => fallback
                };
                value = (T)old;
                Preferences.WriteJson(key, LocalCoordinatorProtocol.Write(value), false);
            }
            Cache[key] = (value, now + 1);
            return value;
        }

        internal static bool Write<T>(string key, T value)
        {
            if (!Preferences.WriteJson(key, LocalCoordinatorProtocol.Write(value))) return false;
            Cache[key] = (value, EditorApplication.timeSinceStartup + 1);
            return true;
        }
    }
}

