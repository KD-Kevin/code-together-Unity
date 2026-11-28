using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace BlueTeamGames.CodeTogether
{
    internal sealed partial class DrawingSettingsWindow
    {
        internal sealed class MaxPlayersControl : VisualElement
        {
            private readonly SliderInt _slider;
            private readonly IntegerField _input;

            internal MaxPlayersControl(string controlName)
            {
                name = controlName;
                AddToClassList("ct-max-players");
                _slider = new SliderInt("Max Users", ManagedServerCatalog.MinPlayers, ManagedServerCatalog.SliderMaxPlayers)
                {
                    name = "max-players-slider", value = ManagedServerCatalog.DefaultMaxPlayers
                };
                _slider.AddToClassList("ct-max-players-slider");
                _input = new IntegerField
                {
                    name = "max-players-input", value = ManagedServerCatalog.DefaultMaxPlayers,
                    tooltip = "Max Users. Enter any whole number of at least 2."
                };
                _input.AddToClassList("ct-max-players-input");
                Add(_slider);
                Add(_input);
                _slider.RegisterValueChangedCallback(evt => _input.SetValueWithoutNotify(evt.newValue));
                _input.RegisterValueChangedCallback(evt => SetSliderValue(evt.newValue));
            }

            internal int Value
            {
                get => _input.value;
                set
                {
                    SetSliderValue(value);
                    _input.SetValueWithoutNotify(value);
                }
            }

            private void SetSliderValue(int value) => _slider.SetValueWithoutNotify(Mathf.Clamp(value, _slider.lowValue, _slider.highValue));
        }
        internal static string GetHostingBlock(string phase, bool busy, bool hostRunning)
        {
            if (hostRunning) return "Stop the running host under Local Servers before rehosting.";
            if (phase == null) return "Shared Perspective is still connecting. Check its status in the Connection tab and try again.";
            if (phase == "active") return "Leave the current session before rehosting.";
            return phase != "idle" || busy ? "Wait for the current connection action to finish, then try again." : null;
        }

        private sealed class ServerControls
        {
            private const string LegacyRuntimeKey = "CodeTogether.SharedPerspectiveFolder";
            private const string DownloadUrl = "https://github.com/KD-Kevin/Shared-Perspective";
            private const string ScriptPath = "Packages/com.blueteamgames.code-together/Editor/UI/ManagedServer.mjs";
            private static Process _coordinatorProcess;
            private static bool _autoStartAttempted;
            private static string _pendingHostId;
            private static string _pendingPassword;
            private static DateTime _pendingUntil;
            private readonly VisualElement _page;
            private readonly LocalCoordinatorClient _client;
            private readonly ManagedServerCatalog _catalog;
            private readonly DateTime _autoStartAt = DateTime.UtcNow.AddSeconds(2);
            private LocalServerRuntime _runtime;
            private VisualElement _setup;
            private HelpBox _runtimeWarning;
            private Label _runtimeNote;
            private Label _runtimeError;
            private VisualElement _setupActions;
            private Button _startCoordinator;
            private VisualElement _host;
            private TextField _hostName;
            private IntegerField _hostPort;
            private Foldout _hostSettings;
            private MaxPlayersControl _hostMaxUsers;
            private TextField _hostPassword;
            private HelpBox _rehostPasswordNotice;
            private Button _cancelRehost;
            private VisualElement _localServers;
            private VisualElement _rows;
            private Label _serverError;
            private Button _hostButton;
            private string _lastRows;
            private DateTime _nextRead;

            internal ServerControls(VisualElement page, LocalCoordinatorClient client)
            {
                _page = page;
                _client = client;
                if (client == null || client.IsScreenshotPreview) return;

                _catalog = new ManagedServerCatalog(LocalCoordinatorProtocol.FindProfileDirectory());
                var preferences = SharedConnectionPreferences.Current;
                string folder = preferences.Read(SharedConnectionPreferences.RuntimeFolder);
                string legacy = folder == null ? EditorPrefs.GetString(LegacyRuntimeKey, "") : "";
                _runtime = LocalServerRuntime.Find(folder ?? legacy, Application.dataPath);
                if (folder != null || _runtime != null && preferences.Write(SharedConnectionPreferences.RuntimeFolder, _runtime.ServerDirectory, false))
                    EditorPrefs.DeleteKey(LegacyRuntimeKey);
            }

            internal bool NeedsRuntime => _client != null && (_client.IsScreenshotPreview ? AdapterScreenshotPreview.RuntimeMissing : _runtime == null);
            internal bool SupportsHosting => _client != null;
            internal List<ManagedServerRecord> ManagedServers { get; private set; } = new List<ManagedServerRecord>();

            internal bool IsHosting(CoordinatorServer session)
            {
                if (_client?.IsScreenshotPreview == true) return session != null && _client.Moderation?.role == "owner";
                string discovery = LocalCoordinatorProtocol.FindDiscoveryDirectory();
                return ManagedServers.Exists(host => ManagedServerCatalog.IsHostingSession(host, session, discovery));
            }

            internal bool CanEditSession(CoordinatorServer session)
            {
                if (_client?.IsScreenshotPreview == true) return IsHosting(session);
                string discovery = LocalCoordinatorProtocol.FindDiscoveryDirectory();
                return ManagedServers.Exists(host => host.SettingsPipe?.IsValid == true &&
                    ManagedServerCatalog.IsHostingSession(host, session, discovery));
            }

            internal System.Threading.Tasks.Task<string> UpdateSession(CoordinatorServer session, string name, int maxUsers, string password) =>
                _client.IsScreenshotPreview ? System.Threading.Tasks.Task.FromResult<string>(null) : _catalog.UpdateSettings(session, name, maxUsers, password);

            internal void Rehost(HostedConnection entry)
            {
                if (_client?.IsScreenshotPreview == true) return;
                if (!SupportsHosting || OpenDownloadIfMissing()) return;
                string blocked = GetHostingBlock(_client.State?.phase, _client.Busy, _catalog.Read().Exists(server => !server.Standalone && server.Running));
                if (blocked != null)
                {
                    EditorUtility.DisplayDialog("Rehost Session", blocked, "OK");
                    return;
                }
                if (!entry.passwordRequired)
                {
                    StartHost(entry.name, entry.port, string.Empty, entry.maxUsers);
                    return;
                }

                _hostName.value = entry.name;
                _hostPort.value = entry.port;
                _hostMaxUsers.Value = entry.maxUsers;
                _hostPassword.SetValueWithoutNotify(string.Empty);
                _hostSettings.value = true;
                _rehostPasswordNotice.style.display = DisplayStyle.Flex;
                _cancelRehost.style.display = DisplayStyle.Flex;
                _hostButton.text = "Rehost Session";
                _host.schedule.Execute(() =>
                {
                    if (_page is ScrollView scroll) scroll.ScrollTo(_host);
                    _hostPassword.Focus();
                });
            }

            internal bool OpenDownloadIfMissing()
            {
                if (!NeedsRuntime) return false;
                if (!_client.IsScreenshotPreview) OpenDownload();
                return true;
            }

            private static void OpenDownload() => Application.OpenURL(DownloadUrl);

            internal void BuildForms()
            {
                _host = AddCard(_page, "Host a Session");
                _hostButton = AddHostForm(_host);
                _localServers = AddCard(_page, "Local Servers");
                _rows = new VisualElement();
                _localServers.Add(_rows);
                _serverError = AddStatus(_localServers);
                if (_client == null)
                    _host.SetEnabled(false);
            }

            internal void BuildSetup()
            {
                if (_client == null) return;
                _setup = AddCard(_page, "Shared Perspective");
                _setup.name = "shared-perspective-setup";
                _setup.AddToClassList("ct-runtime-setup");
                _runtimeWarning = new HelpBox("Shared Perspective is required to host and join multiplayer sessions.", HelpBoxMessageType.Warning) { name = "shared-perspective-warning" };
                _setup.Add(_runtimeWarning);
                _runtimeNote = AddStatus(_setup);
                _runtimeError = AddStatus(_setup);
                _setupActions = new VisualElement();
                _setupActions.AddToClassList("ct-runtime-actions");
                _setup.Add(_setupActions);
                AddButton(_setupActions, "Locate Shared Perspective", SelectRuntime);
                AddButton(_setupActions, "Download", () => { if (!_client.IsScreenshotPreview) OpenDownload(); }).tooltip = "Open Shared Perspective on GitHub.";
                _startCoordinator = AddButton(_setup, "Start Coordinator", StartCoordinator);
                SetRuntime(_runtime);
            }

            internal void Refresh(CoordinatorState state, bool busy)
            {
                if (_client == null) return;
                bool idle = state?.phase == "idle";
                _host.style.display = state == null || idle ? DisplayStyle.Flex : DisplayStyle.None;
                if (_client.IsScreenshotPreview)
                {
                    _runtimeWarning.style.display = _setupActions.style.display = NeedsRuntime ? DisplayStyle.Flex : DisplayStyle.None;
                    _runtimeNote.style.display = NeedsRuntime ? DisplayStyle.None : DisplayStyle.Flex;
                    _startCoordinator.style.display = DisplayStyle.None;
                    return;
                }
                bool coordinatorStarting = _coordinatorProcess != null && !_coordinatorProcess.HasExited;
                _startCoordinator.style.display = !NeedsRuntime && state == null ? DisplayStyle.Flex : DisplayStyle.None;
                _startCoordinator.SetEnabled(!coordinatorStarting);
                if (state != null && _runtimeError.text == "Starting the local coordinator.")
                    _runtimeError.text = string.Empty;
                else if (state == null && _runtime != null && !_autoStartAttempted && DateTime.UtcNow >= _autoStartAt)
                    StartCoordinator();
                else if (state == null && _coordinatorProcess?.HasExited == true && _coordinatorProcess.ExitCode != 0)
                    _runtimeError.text = "The coordinator exited during startup. Check the Shared Perspective installation and try again.";

                _runtimeError.style.display = string.IsNullOrEmpty(_runtimeError.text) ? DisplayStyle.None : DisplayStyle.Flex;
                if (NeedsRuntime)
                    _hostButton.SetEnabled(true);
                if (DateTime.UtcNow < _nextRead) return;
                _nextRead = DateTime.UtcNow.AddMilliseconds(750);
                List<ManagedServerRecord> servers = _catalog.Read();
                ManagedServers = servers;
                bool hosted = servers.Exists(server => !server.Standalone && server.Running);
                _hostButton.SetEnabled(NeedsRuntime || (idle && !busy && !hosted));
                TryJoinHost(servers, state, busy);
                RefreshRows(servers, idle && !busy);
            }

            private void SelectRuntime()
            {
                if (_client.IsScreenshotPreview) return;
                string folder = EditorUtility.OpenFolderPanel("Locate Shared Perspective", _runtime?.ServerDirectory ?? "", "");
                if (string.IsNullOrEmpty(folder)) return;
                LocalServerRuntime runtime = LocalServerRuntime.Locate(folder);
                if (runtime == null)
                {
                    _runtimeError.text = "Select the Shared Perspective project with its server dependencies installed.";
                    _runtimeError.style.display = DisplayStyle.Flex;
                    return;
                }
                bool saved = SharedConnectionPreferences.Current.Write(SharedConnectionPreferences.RuntimeFolder, runtime.ServerDirectory);
                if (saved) EditorPrefs.DeleteKey(LegacyRuntimeKey);
                SetRuntime(runtime);
                if (_client.State == null) StartCoordinator();
                if (!saved) _runtimeError.text = "Could not save the runtime folder to the shared profile.";
            }

            private void SetRuntime(LocalServerRuntime runtime)
            {
                _runtime = runtime;
                _runtimeError.text = string.Empty;
                _runtimeWarning.style.display = NeedsRuntime ? DisplayStyle.Flex : DisplayStyle.None;
                _setupActions.style.display = _runtimeWarning.style.display;
                _runtimeNote.style.display = NeedsRuntime ? DisplayStyle.None : DisplayStyle.Flex;
                _runtimeNote.text = "Runtime found. Used to host and join multiplayer sessions.";
                _runtimeNote.tooltip = runtime?.ServerDirectory;
                _nextRead = DateTime.MinValue;
                _setup.RemoveFromHierarchy();
                if (NeedsRuntime)
                    _page.Insert(0, _setup);
                else
                    _page.Add(_setup);
            }

            private void StartCoordinator()
            {
                if (_runtime == null || _client.State != null) return;
                _autoStartAttempted = true;
                if (_coordinatorProcess != null && !_coordinatorProcess.HasExited) return;
                _coordinatorProcess?.Dispose();
                _coordinatorProcess = null;
                try
                {
                    _coordinatorProcess = Process.Start(_runtime.CoordinatorCommand());
                    _runtimeError.text = "Starting the local coordinator.";
                }
                catch (Win32Exception)
                {
                    _runtimeError.text = "Could not start Node.js. Check that it is installed and available to Unity.";
                }
            }

            private Button AddHostForm(VisualElement card)
            {
                var name = new TextField("Session Name") { value = "Code Together Session" };
                var port = new IntegerField("Port") { name = "host-port", value = 8080, tooltip = "Use 0 to select an available port automatically." };
                var maxUsers = new MaxPlayersControl("host-max-users");
                var password = new TextField("Password")
                {
                    name = "host-password",
                    isPasswordField = true,
                    maxLength = 256,
                    tooltip = "Optional. Leave blank to start without a password."
                };
                _hostName = name;
                _hostPort = port;
                _hostMaxUsers = maxUsers;
                _hostPassword = password;
                card.Add(name);
                _hostSettings = new Foldout { name = "host-settings", text = "Settings", value = false };
                card.Add(_hostSettings);
                _hostSettings.Add(port);
                _hostSettings.Add(maxUsers);
                _hostSettings.Add(password);
                _rehostPasswordNotice = new HelpBox("This session previously required a password. Enter one to rehost it.", HelpBoxMessageType.Info);
                _rehostPasswordNotice.style.display = DisplayStyle.None;
                card.Add(_rehostPasswordNotice);
                _cancelRehost = AddButton(card, "Cancel Rehost", ClearRehost);
                _cancelRehost.style.display = DisplayStyle.None;
                return AddButton(card, "Host Session", () =>
                {
                    if (_client.IsScreenshotPreview) return;
                    if (OpenDownloadIfMissing() || _client.State?.phase != "idle" || _client.Busy) return;
                    if (_rehostPasswordNotice.style.display.value == DisplayStyle.Flex && string.IsNullOrEmpty(password.value))
                    {
                        _hostSettings.value = true;
                        password.Focus();
                        return;
                    }
                    if (StartHost(name.value, port.value, password.value, maxUsers.Value))
                        ClearRehost();
                }, true);
            }

            private void ClearRehost()
            {
                _hostPassword.SetValueWithoutNotify(string.Empty);
                _rehostPasswordNotice.style.display = DisplayStyle.None;
                _cancelRehost.style.display = DisplayStyle.None;
                _hostButton.text = "Host Session";
            }

            private bool StartHost(string name, int port, string password, int maxUsers)
            {
                string script = Path.GetFullPath(ScriptPath);
                var package = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(ScriptPath);
                if (package != null)
                    script = Path.Combine(package.resolvedPath, "Editor", "UI", "ManagedServer.mjs");
                string error = _catalog.Start(_runtime, script, name, port, password, out string id, maxUsers);
                if (error != null) _hostSettings.value = true;
                _serverError.text = error ?? "Starting " + name.Trim() + ".";
                if (_page is ScrollView scroll) _localServers.schedule.Execute(() => scroll.ScrollTo(_localServers));
                if (error != null) return false;
                _pendingHostId = id;
                _pendingPassword = password;
                _pendingUntil = DateTime.UtcNow.AddSeconds(20);
                _nextRead = DateTime.MinValue;
                return true;
            }

            private void TryJoinHost(List<ManagedServerRecord> servers, CoordinatorState state, bool busy)
            {
                if (_pendingHostId == null) return;
                ManagedServerRecord host = servers.Find(server => server.Id == _pendingHostId);
                if (host == null || !host.Running || host.Stopping || DateTime.UtcNow >= _pendingUntil || state?.phase == "active")
                {
                    _pendingHostId = _pendingPassword = null;
                    return;
                }
                if (host.Port == 0 || state?.phase != "idle" || busy) return;
                _client.Request("join", MakeJoinOptions(Address(host.Port), _pendingPassword));
                _pendingHostId = _pendingPassword = null;
            }

            private void RefreshRows(List<ManagedServerRecord> servers, bool canJoin)
            {
                var snapshot = new StringBuilder().Append(canJoin);
                bool hasRows = false;
                for (int i = 0; i < servers.Count; i++)
                {
                    ManagedServerRecord server = servers[i];
                    if (!server.ShowInLocalServers) continue;
                    hasRows = true;
                    snapshot.Append('|').Append(server.Id).Append('|').Append(server.Running).Append('|').Append(server.Stopping).Append('|').Append(server.Status);
                }
                string rows = snapshot.ToString();
                if (rows == _lastRows) return;
                _lastRows = rows;
                _rows.Clear();
                if (!hasRows) AddNote(_rows, "No local servers running.");
                for (int i = 0; i < servers.Count; i++)
                {
                    ManagedServerRecord server = servers[i];
                    if (!server.ShowInLocalServers) continue;
                    string status = server.Running ? server.Stopping ? "Stopping" : server.Port > 0 ? "Running on port " + server.Port : "Starting"
                        : server.Port > 0 || string.IsNullOrEmpty(server.Status) ? "Exited" : server.Status;
                    AddNote(_rows, server.Name + " / " + (server.Standalone ? "Standalone" : "Hosted") + " / " + status);
                    if (server.Running && !server.Stopping && server.Port > 0 && canJoin)
                    {
                        var password = new TextField("Password") { isPasswordField = true, tooltip = "Enter the password if the server requires one." };
                        _rows.Add(password);
                        AddButton(_rows, "Join Local Server", () =>
                        {
                            if (OpenDownloadIfMissing() || _client.State?.phase != "idle" || _client.Busy) return;
                            _client.Request("join", MakeJoinOptions(Address(server.Port), password.value));
                            password.SetValueWithoutNotify(string.Empty);
                        }, true);
                    }
                    if (!server.Running || !server.Stopping)
                        AddButton(_rows, server.Running ? "Stop Server" : "Dismiss", () => StopServer(server));
                }
                if (_serverError.text.StartsWith("Starting ", StringComparison.Ordinal) && !servers.Exists(server => server.Running && server.Port == 0))
                    _serverError.text = string.Empty;
            }

            private void StopServer(ManagedServerRecord server)
            {
                string error = _catalog.StopOrDismiss(server.Id);
                _serverError.text = error ?? string.Empty;
                if (error == null && server.Running && server.Port > 0 && Uri.TryCreate(_client.State?.server?.url, UriKind.Absolute, out Uri endpoint) &&
                    endpoint.IsLoopback && endpoint.Port == server.Port)
                    _client.Request("leave");
                _nextRead = DateTime.MinValue;
            }

            internal string LeaveSession()
            {
                _nextRead = DateTime.MinValue;
                return _catalog?.LeaveSession(_client);
            }

            private static string Address(int port) => new UriBuilder("ws", "127.0.0.1", port).Uri.AbsoluteUri;

            private static Label AddStatus(VisualElement parent)
            {
                var label = new Label { text = string.Empty };
                label.AddToClassList("ct-note");
                parent.Add(label);
                return label;
            }

            private static Button AddButton(VisualElement parent, string text, Action click, bool primary = false)
            {
                var button = new Button(click) { name = text.Replace(' ', '-'), text = text };
                button.AddToClassList(primary ? "ct-primary" : "ct-secondary");
                parent.Add(button);
                return button;
            }
        }
    }
}
