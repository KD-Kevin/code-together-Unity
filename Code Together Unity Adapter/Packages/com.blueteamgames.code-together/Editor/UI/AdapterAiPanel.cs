using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace BlueTeamGames.CodeTogether
{
    internal sealed partial class DrawingSettingsWindow
    {
        private const string AiProfilesKey = "code-together.ai.agents";
        private const string AgentOff = "off";
        private const string AgentOnRequest = "on-request";

        private const string AiModelsKey = "code-together.ai.models";
        private const int MaxAgentBudget = 100000000;

        private static bool CanCapAgentOutput(string provider) => provider == "ChatGPT" || provider == "Claude";

        private static IntegerField AgentBudgetField(string label, int value) =>
            new(label) { value = value, isDelayed = true, tooltip = "0 means unlimited. Budgets reset at midnight UTC." };


        private sealed class AgentModeField : ToolbarMenu
        {
            internal string Mode { get; private set; }
            internal string ModeLabel => Mode == AgentOff ? "Off" : "On Request";

            internal AgentModeField(string mode)
            {
                SetMode(mode);
                AddToClassList("ct-agent-mode");
                menu.AppendAction("Off", _ => SetMode(AgentOff));
                menu.AppendAction("On Request", _ => SetMode(AgentOnRequest));
                menu.AppendAction("Selective (planned)", _ => {}, DropdownMenuAction.Status.Disabled);
                menu.AppendAction("Active (planned)", _ => {}, DropdownMenuAction.Status.Disabled);
            }

            internal void SetMode(string mode)
            {
                Mode = mode == AgentOff ? AgentOff : AgentOnRequest;
                text = ModeLabel;
            }

            internal VisualElement WithLabel()
            {
                var row = new VisualElement();
                row.AddToClassList("unity-base-field");
                row.AddToClassList("ct-agent-mode-field");
                var label = new Label("Mode");
                label.AddToClassList("unity-base-field__label");
                row.Add(label);
                row.Add(this);
                return row;
            }
        }

        [DataContract]
        private sealed class AiModel
        {
            [DataMember] internal string provider, id, label;
        }

        [DataContract]
        private sealed class AiProfile
        {
            [DataMember] internal string model;
            [DataMember] internal string nickname;
            [DataMember(EmitDefaultValue = false)] internal string identity;
            [DataMember(EmitDefaultValue = false)] internal string mode;
            [DataMember(EmitDefaultValue = false)] internal string modelId;
            [DataMember(EmitDefaultValue = false)] internal int dailyRequests, dailyOutputTokens;
            [DataMember(EmitDefaultValue = false)] internal bool allowEdits;
            [DataMember(EmitDefaultValue = false)] internal string endpoint;
            [DataMember(EmitDefaultValue = false)] internal string keyEnvironment;
        }

        internal static string AgentProfilesJson() => LocalCoordinatorProtocol.Write(ReadAiProfiles(LocalAiChat.Preferences.ReadJson(AiProfilesKey)));

        private static void BuildAI(VisualElement page)
        {
            bool screenshot = AdapterScreenshotPreview.Client != null;
            var screenshotAgent = screenshot ? new LocalAiChat.Agent("Codex", "Cody", null, () => AiRequestAvailable) : null;
            var screenshotWorkspace = screenshot ? new AgentWorkspaceInfo
            {
                id = "screenshot", name = "Demo Workspace", agents = Array.Empty<WorkspaceAgent>(), canConfigureProviders = true,
                applications = new[] { new WorkspaceApplication { id = "unity", label = "Unity", active = true } }
            } : null;
            SharedConnectionPreferences preferences = LocalAiChat.Preferences;
            VisualElement context = AddCard(page, "AI Request");
            LocalCoordinatorClient coordinator = GetCoordinator();
            var showContextTabs = BuildChatRequestTabs(context, CreateChatPanel(coordinator), CreateAiRequestPanel(), true);
            VisualElement workspaceCard = AddCard(page, "AI Workspace");
            VisualElement card = AddCard(page, "AI Agents");
            var provider = new DropdownField("Provider", new List<string> { "ChatGPT", "Codex", "Claude", "Claude Code", "Gemini", "Grok", "Ollama", "Compatible API", "Custom" }, 0)
                { name = "ai-provider" };
            var nickname = new TextField("Nickname") { name = "ai-nickname", maxLength = 64 };
            List<AiModel> models = ReadAiModels(preferences);
            var modelId = new DropdownField("Model") { name = "ai-model-id" };
            BindModelPicker(modelId, provider.value, "gpt-4.1-mini");
            var allowEdits = new Toggle("Allow Codex to edit this project") { tooltip = "Codex can write within the project when answering requests." };
            var endpoint = new TextField("Endpoint") { tooltip = "Full chat completions URL for your provider." };
            var keyEnvironment = new TextField("Key variable") { tooltip = "Optional environment variable with the CODE_TOGETHER_AGENT_KEY_ prefix." };
            endpoint.style.display = keyEnvironment.style.display = DisplayStyle.None;
            var library = new Foldout { text = "Model Library", value = false, name = "ai-model-library" };
            var libraryProvider = new DropdownField("Provider", provider.choices.FindAll(item => item != "Custom"), 0);
            var libraryId = new TextField("Model ID") { maxLength = 64 };
            var libraryLabel = new TextField("Display Name") { maxLength = 64, tooltip = "Optional name to show in model dropdowns." };
            var modelFeedback = new Label { enableRichText = false };
            modelFeedback.AddToClassList("ct-note");
            var loadModels = new Button { text = "Load OpenAI Models", name = "ai-load-models" };
            loadModels.AddToClassList("ct-secondary");
            libraryProvider.RegisterValueChangedCallback(evt =>
                loadModels.style.display = evt.newValue == "ChatGPT" ? DisplayStyle.Flex : DisplayStyle.None);

            void BindModelPicker(DropdownField picker, string type, string selected)
            {
                picker.userData = type;
                picker.AddToClassList("ct-agent-model");
                picker.formatSelectedValueCallback = DisplayModel;
                picker.formatListItemCallback = DisplayModel;
                var choices = new List<string> { "" };
                if (type == "Codex" || type == "Claude Code") choices.Add("Default");
                if (type == "ChatGPT") choices.Add("gpt-4.1-mini");
                for (int i = 0; i < models.Count; i++)
                {
                    AiModel model = models[i];
                    if (model.provider == type && !choices.Contains(model.id)) choices.Add(model.id);
                }
                if (!string.IsNullOrEmpty(selected) && !choices.Contains(selected)) choices.Add(selected);
                picker.choices = choices;
                picker.SetValueWithoutNotify(selected ?? "");
                picker.SetEnabled(type != "Custom");

                string DisplayModel(string id)
                {
                    if (string.IsNullOrEmpty(id)) return "Choose a model";
                    AiModel saved = models.Find(item => item.provider == type && item.id == id);
                    if (!string.IsNullOrEmpty(saved?.label)) return saved.label;
                    return id == "Default" ? "Provider Default" : id;
                }
            }

            bool SaveModels(List<AiModel> updated)
            {
                if (!preferences.WriteJson(AiModelsKey, LocalCoordinatorProtocol.Write(updated.ToArray())))
                {
                    modelFeedback.text = "Could not save the model library.";
                    return false;
                }
                models = updated;
                card.Query<DropdownField>(className: "ct-agent-model").ForEach(picker => BindModelPicker(picker, (string)picker.userData, picker.value));
                return true;
            }

            var addModel = new Button(() =>
            {
                if (!LocalAiChat.TryName(libraryId.value, out string id))
                {
                    modelFeedback.text = "Enter a valid model ID.";
                    return;
                }
                string type = libraryProvider.value;
                var updated = ReadAiModels(preferences);
                int index = updated.FindIndex(item => item.provider == type && item.id == id);
                var entry = new AiModel { provider = type, id = id, label = libraryLabel.value?.Trim() };
                if (index < 0) updated.Add(entry);
                else updated[index] = entry;
                if (!SaveModels(updated)) return;
                libraryId.value = "";
                libraryLabel.value = "";
                modelFeedback.text = id + " is available in " + type + " model dropdowns.";
            }) { text = "Add Model" };
            addModel.AddToClassList("ct-secondary");
            loadModels.clicked += async () =>
            {
                loadModels.SetEnabled(false);
                modelFeedback.text = "Loading models from your OpenAI account.";
                try
                {
                    string[] ids = await AgentWorkspaceConnector.OpenAiModels();
                    var updated = ReadAiModels(preferences);
                    var known = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < updated.Count; i++)
                        if (updated[i].provider == "ChatGPT") known.Add(updated[i].id);
                    int added = 0;
                    for (int i = 0; i < ids.Length; i++)
                    {
                        if (!LocalAiChat.TryName(ids[i], out string id) || !known.Add(id)) continue;
                        updated.Add(new AiModel { provider = "ChatGPT", id = id });
                        added++;
                    }
                    if (added == 0 || SaveModels(updated)) modelFeedback.text = added + " new OpenAI models added.";
                }
                catch (InvalidOperationException error) { modelFeedback.text = error.Message; }
                catch (Exception) { modelFeedback.text = "Could not reach the connector to load models."; }
                finally { loadModels.SetEnabled(true); }
            };
            library.Add(libraryProvider);
            library.Add(libraryId);
            library.Add(libraryLabel);
            library.Add(addModel);
            library.Add(loadModels);
            library.Add(modelFeedback);
            allowEdits.style.display = DisplayStyle.None;
            var dailyRequests = AgentBudgetField("Requests per Day", 0);
            var dailyOutput = AgentBudgetField("Output Tokens per Day", 0);
            provider.RegisterValueChangedCallback(evt =>
            {
                BindModelPicker(modelId, evt.newValue, evt.newValue == "ChatGPT" ? "gpt-4.1-mini" :
                    evt.newValue == "Codex" || evt.newValue == "Claude Code" ? "Default" : "");
                if (evt.newValue != "Custom") libraryProvider.value = evt.newValue;
                dailyRequests.style.display = evt.newValue == "Custom" ? DisplayStyle.None : DisplayStyle.Flex;
                dailyOutput.style.display = CanCapAgentOutput(evt.newValue) ? DisplayStyle.Flex : DisplayStyle.None;
                allowEdits.value = false;
                allowEdits.style.display = evt.newValue == "Codex" ? DisplayStyle.Flex : DisplayStyle.None;
                endpoint.style.display = keyEnvironment.style.display = evt.newValue == "Compatible API" ? DisplayStyle.Flex : DisplayStyle.None;
            });
            var editor = new Foldout { text = "Add Agent", value = false };
            editor.Add(provider);
            editor.Add(nickname);
            editor.Add(modelId);
            editor.Add(endpoint);
            editor.Add(keyEnvironment);
            editor.Add(allowEdits);
            var defaultMode = new AgentModeField(AgentOnRequest);
            editor.Add(defaultMode.WithLabel());
            editor.Add(dailyRequests);
            editor.Add(dailyOutput);

            var feedback = new Label { name = "ai-setup-feedback", enableRichText = false };
            feedback.AddToClassList("ct-note");
            feedback.style.whiteSpace = WhiteSpace.Normal;
            var list = new VisualElement { name = "ai-agent-list" };
            string LocateConnector()
            {
                string cli = AgentWorkspaceConnector.FindCliPath();
                if (cli == null) cli = EditorUtility.OpenFilePanel("Locate Code Together CLI", "", "mjs");
                return cli;
            }
            async Task StartWorkspace()
            {
                string cli = LocateConnector();
                if (!string.IsNullOrEmpty(cli)) await AgentWorkspaceConnector.StartLocal(cli);
            }
            bool setupBusy = false;
            var setupFeedback = new Label { enableRichText = false };
            setupFeedback.AddToClassList("ct-note");
            setupFeedback.style.whiteSpace = WhiteSpace.Normal;
            async Task<CodexVerification> CheckCodex(string cli)
            {
                CodexVerification verification = await AgentWorkspaceConnector.VerifyCodex(cli);
                if (verification.status == "missing")
                {
                    int action = EditorUtility.DisplayDialogComplex("Find Codex", verification.message, "Locate Codex", "Close", "Install Guide");
                    if (action == 2) Application.OpenURL("https://developers.openai.com/codex/cli");
                    if (action == 0)
                    {
                        string executable = EditorUtility.OpenFilePanel("Select the native Codex executable", "", Application.platform == RuntimePlatform.WindowsEditor ? "exe" : "");
                        if (!string.IsNullOrEmpty(executable))
                        {
                            AgentWorkspaceConnector.SaveCodexPath(executable);
                            verification = await AgentWorkspaceConnector.VerifyCodex(cli);
                        }
                    }
                }
                if (verification.status == "sign-in" && EditorUtility.DisplayDialog("Sign in to Codex",
                    "Complete ChatGPT sign-in in your browser. Unity will continue setup when you return.", "Sign In", "Close"))
                {
                    setupFeedback.text = "Waiting for Codex sign-in in your browser…";
                    string error = await AgentWorkspaceConnector.SignInToCodex(verification.executable);
                    if (error != null)
                    {
                        setupFeedback.text = error;
                        return verification;
                    }
                    verification = await AgentWorkspaceConnector.VerifyCodex(cli);
                }
                setupFeedback.text = verification.message;
                return verification;
            }

            async Task SyncProfiles()
            {
                string cli = LocateConnector();
                if (string.IsNullOrEmpty(cli))
                {
                    feedback.text = "Locate the CLI and select Sync Agents to apply the saved settings.";
                    return;
                }
                await AgentWorkspaceConnector.StartLocal(cli);
                feedback.text = AgentWorkspaceConnector.Status ?? "";
            }

            async Task RunSetup(AiProfile requested)
            {
                if (setupBusy || AgentWorkspaceConnector.Busy) return;
                setupBusy = true;
                try
                {
                    string cli = LocateConnector();
                    if (string.IsNullOrEmpty(cli)) return;
                    if (requested.model == "Codex")
                    {
                        setupFeedback.text = "Checking Codex for this project…";
                        if ((await CheckCodex(cli)).status != "ready") return;
                    }
                    if (AgentWorkspaceConnector.Current != null && !AgentWorkspaceConnector.Automatic)
                    {
                        if (!EditorUtility.DisplayDialog("Switch AI Workspace", "Switch this editor to its local project workspace?", "Switch", "Cancel")) return;
                        AgentWorkspaceConnector.Detach();
                    }

                    await AgentWorkspaceConnector.StartLocal(cli);
                    if (AgentWorkspaceConnector.Status != null)
                    {
                        setupFeedback.text = AgentWorkspaceConnector.Status;
                        return;
                    }
                    if (LocalAiChat.Find(requested.nickname, null) == null || !preferences.Write(LocalAiChat.SelectionPreferenceKey, requested.nickname))
                        throw new InvalidOperationException("The workspace started, but the agent could not be selected.");
                    setupFeedback.text = LocalAiChat.Find(requested.nickname, null)?.IsReady == true
                        ? requested.nickname + " is primary. Enter a request in AI Request."
                        : requested.nickname + " is primary. Check its credentials or runtime before sending.";
                }
                catch (Exception error) { setupFeedback.text = error.Message; }
                finally { setupBusy = false; }
            }
            bool startAfterSave = false;
            Button saveAgent = null;
            var setup = new Button(() =>
            {
                startAfterSave = true;
                defaultMode.SetMode(AgentOnRequest);
                provider.value = "Codex";
                modelId.value = "Default";
                allowEdits.value = false;
                nickname.value = "";
                editor.text = "AI Setup · Choose Provider and Model";
                editor.value = true;
                saveAgent.text = "Save and Start";
                provider.Focus();
            }) { text = "AI Setup", name = "ai-automatic-setup" };
            setup.AddToClassList("ct-primary");
            var workSetup = new Button(() =>
            {
                string model = string.IsNullOrWhiteSpace(modelId.value) ? "undecided" : modelId.value.Trim();
                string connectionSetup = "";
                if (provider.value == "Compatible API")
                {
                    if (ValidAgentEndpoint(endpoint.value) && Uri.TryCreate(endpoint.value, UriKind.Absolute, out Uri url))
                        connectionSetup += ". Endpoint: " + url.GetLeftPart(UriPartial.Path);
                    string variable = keyEnvironment.value?.Trim();
                    if (!string.IsNullOrEmpty(variable) && System.Text.RegularExpressions.Regex.IsMatch(variable, "^CODE_TOGETHER_AGENT_KEY_[A-Z0-9_]+$"))
                        connectionSetup += ". Key variable: " + variable;
                }
                GUIUtility.systemCopyBuffer = "Set up Code Together AI for my project at " + System.IO.Directory.GetParent(Application.dataPath).FullName +
                    ". Before making changes, ask which editor or IDE adapters I want to connect and whether I want a chat assistant, a coding agent, or both. " +
                    "Offer API chat and local chat options, plus coding CLI options. For each one, ask for the provider, model ID or provider default, " +
                    "nickname, default behavior (Off or On Request), and applicable project file permissions. " +
                    "Ask about the endpoint and credential method if the provider needs them. Keep credentials out of chat. " +
                    "My current selections are suggestions only. Provider: " + provider.value + ". Model: " + model + ". Nickname: " +
                    (string.IsNullOrWhiteSpace(nickname.value) ? provider.value : nickname.value.Trim()) +
                    ". Default behavior: " + defaultMode.ModeLabel + ". Project file edits: " + (provider.value == "Codex" && allowEdits.value ? "allowed" : "disabled") +
                    connectionSetup + ". Verify the local setup without sending a model request, and tell me what still needs sign-in or a click in the selected app.";
                setupFeedback.text = "Setup request copied. Paste it into ChatGPT Work with this project open.";
            }) { text = "Copy Setup Request for Work", name = "ai-work-setup-request" };
            workSetup.AddToClassList("ct-secondary");
            var start = new Button(async () => await StartWorkspace()) { text = "Start Local Workspace", name = "ai-start-connector" };
            start.AddToClassList("ct-primary");
            var join = new Button(() => AgentWorkspaceDialog.Open(false)) { text = "Join Existing Workspace", name = "ai-attach-workspace" };
            join.AddToClassList("ct-secondary");
            var keys = new Button(() => AgentWorkspaceDialog.Open(true)) { text = "Provider API Keys", name = "ai-provider-keys" };
            keys.AddToClassList("ct-secondary");
            var signInStatus = new Label { enableRichText = false };
            signInStatus.AddToClassList("ct-note");
            signInStatus.style.whiteSpace = WhiteSpace.Normal;
            var signIn = new Button(async () =>
            {
                try
                {
                    string cli = LocateConnector();
                    if (!string.IsNullOrEmpty(cli)) await CheckCodex(cli);
                }
                catch (Exception error) { signInStatus.text = error.Message; }
            }) { text = "Check Codex Sign-in", name = "ai-codex-login" };
            signIn.AddToClassList("ct-secondary");
            var disconnect = new Button(AgentWorkspaceConnector.Detach) { text = "Disconnect", name = "ai-disconnect-workspace" };
            disconnect.AddToClassList("ct-secondary");
            var attachedApps = new Label { name = "ai-attached-apps", enableRichText = false };
            attachedApps.AddToClassList("ct-note");
            attachedApps.style.whiteSpace = WhiteSpace.Normal;
            workspaceCard.Add(attachedApps);
            workspaceCard.Add(setup);
            workspaceCard.Add(workSetup);
            workspaceCard.Add(setupFeedback);
            var manual = new Foldout { text = "Manual Setup", value = false, name = "ai-manual-setup" };
            manual.Add(start);
            manual.Add(join);
            manual.Add(keys);
            manual.Add(signIn);
            manual.Add(signInStatus);
            manual.Add(disconnect);
            workspaceCard.Add(manual);

            AddAiDisplayOptions(workspaceCard, preferences);

            string displayedProfiles = null, displayedSelection = null, displayedConnection = null;
            LocalAiChat.Agent[] displayedAgents = null;
            var openAgentSettings = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void RefreshAgents()
            {
                AdapterScreenshotPreview.Agent screenshotState = AdapterScreenshotPreview.AgentState;
                bool exampleAgent = screenshot && screenshotState != AdapterScreenshotPreview.Agent.Setup;
                string raw = screenshot ? null : preferences.ReadJson(AiProfilesKey);
                string selected = screenshot ? (exampleAgent ? screenshotAgent.Nickname : null) : preferences.Read(LocalAiChat.SelectionPreferenceKey);
                LocalAiChat.Agent[] connected = screenshot ? Array.Empty<LocalAiChat.Agent>() : LocalAiChat.Snapshot();
                LocalAiChat.Agent active = screenshot ? (exampleAgent ? screenshotAgent : null) : LocalAiChat.Find("AI", selected);
                bool requestReady = active?.IsReady == true;
                bool showChat = coordinator?.State?.phase == "active" && preferences.Read(SharedConnectionPreferences.ChatAtBottom) == "true";
                context.style.display = requestReady ? DisplayStyle.Flex : DisplayStyle.None;
                showContextTabs(showChat, requestReady);
                AgentWorkspaceInfo workspace = screenshot ? (exampleAgent ? screenshotWorkspace : null) : AgentWorkspaceConnector.Current;
                string statusText = screenshot ? null : AgentWorkspaceConnector.Status;
                bool automatic = screenshot || AgentWorkspaceConnector.Automatic;
                if (workspace != null)
                {
                    statusText = workspace.name + " · Attached Apps\n" + string.Join(", ", Array.ConvertAll(
                        workspace.applications ?? Array.Empty<WorkspaceApplication>(), app => app.label + (app.active ? " (online)" : " (offline)")));
                    if (!screenshot && AgentWorkspaceConnector.Status != null) statusText += "\n" + AgentWorkspaceConnector.Status;
                    else if (automatic && !workspace.canConfigureProviders)
                        statusText += "\nRestart the local connector to enable provider key setup in Unity.";
                }
                attachedApps.text = statusText ?? "Choose where your AI conversations will live.";
                setup.SetEnabled(!setupBusy && !AgentWorkspaceConnector.Busy);
                start.text = automatic ? "Sync Agents" : "Start Local Workspace";
                start.SetEnabled(!AgentWorkspaceConnector.Busy && (workspace == null || AgentWorkspaceConnector.Automatic));
                start.style.display = workspace == null || automatic ? DisplayStyle.Flex : DisplayStyle.None;
                join.style.display = workspace == null ? DisplayStyle.Flex : DisplayStyle.None;
                join.SetEnabled(!AgentWorkspaceConnector.Busy);
                keys.style.display = workspace?.canConfigureProviders == true ? DisplayStyle.Flex : DisplayStyle.None;
                disconnect.style.display = workspace != null ? DisplayStyle.Flex : DisplayStyle.None;
                disconnect.SetEnabled(!AgentWorkspaceConnector.Busy);
                string connection = workspace == null ? "" : workspace.id + "/" + automatic + "/" +
                    workspace.canConfigureProviders + "/" + string.Join(",", workspace.configuredProviders ?? Array.Empty<string>()) + "/" +
                    string.Join(",", Array.ConvertAll(workspace.agents, item => item.id + ":" + item.mode + ":" + item.ready)) + "/" +
                    string.Join(",", Array.ConvertAll(connected, item => item.IsReady ? "ready" : "unavailable"));
                if (screenshot) connection += "/" + screenshotState;
                if (raw == displayedProfiles && selected == displayedSelection && connection == displayedConnection && SameAgents(connected, displayedAgents)) return;
                displayedProfiles = raw;
                displayedSelection = selected;
                displayedConnection = connection;
                displayedAgents = connected;
                list.Clear();

                AiProfile[] profiles = ReadAiProfiles(raw);
                if (exampleAgent)
                {
                    string mode = screenshotState == AdapterScreenshotPreview.Agent.Off ? AgentOff : AgentOnRequest;
                    AddAgentRow("Codex", screenshotAgent.Nickname, screenshotAgent, new AiProfile
                    {
                        identity = "screenshot", model = "Codex", nickname = screenshotAgent.Nickname,
                        modelId = "Default", mode = mode, dailyRequests = 20
                    });
                    MakeScreenshotButtonsInert(list);
                }
                for (int i = 0; i < profiles.Length; i++)
                {
                    AiProfile profile = profiles[i];
                    LocalAiChat.Agent handler = LocalAiChat.Find(profile.nickname, null);
                    AddAgentRow(profile.model, profile.nickname, handler, profile);
                }
                for (int i = 0; i < connected.Length; i++)
                {
                    LocalAiChat.Agent handler = connected[i];
                    if (Array.Exists(profiles, item => LocalAiChat.SameName(item.nickname, handler.Nickname))) continue;
                    AddAgentRow(handler.Model, handler.Nickname, handler, null);
                }
                if (list.childCount == 0) AddNote(list, "No AI agents added.");

                void AddAgentRow(string model, string name, LocalAiChat.Agent handler, AiProfile profile)
                {
                    if (handler != null && handler.Model != "Custom") model = handler.Model;
                    bool current = string.IsNullOrEmpty(selected) ? handler != null && handler == active : LocalAiChat.SameName(selected, name);
                    bool needsModel = profile != null && profile.model != "Custom" && string.IsNullOrWhiteSpace(profile.modelId) && handler == null;
                    string keyProvider = model == "Claude Code" ? "Claude" : model;
                    bool needsKey = (keyProvider == "ChatGPT" || keyProvider == "Claude" || keyProvider == "Gemini" || keyProvider == "Grok") &&
                        handler != null && workspace?.canConfigureProviders == true &&
                        Array.Exists(workspace.agents, item => LocalAiChat.SameName(item.nickname, name) && item.provider == model) &&
                        !Array.Exists(workspace.configuredProviders ?? Array.Empty<string>(), item => item == keyProvider);
                    WorkspaceAgent remote = Array.Find(workspace?.agents ?? Array.Empty<WorkspaceAgent>(), item => LocalAiChat.SameName(item.nickname, name));
                    bool isOff = (automatic ? profile?.mode ?? remote?.mode : remote?.mode ?? profile?.mode) == AgentOff;
                    string status = isOff ? "Off" : needsKey ? "API key needed" : handler != null ? (handler.IsReady ? "Connected" :
                        model == "Claude Code" ? "Native Claude Code CLI needed" : model == "Ollama" ? "Start Ollama and check the model" : "Setup needed") : needsModel ? "Model ID needed" :
                        workspace == null ? "Start or join a workspace" : profile?.model == "Custom" || !automatic ? "Agent must be added in this workspace" : "Sync agents to connect";
                    var agentCard = new VisualElement();
                    agentCard.AddToClassList("ct-agent-card");
                    var row = new VisualElement();
                    row.AddToClassList("ct-agent-row");
                    list.Add(agentCard);
                    agentCard.Add(row);
                    void MakePrimary()
                    {
                        feedback.text = preferences.Write(LocalAiChat.SelectionPreferenceKey, name) ? "" : "Could not save the primary agent.";
                        RefreshAgents();
                    }

                    var select = new Button(MakePrimary)
                    {
                        text = name + " · " + model + " · " + status + (current ? " · Primary" : ""),
                        tooltip = "Use this agent for /AI and Send. Use /\"" + name + "\" in chat to address it directly."
                    };
                    select.AddToClassList(current ? "ct-primary" : "ct-secondary");
                    select.AddToClassList("ct-agent-summary");
                    row.Add(select);
                    if (!current)
                    {
                        var primary = new Button(MakePrimary) { text = "Make Primary", name = "ai-make-primary" };
                        primary.AddToClassList("ct-secondary");
                        row.Add(primary);
                    }
                    bool canEdit = profile != null && profile.model != "Custom" && (workspace == null || automatic);
                    if (canEdit && !needsModel)
                    {
                        var run = new Button(async () =>
                        {
                            if (AgentWorkspaceConnector.Busy || setupBusy) return;
                            if (handler == null && !isOff) { await RunSetup(profile); return; }
                            if (!SaveAgentSettings(profile, name, profile.modelId, isOff ? AgentOnRequest : AgentOff,
                                profile.allowEdits, profile.endpoint, profile.keyEnvironment, profile.dailyRequests, profile.dailyOutputTokens, out AiProfile updated)) return;
                            if (automatic) await SyncProfiles();
                            else if (isOff) await RunSetup(updated);
                            RefreshAgents();
                        }) { text = isOff || handler == null ? "Start" : "Stop" };
                        run.AddToClassList("ct-secondary");
                        row.Add(run);
                    }
                    if (needsKey && !isOff)
                    {
                        var repair = new Button(() => AgentWorkspaceDialog.Open(true, keyProvider)) { text = "Add Key" };
                        repair.AddToClassList("ct-secondary");
                        row.Add(repair);
                    }
                    if (!canEdit) return;

                    string settingsKey = profile.identity ?? name;
                    var settings = new Foldout { text = "Settings", value = openAgentSettings.Contains(settingsKey), name = "ai-agent-settings" };
                    settings.AddToClassList("ct-agent-settings");
                    settings.RegisterValueChangedCallback(evt =>
                    {
                        if (evt.target != settings) return;
                        if (evt.newValue) openAgentSettings.Add(settingsKey);
                        else openAgentSettings.Remove(settingsKey);
                    });
                    var agentNickname = new TextField("Nickname") { value = name, maxLength = 64 };
                    var agentModel = new DropdownField("Model");
                    BindModelPicker(agentModel, profile.model, profile.modelId);
                    var agentMode = new AgentModeField(profile.mode);
                    var agentEdits = new Toggle("Allow Codex to edit this project") { value = profile.allowEdits };
                    var agentEndpoint = new TextField("Endpoint") { value = profile.endpoint ?? "" };
                    var agentKey = new TextField("Key variable") { value = profile.keyEnvironment ?? "" };
                    settings.Add(agentNickname);
                    settings.Add(agentModel);
                    settings.Add(agentMode.WithLabel());
                    var agentRequests = AgentBudgetField("Requests per Day", profile.dailyRequests);
                    var agentOutput = AgentBudgetField("Output Tokens per Day", profile.dailyOutputTokens);
                    settings.Add(agentRequests);
                    if (CanCapAgentOutput(profile.model)) settings.Add(agentOutput);
                    if (profile.model == "Codex") settings.Add(agentEdits);
                    if (profile.model == "Compatible API")
                    {
                        settings.Add(agentEndpoint);
                        settings.Add(agentKey);
                    }
                    var apply = new Button(async () =>
                    {
                        if (AgentWorkspaceConnector.Busy || setupBusy ||
                            !SaveAgentSettings(profile, agentNickname.value, agentModel.value, agentMode.Mode,
                                agentEdits.value, agentEndpoint.value, agentKey.value, agentRequests.value, agentOutput.value, out _)) return;
                        if (automatic) await SyncProfiles();
                        RefreshAgents();
                    }) { text = "Save Settings" };
                    var actions = new VisualElement();
                    actions.AddToClassList("ct-agent-actions");
                    apply.AddToClassList("ct-primary");
                    actions.Add(apply);
                    var copyModelChange = new Button(() =>
                    {
                        string sceneContext = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "../Library/CodeTogether/scene-context.json"));
                        GUIUtility.systemCopyBuffer = "Change the model for this specific Code Together agent. Ask me which " + profile.model +
                            " model ID or provider default to use before changing anything. Agent nickname: " + profile.nickname +
                            ". Current model: " + (profile.modelId ?? "unset") + ". Agent identity: " + (profile.identity ?? profile.nickname) +
                            ". In the shared Code Together CLI, run agent set-model with that identity and the chosen model, passing --context with this snapshot path: " +
                            sceneContext + ". Keep the agent's provider, mode, permissions, and history. Verify the change without sending a model request.";
                        feedback.text = "Model change request copied for " + name + ".";
                    }) { text = "Copy Model Change Request" };
                    copyModelChange.AddToClassList("ct-secondary");
                    actions.Add(copyModelChange);
                    var remove = new Button(async () =>
                    {
                        if (AgentWorkspaceConnector.Busy || setupBusy) return;
                        var saved = new List<AiProfile>(ReadAiProfiles(preferences.ReadJson(AiProfilesKey)));
                        saved.RemoveAll(item => LocalAiChat.SameName(item.nickname, name));
                        if (!preferences.WriteJson(AiProfilesKey, LocalCoordinatorProtocol.Write(saved.ToArray())))
                        {
                            feedback.text = "Could not save the agent list.";
                            return;
                        }
                        if (LocalAiChat.SameName(preferences.Read(LocalAiChat.SelectionPreferenceKey), name))
                            preferences.Write(LocalAiChat.SelectionPreferenceKey, "");
                        openAgentSettings.Remove(settingsKey);
                        if (automatic) await SyncProfiles();
                        RefreshAgents();
                    }) { text = "Remove Agent" };
                    remove.AddToClassList("ct-secondary");
                    actions.Add(remove);
                    settings.Add(actions);
                    agentCard.Add(settings);
                }
            }

            bool SaveAgentSettings(AiProfile previous, string nicknameValue, string modelValue, string mode, bool edits, string url, string key,
                int requestBudget, int outputBudget, out AiProfile profile)
            {
                profile = null;
                string type = previous?.model ?? provider.value;
                if (requestBudget < 0 || requestBudget > MaxAgentBudget || (CanCapAgentOutput(type) && (outputBudget < 0 || outputBudget > MaxAgentBudget)))
                {
                    feedback.text = "Enter a budget from 0 to 100,000,000.";
                    return false;
                }
                if (!LocalAiChat.TryAgentName(string.IsNullOrWhiteSpace(nicknameValue) && previous == null ? type : nicknameValue, out string name))
                {
                    feedback.text = "Use a nickname other than AI, without quotes or line breaks.";
                    return false;
                }
                var profiles = new List<AiProfile>(ReadAiProfiles(preferences.ReadJson(AiProfilesKey)));
                int index = previous == null ? -1 : profiles.FindIndex(item => LocalAiChat.SameName(item.nickname, previous.nickname));
                if (previous != null && index < 0)
                {
                    feedback.text = "This agent was removed. Refresh the agent list.";
                    return false;
                }
                if (!LocalAiChat.SameName(previous?.nickname, name) &&
                    (profiles.Exists(item => LocalAiChat.SameName(item.nickname, name)) || LocalAiChat.Find(name, null) != null))
                {
                    feedback.text = "That nickname is already in use.";
                    return false;
                }
                if (type != "Custom" && !LocalAiChat.TryName(modelValue, out _))
                {
                    feedback.text = "Enter a model ID without quotes or line breaks.";
                    return false;
                }
                if (type == "Compatible API" && !ValidAgentEndpoint(url?.Trim()))
                {
                    feedback.text = "Enter an HTTPS chat completions URL or a local HTTP URL. Keep credentials out of the URL.";
                    return false;
                }
                if (type == "Compatible API" && !string.IsNullOrWhiteSpace(key) &&
                    !System.Text.RegularExpressions.Regex.IsMatch(key.Trim(), "^CODE_TOGETHER_AGENT_KEY_[A-Z0-9_]+$"))
                {
                    feedback.text = "Use a dedicated key variable starting with CODE_TOGETHER_AGENT_KEY_.";
                    return false;
                }
                profile = new AiProfile
                {
                    model = type, nickname = name, modelId = modelValue?.Trim(), mode = mode,
                    identity = previous?.identity ?? previous?.nickname ?? Guid.NewGuid().ToString("N"),
                    allowEdits = type == "Codex" && edits,
                    dailyRequests = type == "Custom" ? 0 : requestBudget,
                    dailyOutputTokens = CanCapAgentOutput(type) ? outputBudget : 0
                };
                if (type == "Compatible API")
                {
                    profile.endpoint = url.Trim();
                    profile.keyEnvironment = string.IsNullOrWhiteSpace(key) ? null : key.Trim();
                }
                if (index >= 0) profiles[index] = profile;
                else profiles.Add(profile);
                if (!preferences.WriteJson(AiProfilesKey, LocalCoordinatorProtocol.Write(profiles.ToArray())))
                {
                    feedback.text = "Could not save the agent.";
                    return false;
                }
                string selectionKey = LocalAiChat.SelectionPreferenceKey;
                if ((previous != null && LocalAiChat.SameName(preferences.Read(selectionKey), previous.nickname)) ||
                    (previous == null && profiles.Count == 1 && LocalAiChat.Find("AI") == null))
                    preferences.Write(selectionKey, name);
                feedback.text = "";
                return true;
            }

            saveAgent = new Button(async () =>
            {
                if (AgentWorkspaceConnector.Busy || setupBusy) return;
                string name = string.IsNullOrWhiteSpace(nickname.value) ? provider.value : nickname.value.Trim();
                string mode = defaultMode.Mode;
                if (!SaveAgentSettings(null, name, modelId.value, mode, allowEdits.value, endpoint.value, keyEnvironment.value, dailyRequests.value, dailyOutput.value, out AiProfile profile)) return;
                bool launch = startAfterSave;
                startAfterSave = false;
                nickname.value = "";
                editor.text = "Add Agent";
                editor.value = false;
                saveAgent.text = "Save Agent";
                feedback.text = "";
                RefreshAgents();
                if (launch && profile.model != "Custom" && mode != AgentOff) await RunSetup(profile);
                else if (AgentWorkspaceConnector.Automatic) await SyncProfiles();
            }) { name = "ai-add-agent", text = "Add Agent" };
            saveAgent.AddToClassList("ct-primary");
            saveAgent.text = "Save Agent";
            editor.Add(saveAgent);
            card.Add(feedback);
            card.Add(list);
            card.Add(editor);
            card.Add(library);
            RefreshAgents();
            card.schedule.Execute(() =>
            {
                if (page.style.display.value != DisplayStyle.None) RefreshAgents();
            }).Every(500);

            VisualElement objects = AddCard(page, "Preferred Objects");
            var picker = new ObjectField("Object or Folder") { allowSceneObjects = true, objectType = typeof(UnityEngine.Object), name = "ai-preferred-picker" };
            var objectFeedback = new Label { enableRichText = false };
            objectFeedback.AddToClassList("ct-note");
            var preferredList = new VisualElement { name = "ai-preferred-objects" };
            int displayedRevision = -1;
            void RefreshObjects()
            {
                if (displayedRevision == PreferredSceneObjects.Revision) return;
                displayedRevision = PreferredSceneObjects.Revision;
                preferredList.Clear();
                IReadOnlyList<PreferredObjectInfo> entries = screenshot ? Array.Empty<PreferredObjectInfo>() : PreferredSceneObjects.Entries;
                if (entries.Count == 0) AddNote(preferredList, "No preferred objects added.");
                for (int i = 0; i < entries.Count; i++)
                {
                    PreferredObjectInfo item = entries[i];
                    var row = new VisualElement { style = { flexDirection = FlexDirection.Row } };
                    var label = new Label(item.path) { enableRichText = false, tooltip = item.scenePath ?? item.kind };
                    label.style.flexGrow = 1;
                    label.style.whiteSpace = WhiteSpace.Normal;
                    row.Add(label);
                    var remove = new Button(() => { PreferredSceneObjects.Remove(item.id); RefreshObjects(); }) { text = "Remove" };
                    remove.AddToClassList("ct-secondary");
                    row.Add(remove);
                    preferredList.Add(row);
                }
            }
            var addObject = new Button(() =>
            {
                string error = PreferredSceneObjects.Add(picker.value);
                objectFeedback.text = error ?? "";
                if (error == null) picker.value = null;
                RefreshObjects();
            }) { name = "ai-preferred-add", text = "Add" };
            addObject.AddToClassList("ct-secondary");
            objects.Add(picker);
            objects.Add(addObject);
            objects.Add(objectFeedback);
            objects.Add(preferredList);
            RefreshObjects();
            objects.schedule.Execute(() =>
            {
                if (page.style.display.value != DisplayStyle.None) RefreshObjects();
            }).Every(500);
            BuildAiSetupGuide(page);
            if (screenshot)
            {
                MakeScreenshotButtonsInert(workspaceCard);
                MakeScreenshotButtonsInert(card);
                MakeScreenshotButtonsInert(objects);
            }
        }

        private static void MakeScreenshotButtonsInert(VisualElement panel)
        {
            panel.Query<Button>().ForEach(button => button.clickable = new Clickable(() => { }));
        }

        internal static bool ValidAgentEndpoint(string value) =>
            Uri.TryCreate(value, UriKind.Absolute, out Uri url) && url.UserInfo.Length == 0 && url.Fragment.Length == 0 &&
            (url.Scheme == "https" || (url.Scheme == "http" && (url.Host == "localhost" || url.Host == "127.0.0.1" || url.Host == "[::1]")));

        private static void AddAiDisplayOptions(VisualElement card, SharedConnectionPreferences preferences)
        {
            var display = new VisualElement();
            display.AddToClassList("ct-display-options");
            card.Add(display);
            AddToggle("Show AI Request in Scene View", "ai-in-scene", SharedConnectionPreferences.SceneAi);
            AddToggle("Show AI Request at Bottom of Tabs", "ai-at-bottom", SharedConnectionPreferences.AiAtBottom);

            void AddToggle(string label, string name, string key)
            {
                Toggle toggle = CreateSwitch(label, name);
                void Refresh()
                {
                    bool value = preferences.Read(key) == "true";
                    toggle.SetValueWithoutNotify(value);
                    toggle.EnableInClassList("ct-switch-on", value);
                }
                toggle.RegisterValueChangedCallback(evt =>
                {
                    preferences.Write(key, evt.newValue ? "true" : "false");
                    Refresh();
                });
                Refresh();
                toggle.schedule.Execute(Refresh).Every(1000);
                display.Add(toggle);
            }
        }

        private static void BuildAiSetupGuide(VisualElement page)
        {
            VisualElement card = AddCard(page, "Manual Setup Guide");
            var agents = new VisualElement();
            var providers = new VisualElement();
            BuildChatRequestTabs(card, agents, providers)(true, true);
            var tabs = card.Q("chat-request-tabs");
            tabs.Q<Button>(className: "ct-tab").text = "Coding Agent";
            ((Button)tabs[1]).text = "Chat Provider";
            var coding = new DropdownField("Provider", new List<string> { "Codex", "Claude Code" }, 0);
            var codingSteps = new Label { enableRichText = false };
            codingSteps.AddToClassList("ct-note");
            agents.Add(coding);
            agents.Add(codingSteps);
            void RefreshCoding() => codingSteps.text = coding.value == "Claude Code"
                ? "1. Install the native Claude Code CLI.\n2. Add a Claude API key in Manual Setup → Provider API Keys.\n3. Add a Claude Code agent and use Default or enter a model ID.\n4. Save and select Start. This agent can read project files."
                : "1. Install Codex CLI and sign in with your ChatGPT account.\n2. Add a Codex agent and use Default or enter a model ID.\n3. Enable project edits only if you want the agent to change files.\n4. Save the agent and select Start.";
            coding.RegisterValueChangedCallback(_ => RefreshCoding());
            RefreshCoding();
            var choice = new DropdownField("Provider", new List<string> { "ChatGPT", "Claude", "Gemini", "Grok", "Ollama", "Compatible API", "Custom" }, 0);
            var steps = new Label { enableRichText = false };
            steps.AddToClassList("ct-note");
            providers.Add(choice);
            providers.Add(steps);
            void Refresh() => steps.text = choice.value switch
            {
                "Ollama" => "1. Install and start Ollama.\n2. Download a model and copy its installed name from Ollama.\n3. Add an Ollama agent, enter that model name, then select Start.",
                "Compatible API" => "1. Copy the full chat completions endpoint and model ID from your provider.\n2. If a key is required, set it in a dedicated CODE_TOGETHER_AGENT_KEY_ environment variable visible to the connector.\n3. Enter the URL, model ID, and optional variable name. Save and select Start.",
                "Custom" => "1. Register a local reply handler through LocalAiChat.Register, or start a connector configured with a custom driver.\n2. Join that workspace and select the agent.",
                _ => "1. Create an API key in " + (choice.value == "Claude" ? "Claude Console" : choice.value == "Gemini" ? "Google AI Studio" : choice.value == "Grok" ? "xAI Console" : "the OpenAI Platform") +
                    ".\n2. Open Manual Setup, start the workspace, and add the key under Provider API Keys.\n3. Add an agent with an available model ID, then select Start."
            };
            choice.RegisterValueChangedCallback(_ => Refresh());
            Refresh();
        }

        private static bool SameAgents(LocalAiChat.Agent[] a, LocalAiChat.Agent[] b)
        {
            if (b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        private static List<AiModel> ReadAiModels(SharedConnectionPreferences preferences)
        {
            string json = preferences.ReadJson(AiModelsKey);
            if (string.IsNullOrEmpty(json)) return new List<AiModel>();
            try
            {
                var items = LocalCoordinatorProtocol.Read<AiModel[]>(json) ?? Array.Empty<AiModel>();
                return new List<AiModel>(Array.FindAll(items, item => item != null && !string.IsNullOrEmpty(item.provider) && LocalAiChat.TryName(item.id, out _)));
            }
            catch (Exception error) when (error is SerializationException || error is System.Xml.XmlException) { return new List<AiModel>(); }
        }

        internal static async Task<string> ChangeAgentModel(string identity, string model)
        {
            if (!LocalAiChat.TryName(identity, out identity) || !LocalAiChat.TryName(model, out model)) return "Enter an agent identity and a valid model ID.";
            if (AgentWorkspaceConnector.Busy) return "The connector is busy. Try again in a moment.";
            if (AgentWorkspaceConnector.Current != null && !AgentWorkspaceConnector.Automatic) return "Change this agent from the editor that owns its workspace.";
            SharedConnectionPreferences preferences = LocalAiChat.Preferences;
            AiProfile[] profiles = ReadAiProfiles(preferences.ReadJson(AiProfilesKey));
            AiProfile profile = Array.Find(profiles, item => LocalAiChat.SameName(item.identity ?? item.nickname, identity));
            if (profile == null || profile.model == "Custom") return "This editor does not manage that agent.";
            profile.modelId = model;
            if (!preferences.WriteJson(AiProfilesKey, LocalCoordinatorProtocol.Write(profiles))) return "Could not save the agent model.";
            if (!AgentWorkspaceConnector.Automatic) return null;
            string cli = AgentWorkspaceConnector.FindCliPath();
            if (cli == null) return "Model saved. Locate the shared CLI and sync agents to apply it.";
            await AgentWorkspaceConnector.StartLocal(cli);
            return AgentWorkspaceConnector.Status == null ? null : "Model saved. " + AgentWorkspaceConnector.Status;
        }

        private static AiProfile[] ReadAiProfiles(string json)
        {
            if (string.IsNullOrEmpty(json)) return Array.Empty<AiProfile>();
            try
            {
                AiProfile[] profiles = LocalCoordinatorProtocol.Read<AiProfile[]>(json);
                if (profiles == null) return Array.Empty<AiProfile>();
                return Array.FindAll(profiles, profile => profile != null && !string.IsNullOrWhiteSpace(profile.model) &&
                    LocalAiChat.TryAgentName(profile.nickname, out _));
            }
            catch (Exception error) when (error is SerializationException || error is System.Xml.XmlException)
            {
                return Array.Empty<AiProfile>();
            }
        }

    }
}
