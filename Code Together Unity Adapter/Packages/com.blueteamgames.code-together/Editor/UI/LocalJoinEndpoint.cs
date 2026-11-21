using System;
using System.Globalization;
using UnityEditor;

namespace BlueTeamGames.CodeTogether
{
    internal static class LocalJoinEndpoint
    {
        internal const int DefaultPort = 8080;
        private const string PreferenceKey = "BlueTeamGames.CodeTogether.Connection.JoinEndpoint";

        internal static (string Address, int Port) Load()
        {
            return ReadSaved(EditorPrefs.GetString(PreferenceKey, string.Empty));
        }

        internal static string Save(string address, int port)
        {
            string error = Validate(address, port, out string normalized);
            if (error == null)
                EditorPrefs.SetString(PreferenceKey, normalized + "\n" + port.ToString(CultureInfo.InvariantCulture));

            return error;
        }

        internal static (string Address, int Port) ReadSaved(string value)
        {
            int separator = value.IndexOf('\n');
            if (separator > 0 && int.TryParse(value.Substring(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int port) &&
                Validate(value.Substring(0, separator), port, out string address) == null)
                return (address, port);

            return (string.Empty, DefaultPort);
        }

        internal static string Validate(string address, int port, out string normalized)
        {
            normalized = address?.Trim() ?? string.Empty;
            if (normalized.Length >= 2 && normalized[0] == '[' && normalized[normalized.Length - 1] == ']' &&
                Uri.CheckHostName(normalized) == UriHostNameType.IPv6)
                normalized = normalized.Substring(1, normalized.Length - 2);

            if (Uri.CheckHostName(normalized) == UriHostNameType.Unknown || normalized.IndexOf('%') >= 0)
                return "Enter a hostname or IP address. Use the Port field for the port.";

            return port >= 1 && port <= 65535 ? null : "Enter a port from 1 to 65535.";
        }
    }
}
