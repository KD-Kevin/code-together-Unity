namespace BlueTeamGames.CodeTogether
{
    internal static class LocalDisplayName
    {
        internal const int MaxLength = 64;

        internal static string Load()
        {
            string saved = SharedProfileStore.Current.Read(SharedProfileStore.DisplayNameFile);
            return TryNormalize(saved, out string name) ? name : string.Empty;
        }

        internal static bool TrySave(string value, out string name)
        {
            if (!TryNormalize(value, out name))
            {
                name = null;
                return false;
            }

            return SharedProfileStore.Current.TryWrite(SharedProfileStore.DisplayNameFile, name);
        }

        internal static bool TryNormalize(string value, out string name)
        {
            name = value?.Trim() ?? string.Empty;
            return name.Length > 0 && name.Length <= MaxLength;
        }
    }
}
