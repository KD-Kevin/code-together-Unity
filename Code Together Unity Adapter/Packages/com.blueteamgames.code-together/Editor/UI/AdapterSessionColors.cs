using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace BlueTeamGames.CodeTogether
{
    internal sealed partial class DrawingSettingsWindow
    {
        private string _pendingSessionColor;
        private string _colorSessionId;
        private bool _colorSent;
        private double _colorDeadline;
        private Action<string> _colorFeedback;

        internal VisualElement BuildSessionColorPicker()
        {
            var section = new VisualElement { name = "session-color-picker" };
            var selection = new Label { name = "session-color-selection" };
            selection.AddToClassList("ct-palette-label");
            section.Add(selection);
            var palette = new VisualElement { name = "session-color-palette" };
            palette.AddToClassList("ct-palette");
            section.Add(palette);
            var feedback = new Label { enableRichText = false };
            feedback.AddToClassList("ct-color-feedback");
            feedback.style.display = DisplayStyle.None;
            section.Add(feedback);
            void ShowFeedback(string message)
            {
                feedback.text = message ?? string.Empty;
                feedback.style.display = string.IsNullOrEmpty(message) ? DisplayStyle.None : DisplayStyle.Flex;
            }

            var swatches = new Button[ParticipantPalette.Presets.Length];
            VisualElement row = null;
            for (int i = 0; i < swatches.Length; i++)
            {
                if (i % SwatchesPerRow == 0)
                {
                    row = new VisualElement();
                    row.AddToClassList("ct-palette-row");
                    palette.Add(row);
                }
                var preset = ParticipantPalette.Presets[i];
                string hex = ColorHex(preset.Color);
                var swatch = new Button(() => QueueSessionColor(hex, ShowFeedback))
                {
                    name = "session-color-" + preset.Name.Replace(' ', '-')
                };
                swatch.AddToClassList("ct-swatch");
                var fill = new VisualElement { pickingMode = PickingMode.Ignore };
                fill.AddToClassList("ct-swatch-fill");
                swatch.Add(fill);
                row.Add(swatch);
                swatches[i] = swatch;
            }

            CoordinatorParticipant[] displayed = null;
            uint? displayedUser = null;
            bool? displayedActive = null;
            void Refresh()
            {
                bool active = ExistingCoordinatorState?.phase == "active";
                bool ready = TryReadSessionColors(out CoordinatorParticipant[] people, out CoordinatorParticipant me);
                section.style.display = active ? DisplayStyle.Flex : DisplayStyle.None;
                if (displayed == people && displayedUser == me?.userId && displayedActive == active) return;
                displayed = people;
                displayedUser = me?.userId;
                displayedActive = active;
                string current = me?.color;
                string name = string.IsNullOrEmpty(current) ? "Unassigned" : current;
                for (int i = 0; i < swatches.Length; i++)
                {
                    var preset = ParticipantPalette.Presets[i];
                    string hex = ColorHex(preset.Color);
                    bool selected = string.Equals(current, hex, StringComparison.OrdinalIgnoreCase);
                    if (selected) name = preset.Name;
                    bool taken = ready && !SessionColorIsAvailable(people, me.userId, hex);
                    SetSessionSwatch(swatches[i], i, selected, taken, ready);
                }
                selection.text = ready ? "Session Color: " + name : "Session Color";
                if (!ready) ShowFeedback(active ? "Join in Unity to choose a session color." : null);
                else if (feedback.text == "Join in Unity to choose a session color.") ShowFeedback(null);
            }

            Refresh();
            section.schedule.Execute(Refresh).Every(250);
            return section;
        }

        private void QueueSessionColor(string color, Action<string> feedback)
        {
            CoordinatorState state = ExistingCoordinatorState;
            if (state?.phase != "active" || state.app != "joined")
            {
                feedback("Join in Unity to choose a session color.");
                return;
            }
            _colorFeedback?.Invoke(null);
            _pendingSessionColor = color;
            _colorSessionId = state.server?.sessionId;
            _colorFeedback = feedback;
            _colorDeadline = EditorApplication.timeSinceStartup + 6;
            _colorSent = false;
            feedback(null);
            PublishSessionColor();
        }

        private void PublishSessionColor()
        {
            if (_pendingSessionColor == null) return;
            CoordinatorState state = ExistingCoordinatorState;
            if (state?.phase != "active" || state.server?.sessionId != _colorSessionId)
            {
                FinishColorRequest(null);
                return;
            }
            if (TryReadSessionColors(out CoordinatorParticipant[] people, out CoordinatorParticipant me))
            {
                if (_colorSent && string.Equals(me.color, _pendingSessionColor, StringComparison.OrdinalIgnoreCase))
                {
                    FinishColorRequest(null);
                    return;
                }
                if (!SessionColorIsAvailable(people, me.userId, _pendingSessionColor))
                {
                    FinishColorRequest("That color is already in use in this session.");
                    return;
                }
                if (!_colorSent) _colorSent = ExistingCoordinator.TryUpdateSessionColor(_pendingSessionColor);
            }
            if (EditorApplication.timeSinceStartup >= _colorDeadline)
                FinishColorRequest("Could not confirm the session color change. Try again.");
        }

        private void FinishColorRequest(string message)
        {
            _pendingSessionColor = null;
            _colorFeedback?.Invoke(message);
            _colorFeedback = null;
        }

        private static bool TryReadSessionColors(out CoordinatorParticipant[] people, out CoordinatorParticipant me)
        {
            LocalCoordinatorClient coordinator = ExistingCoordinator;
            people = coordinator?.Participants;
            me = null;
            uint? local = coordinator?.LocalUserId;
            if (coordinator?.State?.app != "joined" || !local.HasValue || people == null) return false;
            for (int i = 0; i < people.Length; i++)
            {
                if (people[i]?.userId != local.Value) continue;
                me = people[i];
                return true;
            }
            return false;
        }

        private static string ColorHex(Color32 color) => $"#{color.r:X2}{color.g:X2}{color.b:X2}";

        internal static void SetSessionSwatch(Button swatch, int index, bool selected, bool taken, bool ready)
        {
            var preset = ParticipantPalette.Presets[index];
            swatch.SetEnabled(ready && !taken);
            swatch.EnableInClassList("ct-swatch-selected", selected);
            swatch.tooltip = taken ? preset.Name + " (in use)" : preset.Name;
            swatch[0].style.backgroundColor = (Color)(taken ? new Color32(92, 98, 108, 255) : preset.Color);
        }

        private sealed class SessionColorPopup : PopupWindowContent
        {
            private readonly DrawingSettingsWindow _window;
            private IVisualElementScheduledItem _sessionCheck;

            internal SessionColorPopup(DrawingSettingsWindow window) => _window = window;

            public override Vector2 GetWindowSize() => new Vector2(230, 314);

            public override VisualElement CreateGUI()
            {
                var popup = new VisualElement();
                popup.AddToClassList("ct-window");
                popup.AddToClassList("ct-session-color-popup");
                StyleSheet style = AssetDatabase.LoadAssetAtPath<StyleSheet>(StylePath);
                if (style != null) popup.styleSheets.Add(style);
                popup.Add(_window.BuildSessionColorPicker());
                _sessionCheck = popup.schedule.Execute(CheckSession).Every(250);
                return popup;
            }

            public override void OnClose()
            {
                _sessionCheck?.Pause();
                _sessionCheck = null;
                EditorApplication.delayCall -= CloseIfSessionEnded;
            }

            private void CheckSession()
            {
                if (ExistingCoordinatorState?.app == "joined") return;
                _sessionCheck.Pause();
                EditorApplication.delayCall += CloseIfSessionEnded;
            }

            private void CloseIfSessionEnded()
            {
                if (ExistingCoordinatorState?.app == "joined")
                {
                    _sessionCheck?.Resume();
                    return;
                }
                EditorWindow popup = editorWindow;
                if (popup != null && popup.rootVisualElement.panel != null) popup.Close();
            }
        }
    }
}
