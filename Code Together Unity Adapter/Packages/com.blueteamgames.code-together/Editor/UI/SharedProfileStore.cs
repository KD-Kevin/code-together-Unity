using System;
using System.IO;
using System.Text;
using UnityEditor;

namespace BlueTeamGames.CodeTogether
{
    internal sealed class SharedProfileStore
    {
        internal const string DisplayNameFile = "DisplayName.txt";
        internal const string FavoriteColorFile = "FavoriteColor.txt";
        private const string LegacyPrefix = "BlueTeamGames.CodeTogether.Profile.";
        private static readonly Encoding Utf8 = new UTF8Encoding(false);
        internal static readonly SharedProfileStore Current = new SharedProfileStore(
            GetProfileDirectory(Environment.GetEnvironmentVariable("LOCALAPPDATA"), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)));

        private readonly string _directory;

        internal SharedProfileStore(string directory)
        {
            _directory = directory;
        }

        internal static string GetProfileDirectory(string localAppData, string fallback)
        {
            string basePath = string.IsNullOrEmpty(localAppData) ? fallback : localAppData;
            return Path.Combine(basePath, "BlueTeamGames", "CodeTogether", "Profile");
        }

        [InitializeOnLoadMethod]
        private static void ImportUnityPreferences()
        {
            Current.ImportLegacy(EditorPrefs.GetString(LegacyPrefix + "DisplayName", string.Empty),
                EditorPrefs.GetString(LegacyPrefix + "FavoriteColor", string.Empty));
        }

        internal void ImportLegacy(string displayName, string favoriteColor)
        {
            if (LocalDisplayName.TryNormalize(displayName, out string name) && Read(DisplayNameFile) == null)
                TryWrite(DisplayNameFile, name, false);
            if (LocalFavoriteColor.IsPreset(favoriteColor) && Read(FavoriteColorFile) == null)
                TryWrite(FavoriteColorFile, favoriteColor, false);
        }

        internal string Read(string fileName)
        {
            try
            {
                using var stream = new FileStream(Path.Combine(_directory, fileName), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, Utf8);
                return reader.ReadToEnd();
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        internal bool TryWrite(string fileName, string value, bool replaceExisting = true)
        {
            string path = Path.Combine(_directory, fileName);
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(_directory);
                File.WriteAllText(temporary, value, Utf8);

                // Publish the entire field at once. A legacy import can only fill a missing field.
                try { File.Move(temporary, path); }
                catch (IOException) when (replaceExisting && File.Exists(path)) { File.Replace(temporary, path, null); }
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            finally
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
