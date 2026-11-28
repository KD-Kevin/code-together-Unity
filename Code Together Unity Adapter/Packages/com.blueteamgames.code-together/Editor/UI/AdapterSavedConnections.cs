using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine.UIElements;

namespace BlueTeamGames.CodeTogether
{
    internal sealed partial class DrawingSettingsWindow
    {
        private sealed class SavedConnectionsControls
        {
            private sealed class Status
            {
                internal DateTime NextCheck;
                internal Task<SavedConnectionProbe.ServerInfo> Pending;
                internal SavedConnectionProbe.ServerInfo Info;
                internal bool Checked;
            }

            private readonly SavedConnectionStore _store;
            private readonly HostedConnectionHistory _history;
            private readonly ServerControls _servers;
            private readonly Action<string> _select;
            private readonly VisualElement _favorites;
            private readonly VisualElement _recent;
            private readonly Label _error;
            private readonly Dictionary<string, Status> _statuses = new Dictionary<string, Status>(StringComparer.Ordinal);
            private List<string> _endpoints = new List<string>();
            private readonly List<(Label Label, SavedConnection Server, bool Owned)> _statusLabels = new List<(Label, SavedConnection, bool)>();
            private readonly List<Button> _selectButtons = new List<Button>();
            private Dictionary<string, HostedConnection> _owned = new Dictionary<string, HostedConnection>(StringComparer.Ordinal);
            private List<SavedConnection> _lastFavorites;
            private List<SavedConnection> _lastRecent;
            private bool _canSelect;

            internal SavedConnectionsControls(VisualElement page, ServerControls servers, Action<string> select)
            {
                string profile = LocalCoordinatorProtocol.FindProfileDirectory();
                _store = new SavedConnectionStore(profile);
                _history = new HostedConnectionHistory(profile, LocalCoordinatorProtocol.FindDiscoveryDirectory());
                _servers = servers;
                _select = select;
                _favorites = new VisualElement { name = "favorite-connections" };
                _recent = new VisualElement { name = "recent-connections" };
                AddCard(page, "Favorites").Add(_favorites);
                VisualElement recentCard = AddCard(page, "Recent Connections");
                recentCard.Add(_recent);
                _error = new Label();
                _error.AddToClassList("ct-note");
                _error.style.display = DisplayStyle.None;
                recentCard.Add(_error);
            }

            internal void Refresh(bool canSelect, bool probe)
            {
                _canSelect = canSelect;
                List<SavedConnection> favorites;
                List<SavedConnection> recent;
                try
                {
                    favorites = _store.Read(true);
                    recent = _store.Read(false);
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    ShowError("Could not read saved connections.");
                    return;
                }

                var owned = new Dictionary<string, HostedConnection>(StringComparer.Ordinal);
                bool newHost = false;
                for (int i = 0; i < recent.Count; i++)
                {
                    SavedConnection server = recent[i];
                    HostedConnection host = _history.Find(server);
                    if (host == null && _servers.ManagedServers.Count > 0)
                    {
                        _history.ImportLegacy(server, _servers.ManagedServers);
                        host = _history.Find(server);
                    }
                    newHost |= AddHost(server.sessionId, host, owned);
                }
                for (int i = 0; i < favorites.Count; i++)
                {
                    SavedConnection server = favorites[i];
                    if (!owned.ContainsKey(server.sessionId))
                        newHost |= AddHost(server.sessionId, _history.Find(server), owned);
                }
                if (!Same(_lastFavorites, favorites) || !Same(_lastRecent, recent) ||
                    owned.Count != _owned.Count || newHost)
                {
                    _lastFavorites = favorites;
                    _lastRecent = recent;
                    _owned = owned;
                    Rebuild();
                }
                for (int i = 0; i < _selectButtons.Count; i++)
                    _selectButtons[i].SetEnabled(canSelect);
                RefreshStatuses(probe);
            }

            internal void ShowScreenshotExamples(bool canSelect)
            {
                if (_lastRecent == null)
                {
                    var workshop = new SavedConnection { sessionId = "preview-workshop", name = "Level Workshop", url = "ws://workshop.example:8080/" };
                    var review = new SavedConnection { sessionId = "preview-review", name = "Art Review", url = "ws://review.example:8080/" };
                    var lighting = new SavedConnection { sessionId = "preview-lighting", name = "Lighting Lab", url = "ws://lighting.example:8080/" };
                    _lastFavorites = new List<SavedConnection> { workshop, review };
                    _lastRecent = new List<SavedConnection> { workshop, lighting };
                    Rebuild();
                    _statuses[workshop.url].Info = new SavedConnectionProbe.ServerInfo { userCount = 4 };
                    _statuses[lighting.url].Info = new SavedConnectionProbe.ServerInfo { userCount = 2, passwordRequired = true };
                    for (int i = 0; i < _endpoints.Count; i++) _statuses[_endpoints[i]].Checked = true;
                    RefreshStatuses(false);
                }
                for (int i = 0; i < _selectButtons.Count; i++) _selectButtons[i].SetEnabled(canSelect);
            }

            private bool AddHost(string sessionId, HostedConnection host, Dictionary<string, HostedConnection> owned)
            {
                if (host == null) return false;
                owned[sessionId] = host;
                return !_owned.ContainsKey(sessionId);
            }

