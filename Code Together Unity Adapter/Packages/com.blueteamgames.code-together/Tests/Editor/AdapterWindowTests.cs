using NUnit.Framework;
using UnityEngine;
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
        }

        [Test]
        public void HostPasswordIsOptionalAndMasked()
        {
            TextField password = _window.rootVisualElement.Q<TextField>("host-password");

            Assert.That(password, Is.Not.Null);
            Assert.That(password.isPasswordField, Is.True);
            Assert.That(password.value, Is.Empty);
        }

        [Test]
        public void ConnectionCanHostAndJoinWithoutStandaloneCreation()
        {
            VisualElement connection = _window.rootVisualElement.Q("page-Connection");

            Assert.That(connection.Q<Button>("Host-Session"), Is.Not.Null);
            Assert.That(connection.Q<Button>("Join-Session"), Is.Not.Null);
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
        public void AiConnectionControlsBelongToTheAiTab()
        {
            VisualElement ai = _window.rootVisualElement.Q("page-AI");

            Assert.That(ai.Q<DropdownField>("ai-provider").choices, Is.EqualTo(new[] { "ChatGPT", "Claude", "Gemini", "Grok" }));
            Assert.That(ai.Q<Button>("Connect-AI"), Is.Not.Null);
            Assert.That(_window.rootVisualElement.Q("page-Chat").Q<Button>("Connect-AI"), Is.Null);
        }


        [TestCase("User")]
        [TestCase("Connection")]
        [TestCase("Session")]
        [TestCase("Chat")]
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
        public void ChatUsesSwitchControlsAndTheValueChangesTheirStyle()
        {
            VisualElement chat = _window.rootVisualElement.Q("page-Chat");
            Toggle scene = chat.Q<Toggle>("chat-in-scene");
            Toggle bottom = chat.Q<Toggle>("chat-at-bottom");

            Assert.That(scene.ClassListContains("ct-switch"), Is.True);
            Assert.That(bottom.ClassListContains("ct-switch"), Is.True);
            Assert.That(scene.ClassListContains("ct-switch-on"), Is.False);
            scene.value = true;
            Assert.That(scene.ClassListContains("ct-switch-on"), Is.True);
        }
    }
}
