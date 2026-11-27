using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace BlueTeamGames.CodeTogether
{
    public static class LocalAiChat
    {
        private static readonly object Gate = new();
        private static readonly List<Agent> Agents = new();
        private static (long Id, string Agent, string Text) _latestReply;
        internal static (long Id, string Agent, string Text) LatestReply { get { lock (Gate) return _latestReply; } }
        internal static readonly SharedConnectionPreferences Preferences = SharedConnectionPreferences.Current;
        internal const string SelectionKey = "code-together.ai.selected-agent";
        internal static string SelectionPreferenceKey { get; private set; } = SelectionKey;
        internal static void SetSelectionScope(string workspace) =>
            SelectionPreferenceKey = string.IsNullOrEmpty(workspace) ? SelectionKey : SelectionKey + "." + workspace.ToLowerInvariant();

        /// <summary>Connects a local AI handler to the Unity chat commands. Dispose the registration when the agent disconnects.</summary>
        public static IDisposable Register(string nickname, Func<string, Task<string>> reply) => Register("Custom", nickname, reply);

        /// <summary>Connects a named model to the Unity AI tab and local chat. A blank nickname uses the model name.</summary>
        public static IDisposable Register(string model, string nickname, Func<string, Task<string>> reply) => Register(model, nickname, reply, null);

        internal static Agent Register(string model, string nickname, Func<string, Task<string>> reply, Func<bool> ready, Func<bool> off = null)
        {
            if (!TryName(model, out model)) throw new ArgumentException("Enter a valid model name.", nameof(model));
            if (!TryAgentName(string.IsNullOrWhiteSpace(nickname) ? model : nickname, out nickname))
                throw new ArgumentException("Enter an AI nickname other than AI, without quotes or line breaks.", nameof(nickname));
            if (reply == null) throw new ArgumentNullException(nameof(reply));
            lock (Gate)
            {
                if (FindNamed(nickname) != null) throw new ArgumentException("That AI nickname is already connected.", nameof(nickname));
                var agent = new Agent(model, nickname, reply, ready, off);
                Agents.Add(agent);
                return agent;
            }
        }

        internal static bool TryAgentName(string value, out string name) =>
            TryName(value, out name) && !SameName(name, "AI");

        internal static bool TryName(string value, out string name)
        {
            name = value?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > 64) return false;
            for (int i = 0; i < name.Length; i++)
                if (name[i] == '"' || char.IsControl(name[i])) return false;
            return true;
        }

        internal static bool SameName(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        internal static Agent Find(string command) => Find(command, SameName(command, "AI") ? Preferences.Read(SelectionPreferenceKey) : null);

        internal static Agent Find(string command, string selected)
        {
            lock (Gate)
            {
                if (!SameName(command, "AI")) return FindNamed(command);
                if (!string.IsNullOrEmpty(selected)) return FindNamed(selected);
                for (int i = 0; i < Agents.Count; i++)
                    if (!Agents[i].IsOff) return Agents[i];
                return Agents.Count == 0 ? null : Agents[0];
            }
        }

        private static Agent FindNamed(string name)
        {
            for (int i = 0; i < Agents.Count; i++)
                if (SameName(Agents[i].Nickname, name)) return Agents[i];
            return null;
        }

        internal static Agent[] Snapshot()
        {
            lock (Gate) return Agents.ToArray();
        }

        internal sealed class Agent : IDisposable
        {
            internal readonly string Model;
            internal readonly string Nickname;
            private readonly Func<string, Task<string>> _reply;
            private readonly Func<bool> _ready;
            private readonly Func<bool> _off;
            internal bool IsOff => _off?.Invoke() == true;
            internal bool IsReady => !IsOff && (_ready == null || _ready());

            internal bool IsRegistered { get { lock (Gate) return Agents.Contains(this); } }

            internal Agent(string model, string nickname, Func<string, Task<string>> reply, Func<bool> ready = null, Func<bool> off = null)
            {
                Model = model;
                Nickname = nickname;
                _reply = reply;
                _ready = ready;
                _off = off;
            }

            internal async Task Ask(string prompt, Action<string> showReply)
            {
                string response;
                bool succeeded = false;
                try { response = await _reply(prompt); succeeded = !string.IsNullOrWhiteSpace(response); }
                catch (AgentConnectorRequestException error) { response = error.Message; }
                catch (System.Net.Http.HttpRequestException) { response = "The local connector is offline. Reconnect in AI Workspace and try again."; }
                catch (OperationCanceledException) { response = "The local AI request was cancelled or timed out."; }
                catch (Exception) { response = "The local AI request failed."; }
                lock (Gate)
                {
                    if (!Agents.Contains(this)) return;
                    if (succeeded) _latestReply = (_latestReply.Id + 1, Nickname, response);
                }
                showReply(response);
            }

            public void Dispose()
            {
                lock (Gate) Agents.Remove(this);
            }
        }
    }
}
