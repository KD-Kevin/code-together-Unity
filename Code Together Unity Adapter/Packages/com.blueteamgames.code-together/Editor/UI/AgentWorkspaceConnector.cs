using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace BlueTeamGames.CodeTogether
{
    internal sealed class AgentWorkspaceClient
    {
        private static readonly HttpClient Http = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
            { Timeout = TimeSpan.FromSeconds(255) };
        private readonly Uri _endpoint;
        private readonly string _token;

        internal AgentWorkspaceClient(string endpoint, string token)
        {
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out Uri url) || url.Scheme != "http" || url.Host != "127.0.0.1" ||
                url.AbsolutePath != "/" || url.UserInfo.Length != 0 || url.Query.Length != 0 || url.Fragment.Length != 0)
                throw new ArgumentException("Use a connector URL such as http://127.0.0.1:47621.");
            if (!LocalCoordinatorProtocol.IsNonce(token))
                throw new ArgumentException("Use this application's 64-character connector token.");
            _endpoint = url;
            _token = token;
        }

        internal bool Matches(string endpoint, string token) => _token == token && Uri.TryCreate(endpoint, UriKind.Absolute, out Uri url) && _endpoint == url;

        internal Task<AgentWorkspaceInfo> Workspace() => Send<AgentWorkspaceInfo>(HttpMethod.Get, "/v1/workspace", null);
        internal async Task<string[]> OpenAiModels() =>
            (await Send<ModelList>(HttpMethod.Get, "/v1/models/openai", null)).models ?? Array.Empty<string>();

        internal async Task ConfigureProvider(string workspace, string provider, string key)
        {
            var request = new ProviderKeyRequest { workspace = workspace, provider = provider, key = key };
            await Send<AgentReply>(HttpMethod.Post, "/v1/provider-key", LocalCoordinatorProtocol.Write(request));
        }

        internal async Task<string> Ask(string workspace, string agent, string prompt)
        {
            var request = new AgentRequest { workspace = workspace, agent = agent, prompt = prompt };
            AgentReply reply = await Send<AgentReply>(HttpMethod.Post, "/v1/ask", LocalCoordinatorProtocol.Write(request));
            return reply.reply;
        }

        private async Task<T> Send<T>(HttpMethod method, string route, string data)
        {
            using var request = new HttpRequestMessage(method, new Uri(_endpoint, route));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            if (data != null) request.Content = new StringContent(data, Encoding.UTF8, "application/json");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(route == "/v1/ask" ? 250 : route == "/v1/models/openai" ? 15 : 5));
            using HttpResponseMessage response = await Http.SendAsync(request, timeout.Token);
            string body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                AgentReply failure = LocalCoordinatorProtocol.Read<AgentReply>(body);
                throw new AgentConnectorRequestException(failure?.error ?? "The workspace connector rejected the request.");
            }
            return LocalCoordinatorProtocol.Read<T>(body);
        }

        [DataContract]
        private sealed class ModelList
        {
            [DataMember] internal string[] models = null;
        }

        [DataContract]
        private sealed class ProviderKeyRequest
        {
            [DataMember] internal string workspace, provider, key;
        }

        [DataContract]
        private sealed class AgentRequest
        {
            [DataMember] internal string workspace, agent, prompt;
        }

        [DataContract]
        private sealed class AgentReply
        {
            [DataMember] internal string reply = null, error = null;
        }
    }

    internal sealed class AgentConnectorRequestException : InvalidOperationException
    {
        internal AgentConnectorRequestException(string message) : base(message) { }
    }

    [DataContract]
    internal sealed class AgentWorkspaceInfo
    {
        [DataMember] internal string id, name, application;
        [DataMember] internal bool canConfigureProviders;
        [DataMember] internal string[] configuredProviders;
        [DataMember] internal WorkspaceApplication[] applications;
        [DataMember] internal WorkspaceAgent[] agents;
    }

    [DataContract]
    internal sealed class WorkspaceApplication
    {
        [DataMember] internal string id, label;
        [DataMember] internal bool active;
    }

    [DataContract]
    internal sealed class WorkspaceAgent
    {
        [DataMember] internal string id, nickname, model, provider, mode;
        [DataMember] internal bool? ready = null;
    }

    [InitializeOnLoad]
    internal static class AgentWorkspaceConnector
    {
        private static readonly string SettingsKey = "CodeTogether.AgentWorkspace." + Hash128.Compute(Application.dataPath);
        private const string CliPathKey = "CodeTogether.AgentConnector.CliPath";
        private const string CodexPathKey = "CodeTogether.AgentConnector.CodexPath";
        private static readonly Dictionary<string, LocalAiChat.Agent> Registrations = new(StringComparer.Ordinal);
        private static AgentWorkspaceClient _client;
        private static bool _reachable;
        private static double _nextRefresh;
        private static bool _busy;
        internal static AgentWorkspaceInfo Current { get; private set; }
        internal static bool Busy => _busy;
        internal static bool Automatic { get; private set; }
        internal static string Status { get; private set; }

        internal static Task<string[]> OpenAiModels()
        {
            if (_client == null) throw new InvalidOperationException("Start the local workspace before loading models.");
            if (Current?.canConfigureProviders != true)
                throw new InvalidOperationException("This connector cannot load models from Unity. Update or restart the workspace connector.");
            return _client.OpenAiModels();
        }

        internal static async Task<string> SignInToCodex(string executable)
        {
            try
            {
                using Process process = Process.Start(new ProcessStartInfo { FileName = executable, Arguments = "login", UseShellExecute = false, CreateNoWindow = true });
                if (process == null) return "Could not start Codex sign-in.";
                if (!await Task.Run(() => process.WaitForExit(180000)))
                {
                    if (!process.HasExited) process.Kill();
                    return "Codex sign-in timed out. Start setup again when you are ready.";
                }
                return process.ExitCode == 0 ? null : "Codex browser sign-in did not finish successfully.";
            }
            catch (Win32Exception)
            {
                if (EditorUtility.DisplayDialog("Install Codex CLI", "Unity could not find the Codex CLI. Install the CLI and try signing in again.", "Open Install Guide", "Close"))
                    Application.OpenURL("https://developers.openai.com/codex/cli");
                return "Codex CLI needs to be installed and available to Unity.";
            }
        }

        internal static async Task<CodexVerification> VerifyCodex(string script)
        {
            string project = Directory.GetParent(Application.dataPath).FullName;
            string node = Environment.GetEnvironmentVariable("CODE_TOGETHER_NODE") ?? "node";
            ProcessStartInfo command = AgentConnectorProcess.CreateVerificationCommand(node, script, project);
            UseSavedCodexPath(command);
            using Process process = Process.Start(command);
            if (process == null) throw new InvalidOperationException("Could not start the Code Together CLI.");
            string line = await ReadStartupLine(process, "Codex verification took too long.");
            return LocalCoordinatorProtocol.Read<CodexVerification>(line) ?? throw new InvalidOperationException("The CLI returned no verification result.");
        }

        internal static void SaveCodexPath(string path) => EditorPrefs.SetString(CodexPathKey, path);

        private static void UseSavedCodexPath(ProcessStartInfo command)
        {
            string path = EditorPrefs.GetString(CodexPathKey, "");
            if (File.Exists(path)) command.EnvironmentVariables["CODE_TOGETHER_CODEX"] = path;
        }

        internal static async Task ConfigureProvider(string provider, string key)
        {
            if (_client == null || Current?.canConfigureProviders != true)
                throw new InvalidOperationException("Provider keys are managed by the app that created this workspace.");
            AgentWorkspaceClient client = _client;
            await client.ConfigureProvider(Current.id, provider, key);
            AgentWorkspaceInfo workspace = await client.Workspace();
            if (_client == client) Current = workspace;
        }

        static AgentWorkspaceConnector()
        {
            EditorApplication.delayCall += Restore;
            EditorApplication.update += Tick;
            AssemblyReloadEvents.beforeAssemblyReload += Release;
        }

        private static async void Restore()
        {
            string saved = EditorPrefs.GetString(SettingsKey, "");
            if (saved.Length == 0) return;
            try
            {
                Settings settings = LocalCoordinatorProtocol.Read<Settings>(saved);
                if (settings?.automatic == true)
                {
                    string cli = FindCliPath();
                    if (cli != null) await StartLocal(cli);
                    else Status = "Locate the Code Together CLI to restart the project connector.";
                }
                else if (settings != null) await Attach(settings.url, settings.token);
            }
            catch (SerializationException) { }
        }

        internal static async Task Attach(string url, string token)
        {
            if (_busy || _client != null) return;
            _busy = true;
            Status = "Connecting to the local agent connector…";
            try
            {
                await AttachCore(new Settings { url = url?.Trim(), token = token?.Trim() });
            }
            catch (Exception error) when (error is ArgumentException || error is InvalidOperationException)
            {
                Release();
                Status = error.Message;
            }
            catch (Exception)
            {
                Release();
                Status = "The local agent connector did not respond.";
            }
            finally { _busy = false; }
        }

        internal static string FindCliPath()
        {
            string configured = Environment.GetEnvironmentVariable("CODE_TOGETHER_CLI");
            if (IsCli(configured)) return configured;
            string saved = EditorPrefs.GetString(CliPathKey, "");
            if (IsCli(saved)) return saved;
            for (DirectoryInfo folder = Directory.GetParent(Application.dataPath); folder != null; folder = folder.Parent)
            {
                string candidate = Path.Combine(folder.FullName, "code-together", "cli", "code-together.mjs");
                if (IsCli(candidate)) return candidate;
            }
            return null;
        }

        private static bool IsCli(string path) => !string.IsNullOrEmpty(path) && Path.GetFileName(path) == "code-together.mjs" &&
            File.Exists(path) && File.Exists(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), "agent-connector.mjs"));

        internal static async Task StartLocal(string script)
        {
            if (_busy || (_client != null && !Automatic)) return;
            _busy = true;
            Status = "Starting the project agent connector.";
            try
            {
                if (!IsCli(script)) throw new ArgumentException("Choose cli/code-together.mjs in the shared Code Together repository.");
                string project = Directory.GetParent(Application.dataPath).FullName;
                string directory = Path.Combine(LocalCoordinatorProtocol.FindProfileDirectory(), "agent-workspaces", Hash128.Compute(project).ToString());
                string node = Environment.GetEnvironmentVariable("CODE_TOGETHER_NODE") ?? "node";
                ProcessStartInfo command = AgentConnectorProcess.CreateCommand(node, script, directory, project, DrawingSettingsWindow.AgentProfilesJson());
                UseSavedCodexPath(command);
                using Process process = Process.Start(command);
                if (process == null) throw new InvalidOperationException("Could not start the connector process.");
                string result = await ReadStartupLine(process, "The project connector took too long to start.");
                Settings settings = LocalCoordinatorProtocol.Read<Settings>(result);
                settings.automatic = true;
                EditorPrefs.SetString(CliPathKey, script);
                await AttachCore(settings);
            }
            catch (Win32Exception)
            {
                Status = "Node.js could not start. Install Node.js or set CODE_TOGETHER_NODE to its executable.";
            }
            catch (Exception error) when (error is ArgumentException || error is InvalidOperationException)
            {
                Release();
                Status = error.Message;
            }
            catch (Exception)
            {
                Release();
                Status = "Could not start or attach to the project connector.";
            }
            finally { _busy = false; }
        }

        private static async Task<string> ReadStartupLine(Process process, string timeout)
        {
            Task<string> output = process.StandardOutput.ReadLineAsync();
            Task<string> errors = process.StandardError.ReadLineAsync();
            if (await Task.WhenAny(output, Task.Delay(12000)) != output)
            {
                if (!process.HasExited) process.Kill();
                throw new InvalidOperationException(timeout);
            }
            string result = await output;
            if (!string.IsNullOrEmpty(result)) return result;
            string error = await Task.WhenAny(errors, Task.Delay(500)) == errors ? await errors : null;
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? "The Code Together CLI exited before it reported a result." : error);
        }

        private static async Task AttachCore(Settings settings)
        {
            AgentWorkspaceClient client = _client?.Matches(settings.url, settings.token) == true ? _client : new AgentWorkspaceClient(settings.url, settings.token);
            AgentWorkspaceInfo workspace = await client.Workspace();
            if (workspace?.agents == null || workspace.applications == null)
                throw new InvalidOperationException("The connector did not return a valid workspace.");
            if (_client != client || Current?.id != workspace.id || Current?.application != workspace.application) Release();
            _client = client;
            ApplyWorkspace(client, workspace);
            Automatic = settings.automatic;
            LocalAiChat.SetSelectionScope(workspace.id);
            _nextRefresh = EditorApplication.timeSinceStartup + 12;
            EditorPrefs.SetString(SettingsKey, LocalCoordinatorProtocol.Write(settings));
            Status = null;
        }

        private static void ApplyWorkspace(AgentWorkspaceClient client, AgentWorkspaceInfo workspace)
        {
            if (Current?.agents != null)
            {
                for (int i = 0; i < Current.agents.Length; i++)
                {
                    WorkspaceAgent before = Current.agents[i];
                    if (Array.Exists(workspace.agents, item => item.id == before.id && item.nickname == before.nickname &&
                        (item.provider ?? item.model) == (before.provider ?? before.model))) continue;
                    if (Registrations.Remove(before.id, out LocalAiChat.Agent registration)) registration.Dispose();
                }
            }
            for (int i = 0; i < workspace.agents.Length; i++)
            {
                WorkspaceAgent agent = workspace.agents[i];
                if (Registrations.ContainsKey(agent.id)) continue;
                Registrations.Add(agent.id, LocalAiChat.Register(agent.provider ?? agent.model, agent.nickname, prompt => client.Ask(workspace.id, agent.id, prompt),
                    () => _reachable && _client == client && Array.Exists(Current?.agents ?? Array.Empty<WorkspaceAgent>(), item =>
                        item.id == agent.id && item.ready != false),
                    () => Array.Exists(Current?.agents ?? Array.Empty<WorkspaceAgent>(), item => item.id == agent.id && item.mode == "off")));
            }
            Current = workspace;
            _reachable = true;
        }

        private static async void Tick()
        {
            double now = EditorApplication.timeSinceStartup;
            AgentWorkspaceClient client = _client;
            if (client == null || _busy || now < _nextRefresh) return;
            _nextRefresh = now + 12;
            _busy = true;
            try
            {
                AgentWorkspaceInfo workspace = await client.Workspace();
                if (_client != client) return;
                if (workspace?.id != Current?.id || workspace?.application != Current?.application)
                {
                    Detach();
                    Status = "The connector assigned this app to a different workspace. Attach again to confirm.";
                    return;
                }
                ApplyWorkspace(client, workspace);
                Status = null;
            }
            catch (Exception)
            {
                if (_client == client)
                {
                    _reachable = false;
                    Status = "The local agent connector is offline.";
                }
            }
            finally { _busy = false; }
        }

        internal static void Detach()
        {
            Release();
            EditorPrefs.DeleteKey(SettingsKey);
            Status = null;
        }

        private static void Release()
        {
            _client = null;
            _reachable = false;
            Current = null;
            Automatic = false;
            LocalAiChat.SetSelectionScope(null);
            foreach (LocalAiChat.Agent registration in Registrations.Values) registration.Dispose();
            Registrations.Clear();
        }

        [DataContract]
        private sealed class Settings
        {
            [DataMember] internal string url, token;
            [DataMember(EmitDefaultValue = false)] internal bool automatic;
        }
    }

    [DataContract]
    internal sealed class CodexVerification
    {
        [DataMember] internal string status, executable, message;
    }

    internal static class AgentConnectorProcess
    {
        internal static ProcessStartInfo CreateCommand(string node, string script, string directory, string project, string profiles)
        {
            ProcessStartInfo command = CreateNodeCommand(node, script, "agent", "start-project", directory, project);
            command.EnvironmentVariables["CODE_TOGETHER_PROJECT_AGENTS"] = profiles;
            return command;
        }

        internal static ProcessStartInfo CreateVerificationCommand(string node, string script, string project) =>
            CreateNodeCommand(node, script, "agent", "verify-codex", project);

        private static ProcessStartInfo CreateNodeCommand(string node, params string[] arguments)
        {
            var command = new ProcessStartInfo
            {
                FileName = node, UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            for (int i = 0; i < arguments.Length; i++) command.Arguments += (i == 0 ? "" : " ") + QuoteArgument(arguments[i]);
            return command;
        }

        private static string QuoteArgument(string value) =>
            "\"" + System.Text.RegularExpressions.Regex.Replace(value, "(\\\\*)(\"|$)", "$1$1$2").Replace("\"", "\\\"") + "\"";
    }
}
