using UnityEditor;
using UnityEngine.UIElements;

namespace BlueTeamGames.CodeTogether
{
    internal sealed partial class DrawingSettingsWindow
    {
        private const string ChatInputLinesKey = "CodeTogether.ChatInputLines";
        private const string AiRequestLinesKey = "CodeTogether.AiRequestLines";
        private const int MinInputLines = 2;
        private const int MaxInputLines = 8;
        private const string SharedChatLines = "code-together.chat.input-lines";
        private const string SharedAiLines = "code-together.ai.input-lines";

        private static int ComposerLines(bool request) => UnityEngine.Mathf.Clamp(
            SharedAdapterSettings.Read(request ? SharedAiLines : SharedChatLines, request ? AiRequestLinesKey : ChatInputLinesKey, request ? 3 : 5),
            MinInputLines, MaxInputLines);

        private static SliderInt CreateComposerSizeSetting(string label, bool request)
        {
            var slider = new SliderInt(label, MinInputLines, MaxInputLines)
            {
                name = request ? "ai-request-lines" : "chat-input-lines",
                value = ComposerLines(request),
                showInputField = true
            };
            slider.RegisterValueChangedCallback(evt => SharedAdapterSettings.Write(request ? SharedAiLines : SharedChatLines, evt.newValue));
            slider.schedule.Execute(() =>
            {
                if (slider.focusController?.focusedElement is not VisualElement focused || (focused != slider && !slider.Contains(focused)))
                    slider.SetValueWithoutNotify(ComposerLines(request));
            }).Every(250);
            return slider;
        }

        private static void BindComposer(TextField field, bool request)
        {
            field.AddToClassList("ct-compose");
            field.verticalScrollerVisibility = ScrollerVisibility.Auto;
            void Resize()
            {
                float height = 12 + 16 * ComposerLines(request);
                if (field.style.height.value.value != height) field.style.height = height;
            }
            field.schedule.Execute(Resize).Every(250);
            Resize();
            UnitySessionPresence.TrackComposer(field);
        }

        internal static bool AiRequestAvailable => AdapterScreenshotPreview.Client != null ?
            AdapterScreenshotPreview.AgentState == AdapterScreenshotPreview.Agent.Ready : LocalAiChat.Find("AI")?.IsReady == true;

        internal static VisualElement CreateAiRequestPanel()
        {
            var panel = new VisualElement { name = "ai-request-panel" };
            var pingLabel = new Label { name = "ai-last-ping" };
            pingLabel.AddToClassList("ct-note");
            panel.Add(pingLabel);
            var request = new TextField { name = "ai-request-message", multiline = true, tooltip = "AI request", maxLength = 4000 };
            BindComposer(request, true);
            panel.Add(request);
            var output = new Label { enableRichText = false };
            output.AddToClassList("ct-note");
            var replyView = new ScrollView { verticalScrollerVisibility = ScrollerVisibility.Auto };
            replyView.AddToClassList("ct-ai-inline-reply");
            replyView.style.display = DisplayStyle.None;
            replyView.Add(output);
            var send = new Button { name = "ai-send", text = "Send" };
            send.clicked += () =>
            {
                string prompt = request.value?.Trim();
                if (!AiRequestAvailable || !SessionChatLine.IsValid(prompt)) return;
                if (AdapterScreenshotPreview.Client != null)
                {
                    output.text = "Cody\nThe entrance and marked sightline are visible in this example.";
                    replyView.style.display = DisplayStyle.Flex;
                    request.value = "";
                    return;
                }
                var agent = LocalAiChat.Find("AI");
                if (agent?.IsReady != true) return;
                void ShowReply(string reply) => output.text = agent.Nickname + "\n" + reply;
                replyView.style.display = DisplayStyle.Flex;
                output.text = "Request sent.";
                if (ExistingCoordinatorState?.app == "joined")
                {
                    string error = SessionChatCommands.AskLocalAi(ExistingCoordinator, agent, prompt, ShowReply);
                    if (error != null) { output.text = error; return; }
                }
                else _ = agent.Ask(prompt, ShowReply);
                request.SetValueWithoutNotify("");
                Refresh();
            };
            send.AddToClassList("ct-primary");
            panel.Add(send);
            panel.Add(replyView);

            void Refresh()
            {
                var ping = ScenePingOverlay.LastPing;
                pingLabel.text = ping.HasValue ? $"Last ping · {ping.Value.Position.ToString("F2")}" : "No ping in this scene.";
                send.SetEnabled(AiRequestAvailable && !string.IsNullOrWhiteSpace(request.value));
            }
            request.RegisterValueChangedCallback(_ => Refresh());
            Refresh();
            panel.schedule.Execute(Refresh).Every(500);
            return panel;
        }

        internal static System.Action<bool, bool> BuildChatRequestTabs(VisualElement container, VisualElement chat, VisualElement request, bool requestFirst = false)
        {
            var tabs = new VisualElement { name = "chat-request-tabs" };
            tabs.AddToClassList("ct-scene-chat-header");
            var chatTab = new Button { text = "Chat" };
            var requestTab = new Button { text = "Request" };
            chatTab.AddToClassList("ct-tab");
            requestTab.AddToClassList("ct-tab");
            tabs.Add(requestFirst ? requestTab : chatTab);
            tabs.Add(requestFirst ? chatTab : requestTab);
            container.Add(tabs);
            if (chat != null) container.Add(chat);
            if (request != null) container.Add(request);
            bool showChat = false, showRequest = false, requestSelected = requestFirst;
            void Refresh()
            {
                tabs.style.display = showChat && showRequest ? DisplayStyle.Flex : DisplayStyle.None;
                bool displayRequest = showRequest && (!showChat || requestSelected);
                if (chat != null) chat.style.display = showChat && !displayRequest ? DisplayStyle.Flex : DisplayStyle.None;
                if (request != null) request.style.display = displayRequest ? DisplayStyle.Flex : DisplayStyle.None;
                chatTab.EnableInClassList("ct-tab-selected", !displayRequest);
                requestTab.EnableInClassList("ct-tab-selected", displayRequest);
            }
            chatTab.clicked += () => { requestSelected = false; Refresh(); };
            requestTab.clicked += () => { requestSelected = true; Refresh(); };
            return (chatEnabled, requestEnabled) =>
            {
                showChat = chatEnabled;
                showRequest = requestEnabled;
                Refresh();
            };
        }
    }
}
