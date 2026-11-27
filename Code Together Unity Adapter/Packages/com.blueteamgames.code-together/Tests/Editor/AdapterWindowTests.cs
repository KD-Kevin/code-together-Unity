using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace BlueTeamGames.CodeTogether.Tests
{
    public sealed class AdapterWindowTests
    {
        private DrawingSettingsWindow _window;

        [SetUp]
        public void CreateWindowLayout()
        {
            _window = ScriptableObject.CreateInstance<DrawingSettingsWindow>();
            _window.CreateGUI();
        }

        [TearDown]
        public void CloseWindow()
        {
            Object.DestroyImmediate(_window);
        }

        [Test]
        public void MiscInitiallyContainsTheExistingDrawingSettings()
        {
            VisualElement root = _window.rootVisualElement;
            Assert.That(root.Q("participant-presence"), Is.Not.Null);
            Assert.That(root.Q("page-Misc").style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(root.Q<IMGUIContainer>("drawing-settings"), Is.Not.Null);
            Assert.That(root.Q<DropdownField>("ping-modifier").choices, Is.EqualTo(new[] { "None", "Shift", "Control", "Alt" }));
        }

        [Test]
        public void PresenceHeaderShowsDisconnectedStatusWithoutUsers()
        {
            VisualElement presence = _window.rootVisualElement.Q("participant-presence");
            Assert.That(presence.Q<Label>("presence-status").text, Is.EqualTo("No session connected"));
            Assert.That(presence.Q<ScrollView>("presence-users").style.display.value, Is.EqualTo(DisplayStyle.None));
        }

        [UnityTest]
        public IEnumerator ChangingAnAvatarFrameRebuildsTheImageMeshOnTheSameTexture()
        {
            _window.position = new Rect(0, 0, 640, 500);
            _window.Show();
            yield return null;

            var card = new DrawingSettingsWindow.PresenceAvatar();
            Image image = card.Q<Image>(className: "ct-presence-avatar");
            int generated = 0;
            image.generateVisualContent += _ => generated++;
            _window.rootVisualElement.Clear();
            _window.rootVisualElement.Add(card);
            card.UpdatePerson(new CoordinatorParticipant { userId = 1, activity = "idle" }, 1, false, 0);
            for (int i = 0; i < 10; i++) yield return null;
            Assert.That(generated, Is.Positive);
            Assert.That(image.image, Is.Not.Null);
            Texture atlas = image.image;
            Rect crop = image.sourceRect;
            int previouslyGenerated = generated;

            card.DrawFrame(0.1);
            Assert.That(image.image, Is.SameAs(atlas));
            Assert.That(image.sourceRect, Is.Not.EqualTo(crop));
            for (int i = 0; i < 10 && generated == previouslyGenerated; i++) yield return null;
            Assert.That(generated, Is.GreaterThan(previouslyGenerated));
        }

        [UnityTest]
        public IEnumerator PresenceScrollbarAppearsOnlyWhenParticipantsOverflowInEitherMode()
        {
            _window.position = new Rect(0, 0, 640, 500);
            _window.Show();
            yield return null;

            var presence = new VisualElement();
            presence.AddToClassList("ct-presence");
            presence.style.width = 400;
            _window.rootVisualElement.Clear();
            _window.rootVisualElement.Add(presence);
            DrawingSettingsWindow.BuildPresence(presence, null);
            ScrollView users = presence.Q<ScrollView>("presence-users");
            users.style.display = DisplayStyle.Flex;
            Assert.That(users.verticalScrollerVisibility, Is.EqualTo(ScrollerVisibility.Hidden));

            for (int mode = 0; mode < 2; mode++)
            {
                presence.EnableInClassList("ct-presence-minimized", mode == 1);
                users.Clear();
                AddPresenceChip(users, 0);
                for (int frame = 0; frame < 10; frame++) yield return null;
                Assert.That(users.horizontalScroller.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));

                for (int i = 1; i < 40; i++) AddPresenceChip(users, i);
                for (int frame = 0; frame < 10; frame++) yield return null;
                Assert.That(users.horizontalScroller.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(users.contentContainer.layout.width, Is.GreaterThan(users.contentViewport.layout.width));
                users.ScrollTo(users.contentContainer.ElementAt(39));
                Assert.That(users.scrollOffset.x, Is.Positive);
            }
        }

        private static void AddPresenceChip(ScrollView users, int index)
        {
            var chip = new VisualElement();
            chip.AddToClassList("ct-presence-chip");
            chip.Add(new Label($"Participant {index}"));
            users.Add(chip);
        }

        [Test]
        public void HostSettingsAreCollapsedAndKeepThePasswordOptionalAndMasked()
        {
            Foldout settings = _window.rootVisualElement.Q<Foldout>("host-settings");
            Assert.That(settings.value, Is.False);
            Assert.That(settings.Q<IntegerField>("host-port").value, Is.EqualTo(8080));
            var maxPlayers = settings.Q<DrawingSettingsWindow.MaxPlayersControl>("host-max-users");
            SliderInt slider = maxPlayers.Q<SliderInt>("max-players-slider");
            Assert.That(slider.lowValue, Is.EqualTo(2));
            Assert.That(slider.highValue, Is.EqualTo(32));
            Assert.That(maxPlayers.Value, Is.EqualTo(16));

            TextField password = settings.Q<TextField>("host-password");
            Assert.That(password, Is.Not.Null);
            Assert.That(password.isPasswordField, Is.True);
            Assert.That(password.value, Is.Empty);
        }

        [UnityTest]
        public IEnumerator MaxPlayersNumberBoxAcceptsValuesAboveTheSliderRange()
        {
            _window.Show();
            yield return null;

            var maxPlayers = _window.rootVisualElement.Q<DrawingSettingsWindow.MaxPlayersControl>("host-max-users");
            SliderInt slider = maxPlayers.Q<SliderInt>("max-players-slider");
            IntegerField input = maxPlayers.Q<IntegerField>("max-players-input");
            input.value = 48;
            Assert.That(slider.value, Is.EqualTo(32));
            Assert.That(maxPlayers.Value, Is.EqualTo(48));
            slider.value = 30;
            Assert.That(input.value, Is.EqualTo(30));
            maxPlayers.Value = 64;
            Assert.That(input.value, Is.EqualTo(64));
            Assert.That(slider.value, Is.EqualTo(32));
        }

        [Test]
        public void ConnectionCanHostAndJoinWithoutStandaloneCreation()
        {
            VisualElement connection = _window.rootVisualElement.Q("page-Connection");

            Assert.That(connection.Q<Button>("Host-Session").ClassListContains("ct-primary"), Is.True);
            Assert.That(connection.Q<Button>("Join-Session").ClassListContains("ct-primary"), Is.True);
            Assert.That(connection.Q<Button>("Start-Standalone-Server"), Is.Null);
            Assert.That(connection.Q<TextField>("standalone-password"), Is.Null);
        }

        [Test]
        public void SharedPerspectiveSetupUsesTheWarningToDetermineItsPosition()
        {
            if (Application.platform != RuntimePlatform.WindowsEditor) Assert.Ignore("Windows coordinator.");

            VisualElement connection = _window.rootVisualElement.Q("page-Connection");
            VisualElement setup = connection.Q("shared-perspective-setup");
            HelpBox warning = setup.Q<HelpBox>("shared-perspective-warning");
            Button download = setup.Q<Button>("Download");
            Button locate = setup.Q<Button>("Locate-Shared-Perspective");
            bool missing = warning.style.display.value == DisplayStyle.Flex;

            Assert.That(setup, Is.SameAs(connection[missing ? 0 : connection.childCount - 1]));
            Assert.That(download.parent.style.display.value, Is.EqualTo(missing ? DisplayStyle.Flex : DisplayStyle.None));
            Assert.That(locate.parent, Is.SameAs(download.parent));
            if (missing)
            {
                Assert.That(warning.messageType, Is.EqualTo(HelpBoxMessageType.Warning));
                Assert.That(connection.Q<Button>("Host-Session").enabledSelf, Is.True);
                Assert.That(connection.Q<Button>("Join-Session").enabledSelf, Is.True);
            }
        }

        [Test]
        public void UserPageShowsAllPaletteSwatchesAndNoFreeformColorPicker()
        {
            VisualElement user = _window.rootVisualElement.Q("page-User");
            VisualElement palette = user.Q("favorite-color-palette");

            Assert.That(palette.Query<Button>(className: "ct-swatch").ToList().Count, Is.EqualTo(ParticipantPalette.Presets.Length));
            Assert.That(palette.childCount, Is.EqualTo(7));
            for (int i = 0; i < palette.childCount - 1; i++)
                Assert.That(palette[i].childCount, Is.EqualTo(5));

            VisualElement neutral = palette[palette.childCount - 1];
            Assert.That(neutral.childCount, Is.EqualTo(5));
            Assert.That(neutral[0].name, Is.EqualTo("favorite-color-Black"));
            Assert.That(neutral[1].name, Is.EqualTo("favorite-color-Dark-Gray"));
            Assert.That(neutral[2].name, Is.EqualTo("favorite-color-Gray"));
            Assert.That(neutral[3].name, Is.EqualTo("favorite-color-Light-Gray"));
            Assert.That(neutral[4].name, Is.EqualTo("favorite-color-White"));
            Assert.That(user.Q<Button>("favorite-color-Royal-Blue"), Is.Not.Null);
            Assert.That(user.Q<UnityEditor.UIElements.ColorField>(), Is.Null);
        }

        [Test]
        public void SessionColorPickerUsesSeparateSwatchesAndDisablesTakenColors()
        {
            VisualElement user = _window.rootVisualElement.Q("page-User");
            VisualElement picker = user.Q("session-color-picker");
            Button sessionNavy = picker.Q<Button>("session-color-Navy");
            Button favoriteNavy = user.Q<Button>("favorite-color-Navy");
            Assert.That(sessionNavy, Is.Not.SameAs(favoriteNavy));

            DrawingSettingsWindow.SetSessionSwatch(sessionNavy, 0, false, true, true);
            Assert.That(sessionNavy.enabledSelf, Is.False);
            Assert.That((Color32)sessionNavy[0].style.backgroundColor.value, Is.EqualTo(new Color32(92, 98, 108, 255)));
            Assert.That(favoriteNavy.enabledSelf, Is.True);

            DrawingSettingsWindow.SetSessionSwatch(sessionNavy, 0, true, false, true);
            Assert.That(sessionNavy.enabledSelf, Is.True);
            Assert.That(sessionNavy.ClassListContains("ct-swatch-selected"), Is.True);
        }

        [Test]
        public void AiConnectionControlsBelongToTheAiTab()
        {
            ScrollView ai = _window.rootVisualElement.Q<ScrollView>("page-AI");

            Assert.That(ai.Q<DropdownField>("ai-provider").choices, Is.EqualTo(new[] { "ChatGPT", "Codex", "Claude", "Claude Code", "Gemini", "Grok", "Ollama", "Compatible API", "Custom" }));
            Assert.That(ai.Q<Button>("ai-start-connector"), Is.Not.Null);
            Assert.That(ai.Q<Button>("ai-automatic-setup"), Is.Not.Null);
            Assert.That(ai.Q<Foldout>("ai-manual-setup").value, Is.False);
            Assert.That(ai.Q<Button>("ai-work-setup-request"), Is.Not.Null);
            Assert.That(ai.Q<Button>("ai-attach-workspace"), Is.Not.Null);
            Assert.That(ai.Q<TextField>("ai-connector-url"), Is.Null);
            Assert.That(ai.Q<TextField>("ai-connector-token"), Is.Null);
            Assert.That(_window.rootVisualElement.Q("page-Chat").Q<Button>("ai-start-connector"), Is.Null);
            Assert.That(ai.contentContainer.ClassListContains("ct-page-content"), Is.True);
            Assert.That(ai.verticalScrollerVisibility, Is.EqualTo(ScrollerVisibility.Auto));
        }

        [Test]
        public void PresenceKeepsItsOwnRowAndChatFooterSharesTheTabBody()
        {
            VisualElement root = _window.rootVisualElement;
            ScrollView users = root.Q<ScrollView>("presence-users");
            Assert.That(users.contentContainer.ClassListContains("ct-presence-row"), Is.True);
            Assert.That(users.horizontalScrollerVisibility, Is.EqualTo(ScrollerVisibility.Auto));

            VisualElement body = root.Q("adapter-pages");
            VisualElement viewport = root.Q("adapter-page-viewport");
            Assert.That(viewport.parent, Is.SameAs(body));
            Assert.That(root.Q("page-AI").parent, Is.SameAs(viewport));
            Assert.That(root.Q("chat-at-bottom-panel").parent, Is.SameAs(body));
        }


        [TestCase("User")]
        [TestCase("Connection")]
        [TestCase("AI")]
        public void SelectingTabShowsOnlyItsPage(string name)
        {
            AdapterTab tab = (AdapterTab)System.Enum.Parse(typeof(AdapterTab), name);
            _window.SelectTab(tab);
            VisualElement root = _window.rootVisualElement;

            Assert.That(root.Q("page-" + name).style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(root.Q("page-Misc").style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(root.Q<Button>("tab-" + name).ClassListContains("ct-tab-selected"), Is.True);
        }

        [Test]
        public void ParticipantsAppearAboveSessionDetailsAndLeaveAction()
        {
            VisualElement page = _window.rootVisualElement.Q("page-Session");
            VisualElement participants = page.Q("session-participants");
            VisualElement footer = page.Q("session-footer");
            Assert.That(page[0], Is.TypeOf<Foldout>());
            var participantsSection = (Foldout)page[0];
            Assert.That(participantsSection.contentContainer, Is.SameAs(participants.parent));
            participantsSection.value = false;
            Assert.That(participantsSection.contentContainer.style.display.value, Is.EqualTo(DisplayStyle.None));
            participantsSection.value = true;
            Assert.That(participantsSection.contentContainer.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(page[1].name, Is.EqualTo("session-settings"));
            Assert.That(page[1].ClassListContains("ct-session-settings"), Is.True);
            Assert.That(page[1].Q<TextField>("session-settings-name").isReadOnly, Is.True);
            Assert.That(page[1].Q<DrawingSettingsWindow.MaxPlayersControl>("session-settings-max-users"), Is.Not.Null);
            Assert.That(page[1].Q<TextField>("session-settings-published-limit").isReadOnly, Is.True);
            Assert.That(page[1].Q<TextField>("session-settings-password").isPasswordField, Is.True);
            Assert.That(page[1].Q("session-settings-host-controls").style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(footer.parent, Is.SameAs(participants.parent));
            Assert.That(footer.parent.IndexOf(footer), Is.GreaterThan(participants.parent.IndexOf(participants)));
            Assert.That(footer[footer.childCount - 1].name, Is.EqualTo("session-leave"));
        }

        [Test]
        public void DisconnectedSessionTabFallsBackToConnection()
        {
            VisualElement root = _window.rootVisualElement;
            root.Q<Button>("tab-Session").style.display = DisplayStyle.None;
            _window.SelectTab(AdapterTab.Session);

            Assert.That(root.Q("page-Connection").style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(root.Q("page-Session").style.display.value, Is.EqualTo(DisplayStyle.None));
        }

        [Test]
        public void ChatUsesSwitchControlsAndTheValueChangesTheirStyle()
        {
            VisualElement chat = _window.rootVisualElement.Q("page-Chat");
            Toggle scene = chat.Q<Toggle>("chat-in-scene");
            Toggle bottom = chat.Q<Toggle>("chat-at-bottom");

            Assert.That(scene.ClassListContains("ct-switch"), Is.True);
            Assert.That(bottom.ClassListContains("ct-switch"), Is.True);
            Assert.That(scene.ClassListContains("ct-switch-on"), Is.EqualTo(scene.value));
            Assert.That(scene.enabledSelf, Is.True);
            Assert.That(bottom.ClassListContains("ct-switch-on"), Is.EqualTo(bottom.value));
            Assert.That(bottom.enabledSelf, Is.True);
        }

        [Test]
        public void SceneChatUsesTheSharedComposerAndHasAMinimizeControl()
        {
            VisualElement panel = SceneViewChatOverlay.BuildPanel(null);
            Assert.That(panel.Q<Button>("scene-chat-minimize").text, Is.EqualTo("Minimize"));
            Assert.That(panel.Q<ScrollView>("chat-log"), Is.Not.Null);
            Assert.That(panel.Q<TextField>("chat-message").maxLength, Is.EqualTo(SessionChatLine.MaxLength));
            Assert.That(panel.Q<Button>("chat-send").enabledSelf, Is.False);
        }

        [Test]
        public void ChatSettingsRemainAvailableWhileDisconnected()
        {
            VisualElement root = _window.rootVisualElement;
            VisualElement chat = root.Q("page-Chat");
            Assert.That(chat.Q<ScrollView>("chat-log"), Is.Not.Null);
            Assert.That(chat.Q<TextField>("chat-message").maxLength, Is.EqualTo(SessionChatLine.MaxLength));
            Assert.That(chat.Q<Button>("chat-send").enabledSelf, Is.False);
            Assert.That(chat.Q<ScrollView>("chat-log").parent.style.display.value, Is.EqualTo(DisplayStyle.None));
            VisualElement footer = root.Q("chat-at-bottom-panel");
            Assert.That(footer.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(footer.Q<TextField>("chat-message").style.height.value.value,
                Is.EqualTo(chat.Q<TextField>("chat-message").style.height.value.value));
            Assert.That(footer.Q<TextField>("ai-request-message").style.height.value.value,
                Is.EqualTo(root.Q("page-AI").Q<TextField>("ai-request-message").style.height.value.value));
            Assert.That(chat.Q<SliderInt>("chat-input-lines"), Is.Not.Null);
            Assert.That(chat.Q<SliderInt>("ai-request-lines"), Is.Not.Null);
            _window.SelectTab(AdapterTab.Chat);
            Assert.That(chat.style.display.value, Is.EqualTo(DisplayStyle.Flex));
        }
    }
}
