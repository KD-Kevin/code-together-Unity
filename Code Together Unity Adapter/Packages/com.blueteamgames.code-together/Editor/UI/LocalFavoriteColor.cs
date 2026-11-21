namespace BlueTeamGames.CodeTogether
{
    internal static class LocalFavoriteColor
    {
        internal static string Load(string previousSelection)
        {
            return Resolve(SharedProfileStore.Current.Read(SharedProfileStore.FavoriteColorFile), previousSelection);
        }

        internal static bool TrySave(string presetName)
        {
            return IsPreset(presetName) && SharedProfileStore.Current.TryWrite(SharedProfileStore.FavoriteColorFile, presetName);
        }

        internal static string Resolve(string saved, string previousSelection)
        {
            if (IsPreset(saved))
                return saved;

            return IsPreset(previousSelection) ? previousSelection : ParticipantPalette.DefaultName;
        }

        internal static bool IsPreset(string name)
        {
            for (int i = 0; i < ParticipantPalette.Presets.Length; i++)
            {
                if (ParticipantPalette.Presets[i].Name == name)
                    return true;
            }

            return false;
        }
    }
}
