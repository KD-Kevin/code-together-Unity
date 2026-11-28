using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace BlueTeamGames.CodeTogether
{
    [InitializeOnLoad]
    internal static class SceneViewChatOverlay
    {
        private const string PanelName = "code-together-scene-chat";
        private const string ReplyName = "code-together-scene-reply";
        private static double _nextRefresh;
        private static double _nextPreferenceRead;
        private static bool _requestsEnabled, _hasDecorations;
        private static readonly SharedConnectionPreferences Preferences = SharedConnectionPreferences.Current;
        private static long _replyId;
        private static double _replyUntil;
        internal static bool Enabled { get; private set; }

        static SceneViewChatOverlay()
        {
            EditorApplication.update += Refresh;
            AssemblyReloadEvents.beforeAssemblyReload += RemovePanels;
        }

        internal static bool SetEnabled(bool enabled)
        {
            if (!Preferences.Write(SharedConnectionPreferences.SceneChat, enabled ? "true" : "false"))
                return false;
            Enabled = enabled;
            _nextRefresh = 0;
            _nextPreferenceRead = 0;
            return true;
        }

        internal static void RefreshPreview()
        {
            RemovePanels();
            _nextRefresh = 0;
        }

        private static void Refresh()
        {
            double now = EditorApplication.timeSinceStartup;
            if (now < _nextRefresh) return;
            _nextRefresh = now + 0.25;
            if (now >= _nextPreferenceRead)
            {
                _nextPreferenceRead = now + 1;
                Enabled = Preferences.Read(SharedConnectionPreferences.SceneChat) == "true";
                _requestsEnabled = Preferences.Read(SharedConnectionPreferences.SceneAi) == "true";
            }

            var reply = LocalAiChat.LatestReply;
            if (reply.Id != _replyId)
            {
                _replyId = reply.Id;
                _replyUntil = now + 5;
            }
            var views = SceneView.sceneViews;
            if (views.Count == 0)
            {
                _hasDecorations = false;
                return;
            }
            bool screenshot = AdapterScreenshotPreview.Client != null;
            bool showOverlay = screenshot ? AdapterScreenshotPreview.ShowOverlay : Enabled;
            LocalCoordinatorClient coordinator = showOverlay ? DrawingSettingsWindow.GetCoordinator() : null;
            bool showChat = coordinator?.State?.phase == "active";
            bool showRequests = (screenshot ? showOverlay : _requestsEnabled) && DrawingSettingsWindow.AiRequestAvailable;
            int surfaces = (showChat ? 1 : 0) | (showRequests ? 2 : 0);
            bool showReply = !screenshot && now < _replyUntil;
            if (!_hasDecorations && surfaces == 0 && !showReply) return;
            _hasDecorations = surfaces != 0 || showReply;
            for (int i = 0; i < views.Count; i++)
            {
                if (!(views[i] is SceneView view) || view == null) continue;
                VisualElement root = view.rootVisualElement;
                VisualElement panel = root.Q(PanelName);
                if (panel != null && !Equals(panel.userData, surfaces))
                {
                    panel.RemoveFromHierarchy();
                    panel = null;
                }
                if (surfaces != 0 && panel == null) root.Add(BuildPanel(coordinator, showChat, showRequests));
                Label toast = root.Q<Label>(ReplyName);
                if (!showReply)
                {
                    toast?.RemoveFromHierarchy();
                    continue;
                }
                if (toast == null)
                {
                    toast = new Label { name = ReplyName, pickingMode = PickingMode.Ignore, enableRichText = false };
                    toast.AddToClassList("ct-scene-ai-reply");
                    StyleSheet style = AssetDatabase.LoadAssetAtPath<StyleSheet>(DrawingSettingsWindow.StylePath);
                    if (style != null) toast.styleSheets.Add(style);
                    Label fading = toast;
                    toast.schedule.Execute(() =>
                    {
                        float opacity = Mathf.Clamp01((float)(_replyUntil - EditorApplication.timeSinceStartup));
                        if (fading.style.opacity.value != opacity) fading.style.opacity = opacity;
                    }).Every(40);
                    root.Add(toast);
                }
                if (!Equals(toast.userData, reply.Id))
                {
                    toast.userData = reply.Id;
                    string preview = reply.Text.Length <= 280 ? reply.Text : reply.Text.Substring(0, 277) + "…";
                    toast.text = reply.Agent + " · " + preview;
                    toast.style.opacity = 1;
                }
            }
        }

        internal static VisualElement BuildPanel(LocalCoordinatorClient coordinator, bool showChat = true, bool showRequests = false)
        {
            var panel = new VisualElement { name = PanelName, userData = (showChat ? 1 : 0) | (showRequests ? 2 : 0) };
            panel.AddToClassList("ct-scene-chat");
            StyleSheet style = AssetDatabase.LoadAssetAtPath<StyleSheet>(DrawingSettingsWindow.StylePath);
            if (style != null) panel.styleSheets.Add(style);

            var header = new VisualElement();
            header.AddToClassList("ct-scene-chat-header");
            panel.Add(header);
            string heading = showChat ? "Chat" : "AI Request";
            var title = new Label(heading);
            title.AddToClassList("ct-scene-chat-title");
            header.Add(title);
            var content = new VisualElement();
            panel.Add(content);
            VisualElement chat = showChat ? DrawingSettingsWindow.CreateChatPanel(coordinator) : null;
            VisualElement requests = showRequests ? DrawingSettingsWindow.CreateAiRequestPanel() : null;
            DrawingSettingsWindow.BuildChatRequestTabs(content, chat, requests)(showChat, showRequests);

            var toggle = new Button { name = "scene-chat-minimize" };
            toggle.AddToClassList("ct-secondary");
            toggle.AddToClassList("ct-scene-chat-toggle");
            header.Add(toggle);
            bool minimized = false;
            void RenderState()
            {
                panel.EnableInClassList("ct-scene-chat-minimized", minimized);
                content.style.display = minimized ? DisplayStyle.None : DisplayStyle.Flex;
                title.style.display = minimized ? DisplayStyle.None : DisplayStyle.Flex;
                toggle.text = minimized ? heading : "Minimize";
                toggle.tooltip = minimized ? "Show panel" : "Minimize panel";
            }

            toggle.clicked += () =>
            {
                minimized = !minimized;
                RenderState();
                if (minimized) toggle.Blur();
            };
            RenderState();
            panel.RegisterCallback<PointerDownEvent>(evt => evt.StopPropagation());
            panel.RegisterCallback<PointerUpEvent>(evt => evt.StopPropagation());
            panel.RegisterCallback<PointerMoveEvent>(evt => evt.StopPropagation());
            panel.RegisterCallback<WheelEvent>(evt => evt.StopPropagation());
            panel.RegisterCallback<KeyDownEvent>(evt => evt.StopPropagation());
            panel.RegisterCallback<KeyUpEvent>(evt => evt.StopPropagation());
            return panel;
        }

        private static void RemovePanels()
        {
            EditorApplication.update -= Refresh;
            var views = SceneView.sceneViews;
            for (int i = 0; i < views.Count; i++)
            {
                if (views[i] is SceneView view && view != null)
                {
                    view.rootVisualElement.Q(PanelName)?.RemoveFromHierarchy();
                    view.rootVisualElement.Q(ReplyName)?.RemoveFromHierarchy();
                }
            }
        }
    }
}
