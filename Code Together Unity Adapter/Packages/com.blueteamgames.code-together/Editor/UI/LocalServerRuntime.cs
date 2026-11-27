using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BlueTeamGames.CodeTogether
{
    internal sealed class LocalServerRuntime
    {
        internal readonly string ServerDirectory;
        internal const string FolderVariable = "SHARED_PERSPECTIVE_HOME";

        private LocalServerRuntime(string directory) => ServerDirectory = Path.GetFullPath(directory);

        internal static LocalServerRuntime Locate(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
                return null;

            string[] candidates = { folder, Path.Combine(folder, "server"), Path.Combine(folder, "Shared Perspective", "server") };
            for (int i = 0; i < candidates.Length; i++)
            {
                string directory = candidates[i];
                if (File.Exists(Path.Combine(directory, "src", "SharedServer.ts")) && File.Exists(Path.Combine(directory, "src", "local-session.ts")) &&
                    File.Exists(Path.Combine(directory, "node_modules", "tsx", "dist", "loader.mjs")))
                    return new LocalServerRuntime(directory);
            }
            return null;
        }

        internal static LocalServerRuntime Find(string configured, string projectPath)
        {
            LocalServerRuntime selected = Locate(configured);
            if (selected != null) return selected;
            string environment = Environment.GetEnvironmentVariable(FolderVariable);
            selected = Locate(environment);
            if (selected != null) return selected;

            for (DirectoryInfo folder = new DirectoryInfo(projectPath); folder != null; folder = folder.Parent)
            {
                LocalServerRuntime runtime = Locate(Path.Combine(folder.FullName, "Shared Perspective"));
                if (runtime != null) return runtime;
            }
            return null;
        }

        internal ProcessStartInfo CoordinatorCommand() => NodeCommand(Path.Combine(ServerDirectory, "src", "local-session.ts"));

        internal ProcessStartInfo ReloadKeeperCommand(string script, string directory, string sessionId, int editorPid) =>
            NodeCommand(script, Path.Combine(ServerDirectory, "src"), directory, sessionId, editorPid.ToString(CultureInfo.InvariantCulture));

        internal ProcessStartInfo ServerCommand(string script, string directory, int port, string name, string password, int maxUsers = ManagedServerCatalog.DefaultMaxPlayers)
        {
            ProcessStartInfo command = NodeCommand(script, Path.Combine(ServerDirectory, "src"), directory, port.ToString(CultureInfo.InvariantCulture), name, maxUsers.ToString(CultureInfo.InvariantCulture));
            command.EnvironmentVariables["CODE_TOGETHER_SERVER_PASSWORD"] = password ?? string.Empty;
            return command;
        }

        private ProcessStartInfo NodeCommand(params string[] arguments)
        {
            string node = Environment.GetEnvironmentVariable("SHARED_PERSPECTIVE_NODE");
            string loader = new Uri(Path.Combine(ServerDirectory, "node_modules", "tsx", "dist", "loader.mjs")).AbsoluteUri;
            var command = new ProcessStartInfo
            {
                FileName = string.IsNullOrWhiteSpace(node) ? "node.exe" : node,
                Arguments = "--import " + Quote(loader),
                WorkingDirectory = ServerDirectory,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            command.EnvironmentVariables.Remove("CODE_TOGETHER_SERVER_PASSWORD");
            command.EnvironmentVariables.Remove("SERVER_PASSWORD");
            for (int i = 0; i < arguments.Length; i++)
                command.Arguments += " " + Quote(arguments[i]);
            return command;
        }

        internal static string Quote(string value)
        {
            var quoted = new StringBuilder().Append('"');
            int slashes = 0;
            for (int i = 0; i < value.Length; i++)
            {
                char character = value[i];
                if (character == '\\')
                {
                    slashes++;
                    continue;
                }
                quoted.Append('\\', character == '"' ? slashes * 2 + 1 : slashes).Append(character);
                slashes = 0;
            }
            return quoted.Append('\\', slashes * 2).Append('"').ToString();
        }
    }

    [DataContract]
    internal sealed class HostSettingsAddress
    {
        [DataMember] internal string id;
        [DataMember] internal string key;
        internal bool IsValid => Guid.TryParseExact(id, "D", out _) && key?.Length == 64;
    }

    [DataContract]
    internal sealed class ManagedServerRecord
    {
        [DataMember] internal string Name;
        [DataMember] internal bool Standalone;
        [DataMember] internal int Pid;
        [DataMember] internal long Started;
        internal string Id;
        internal string SessionId;
        internal HostSettingsAddress SettingsPipe;
        internal string Status;
        internal bool Running;
        internal bool Stopping;
        internal bool ShowInLocalServers => Running || !Stopping;
        internal long StopRequestedAt;
        internal int Port => int.TryParse(Status, out int port) && port > 0 && port <= 65535 ? port : 0;
    }

    internal sealed class ManagedServerCatalog
    {
        internal const int MinPlayers = 2;
        internal const int DefaultMaxPlayers = 16;
        internal const int SliderMaxPlayers = 32;
        internal const string MaxPlayersKey = "code-together.session.max-users";
        private readonly string _directory;
        private readonly string _mutex;

        internal ManagedServerCatalog(string profile)
        {
            _directory = Path.GetFullPath(Path.Combine(profile, "managed-servers"));
            using var hash = System.Security.Cryptography.SHA256.Create();
            _mutex = "Local\\CodeTogether-Servers-" + LocalCoordinatorProtocol.Hex(hash.ComputeHash(Encoding.UTF8.GetBytes(_directory.ToUpperInvariant())));
        }

        internal static string Validate(string name, int port, int maxUsers = DefaultMaxPlayers)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 80 || name.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
                return "Enter a session name of 1 to 80 characters.";
            if (port < 0 || port > 65535) return "Enter a port from 0 to 65535. Use 0 for an automatic port.";
            return maxUsers < MinPlayers ? $"Enter a whole number of at least {MinPlayers} for Max Users." : null;
        }

        [DataContract]
        private sealed class SettingsUpdate
        {
            [DataMember] internal string key;
            [DataMember] internal string name;
            [DataMember] internal int maxUsers;
            [DataMember(EmitDefaultValue = false)] internal string password;
            [DataMember(EmitDefaultValue = false)] internal uint? sceneHostClient;
        }

        internal Task<string> UpdateSettings(CoordinatorServer session, string name, int maxUsers, string password)
        {
            string validation = Validate(name, 0, maxUsers);
            if (validation != null) return Task.FromResult(validation);
            if (password?.Length > 256) return Task.FromResult("Use a password of up to 256 characters.");
            return SendHostSettings(session, new SettingsUpdate { name = name.Trim(), maxUsers = maxUsers, password = password });
        }

        internal Task<string> ClaimSceneHost(CoordinatorServer session, uint clientId) =>
            SendHostSettings(session, new SettingsUpdate { sceneHostClient = clientId });

        private async Task<string> SendHostSettings(CoordinatorServer session, SettingsUpdate update)
        {
            string discovery = LocalCoordinatorProtocol.FindDiscoveryDirectory();
            ManagedServerRecord host = Read().Find(server => IsHostingSession(server, session, discovery));
            HostSettingsAddress address = host?.SettingsPipe;
            if (address?.IsValid != true) return "Session settings are editable from the current host.";

            using var timeout = new CancellationTokenSource(2500);
            using var pipe = new NamedPipeClientStream(".", "CodeTogether-HostSettings-" + address.id, PipeDirection.InOut, PipeOptions.Asynchronous);
            using var cancel = timeout.Token.Register(pipe.Dispose);
            try
            {
                await pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
                var encoding = new UTF8Encoding(false);
                using var reader = new StreamReader(pipe, encoding, false, 1024, true);
                using var writer = new StreamWriter(pipe, encoding, 1024, true) { AutoFlush = true };
                update.key = address.key;
                await writer.WriteLineAsync(LocalCoordinatorProtocol.Write(update)).ConfigureAwait(false);
                string reply = await reader.ReadLineAsync().ConfigureAwait(false);
                return reply == "ok" ? null : "The host rejected the session settings.";
            }
            catch (Exception error) when (error is IOException || error is OperationCanceledException || error is ObjectDisposedException || error is UnauthorizedAccessException)
            {
                return "Could not reach the host settings service.";
            }
        }

        internal string Start(LocalServerRuntime runtime, string script, string name, int port, string password, out string id, int maxUsers = DefaultMaxPlayers)
        {
            id = null;
            string error = Validate(name, port, maxUsers);
            if (error != null) return error;
            if (password?.Length > 256) return "Use a password of up to 256 characters.";
            if (runtime == null || !File.Exists(script)) return "Locate Shared Perspective before starting a server.";

            using var mutex = new Mutex(false, _mutex);
            try
            {
                if (!mutex.WaitOne(0)) return "Another adapter is starting a local server. Try again.";
            }
            catch (AbandonedMutexException) { }

            try
            {
                if (Read().Exists(server => !server.Standalone && server.Running))
                    return "A hosted server is already running on this computer.";

                string serverId = Guid.NewGuid().ToString("N");
                string directory = Path.Combine(_directory, serverId);
                Directory.CreateDirectory(directory);
                using var process = Process.Start(runtime.ServerCommand(script, directory, port, name.Trim(), password, maxUsers));
                try
                {
                    var record = new ManagedServerRecord { Name = name.Trim(), Pid = process.Id, Started = process.StartTime.ToUniversalTime().Ticks };
                    string temporary = Path.Combine(directory, "server.tmp");
                    File.WriteAllText(temporary, LocalCoordinatorProtocol.Write(record));
                    File.Move(temporary, Path.Combine(directory, "server.json"));
                }
                catch
                {
                    File.WriteAllText(Path.Combine(directory, "stop"), string.Empty);
                    throw;
                }
                id = serverId;
                return null;
            }
            catch (Win32Exception) { return "Could not start Node.js. Check that Node.js is installed and available to Unity."; }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is InvalidOperationException)
            {
                return "Could not start or register the local server.";
            }
            finally { mutex.ReleaseMutex(); }
        }

        internal List<ManagedServerRecord> Read()
        {
            var servers = new List<ManagedServerRecord>();
            if (!Directory.Exists(_directory)) return servers;
            try
            {
                string[] directories = Directory.GetDirectories(_directory);
                Array.Sort(directories, StringComparer.Ordinal);
                for (int i = 0; i < directories.Length; i++)
                {
                    string id = Path.GetFileName(directories[i]);
                    if (!Guid.TryParseExact(id, "N", out _)) continue;
                    try
                    {
                        string manifest = Path.Combine(directories[i], "server.json");
                        if (!File.Exists(manifest)) continue;
                        ManagedServerRecord server = LocalCoordinatorProtocol.Read<ManagedServerRecord>(File.ReadAllText(manifest));
                        if (server == null) continue;
                        server.Id = id;
                        string status = Path.Combine(directories[i], "status");
                        server.Status = File.Exists(status) ? File.ReadAllText(status) : null;
                        string sessionId = Path.Combine(directories[i], "session-id");
                        server.SessionId = File.Exists(sessionId) ? File.ReadAllText(sessionId) : null;
                        string settingsPipe = Path.Combine(directories[i], "settings-pipe");
                        if (File.Exists(settingsPipe))
                        {
                            try { server.SettingsPipe = LocalCoordinatorProtocol.Read<HostSettingsAddress>(File.ReadAllText(settingsPipe)); }
                            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is SerializationException || error is System.Xml.XmlException) { }
                        }
                        string stop = Path.Combine(directories[i], "stop");
                        server.Stopping = File.Exists(stop);
                        if (server.Stopping) server.StopRequestedAt = File.GetLastWriteTimeUtc(stop).Ticks;
                        server.Running = IsRunning(server);
                        servers.Add(server);
                    }
                    catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is SerializationException || exception is System.Xml.XmlException) { }
                }
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException) { }
            return servers;
        }

        internal string StopOrDismiss(string id)
        {
            if (!Guid.TryParseExact(id, "N", out _)) return "Unknown local server.";
            ManagedServerRecord server = Read().Find(record => record.Id == id);
            if (server == null) return null;
            string directory = Path.Combine(_directory, id);
            try
            {
                if (server.Running)
                    File.WriteAllText(Path.Combine(directory, "stop"), string.Empty);
                else
                {
                    File.Delete(Path.Combine(directory, "server.json"));
                    File.Delete(Path.Combine(directory, "status"));
                    File.Delete(Path.Combine(directory, "status.tmp"));
                    File.Delete(Path.Combine(directory, "session-id"));
                    File.Delete(Path.Combine(directory, "settings-pipe"));
                    File.Delete(Path.Combine(directory, "stop"));
                    Directory.Delete(directory);
                }
                return null;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                return "Could not update the local server.";
            }
        }

        internal string LeaveSession(LocalCoordinatorClient client)
        {
            if (client == null || client.Busy) return null;
            CoordinatorServer session = client.State?.server;
            if (session != null)
            {
                string discovery = LocalCoordinatorProtocol.FindDiscoveryDirectory();
                ManagedServerRecord owned = Read().Find(server => IsHostingSession(server, session, discovery));
                if (owned != null)
                {
                    string error = StopOrDismiss(owned.Id);
                    if (error != null) return error;
                }
            }
            client.Request("leave");
            return null;
        }

        [DataContract]
        private sealed class DiscoveryRecord
        {
            [DataMember] internal string sessionId { get; set; }
            [DataMember] internal int port { get; set; }
        }

        internal static bool IsHostingSession(ManagedServerRecord host, CoordinatorServer session, string discoveryDirectory)
        {
            if (host.Standalone || !host.Running || host.Port == 0 || !Guid.TryParseExact(session?.sessionId, "D", out Guid sessionId)) return false;
            if (!string.IsNullOrEmpty(host.SessionId))
                return Guid.TryParseExact(host.SessionId, "D", out Guid ownId) && ownId == sessionId;

            // Hosts already running before the session ID marker was introduced still have a discovery record.
            if (!Uri.TryCreate(session.url, UriKind.Absolute, out Uri endpoint) || !endpoint.IsLoopback || endpoint.Port != host.Port) return false;
            string path = Path.Combine(discoveryDirectory, sessionId.ToString("D") + ".json");
            try
            {
                var record = LocalCoordinatorProtocol.Read<DiscoveryRecord>(File.ReadAllText(path));
                return record?.sessionId == sessionId.ToString("D") && record.port == host.Port;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is SerializationException || error is System.Xml.XmlException)
            {
                return false;
            }
        }

        internal static bool IsRunning(ManagedServerRecord record)
        {
            try
            {
                using var process = Process.GetProcessById(record.Pid);
                return !process.HasExited && process.StartTime.ToUniversalTime().Ticks == record.Started;
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException || exception is Win32Exception)
            {
                return false;
            }
        }
    }
}
