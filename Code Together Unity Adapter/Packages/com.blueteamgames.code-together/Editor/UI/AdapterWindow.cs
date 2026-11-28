using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace BlueTeamGames.CodeTogether
{
    internal enum AdapterTab { User, Connection, Session, Chat, AI, Misc }

    internal sealed partial class DrawingSettingsWindow
    {
        private const int SwatchesPerRow = 5;
        private const long ProfileRefreshMilliseconds = 1000;
        internal const string StylePath = "Packages/com.blueteamgames.code-together/Editor/UI/AdapterWindow.uss";
        private static readonly string[] TabNames = { "User", "Connection", "Session", "Chat", "AI", "Misc" };
        private readonly Button[] _tabButtons = new Button[TabNames.Length];
        private readonly VisualElement[] _pages = new VisualElement[TabNames.Length];
        [SerializeField] private AdapterTab _activeTab = AdapterTab.Misc;
        [SerializeField] private string _favoriteColorName = ParticipantPalette.DefaultName;
        private System.Action _refreshUserProfile;
        private System.Action _commitDisplayName;
        private System.Action _refreshChatFooter;
        private static LocalCoordinatorClient _coordinator;
        internal static LocalCoordinatorClient ExistingCoordinator => AdapterScreenshotPreview.Client ?? _coordinator;
        internal static CoordinatorState ExistingCoordinatorState => ExistingCoordinator?.State;

        public void CreateGUI()
        {
            VisualElement root = rootVisualElement;
            root.Clear();
            root.AddToClassList("ct-window");

            StyleSheet style = AssetDatabase.LoadAssetAtPath<StyleSheet>(StylePath);
            if (style != null && !root.styleSheets.Contains(style))
                root.styleSheets.Add(style);

            VisualElement header = new VisualElement();
            header.AddToClassList("ct-header");
            Label title = new Label("Code Together");
            title.AddToClassList("ct-title");
            header.Add(title);

            VisualElement presence = new VisualElement { name = "participant-presence" };
            presence.AddToClassList("ct-presence");
            BuildPresence(presence, GetCoordinator());
            header.Add(presence);
            root.Add(header);

            VisualElement tabs = new VisualElement { name = "adapter-tabs" };
            tabs.AddToClassList("ct-tabs");
            root.Add(tabs);

            VisualElement main = new VisualElement { name = "adapter-pages" };
            main.AddToClassList("ct-main");
            root.Add(main);

            var pages = new VisualElement { name = "adapter-page-viewport" };
            pages.AddToClassList("ct-page-viewport");
            main.Add(pages);

            for (int i = 0; i < TabNames.Length; i++)
            {
                AdapterTab tab = (AdapterTab)i;
                string tabName = TabNames[i];
                Button button = new Button(() => SelectTab(tab)) { name = "tab-" + tabName, text = tabName };
                button.AddToClassList("ct-tab");
                button.tooltip = tabName;
                _tabButtons[i] = button;
                tabs.Add(button);

                ScrollView page = new ScrollView { name = "page-" + tabName };
                page.AddToClassList("ct-page");
                page.contentContainer.AddToClassList("ct-page-content");
                page.verticalScrollerVisibility = ScrollerVisibility.Auto;
                _pages[i] = page;
                pages.Add(page);
            }

            BuildUser(_pages[(int)AdapterTab.User]);
            ServerControls servers = BuildConnection(_pages[(int)AdapterTab.Connection]);
            BuildSession(_pages[(int)AdapterTab.Session], servers);
            BuildChat(_pages[(int)AdapterTab.Chat], main);
            BuildAI(_pages[(int)AdapterTab.AI]);
            BuildMisc(_pages[(int)AdapterTab.Misc]);
            SelectTab(_activeTab);
        }

        internal void SelectTab(AdapterTab tab)
        {
            if (tab == AdapterTab.Session && _tabButtons[(int)tab].style.display.value == DisplayStyle.None)
                tab = AdapterTab.Connection;
            if (_activeTab == AdapterTab.User && tab != AdapterTab.User)
                _commitDisplayName?.Invoke();
            _activeTab = tab;
            if (tab == AdapterTab.User)
                _refreshUserProfile?.Invoke();
            for (int i = 0; i < _pages.Length; i++)
            {
                bool active = i == (int)tab;
                _pages[i].style.display = active ? DisplayStyle.Flex : DisplayStyle.None;
                _tabButtons[i].EnableInClassList("ct-tab-selected", active);
            }
            _refreshChatFooter?.Invoke();
        }

        private void BuildUser(VisualElement page)
        {
            VisualElement card = AddCard(page, "Profile");
            bool screenshot = AdapterScreenshotPreview.Client != null;
            string ReadName() => screenshot ? "Alex" : LocalDisplayName.Load();
            string appliedName = ReadName();
            string observedName = appliedName;
            string pendingName = null;
            string sessionWithPublishedName = null;
            void PublishName()
            {
                LocalCoordinatorClient coordinator = GetCoordinator();
                CoordinatorState state = coordinator?.State;
                if (state?.app != "joined")
                {
                    sessionWithPublishedName = null;
                    return;
                }
                if (pendingName == null && sessionWithPublishedName == state.server?.sessionId) return;
                string target = pendingName ?? observedName;
                if (string.IsNullOrEmpty(target)) return;
                CoordinatorParticipant[] participants = coordinator.Participants;
                uint? ownId = coordinator.LocalUserId;
                if (!ownId.HasValue || participants == null) return;
                for (int i = 0; i < participants.Length; i++)
                {
                    CoordinatorParticipant participant = participants[i];
                    if (participant?.userId != ownId) continue;
                    if (participant.username == target)
                    {
                        pendingName = null;
                        sessionWithPublishedName = state.server?.sessionId;
                    }
                    else
                    {
                        coordinator.TryUpdateUsername(target);
                    }
                    break;
                }
            }
            TextField displayName = new TextField("Display Name")
            {
                name = "profile-display-name",
                tooltip = "Press Enter or leave the field to save and update your session name.",
                value = appliedName,
                isReadOnly = screenshot
            };
            card.Add(displayName);

            Label nameError = new Label("Enter a display name between 1 and 64 characters.");
            nameError.AddToClassList("ct-note");
            nameError.style.display = DisplayStyle.None;
            card.Add(nameError);
            bool editing = false;
            void CommitDisplayName()
            {
                if (!editing) return;
                editing = false;
                if (LocalDisplayName.TryNormalize(displayName.value, out string value) && value == appliedName)
                {
                    displayName.SetValueWithoutNotify(value);
                    nameError.style.display = DisplayStyle.None;
                    return;
                }
                bool saved = LocalDisplayName.TrySave(displayName.value, out string normalized);
                nameError.text = normalized != null ? "Could not save the shared display name." : "Enter a display name between 1 and 64 characters.";
                nameError.style.display = saved ? DisplayStyle.None : DisplayStyle.Flex;
                if (saved)
                {
                    appliedName = normalized;
                    observedName = pendingName = normalized;
                    displayName.SetValueWithoutNotify(normalized);
                    PublishName();
                }
            }
            _commitDisplayName = CommitDisplayName;
            displayName.RegisterValueChangedCallback(_ => editing = true);
            displayName.RegisterCallback<FocusOutEvent>(_ => CommitDisplayName());
            displayName.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter)
                    CommitDisplayName();
            }, TrickleDown.TrickleDown);
            System.Action refreshColor = BuildFavoriteColorPalette(card);
            card.Add(BuildSessionColorPicker());
            void RefreshProfile(string latestName)
            {
                if (displayName.focusController?.focusedElement is VisualElement focused && (focused == displayName || displayName.Contains(focused)))
                    return;

                if (latestName == appliedName)
                    return;

                appliedName = latestName;
                displayName.SetValueWithoutNotify(latestName);
                nameError.style.display = DisplayStyle.None;
            }

            _refreshUserProfile = () =>
            {
                refreshColor();
                RefreshProfile(ReadName());
            };
            page.schedule.Execute(() =>
            {
                string latestName = ReadName();
                if (latestName != observedName)
                {
                    observedName = latestName;
                    pendingName = string.IsNullOrEmpty(latestName) ? null : latestName;
                }
                PublishName();
                refreshColor();
                if (_activeTab == AdapterTab.User)
                    RefreshProfile(latestName);
            }).Every(ProfileRefreshMilliseconds);
            AddNote(card, "Your favorite color is used in the session when it’s available.");
        }

        private System.Action BuildFavoriteColorPalette(VisualElement card)
        {
            _favoriteColorName = LocalFavoriteColor.Load(_favoriteColorName);
            Label selection = new Label("Favorite Color: " + _favoriteColorName)
            {
                name = "favorite-color-selection"
            };
            selection.AddToClassList("ct-palette-label");
            card.Add(selection);
            Label colorError = new Label("Could not save the shared favorite color.");
            colorError.AddToClassList("ct-note");
            colorError.style.display = DisplayStyle.None;
            card.Add(colorError);

            VisualElement palette = new VisualElement { name = "favorite-color-palette" };
            palette.AddToClassList("ct-palette");
            card.Add(palette);
            Button selectedSwatch = null;
            void RequestFavorite(string hex)
            {
                if (ExistingCoordinatorState?.app != "joined") return;
                QueueSessionColor(hex, error =>
                {
                    colorError.text = error == null ? string.Empty : "Favorite saved. " + error;
                    colorError.style.display = error == null ? DisplayStyle.None : DisplayStyle.Flex;
                });
            }
            void ApplyColor(string name, Button swatch)
            {
                selectedSwatch?.RemoveFromClassList("ct-swatch-selected");
                selectedSwatch = swatch;
                swatch.AddToClassList("ct-swatch-selected");
                _favoriteColorName = name;
                selection.text = "Favorite Color: " + name;
            }

            VisualElement row = null;
            for (int i = 0; i < ParticipantPalette.Presets.Length; i++)
            {
                var preset = ParticipantPalette.Presets[i];
                if (i % SwatchesPerRow == 0)
                {
                    row = new VisualElement();
                    row.AddToClassList("ct-palette-row");
                    palette.Add(row);
                }

                Button swatch = new Button
                {
                    name = "favorite-color-" + preset.Name.Replace(' ', '-'),
                    tooltip = preset.Name
                };
                swatch.AddToClassList("ct-swatch");
                if (preset.Name == _favoriteColorName)
                {
                    swatch.AddToClassList("ct-swatch-selected");
                    selectedSwatch = swatch;
                }

                swatch.clicked += () =>
                {
                    bool saved = LocalFavoriteColor.TrySave(preset.Name);
                    colorError.text = "Could not save the shared favorite color.";
                    colorError.style.display = saved ? DisplayStyle.None : DisplayStyle.Flex;
                    if (!saved)
                        return;
                    if (preset.Name == _favoriteColorName) return;
                    ApplyColor(preset.Name, swatch);
                    RequestFavorite(ColorHex(preset.Color));
                };

                VisualElement fill = new VisualElement { pickingMode = PickingMode.Ignore };
                fill.AddToClassList("ct-swatch-fill");
                fill.style.backgroundColor = (Color)preset.Color;
                swatch.Add(fill);
                row.Add(swatch);
            }

            return () =>
            {
                string latestColor = LocalFavoriteColor.Load(_favoriteColorName);
                if (latestColor != _favoriteColorName && palette.Q<Button>("favorite-color-" + latestColor.Replace(' ', '-')) is Button swatch)
                {
                    ApplyColor(latestColor, swatch);
                    colorError.style.display = DisplayStyle.None;
                    for (int i = 0; i < ParticipantPalette.Presets.Length; i++)
                    {
                        if (ParticipantPalette.Presets[i].Name != latestColor) continue;
                        RequestFavorite(ColorHex(ParticipantPalette.Presets[i].Color));
                        break;
                    }
                }
                PublishSessionColor();
            };
        }

        internal static bool SessionColorIsAvailable(CoordinatorParticipant[] people, uint ownId, string color)
        {
            for (int i = 0; i < people.Length; i++)
            {
                CoordinatorParticipant person = people[i];
                if (person != null && person.userId != ownId && string.Equals(person.color, color, System.StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }

        internal static LocalCoordinatorClient GetCoordinator()
        {
            if (AdapterScreenshotPreview.Client != null) return AdapterScreenshotPreview.Client;
            if (Application.platform != RuntimePlatform.WindowsEditor)
                return null;
            if (_coordinator == null)
            {
                _coordinator = new LocalCoordinatorClient(LocalCoordinatorProtocol.FindProfileDirectory(), ReloadSessionKeeper.PendingChatHistory());
                AssemblyReloadEvents.beforeAssemblyReload += PrepareCoordinatorReload;
                EditorApplication.quitting += CloseCoordinator;
            }
            return _coordinator;
        }

        private static void CloseCoordinator()
        {
            _coordinator?.Dispose();
            _coordinator = null;
            AssemblyReloadEvents.beforeAssemblyReload -= PrepareCoordinatorReload;
            EditorApplication.quitting -= CloseCoordinator;
        }

        private static void PrepareCoordinatorReload()
        {
            ReloadSessionKeeper.BeginReload(_coordinator);
            CloseCoordinator();
        }

        private static ServerControls BuildConnection(VisualElement page)
        {
            LocalCoordinatorClient coordinator = GetCoordinator();
            VisualElement status = AddCard(page, "Local Session");
            Label sessionStatus = new Label { name = "connection-session-state" };
            sessionStatus.AddToClassList("ct-note");
            status.Add(sessionStatus);
            Label sessionError = new Label();
            sessionError.AddToClassList("ct-note");
            status.Add(sessionError);
            var localServers = new ServerControls(page, coordinator);
            Button joinCurrent = new Button(() =>
            {
                if (!localServers.OpenDownloadIfMissing())
                    coordinator?.Request("join", MakeJoinOptions(null, null));
            }) { text = "Join Current Session" };
            joinCurrent.AddToClassList("ct-primary");
            status.Add(joinCurrent);
            Button leave = new Button(() =>
            {
                string leaveError = localServers.LeaveSession();
                if (leaveError != null)
                    EditorUtility.DisplayDialog("Leave Session", leaveError, "OK");
            }) { text = "Leave Session" };
            leave.AddToClassList("ct-secondary");
            status.Add(leave);

            VisualElement join = AddCard(page, "Join by Address");
            var savedEndpoint = LocalJoinEndpoint.Load();
            TextField address = new TextField("Address") { isDelayed = true, value = savedEndpoint.Address, tooltip = "Server hostname or IP address" };
            IntegerField port = new IntegerField("Port") { isDelayed = true, value = savedEndpoint.Port, tooltip = "Server port" };
            join.Add(address);
            join.Add(port);
            string selectedUrl = null;

            Label endpointError = new Label();
            endpointError.AddToClassList("ct-note");
            endpointError.style.display = DisplayStyle.None;
            join.Add(endpointError);

            void SaveEndpoint()
            {
                selectedUrl = null;
                string error = LocalJoinEndpoint.Save(address.value, port.value);
                endpointError.text = error;
                endpointError.style.display = error == null ? DisplayStyle.None : DisplayStyle.Flex;
            }

            address.RegisterValueChangedCallback(_ => SaveEndpoint());
            port.RegisterValueChangedCallback(_ => SaveEndpoint());
            TextField password = new TextField("Password") { isPasswordField = true };
            join.Add(password);
            Button joinButton = new Button(() =>
            {
                if (localServers.OpenDownloadIfMissing())
                    return;
                string error = LocalJoinEndpoint.Validate(address.value, port.value, out string normalized);
                if (error != null)
                {
                    endpointError.text = error;
                    endpointError.style.display = DisplayStyle.Flex;
                    return;
                }
                string url = selectedUrl ?? new System.UriBuilder("ws", normalized, port.value).Uri.AbsoluteUri;
                coordinator?.Request("join", MakeJoinOptions(url, password.value));
            }) { name = "Join-Session", text = "Join Session" };
            joinButton.AddToClassList("ct-primary");
            join.Add(joinButton);

            localServers.BuildForms();

            var savedConnections = new SavedConnectionsControls(page, localServers, url =>
            {
                var endpoint = new System.Uri(url);
                selectedUrl = url;
                address.SetValueWithoutNotify(endpoint.Host);
                port.SetValueWithoutNotify(endpoint.Port);
                endpointError.text = url;
                endpointError.style.display = DisplayStyle.Flex;
                password.SetValueWithoutNotify(string.Empty);
                if (page is ScrollView scroll) scroll.ScrollTo(join);
                password.Focus();
            });
            localServers.BuildSetup();

            void RefreshSession()
            {
                CoordinatorState state = coordinator?.State;
                bool busy = coordinator?.Busy == true;
                bool idle = state == null || state.phase == "idle";
                bool active = state?.phase == "active";
                string serverName = state?.server?.name ?? state?.server?.url ?? "Session";
                if (state == null)
                    sessionStatus.text = coordinator == null ? "The local coordinator is supported on Windows."
                        : localServers.NeedsRuntime ? "No session connected" : "Waiting for the local coordinator.";
                else if (state.phase == "joining")
                    sessionStatus.text = "Joining session…";
                else if (state.phase == "leaving")
                    sessionStatus.text = "Leaving session…";
                else if (active)
                {
                    sessionStatus.text = state.app switch
                    {
                        "joined" => serverName + " · Connected in Unity",
                        "joining" => serverName + " · Joining from Unity…",
                        "reconnecting" => serverName + " · Reconnecting…",
                        _ => serverName + " · Unity has not joined"
                    };
                    if (state.app == "joined" && !string.IsNullOrEmpty(password.value))
                        password.SetValueWithoutNotify(string.Empty);
                }
                else
                    sessionStatus.text = "No session connected";

                string problem = coordinator?.Problem;
                sessionError.text = problem;
                sessionError.style.display = string.IsNullOrEmpty(problem) ? DisplayStyle.None : DisplayStyle.Flex;
                join.style.display = idle ? DisplayStyle.Flex : DisplayStyle.None;
                localServers.Refresh(state, busy);
                joinButton.SetEnabled(localServers.NeedsRuntime || (state?.phase == "idle" && !busy));
                joinCurrent.style.display = active && state.app == "idle" ? DisplayStyle.Flex : DisplayStyle.None;
                joinCurrent.SetEnabled(!busy);
                leave.style.display = active || state?.phase == "joining" ? DisplayStyle.Flex : DisplayStyle.None;
                leave.SetEnabled(!busy);
            }

            RefreshSession();
            void RefreshSavedConnections()
            {
                if (coordinator?.IsScreenshotPreview == true)
                {
                    savedConnections.ShowScreenshotExamples(coordinator.State?.phase == "idle");
                    return;
                }
                savedConnections.Refresh(coordinator != null && !coordinator.Busy &&
                    (coordinator.State?.phase == "idle" || coordinator.State == null && localServers.NeedsRuntime), !localServers.NeedsRuntime && coordinator != null);
            }
            if (coordinator?.IsScreenshotPreview == true) RefreshSavedConnections();
            else savedConnections.Refresh(false, false);
            page.schedule.Execute(() =>
            {
                if (page.style.display.value != DisplayStyle.None) RefreshSavedConnections();
            }).Every(1000);
            if (coordinator != null)
                page.schedule.Execute(RefreshSession).Every(250);
            return localServers;
        }

        internal static CoordinatorJoin MakeJoinOptions(string url, string password)
        {
            string displayName = LocalDisplayName.Load();
            string favorite = LocalFavoriteColor.Load(ParticipantPalette.DefaultName);
            string color = null;
            for (int i = 0; i < ParticipantPalette.Presets.Length; i++)
            {
                if (ParticipantPalette.Presets[i].Name != favorite)
                    continue;
                color = "#" + ColorUtility.ToHtmlStringRGB(ParticipantPalette.Presets[i].Color);
                break;
            }
            return new CoordinatorJoin
            {
                url = url,
                username = string.IsNullOrEmpty(displayName) ? null : displayName,
                color = color,
                password = string.IsNullOrEmpty(password) ? null : password
            };
        }

        private void BuildSession(VisualElement page, ServerControls servers)
        {
            LocalCoordinatorClient coordinator = GetCoordinator();
            VisualElement roster = AddCard(page, "Participants");
            roster.AddToClassList("ct-session-card");
            var rows = new VisualElement { name = "session-participants" };
            roster.Add(rows);

            var footer = new VisualElement { name = "session-footer" };
            footer.AddToClassList("ct-session-footer");
            roster.Add(footer);
            var sessionInfo = new Label { name = "session-info" };
            sessionInfo.AddToClassList("ct-session-info");
            footer.Add(sessionInfo);
            var actions = new VisualElement { name = "session-footer-actions" };
            actions.AddToClassList("ct-session-footer-actions");
            footer.Add(actions);
            var join = new Button(() => coordinator?.Request("join", MakeJoinOptions(null, null))) { text = "Join in Unity" };
            join.AddToClassList("ct-primary");
            actions.Add(join);
            var leave = new Button(() =>
            {
                string error = servers.LeaveSession();
                if (error != null) EditorUtility.DisplayDialog("Leave Session", error, "OK");
            }) { text = "Leave Session", name = "session-leave" };
            leave.AddToClassList("ct-secondary");
            leave.AddToClassList("ct-session-leave");
            actions.Add(leave);
            System.Func<CoordinatorState, string> refreshSettings = BuildSessionSettings(page, servers, coordinator);
            BuildSessionScene(page, coordinator);
            BuildSessionModeration(page, coordinator);

            CoordinatorParticipant[] displayed = null;
            string displayedApp = null;
            uint? displayedLocalUser = null;

            void Refresh()
            {
                CoordinatorState state = coordinator?.State;
                string currentName = refreshSettings(state);
                bool active = state?.phase == "active";
                bool restoring = ReloadSessionKeeper.IsResuming && state?.app != "joined";
                _tabButtons[(int)AdapterTab.Session].style.display = active || restoring ? DisplayStyle.Flex : DisplayStyle.None;
                if (!active && !restoring && _activeTab == AdapterTab.Session) SelectTab(AdapterTab.Connection);
                if (restoring)
                {
                    sessionInfo.text = "Reconnecting after script reload…";
                    join.style.display = DisplayStyle.None;
                    leave.SetEnabled(false);
                    return;
                }
                if (!active)
                {
                    if (displayedApp != null) rows.Clear();
                    displayed = null;
                    displayedApp = null;
                    displayedLocalUser = null;
                    return;
                }

                bool hosting = servers.IsHosting(state.server);
                string connection = state.app switch
                {
                    "joined" => hosting ? "Hosting on this computer" : "Unity is connected",
                    "joining" => "Unity is joining",
                    "reconnecting" => "Unity is reconnecting",
                    _ => hosting ? "Hosted on this computer · Unity can join" : "Another app is connected to this session"
                };
                sessionInfo.text = (currentName ?? "Current session") + " · " + connection;
                sessionInfo.tooltip = sessionInfo.text;
                join.style.display = state.app == "idle" ? DisplayStyle.Flex : DisplayStyle.None;
                join.SetEnabled(!coordinator.Busy);
                leave.SetEnabled(!coordinator.Busy);
                leave.text = hosting ? "End Hosted Session" : "Leave Session";
                CoordinatorParticipant[] participants = state.app == "joined" ? coordinator.Participants : null;
                uint? localUser = coordinator.LocalUserId;
                if (displayed == participants && displayedApp == state.app && displayedLocalUser == localUser) return;
                displayed = participants;
                displayedApp = state.app;
                displayedLocalUser = localUser;
                rows.Clear();
                if (participants == null || participants.Length == 0)
                {
                    AddNote(rows, state.app == "joined" ? "Waiting for participants." : "Join in Unity to view participants.");
                    return;
                }

                for (int i = 0; i < participants.Length; i++)
                {
                    if (participants[i] != null) AddParticipantRow(rows, participants[i], localUser);
                }
            }

            Refresh();
            if (coordinator != null)
                page.schedule.Execute(Refresh).Every(250);
        }

        private static void BuildSessionScene(VisualElement page, LocalCoordinatorClient coordinator)
        {
            VisualElement card = AddCard(page, "Scene");
            card.name = "session-scene";
            card.AddToClassList("ct-session-settings");
            var settings = new Foldout { name = "scene-sync-settings", text = "Sync Settings", value = true };
            settings.AddToClassList("ct-scene-section");
            card.Add(settings);
            var mode = new EnumField("Sync Mode", UnitySceneSync.Mode) { name = "scene-sync-mode" };
            var rate = new Slider("Sync Rate (seconds)", 1, 60) { name = "scene-sync-rate", value = UnitySceneSync.Seconds, showInputField = true };
            var sync = new Button(UnitySceneSync.SyncNow) { text = "Sync Scene", name = "scene-sync-now" };
            sync.AddToClassList("ct-primary");
            settings.Add(mode);
            settings.Add(rate);
            Toggle review = CreateSwitch("Review Scene Overrides", "scene-sync-review");
            review.SetValueWithoutNotify(UnitySceneSync.Review);
            review.EnableInClassList("ct-switch-on", review.value);
            review.RegisterValueChangedCallback(evt => UnitySceneSync.SetReview(evt.newValue));
            settings.Add(review);
            var actions = new VisualElement();
            actions.AddToClassList("ct-agent-actions");
            var push = new Button(UnitySceneSync.PushChanges) { text = "Push Changes", name = "scene-sync-push",
                tooltip = "Send your personally created objects to the scene authority to merge." };
            push.AddToClassList("ct-secondary");
            actions.Add(sync);
            actions.Add(push);
            settings.Add(actions);
            var reviewActions = new VisualElement();
            reviewActions.AddToClassList("ct-agent-actions");
            var apply = new Button(() => UnitySceneSync.ReviewPending(true)) { text = "Apply Update" };
            var dismiss = new Button(() => UnitySceneSync.ReviewPending(false)) { text = "Dismiss" };
            apply.AddToClassList("ct-primary");
            dismiss.AddToClassList("ct-secondary");
            reviewActions.Add(apply);
            reviewActions.Add(dismiss);
            card.Add(reviewActions);
            var status = new Label();
            status.AddToClassList("ct-note");
            card.Add(status);
            var activitySection = new Foldout { name = "scene-activity-section", text = "Scene Activity", value = true };
            activitySection.AddToClassList("ct-scene-section");
            activitySection.style.marginTop = 8;
            card.Add(activitySection);
            var activity = new VisualElement { name = "scene-activity" };
            activitySection.Add(activity);
            mode.RegisterValueChangedCallback(change => UnitySceneSync.SetMode((SceneSyncMode)change.newValue));
            rate.RegisterValueChangedCallback(change => UnitySceneSync.SetSeconds(change.newValue));
            CoordinatorParticipant[] displayed = null;
            int revision = -1;

            void Refresh()
            {
                bool joined = coordinator?.State?.app == "joined";
                bool supported = coordinator?.SupportsSceneSync == true;
                bool busy = UnitySceneSync.Busy;
                card.style.display = coordinator?.State?.phase == "active" ? DisplayStyle.Flex : DisplayStyle.None;
                mode.SetValueWithoutNotify(UnitySceneSync.Mode);
                mode.SetEnabled(!busy);
                review.SetValueWithoutNotify(UnitySceneSync.Review);
                review.EnableInClassList("ct-switch-on", review.value);
                rate.style.display = UnitySceneSync.Mode == SceneSyncMode.Active ? DisplayStyle.Flex : DisplayStyle.None;
                rate.SetEnabled(!busy);
                if (rate.focusController?.focusedElement is not VisualElement focused || (focused != rate && !rate.Contains(focused)))
                    rate.SetValueWithoutNotify(UnitySceneSync.Seconds);
                sync.SetEnabled(supported && UnitySceneSync.HasScene && !busy);
                push.style.display = UnitySceneSync.IsAuthority ? DisplayStyle.None : DisplayStyle.Flex;
                push.SetEnabled(supported && UnitySceneSync.HasScene && !busy);
                reviewActions.style.display = UnitySceneSync.PendingReview ? DisplayStyle.Flex : DisplayStyle.None;
                reviewActions.SetEnabled(!busy);
                status.text = !joined ? "Join in Unity to sync a scene." : !supported ? "Scene sync requires an updated Code Together host." :
                    !UnitySceneSync.HasScene ? "Open a saved scene to sync." : coordinator.IsScreenshotPreview ?
                        busy ? "Receiving scene update" : UnitySceneSync.PendingReview ? "Scene update ready for review." : "Scene is current." :
                        UnitySceneSync.Status;
                status.style.display = string.IsNullOrEmpty(status.text) ? DisplayStyle.None : DisplayStyle.Flex;
                CoordinatorParticipant[] participants = joined ? coordinator.Participants : null;
                if (displayed == participants && revision == UnitySceneSync.LocationRevision) return;
                displayed = participants;
                revision = UnitySceneSync.LocationRevision;
                activity.Clear();
                for (int i = 0; participants != null && i < participants.Length; i++)
                {
                    CoordinatorParticipant person = participants[i];
                    if (person == null || person.participantKind == "ai") continue;
                    var row = new VisualElement();
                    row.AddToClassList("ct-saved-connection");
                    row.AddToClassList("ct-scene-activity-row");
                    var details = new VisualElement();
                    details.AddToClassList("ct-scene-activity-details");
                    row.Add(details);
                    var username = new Label(person.username) { enableRichText = false, tooltip = person.username };
                    username.AddToClassList("ct-saved-connection-name");
                    details.Add(username);
                    var spacer = new VisualElement();
                    spacer.AddToClassList("ct-saved-connection-spacer");
                    details.Add(spacer);
                    bool authority = UnitySceneSync.IsAuthorityFor(person);
                    string sceneLabel = UnitySceneSync.SceneFor(person) + (authority ? " · Authority" : "");
                    var location = new Label(sceneLabel) { enableRichText = false, tooltip = sceneLabel };
                    location.AddToClassList("ct-saved-connection-status");
                    details.Add(location);
                    uint? unityClient = UnitySceneSync.ClientFor(person);
                    if (unityClient.HasValue && UnitySceneSync.CanAssign)
                    {
                        uint id = unityClient.Value;
                        var controls = new VisualElement();
                        controls.AddToClassList("ct-saved-connection-actions");
                        controls.AddToClassList("ct-scene-activity-actions");
                        if (!authority)
                        {
                            var assign = new Button(() => UnitySceneSync.ManageAuthority(id, false)) { text = "Make Authority" };
                            assign.AddToClassList("ct-secondary");
                            controls.Add(assign);
                        }
                        if (UnitySceneSync.IsHost && coordinator.Moderation == null && person.userId != coordinator.LocalUserId)
                        {
                            var admin = new Button(() => UnitySceneSync.ManageAuthority(id, true)) { text = UnitySceneSync.IsAdmin(id) ? "Remove Admin" : "Make Admin" };
                            admin.AddToClassList("ct-secondary");
                            controls.Add(admin);
                        }
                        if (controls.childCount != 0) row.Add(controls);
                    }
                    activity.Add(row);
                }
                if (activity.childCount == 0) AddNote(activity, "No developers in this session.");
            }
            Refresh();
            card.schedule.Execute(Refresh).Every(200);
        }

        private static System.Func<CoordinatorState, string> BuildSessionSettings(VisualElement page, ServerControls servers, LocalCoordinatorClient coordinator)
        {
            VisualElement card = AddCard(page, "Session Settings");
            card.name = "session-settings";
            card.AddToClassList("ct-session-settings");
            var name = new TextField("Session Name") { name = "session-settings-name", maxLength = 80, isReadOnly = true };
            card.Add(name);
            var maxUsers = new MaxPlayersControl("session-settings-max-users");
            maxUsers.style.display = DisplayStyle.None;
            card.Add(maxUsers);
            var publishedLimit = new TextField("Max Users") { name = "session-settings-published-limit", value = "Unavailable", isReadOnly = true };
            card.Add(publishedLimit);
            var access = new Label();
            access.AddToClassList("ct-note");
            card.Add(access);
            var changes = new VisualElement { name = "session-settings-host-controls" };
            changes.style.display = DisplayStyle.None;
            card.Add(changes);
            var password = new TextField("New Password") { name = "session-settings-password", isPasswordField = true, maxLength = 256 };
            changes.Add(password);
            Toggle removePassword = CreateSwitch("Remove Password", "session-settings-remove-password");
            changes.Add(removePassword);
            removePassword.RegisterValueChangedCallback(evt => password.SetEnabled(!evt.newValue));
            var status = new Label();
            status.AddToClassList("ct-note");
            status.style.display = DisplayStyle.None;
            card.Add(status);
            CoordinatorServer session = null;
            SavedConnectionProbe.ServerInfo latest = null;
            int? shownLimit = null;
            double nextProbe = 0;
            bool probing = false;
            bool saving = false;

            async System.Threading.Tasks.Task Probe(CoordinatorServer target)
            {
                probing = true;
                try
                {
                    SavedConnectionProbe.ServerInfo current = await SavedConnectionProbe.Check(target.url);
                    if (session?.sessionId == target.sessionId && current?.sessionId == target.sessionId && !saving)
                    {
                        if (latest == null || name.value == latest.name) name.SetValueWithoutNotify(current.name);
                        latest = current;
                    }
                }
                finally { probing = false; }
            }

            var save = new Button(async () =>
            {
                CoordinatorServer target = session;
                if (saving || !servers.CanEditSession(target)) return;
                string newPassword = removePassword.value ? string.Empty : string.IsNullOrEmpty(password.value) ? null : password.value;
                saving = true;
                string error = await servers.UpdateSession(target, name.value, maxUsers.Value, newPassword);
                saving = false;
                if (session?.sessionId != target.sessionId) return;
                status.text = error ?? "Session settings saved.";
                status.style.display = DisplayStyle.Flex;
                if (error != null) return;
                password.SetValueWithoutNotify(string.Empty);
                removePassword.value = false;
                latest = null;
                nextProbe = 0;
            }) { name = "session-settings-save", text = "Save Session Settings" };
            save.AddToClassList("ct-primary");
            changes.Add(save);

            return state =>
            {
                CoordinatorServer current = state?.phase == "active" ? state.server : null;
                if (session?.sessionId != current?.sessionId)
                {
                    latest = null;
                    nextProbe = 0;
                    name.SetValueWithoutNotify(current?.name ?? string.Empty);
                    shownLimit = null;
                    maxUsers.Value = ManagedServerCatalog.DefaultMaxPlayers;
                    password.SetValueWithoutNotify(string.Empty);
                    removePassword.value = false;
                    status.style.display = DisplayStyle.None;
                }
                session = current;
                card.style.display = session == null ? DisplayStyle.None : DisplayStyle.Flex;
                if (session == null) return null;

                bool editable = servers.CanEditSession(session);
                changes.style.display = editable ? DisplayStyle.Flex : DisplayStyle.None;
                name.isReadOnly = !editable || saving;
                int? limit = coordinator?.SessionMaxPlayers ?? latest?.maxUsers;
                if (limit < ManagedServerCatalog.MinPlayers) limit = null;
                if (limit != shownLimit)
                {
                    if (limit.HasValue && maxUsers.Value == (shownLimit ?? ManagedServerCatalog.DefaultMaxPlayers)) maxUsers.Value = limit.Value;
                    shownLimit = limit;
                }
                publishedLimit.SetValueWithoutNotify(limit?.ToString() ?? "Unavailable");
                maxUsers.style.display = editable ? DisplayStyle.Flex : DisplayStyle.None;
                publishedLimit.style.display = editable ? DisplayStyle.None : DisplayStyle.Flex;
                maxUsers.SetEnabled(!saving);
                changes.SetEnabled(!saving);
                save.SetEnabled(latest != null);
                access.text = latest == null ? "Checking access settings…" : latest.passwordRequired == true ? "Password required" : "Open to join";
                access.style.display = DisplayStyle.Flex;
                double now = EditorApplication.timeSinceStartup;
                if (coordinator?.IsScreenshotPreview == true)
                {
                    save.SetEnabled(editable);
                    access.text = "Open to join";
                }
                else if (!probing && !saving && now >= nextProbe && !string.IsNullOrEmpty(session.url))
                {
                    nextProbe = now + 2;
                    _ = Probe(session);
                }
                return latest?.name ?? session.name;
            };
        }

        private void AddParticipantRow(VisualElement list, CoordinatorParticipant participant, uint? localUser)
        {
            VisualElement row = participant.userId == localUser ? new Button() : new VisualElement();
            row.AddToClassList("ct-session-participant");
            if (row is Button localRow)
            {
                localRow.name = "session-local-participant";
                localRow.AddToClassList("ct-session-participant-local");
                localRow.tooltip = "Change your session color";
                localRow.clicked += () => UnityEditor.PopupWindow.Show(localRow.worldBound, new SessionColorPopup(this));
            }
            list.Add(row);
            var color = new VisualElement();
            color.AddToClassList("ct-session-color");
            if (!string.IsNullOrEmpty(participant.color) && ColorUtility.TryParseHtmlString(participant.color, out Color value))
                color.style.backgroundColor = value;
            row.Add(color);
            var identity = new VisualElement();
            identity.AddToClassList("ct-session-identity");
            row.Add(identity);
            string label = string.IsNullOrWhiteSpace(participant.username) ? "Participant" : participant.username;
            if (participant.userId == localUser) label += " (You)";
            if (participant.participantKind == "agent") label += " (Agent)";
            var name = new Label(label) { tooltip = label };
            name.AddToClassList("ct-session-text");
            name.AddToClassList("ct-session-person");
            identity.Add(name);
            string apps = FormatParticipantApps(participant.clients);
            var app = new Label(apps) { tooltip = apps };
            app.AddToClassList("ct-session-text");
            app.AddToClassList("ct-session-app");
            identity.Add(app);
            var activity = new Label(ParticipantActivityLabel(participant.activity));
            activity.AddToClassList("ct-session-activity");
            row.Add(activity);
        }

        private static string ParticipantActivityLabel(string activity) => activity switch
            {
                "ide" => "In IDE",
                "engine" => "In Engine",
                "chat" or "chatting" => "Chatting",
                "gamestyle" or "game-style" => "In Game-Style",
                "away" => "Away",
                "idle" => "Idle",
                _ => "Activity unknown"
            };

        internal static string FormatParticipantApps(CoordinatorParticipantApp[] clients)
        {
            if (clients == null || clients.Length == 0) return "No apps reported";
            var apps = new System.Collections.Generic.List<string>();
            for (int i = 0; i < clients.Length; i++)
            {
                string owner = clients[i]?.ownerApp;
                if (string.IsNullOrEmpty(owner)) continue;
                string app = owner switch
                {
                    "unity" => "Unity",
                    "unreal" => "Unreal",
                    "godot" => "Godot",
                    "vscode" or "vs-code" => "VS Code",
                    "visualstudio" or "visual-studio" => "Visual Studio",
                    "rider" => "Rider",
                    "gamestyle" or "game-style" => "Game-Style",
                    "cli" => "CLI",
                    _ => owner
                };
                if (!apps.Contains(app)) apps.Add(app);
            }
            return apps.Count == 0 ? "No apps reported" : string.Join(" · ", apps);
        }

        private void BuildChat(VisualElement page, VisualElement main)
        {
            LocalCoordinatorClient coordinator = GetCoordinator();
            VisualElement card = AddCard(page, "Chat");
            VisualElement chat = CreateChatPanel(coordinator);
            card.Add(chat);
            Foldout footer = AddCard(main, "Chat");
            footer.name = "chat-at-bottom-panel";
            footer.AddToClassList("ct-chat-footer");
            var showFooterTabs = BuildChatRequestTabs(footer, CreateChatPanel(coordinator), CreateAiRequestPanel());

            VisualElement displayOptions = new VisualElement();
            displayOptions.AddToClassList("ct-display-options");
            Toggle scene = CreateSwitch("Show Chat in Scene View", "chat-in-scene");
            Toggle bottom = CreateSwitch("Show Chat at Bottom of Tabs", "chat-at-bottom");
            displayOptions.Add(scene);
            displayOptions.Add(bottom);
            displayOptions.Add(CreateComposerSizeSetting("Chat Input Lines", false));
            displayOptions.Add(CreateComposerSizeSetting("AI Request Lines", true));
            card.Add(displayOptions);

            var settingError = new Label();
            settingError.AddToClassList("ct-note");
            settingError.style.display = DisplayStyle.None;
            card.Add(settingError);
            var preferences = SharedConnectionPreferences.Current;
            bool chatAtBottom = preferences.Read(SharedConnectionPreferences.ChatAtBottom) == "true";
            bool aiAtBottom = false;
            double nextPreferenceRead = 0;
            void Refresh()
            {
                double now = EditorApplication.timeSinceStartup;
                if (now >= nextPreferenceRead)
                {
                    nextPreferenceRead = now + 1;
                    chatAtBottom = preferences.Read(SharedConnectionPreferences.ChatAtBottom) == "true";
                    aiAtBottom = preferences.Read(SharedConnectionPreferences.AiAtBottom) == "true";
                }
                bool active = coordinator?.State?.phase == "active";
                bool footerRequest = aiAtBottom && _activeTab != AdapterTab.AI && AiRequestAvailable;
                bool combinedOnChatTab = _activeTab == AdapterTab.Chat && active && chatAtBottom && footerRequest;
                chat.style.display = active && !combinedOnChatTab ? DisplayStyle.Flex : DisplayStyle.None;
                bool footerChat = (ShowChatFooter(active, chatAtBottom, _activeTab) && (_activeTab != AdapterTab.AI || !AiRequestAvailable)) || combinedOnChatTab;
                footer.style.display = footerChat || footerRequest ? DisplayStyle.Flex : DisplayStyle.None;
                footer.text = footerChat ? (footerRequest ? "Chat & AI Request" : "Chat") : "AI Request";
                showFooterTabs(footerChat, footerRequest);
                bool enabled = SceneViewChatOverlay.Enabled;
                scene.SetValueWithoutNotify(enabled);
                scene.EnableInClassList("ct-switch-on", enabled);
                bottom.SetValueWithoutNotify(chatAtBottom);
                bottom.EnableInClassList("ct-switch-on", chatAtBottom);
            }

            void ShowSettingResult(bool saved, string error)
            {
                settingError.text = saved ? string.Empty : error;
                settingError.style.display = saved ? DisplayStyle.None : DisplayStyle.Flex;
                Refresh();
            }
            scene.RegisterValueChangedCallback(change =>
            {
                bool saved = SceneViewChatOverlay.SetEnabled(change.newValue);
                ShowSettingResult(saved, "Could not save the Scene view chat setting.");
            });
            bottom.RegisterValueChangedCallback(change =>
            {
                bool saved = preferences.Write(SharedConnectionPreferences.ChatAtBottom, change.newValue ? "true" : "false");
                if (saved) chatAtBottom = change.newValue;
                ShowSettingResult(saved, "Could not save the chat footer setting.");
            });
            _refreshChatFooter = Refresh;
            Refresh();
            footer.schedule.Execute(Refresh).Every(250);
        }

        internal static bool ShowChatFooter(bool active, bool enabled, AdapterTab tab) => active && enabled && tab != AdapterTab.Chat;

        internal static VisualElement CreateChatPanel(LocalCoordinatorClient coordinator)
        {
            var panel = new VisualElement();
            panel.AddToClassList("ct-chat-panel");
            var log = new ScrollView { name = "chat-log" };
            log.AddToClassList("ct-chat-log");
            panel.Add(log);
            var status = new Label();
            status.AddToClassList("ct-note");
            panel.Add(status);
            var compose = new TextField
            {
                name = "chat-message",
                multiline = true,
                maxLength = SessionChatLine.MaxLength,
                tooltip = "Enter to send. Shift+Enter for a new line."
            };
            BindComposer(compose, false);
            panel.Add(compose);
            void Send()
            {
                if (coordinator == null || !SessionChatLine.IsValid(compose.value)) return;
                string input = compose.value.Trim();
                if (coordinator.IsScreenshotPreview)
                {
                    if (coordinator.LocalUserId.HasValue) coordinator.AddLocalChat(input);
                    compose.SetValueWithoutNotify(string.Empty);
                    return;
                }
                if (input.StartsWith("/", System.StringComparison.Ordinal))
                {
                    SessionChatCommands.Execute(coordinator, input, url => MakeJoinOptions(url, null));
                    compose.SetValueWithoutNotify(string.Empty);
                }
                else if (coordinator.TrySendChat(input))
                    compose.SetValueWithoutNotify(string.Empty);
            }
            var button = new Button(Send) { text = "Send", name = "chat-send" };
            button.AddToClassList("ct-primary");
            panel.Add(button);
            compose.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.shiftKey || (evt.keyCode != KeyCode.Return && evt.keyCode != KeyCode.KeypadEnter)) return;
                Send();
                evt.StopImmediatePropagation();
            }, TrickleDown.TrickleDown);
            SessionChatLine[] rendered = null;
            void Refresh()
            {
                CoordinatorState state = coordinator?.State;
                bool active = state?.phase == "active";
                if (!active) compose.SetValueWithoutNotify(string.Empty);
                bool joined = active && state.app == "joined";
                compose.SetEnabled(joined || active && state.app == "idle");
                bool isCommand = compose.value?.TrimStart().StartsWith("/", System.StringComparison.Ordinal) == true;
                button.SetEnabled(active && (isCommand || joined && !coordinator.Busy) && SessionChatLine.IsValid(compose.value));
                SessionChatLine[] messages = active ? coordinator.ChatLog : System.Array.Empty<SessionChatLine>();
                string problem = active ? coordinator.Problem : null;
                status.text = problem ?? (joined ? (messages.Length == 0 ? "No messages yet." : string.Empty)
                    : state?.app == "reconnecting" ? "Unity is reconnecting." : "Join in Unity from the Session tab to chat.");
                status.style.display = string.IsNullOrEmpty(status.text) ? DisplayStyle.None : DisplayStyle.Flex;
                if (rendered == messages) return;
                if (rendered != null && rendered.Length == messages.Length)
                {
                    int matching = 0;
                    while (matching < messages.Length && rendered[matching].UserId == messages[matching].UserId &&
                        ReferenceEquals(rendered[matching].Text, messages[matching].Text) && rendered[matching].AiNickname == messages[matching].AiNickname)
                        matching++;
                    if (matching == messages.Length)
                    {
                        for (int i = 0; i < messages.Length; i++)
                        {
                            if (rendered[i] != messages[i] && log[i].Q<Label>("chat-author") is Label author)
                                SetChatAuthor(author, messages[i]);
                        }
                        rendered = messages;
                        return;
                    }
                }
                bool followLatest = log.verticalScroller.value >= log.verticalScroller.highValue - 4f ||
                    (messages.Length > 0 && (messages[messages.Length - 1].UserId == 0 ||
                    messages[messages.Length - 1].UserId == coordinator?.LocalUserId));
                rendered = messages;
                log.Clear();
                for (int i = 0; i < messages.Length; i++) AddChatLine(log, messages[i]);
                if (followLatest && log.childCount > 0)
                {
                    VisualElement last = log[log.childCount - 1];
                    log.schedule.Execute(() =>
                    {
                        if (last.parent != null) log.ScrollTo(last);
                    });
                }
            }

            compose.RegisterValueChangedCallback(_ => Refresh());
            Refresh();
            if (coordinator != null) panel.schedule.Execute(Refresh).Every(200);
            return panel;
        }

        private static void AddChatLine(VisualElement log, SessionChatLine message)
        {
            var row = new VisualElement();
            row.AddToClassList("ct-chat-line");
            log.Add(row);
            var author = new Label { name = "chat-author", enableRichText = false };
            author.AddToClassList("ct-chat-author");
            SetChatAuthor(author, message);
            row.Add(author);
            var text = new Label(message.Text) { enableRichText = false, selection = { isSelectable = true } };
            text.AddToClassList("ct-chat-body");
            row.Add(text);
        }

        private static void SetChatAuthor(Label author, SessionChatLine message)
        {
            author.text = message.AiNickname != null ? message.AiNickname + " (AI · Local)" : message.Name ?? ("Participant " + message.UserId);
            if (message.UserId == 0)
                author.style.color = Color.white;
            else if (!string.IsNullOrEmpty(message.Color) && ColorUtility.TryParseHtmlString(message.Color, out Color color))
                author.style.color = Color.Lerp(color, Color.white, 0.5f);
            else
                author.style.color = StyleKeyword.Null;
        }

        private void BuildMisc(VisualElement page)
        {
            Foldout card = AddCard(page, "Drawing");
            var drawingSettings = new IMGUIContainer(DrawDrawingSettings) { name = "drawing-settings" };
            card.Add(drawingSettings);
            static (GuidePlane, bool, float, float, float, int, float, float, bool) CurrentDrawingSettings() =>
                (Plane, FollowSurfaces, Height, Snap, Width, HeightMask, MinSegment, Smoothing, PencilSnap);
            var previous = CurrentDrawingSettings();
            drawingSettings.schedule.Execute(() =>
            {
                if (_activeTab != AdapterTab.Misc || !card.value) return;
                var current = CurrentDrawingSettings();
                if (current.Equals(previous)) return;
                previous = current;
                drawingSettings.MarkDirtyRepaint();
            }).Every(1000);

            VisualElement ping = AddCard(page, "Context Ping");
            ScenePingOverlay.BuildSettings(ping, CreateSwitch("Reduced Motion", "ping-reduced-motion"));

            SceneViewPresence.BuildSettings(AddCard(page, "Scene Presence"), CreateSwitch("Use Live Scene Presence", "scene-presence-enabled"));

            VisualElement audio = AddCard(page, "Audio");
            AdapterAudio.BuildSettings(audio);
        }

        private static Toggle CreateSwitch(string label, string name)
        {
            Toggle toggle = new Toggle(label) { name = name };
            toggle.AddToClassList("ct-switch");
            toggle.RegisterValueChangedCallback(change => toggle.EnableInClassList("ct-switch-on", change.newValue));
            return toggle;
        }

        private static Foldout AddCard(VisualElement page, string title)
        {
            var card = new Foldout { text = title, value = true };
            card.AddToClassList("ct-card");
            page.Add(card);
            return card;
        }

        private static void AddNote(VisualElement card, string text)
        {
            Label label = new Label(text);
            label.AddToClassList("ct-note");
            card.Add(label);
        }

        private static void AddUnavailableAction(VisualElement card, string text, bool primary)
        {
            Button button = new Button { name = text.Replace(' ', '-'), text = text };
            button.AddToClassList(primary ? "ct-primary" : "ct-secondary");
            button.SetEnabled(false);
            card.Add(button);
        }
    }
}
