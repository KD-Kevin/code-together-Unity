using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace BlueTeamGames.CodeTogether
{
    internal static class SessionChatCommands
    {
        private static readonly Regex PreferenceKey = new Regex("^[a-z][a-z0-9._-]{0,63}$", RegexOptions.CultureInvariant);

        internal static bool TryParse(string input, out string command, out string argument)
        {
            command = argument = string.Empty;
            return input != null && input.StartsWith("/", StringComparison.Ordinal) && TakeToken(input.Substring(1).TrimStart(), out command, out argument);
        }

        private static bool TakeToken(string input, out string token, out string rest)
        {
            token = rest = string.Empty;
            if (input.Length == 0) return false;
            bool quoted = input[0] == '"';
            int end = quoted ? input.IndexOf('"', 1) : 0;
            if (quoted)
            {
                if (end <= 1 || (end + 1 < input.Length && !char.IsWhiteSpace(input[end + 1]))) return false;
                token = input.Substring(1, end - 1);
                end++;
            }
            else
            {
                while (end < input.Length && !char.IsWhiteSpace(input[end])) end++;
                token = input.Substring(0, end);
            }
            rest = input.Substring(end).TrimStart();
            return true;
        }

        private static string Unquote(string text)
        {
            string trimmed = text.Trim();
            return trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[trimmed.Length - 1] == '"' ? trimmed.Substring(1, trimmed.Length - 2) : trimmed;
        }

        internal static void Execute(LocalCoordinatorClient client, string input, Func<string, CoordinatorJoin> joinOptions)
        {
            string feedback;
            try
            {
                feedback = TryParse(input, out string command, out string argument)
                    ? Run(client, command.ToLowerInvariant(), argument, input.Substring(1).TrimStart()[0] == '"', joinOptions)
                    : "Enter a command after /.";
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                feedback = "Could not access the shared profile.";
            }
            if (!string.IsNullOrEmpty(feedback)) client.AddLocalChat(feedback);
        }

        private static string Run(LocalCoordinatorClient client, string command, string argument, bool quotedCommand, Func<string, CoordinatorJoin> joinOptions)
        {
            if (argument.StartsWith("\"", StringComparison.Ordinal) && argument.IndexOf('"', 1) < 0)
                return "Close the quoted argument with a double quote.";
            string text = Unquote(argument);
            LocalAiChat.Agent agent = LocalAiChat.Find(command);
            if (quotedCommand && agent != null) return AskLocalAi(client, agent, text);
            string profile = LocalCoordinatorProtocol.FindProfileDirectory();
            switch (command)
            {
                case "ai":
                    return AskLocalAi(client, agent, text);
                case "all":
                case "others":
                    return SendChat(client, text, command);
                case "target":
                    if (!TakeToken(argument, out string target, out string body) || !ParseId(target, out uint targetId))
                        return "Usage: /target <clientId> <message>";
                    return SendChat(client, Unquote(body), command, targetId);
                case "ping":
                    return Send(client, new CoordinatorSessionMessage { type = "session.ping" });
                case "users":
                    return Roster(client.Participants);
                case "session-data":
                    return client.ReadChatData(text, null);
                case "user-data":
                    return ParseId(text, out uint userId) ? client.ReadChatData(string.Empty, userId) : "Usage: /user-data <userId>";
                case "set-session-data":
                case "set-user-data":
                    if (!TakeToken(argument, out string key, out string value) || Encoding.UTF8.GetByteCount(key) > 128 ||
                        Encoding.UTF8.GetByteCount(Unquote(value)) > 4096) return "Provide a key up to 128 bytes and a value up to 4,096 bytes.";
                    return Send(client, new CoordinatorSessionMessage
                    {
                        type = command == "set-session-data" ? "session.data.set" : "user.data.set",
                        data = new CoordinatorSessionPayload { key = key, value = Unquote(value) }
                    });
                case "profile":
                    return "Username: " + LocalDisplayName.Load() + "\nFavorite color: " + LocalFavoriteColor.Load(ParticipantPalette.DefaultName);
                case "username":
                    if (!LocalDisplayName.TryNormalize(text, out string name)) return "Enter a username between 1 and 64 characters.";
                    if (!LocalDisplayName.TrySave(name, out _)) return "Could not save the shared username.";
                    return client.TryUpdateUsername(name) ? null : "Username saved. It will sync when Unity reconnects.";
                case "color":
                    if (!ReadColor(text, out string color) && !string.Equals(text, "clear", StringComparison.OrdinalIgnoreCase))
                        return "Enter a preset name, #RRGGBB, or clear.";
                    return Send(client, new CoordinatorSessionMessage { data = new CoordinatorColorChange { color = color } });
                case "favorite-color":
                    if (string.Equals(text, "clear", StringComparison.OrdinalIgnoreCase))
                        return LocalFavoriteColor.TrySave(ParticipantPalette.DefaultName) ? "Favorite color reset." : "Could not reset the shared favorite color.";
                    if (!ReadColor(text, out string favorite)) return "Enter a palette preset or #RRGGBB.";
                    for (int i = 0; i < ParticipantPalette.Presets.Length; i++)
                    {
                        var preset = ParticipantPalette.Presets[i];
                        if (Hex(preset.Color) == favorite)
                            return LocalFavoriteColor.TrySave(preset.Name) ? "Favorite color saved." : "Could not save the shared favorite color.";
                    }
                    return "That color is outside Unity's shared palette. Choose a preset.";
                case "pref":
                    return Preference(profile, argument);
                case "visited":
                case "favorites":
                    return Servers(new SavedConnectionStore(profile).Read(command == "favorites"));
                case "favorite":
                case "unfavorite":
                    CoordinatorServer server = client.State?.server;
                    if (server?.url == null) return "Join a session first.";
                    var store = new SavedConnectionStore(profile);
                    if (command == "favorite") store.SetFavorite(new SavedConnection { name = server.name, url = server.url, sessionId = server.sessionId });
                    else store.Remove(server.url, true);
                    return command == "favorite" ? "Session added to Favorites." : "Session removed from Favorites.";
                case "join":
                    if (client.State?.app == "joined") return "Unity is already connected. Leave the current session before joining another.";
                    if (client.Busy) return "Wait for the current connection action to finish.";
                    string url = text.Length == 0 ? null : SavedConnectionStore.Normalize(text);
                    if (url == null && text.Length != 0) return "Use /join to join the current session, or join by address from the Connection tab.";
                    client.Request("join", joinOptions(url));
                    return null;
                case "leave":
                    if (client.Busy) return "Wait for the current connection action to finish.";
                    return new ManagedServerCatalog(profile).LeaveSession(client);
                case "exit":
                    client.DisconnectApp();
                    return null;
                default:
                    return agent != null ? AskLocalAi(client, agent, text) : "Unknown command: /" + command;
            }
        }

        internal static string AskLocalAi(LocalCoordinatorClient client, LocalAiChat.Agent agent, string prompt, Action<string> received = null)
        {
            if (!SessionChatLine.IsValid(prompt)) return "Usage: /AI \"Prompt\" or /\"AI Nickname\" \"Prompt\"";
            if (agent == null) return "The requested local AI agent is unavailable. Check the AI tab.";
            if (agent.IsOff) return "This agent is off. Start it in the AI tab before sending a request.";
            if (!agent.IsReady) return "This agent needs attention. Check its connection or credentials in the AI tab.";
            Action<string> showReply = client?.CaptureLocalAiReply(agent.Nickname, agent);
            if (showReply == null) return "Join the session in Unity to ask the local AI.";
            _ = agent.Ask(prompt, reply =>
            {
                showReply(reply);
                received?.Invoke(reply);
            });
            return null;
        }

        private static bool ParseId(string text, out uint id) => uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;

        private static string Send(LocalCoordinatorClient client, CoordinatorSessionMessage message) =>
            client.TrySendMessage(message) ? null : "Unity is not connected or is processing another request.";

        private static string SendChat(LocalCoordinatorClient client, string text, string route, uint? target = null)
        {
            if (!SessionChatLine.IsValid(text)) return "Enter a message between 1 and 4,000 characters.";
            return client.TrySendChat(text, route, target) ? null : "Unity is not connected or is processing another request.";
        }

        private static bool ReadColor(string text, out string color)
        {
            for (int i = 0; i < ParticipantPalette.Presets.Length; i++)
            {
                var preset = ParticipantPalette.Presets[i];
                if (!string.Equals(preset.Name, text, StringComparison.OrdinalIgnoreCase)) continue;
                color = Hex(preset.Color);
                return true;
            }
            color = text.Length == 7 && text[0] == '#' && uint.TryParse(text.Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _)
                ? text.ToUpperInvariant() : null;
            return color != null;
        }

        private static string Hex(Color32 color) => $"#{color.r:X2}{color.g:X2}{color.b:X2}";

        private static string Preference(string profile, string argument)
        {
            if (!TakeToken(argument, out string key, out string value) || !PreferenceKey.IsMatch(key)) return "Usage: /pref <key> [JSON value]";
            var preferences = new SharedConnectionPreferences(profile);
            if (value.Length == 0) return preferences.ReadJson(key) ?? "Preference is unset.";
            try { LocalCoordinatorProtocol.Read<object>(value); }
            catch (Exception error) when (error is SerializationException || error is System.Xml.XmlException) { return "Preference value must be valid JSON."; }
            return preferences.WriteJson(key, value) ? "Preference saved." : "Could not save the shared preference.";
        }

        private static string Roster(CoordinatorParticipant[] participants)
        {
            if (participants == null || participants.Length == 0) return "No participants reported.";
            var lines = new StringBuilder();
            for (int i = 0; i < participants.Length; i++)
            {
                CoordinatorParticipant person = participants[i];
                if (person == null) continue;
                if (lines.Length > 0) lines.AppendLine();
                lines.Append(person.userId).Append(": ").Append(person.username);
                CoordinatorParticipantApp[] apps = person.clients;
                for (int j = 0; apps != null && j < apps.Length; j++)
                    if (apps[j] != null) lines.Append(" · ").Append(apps[j].ownerApp).Append(':').Append(apps[j].clientId);
            }
            return lines.ToString();
        }

        private static string Servers(List<SavedConnection> servers)
        {
            if (servers.Count == 0) return "No saved servers.";
            var lines = new StringBuilder();
            for (int i = 0; i < servers.Count; i++)
            {
                if (i > 0) lines.AppendLine();
                lines.Append(i + 1).Append(". ").Append(servers[i].name).Append(" · ").Append(servers[i].url);
            }
            return lines.ToString();
        }
    }
}