            private void Rebuild()
            {
                _favorites.Clear();
                _recent.Clear();
                _statusLabels.Clear();
                _selectButtons.Clear();
                var retained = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < _lastFavorites.Count; i++)
                {
                    SavedConnection server = _lastFavorites[i];
                    retained.Add(server.url);
                    AddRow(_favorites, server, true, true);
                }
                for (int i = 0; i < _lastRecent.Count; i++)
                {
                    SavedConnection server = _lastRecent[i];
                    AddRow(_recent, server, false, _lastFavorites.Exists(favorite => favorite.url == server.url));
                    retained.Add(server.url);
                }
                var previous = new List<string>(_statuses.Keys);
                for (int i = 0; i < previous.Count; i++)
                    if (!retained.Contains(previous[i])) _statuses.Remove(previous[i]);
                _endpoints = new List<string>(_statuses.Keys);
                if (_lastFavorites.Count == 0) AddNote(_favorites, "No favorites saved.");
                if (_lastRecent.Count == 0) AddNote(_recent, "Servers appear here after you join them.");
            }

            private void AddRow(VisualElement list, SavedConnection server, bool favoriteList, bool isFavorite)
            {
                var row = new VisualElement();
                row.AddToClassList("ct-saved-connection");
                list.Add(row);
                var name = new Label(server.name) { tooltip = server.name };
                name.AddToClassList("ct-saved-connection-name");
                row.Add(name);

                bool owned = _owned.TryGetValue(server.sessionId, out HostedConnection host);
                var status = new Label();
                status.AddToClassList("ct-saved-connection-status");
                row.Add(status);
                if (!_statuses.ContainsKey(server.url)) _statuses.Add(server.url, new Status());
                _statusLabels.Add((status, server, owned));

                var spacer = new VisualElement();
                spacer.AddToClassList("ct-saved-connection-spacer");
                row.Add(spacer);
                var actions = new VisualElement();
                actions.AddToClassList("ct-saved-connection-actions");
                row.Add(actions);
                if (owned)
                {
                    Button rehost = AddAction(actions, "Rehost", () => _servers.Rehost(host), true);
                    rehost.tooltip = "Start this session again with its saved settings.";
                    rehost.SetEnabled(_servers.SupportsHosting);
                }
                else
                {
                    Button join = AddAction(actions, "Join", () => _select(server.url), true);
                    join.tooltip = "Open the join form with this server's address.";
                    _selectButtons.Add(join);
                }
                if (!isFavorite)
                    AddAction(actions, "Favorite", () => Change(() => _store.SetFavorite(server))).tooltip = "Add to Favorites.";
                AddAction(actions, favoriteList ? "Unfavorite" : "Forget", () => Change(() => _store.Remove(server.url, favoriteList)));
            }

            private void RefreshStatuses(bool probe)
            {
                DateTime now = DateTime.UtcNow;
                int pending = 0;
                for (int i = 0; i < _endpoints.Count; i++)
                {
                    Status status = _statuses[_endpoints[i]];
                    if (status.Pending == null) continue;
                    if (!status.Pending.IsCompleted)
                    {
                        pending++;
                        continue;
                    }
                    status.Info = status.Pending.Status == TaskStatus.RanToCompletion ? status.Pending.Result : null;
                    status.Pending = null;
                    status.Checked = true;
                    status.NextCheck = now.AddSeconds(15);
                }
                if (probe && pending < 6)
                {
                    for (int i = 0; i < _endpoints.Count; i++)
                    {
                        string url = _endpoints[i];
                        Status status = _statuses[url];
                        if (status.Pending != null || status.NextCheck > now) continue;
                        status.Pending = SavedConnectionProbe.Check(url);
                        if (++pending == 6) break;
                    }
                }
                for (int i = 0; i < _statusLabels.Count; i++)
                {
                    var (label, server, owned) = _statusLabels[i];
                    Status status = _statuses[server.url];
                    bool online = status.Info != null && (!owned || status.Info.sessionId == server.sessionId);
                    if (online)
                    {
                        int? users = status.Info.userCount;
                        label.text = "● Online" + (users.HasValue ? " · " + users.Value + " connected" : "") +
                            (status.Info.passwordRequired == true ? " · Password required" : "");
                    }
                    else
                        label.text = status.Checked ? "● Offline" : probe ? "● Checking…" : "● Status unavailable";
                    label.tooltip = label.text;
                    label.EnableInClassList("ct-connection-online", online);
                    label.EnableInClassList("ct-connection-offline", status.Checked && !online);
                }
            }

            private void Change(Action change)
            {
                if (AdapterScreenshotPreview.Client != null) return;
                try
                {
                    change();
                    ShowError(null);
                    Refresh(_canSelect, false);
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    ShowError("Could not update the saved connection.");
                }
            }

            private void ShowError(string message)
            {
                _error.text = message;
                _error.style.display = message == null ? DisplayStyle.None : DisplayStyle.Flex;
            }

            private static Button AddAction(VisualElement row, string text, Action click, bool primary = false)
            {
                var button = new Button(click) { text = text };
                button.AddToClassList(primary ? "ct-primary" : "ct-secondary");
                row.Add(button);
                return button;
            }

            private static bool Same(List<SavedConnection> left, List<SavedConnection> right)
            {
                if (left == null || left.Count != right.Count) return false;
                for (int i = 0; i < left.Count; i++)
                    if (left[i].url != right[i].url || left[i].name != right[i].name || left[i].sessionId != right[i].sessionId ||
                        left[i].visitedAt != right[i].visitedAt) return false;
                return true;
            }
        }
    }
}
