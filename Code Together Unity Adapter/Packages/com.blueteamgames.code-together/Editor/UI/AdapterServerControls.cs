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
        private sealed class ServerControls
        {
            private const string RuntimeKey = "CodeTogether.SharedPerspectiveFolder";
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
            private VisualElement _rows;
            private Label _serverError;
            private Button _hostButton;
            private string _lastRows;
            private DateTime _nextRead;

            internal ServerControls(VisualElement page, LocalCoordinatorClient client)
            {
                _page = page;
                _client = client;
                if (client == null) return;

                _catalog = new ManagedServerCatalog(LocalCoordinatorProtocol.FindProfileDirectory());
                _runtime = LocalServerRuntime.Find(EditorPrefs.GetString(RuntimeKey, ""), Application.dataPath);
            }

            internal bool NeedsRuntime => _client != null && _runtime == null;

            internal bool OpenDownloadIfMissing()
            {
                if (!NeedsRuntime) return false;
                OpenDownload();
                return true;
            }

            private static void OpenDownload() => Application.OpenURL(DownloadUrl);

            internal void BuildForms()
            {
                _host = AddCard(_page, "Host a Session");
                _hostButton = AddHostForm(_host);
                VisualElement servers = AddCard(_page, "Local Servers");
                _rows = new VisualElement();
                servers.Add(_rows);
                _serverError = AddStatus(servers);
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
                AddButton(_setupActions, "Download", OpenDownload).tooltip = "Open Shared Perspective on GitHub.";
                _startCoordinator = AddButton(_setup, "Start Coordinator", StartCoordinator);
                SetRuntime(_runtime);
            }

            internal void Refresh(CoordinatorState state, bool busy)
            {
                if (_client == null) return;
                bool idle = state?.phase == "idle";
                _host.style.display = state == null || idle ? DisplayStyle.Flex : DisplayStyle.None;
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
                bool hosted = servers.Exists(server => !server.Standalone && server.Running);
                _hostButton.SetEnabled(NeedsRuntime || (idle && !busy && !hosted));
                TryJoinHost(servers, state, busy);
                RefreshRows(servers, idle && !busy);
            }

            private void SelectRuntime()
            {
                string folder = EditorUtility.OpenFolderPanel("Locate Shared Perspective", _runtime?.ServerDirectory ?? "", "");
                if (string.IsNullOrEmpty(folder)) return;
                LocalServerRuntime runtime = LocalServerRuntime.Locate(folder);
                if (runtime == null)
                {
                    _runtimeError.text = "Select the Shared Perspective project with its server dependencies installed.";
                    _runtimeError.style.display = DisplayStyle.Flex;
                    return;
                }
                EditorPrefs.SetString(RuntimeKey, runtime.ServerDirectory);
                SetRuntime(runtime);
                if (_client.State == null) StartCoordinator();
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
                var port = new IntegerField("Port") { value = 8080, tooltip = "Use 0 to select an available port automatically." };
                var password = new TextField("Password")
                {
                    name = "host-password",
                    isPasswordField = true,
                    tooltip = "Optional. Leave blank to start without a password."
                };
                card.Add(name);
                card.Add(port);
                card.Add(password);
                return AddButton(card, "Host Session", () =>
                {
                    if (OpenDownloadIfMissing() || _client.State?.phase != "idle" || _client.Busy) return;
                    string script = Path.GetFullPath(ScriptPath);
                    var package = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(ScriptPath);
                    if (package != null)
                        script = Path.Combine(package.resolvedPath, "Editor", "UI", "ManagedServer.mjs");
                    string error = _catalog.Start(_runtime, script, name.value, port.value, password.value, out string id);
                    _serverError.text = error ?? "Starting " + name.value.Trim() + ".";
                    if (error != null) return;
                    _pendingHostId = id;
                    _pendingPassword = password.value;
                    _pendingUntil = DateTime.UtcNow.AddSeconds(20);
                    password.SetValueWithoutNotify(string.Empty);
                    _nextRead = DateTime.MinValue;
                });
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
                for (int i = 0; i < servers.Count; i++)
                {
                    ManagedServerRecord server = servers[i];
                    snapshot.Append('|').Append(server.Id).Append('|').Append(server.Running).Append('|').Append(server.Stopping).Append('|').Append(server.Status);
                }
                string rows = snapshot.ToString();
                if (rows == _lastRows) return;
                _lastRows = rows;
                _rows.Clear();
                if (servers.Count == 0) AddNote(_rows, "No servers started from the adapter.");
                for (int i = 0; i < servers.Count; i++)
                {
                    ManagedServerRecord server = servers[i];
                    string status = server.Running ? server.Stopping ? "Stopping" : server.Port > 0 ? "Running on port " + server.Port : "Starting"
                        : server.Stopping ? "Stopped" : server.Port > 0 || string.IsNullOrEmpty(server.Status) ? "Exited" : server.Status;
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
                        });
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

            private static string Address(int port) => new UriBuilder("ws", "127.0.0.1", port).Uri.AbsoluteUri;

            private static Label AddStatus(VisualElement parent)
            {
                var label = new Label { text = string.Empty };
                label.AddToClassList("ct-note");
                parent.Add(label);
                return label;
            }

            private static Button AddButton(VisualElement parent, string text, Action click)
            {
                var button = new Button(click) { name = text.Replace(' ', '-'), text = text };
                button.AddToClassList("ct-secondary");
                parent.Add(button);
                return button;
            }
        }
    }
}
