using System;
using System.Globalization;

namespace BlueTeamGames.CodeTogether
{
    internal enum AdapterSound { Join, Disconnect, Ping }

    internal sealed class SharedAudioPreferences
    {
        internal const float DefaultVolume = 0.7f;
        private readonly SharedConnectionPreferences _preferences;

        internal SharedAudioPreferences(SharedConnectionPreferences preferences) => _preferences = preferences;

        private static string Key(AdapterSound sound, string field) => "code-together.audio." + sound.ToString().ToLowerInvariant() + "." + field;

        internal string Clip(AdapterSound sound) => _preferences.Read(Key(sound, "clip"));
        internal bool SaveClip(AdapterSound sound, string filename) => _preferences.Write(Key(sound, "clip"), filename);

        internal float Volume(AdapterSound sound)
        {
            string raw = _preferences.ReadJson(Key(sound, "volume"));
            return float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) && ValidVolume(value) ? value : DefaultVolume;
        }

        internal bool SaveVolume(AdapterSound sound, float value, bool replace = true) => ValidVolume(value) &&
            _preferences.WriteJson(Key(sound, "volume"), value.ToString("R", CultureInfo.InvariantCulture), replace);

        private static bool ValidVolume(float value) => value >= 0f && value <= 1f;
    }
}
