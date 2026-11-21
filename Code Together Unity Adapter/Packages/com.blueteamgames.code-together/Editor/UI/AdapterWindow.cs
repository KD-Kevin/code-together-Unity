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
        private const string StylePath = "Packages/com.blueteamgames.code-together/Editor/UI/AdapterWindow.uss";
        private static readonly string[] TabNames = { "User", "Connection", "Session", "Chat", "AI", "Misc" };
        private readonly Button[] _tabButtons = new Button[TabNames.Length];
        private readonly VisualElement[] _pages = new VisualElement[TabNames.Length];
        [SerializeField] private AdapterTab _activeTab = AdapterTab.Misc;
        [SerializeField] private string _favoriteColorName = ParticipantPalette.DefaultName;
        private System.Action _refreshUserProfile;
        private static LocalCoordinatorClient _coordinator;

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
            presence.Add(new Label("No session connected"));
            header.Add(presence);
            root.Add(header);

            VisualElement tabs = new VisualElement { name = "adapter-tabs" };
            tabs.AddToClassList("ct-tabs");
            root.Add(tabs);

            VisualElement main = new VisualElement { name = "adapter-pages" };
            main.AddToClassList("ct-main");
            root.Add(main);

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
                page.verticalScrollerVisibility = ScrollerVisibility.Auto;
                _pages[i] = page;
                main.Add(page);
            }

            BuildUser(_pages[(int)AdapterTab.User]);
            BuildConnection(_pages[(int)AdapterTab.Connection]);
            BuildSession(_pages[(int)AdapterTab.Session]);
            BuildChat(_pages[(int)AdapterTab.Chat]);
            BuildAI(_pages[(int)AdapterTab.AI]);
            BuildMisc(_pages[(int)AdapterTab.Misc]);
            SelectTab(_activeTab);
        }

        internal void SelectTab(AdapterTab tab)
        {
            _activeTab = tab;
            if (tab == AdapterTab.User)
                _refreshUserProfile?.Invoke();
            for (int i = 0; i < _pages.Length; i++)
            {
                bool active = i == (int)tab;
                _pages[i].style.display = active ? DisplayStyle.Flex : DisplayStyle.None;
                _tabButtons[i].EnableInClassList("ct-tab-selected", active);
            }
        }

        private void BuildUser(VisualElement page)
        {
            VisualElement card = AddCard(page, "Profile");
            string appliedName = LocalDisplayName.Load();
            TextField displayName = new TextField("Display Name")
            {
                name = "profile-display-name",
                tooltip = "Press Enter or leave the field to save locally.",
                isDelayed = true,
                value = appliedName
            };
            card.Add(displayName);

            Label nameError = new Label("Enter a display name between 1 and 64 characters.");
            nameError.AddToClassList("ct-note");
            nameError.style.display = DisplayStyle.None;
            card.Add(nameError);
            displayName.RegisterValueChangedCallback(change =>
            {
                if (LocalDisplayName.TryNormalize(change.newValue, out string value) && value == change.previousValue)
                {
                    displayName.SetValueWithoutNotify(value);
                    nameError.style.display = DisplayStyle.None;
                    return;
                }
                bool saved = LocalDisplayName.TrySave(change.newValue, out string normalized);
                nameError.text = normalized != null ? "Could not save the shared display name." : "Enter a display name between 1 and 64 characters.";
                nameError.style.display = saved ? DisplayStyle.None : DisplayStyle.Flex;
                if (saved)
                {
                    appliedName = normalized;
                    displayName.SetValueWithoutNotify(normalized);
                }
            });
            System.Action refreshColor = BuildFavoriteColorPalette(card);
            void RefreshProfile()
            {
                refreshColor();
                if (displayName.focusController?.focusedElement is VisualElement focused && (focused == displayName || displayName.Contains(focused)))
                    return;

                string latestName = LocalDisplayName.Load();
                if (latestName == appliedName)
                    return;

                appliedName = latestName;
                displayName.SetValueWithoutNotify(latestName);
                nameError.style.display = DisplayStyle.None;
            }

            _refreshUserProfile = RefreshProfile;
            card.schedule.Execute(() =>
            {
                if (_activeTab == AdapterTab.User)
                    RefreshProfile();
            }).Every(ProfileRefreshMilliseconds);
            AddNote(card, "Your favorite color is requested when you join.");
            AddUnavailableAction(card, "Choose Session Color", false);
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
                    colorError.style.display = saved ? DisplayStyle.None : DisplayStyle.Flex;
                    if (!saved)
                        return;
                    ApplyColor(preset.Name, swatch);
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
                }
            };
        }

        private static LocalCoordinatorClient GetCoordinator()
        {
            if (Application.platform != RuntimePlatform.WindowsEditor)
                return null;
            if (_coordinator == null)
            {
                _coordinator = new LocalCoordinatorClient(LocalCoordinatorProtocol.FindProfileDirectory());
                AssemblyReloadEvents.beforeAssemblyReload += CloseCoordinator;
                EditorApplication.quitting += CloseCoordinator;
            }
            return _coordinator;
        }

        private static void CloseCoordinator()
        {
            _coordinator?.Dispose();
            _coordinator = null;
            AssemblyReloadEvents.beforeAssemblyReload -= CloseCoordinator;
            EditorApplication.quitting -= CloseCoordinator;
        }

        private static void BuildConnection(VisualElement page)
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
            Button leave = new Button(() => coordinator?.Request("leave")) { text = "Leave Session" };
            leave.AddToClassList("ct-secondary");
            status.Add(leave);

            VisualElement join = AddCard(page, "Join by Address");
            var savedEndpoint = LocalJoinEndpoint.Load();
            TextField address = new TextField("Address") { isDelayed = true, value = savedEndpoint.Address, tooltip = "Server hostname or IP address" };
            IntegerField port = new IntegerField("Port") { isDelayed = true, value = savedEndpoint.Port, tooltip = "Server port" };
            join.Add(address);
            join.Add(port);

            Label endpointError = new Label();
            endpointError.AddToClassList("ct-note");
            endpointError.style.display = DisplayStyle.None;
            join.Add(endpointError);

            void SaveEndpoint()
            {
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
                string url = new System.UriBuilder("ws", normalized, port.value).Uri.AbsoluteUri;
                coordinator?.Request("join", MakeJoinOptions(url, password.value));
            }) { name = "Join-Session", text = "Join Session" };
            joinButton.AddToClassList("ct-primary");
            join.Add(joinButton);

            localServers.BuildForms();

            AddNote(AddCard(page, "Favorites"), "No favorites saved.");
            AddNote(AddCard(page, "Recent Connections"), "No recent connections.");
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
            if (coordinator != null)
                page.schedule.Execute(RefreshSession).Every(250);
        }

        private static CoordinatorJoin MakeJoinOptions(string url, string password)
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

        private static void BuildSession(VisualElement page)
        {
            VisualElement card = AddCard(page, "Session");
            AddNote(card, "Join a session to see participants and their current apps.");
        }

        private static void BuildChat(VisualElement page)
        {
            VisualElement card = AddCard(page, "Chat");
            AddNote(card, "Join a session to chat across connected IDEs and engines.");
            TextField compose = new TextField { multiline = true, tooltip = "Message" };
            compose.AddToClassList("ct-compose");
            compose.SetEnabled(false);
            card.Add(compose);
            AddUnavailableAction(card, "Send", true);
            VisualElement displayOptions = new VisualElement();
            displayOptions.AddToClassList("ct-display-options");
            displayOptions.Add(CreateSwitch("Show Chat in Scene View", "chat-in-scene"));
            displayOptions.Add(CreateSwitch("Show Chat at Bottom of Tabs", "chat-at-bottom"));
            card.Add(displayOptions);
        }

        private static void BuildAI(VisualElement page)
        {
            VisualElement agent = AddCard(page, "AI Agent");
            AddNote(agent, "No AI agent connected.");
            agent.Add(new DropdownField("Provider", new System.Collections.Generic.List<string> { "ChatGPT", "Claude", "Gemini", "Grok" }, 0)
            {
                name = "ai-provider"
            });
            AddUnavailableAction(agent, "Connect AI", true);
            agent.Add(new TextField("Nickname"));
            agent.Add(new DropdownField("Mode", new System.Collections.Generic.List<string> { "Off", "On Request", "Selective", "Active" }, 0));

            VisualElement context = AddCard(page, "Scene Context");
            AddNote(context, "No guide attached.");
            TextField request = new TextField { multiline = true, tooltip = "AI request" };
            request.AddToClassList("ct-compose");
            context.Add(request);
            AddUnavailableAction(context, "Send", true);

            VisualElement objects = AddCard(page, "Preferred Objects");
            AddNote(objects, "No preferred objects added.");
            AddUnavailableAction(objects, "Add Objects", false);
        }

        private void BuildMisc(VisualElement page)
        {
            VisualElement card = AddCard(page, "Drawing");
            card.Add(new IMGUIContainer(DrawDrawingSettings) { name = "drawing-settings" });

            VisualElement ping = AddCard(page, "Context Ping");
            ping.Add(new FloatField("Duration (s)") { value = 5f });
            ping.Add(new FloatField("Size") { value = 1f });
            ping.Add(CreateSwitch("Reduced Motion", "ping-reduced-motion"));
            ping.SetEnabled(false);

            VisualElement audio = AddCard(page, "Audio");
            audio.Add(new Slider("Ping Sound", 0f, 1f) { value = 0.7f });
            audio.Add(new Slider("Presence Sound", 0f, 1f) { value = 0.7f });
            audio.SetEnabled(false);
        }

        private static Toggle CreateSwitch(string label, string name)
        {
            Toggle toggle = new Toggle(label) { name = name };
            toggle.AddToClassList("ct-switch");
            toggle.RegisterValueChangedCallback(change => toggle.EnableInClassList("ct-switch-on", change.newValue));
            return toggle;
        }

        private static VisualElement AddCard(VisualElement page, string title)
        {
            VisualElement card = new VisualElement();
            card.AddToClassList("ct-card");
            Label heading = new Label(title);
            heading.AddToClassList("ct-card-title");
            card.Add(heading);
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
