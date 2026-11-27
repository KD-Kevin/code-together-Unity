using System;
using System.Runtime.InteropServices;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.UIElements;

namespace BlueTeamGames.CodeTogether
{
    internal sealed class EditorActivityTracker
    {
        private const double EngineIdleSeconds = 15;
        private const double ChatIdleSeconds = 20;
        private const double ChatInputWindow = 0.35;
        private bool _sampled;
        private uint _inputStamp;
        private double _lastActivity = double.NegativeInfinity;
        private double _lastChat = double.NegativeInfinity;
        private string _activity = "idle";

        internal void NoteChat(double now)
        {
            _lastChat = _lastActivity = now;
            _activity = "chat";
        }

        internal string Sample(double now, bool focused, uint inputStamp, bool chatFocused = false)
        {
            bool newInput = _sampled && _inputStamp != inputStamp;
            _sampled = true;
            _inputStamp = inputStamp;
            if (!focused)
            {
                _lastActivity = _lastChat = double.NegativeInfinity;
                _activity = "idle";
                return _activity;
            }
            if (newInput && !chatFocused && now - _lastChat > ChatInputWindow)
            {
                _lastActivity = now;
                _activity = "engine";
            }
            double timeout = _activity == "chat" ? ChatIdleSeconds : EngineIdleSeconds;
            return now - _lastActivity >= timeout ? "idle" : _activity;
        }
    }

    [InitializeOnLoad]
    internal static class UnitySessionPresence
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct LastInputInfo
        {
            internal uint Size;
            internal uint Timestamp;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetLastInputInfo(ref LastInputInfo info);

        private static readonly EditorActivityTracker Activity = new EditorActivityTracker();
        private static readonly uint InputInfoSize = (uint)Marshal.SizeOf<LastInputInfo>();
        private static double _nextSample;
        private static double _lastSent;
        private static string _lastPublished;
        private static string _sessionId;
        private static TextField _focusedChat;
        private static readonly bool IsWindows = Application.platform == RuntimePlatform.WindowsEditor;
        internal static bool IsChatting { get; private set; }

        static UnitySessionPresence()
        {
            EditorApplication.update += Tick;
        }

        internal static void TrackComposer(TextField field)
        {
            field.RegisterCallback<FocusInEvent>(_ => _focusedChat = field);
            field.RegisterCallback<FocusOutEvent>(evt =>
            {
                if (_focusedChat == field && !HasFocusWithin(field, evt.relatedTarget)) _focusedChat = null;
            });
            field.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                if (_focusedChat == field) _focusedChat = null;
            });
            field.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue == evt.previousValue ||
                    (_focusedChat != field && !HasFocusWithin(field, field.focusController?.focusedElement))) return;
                Activity.NoteChat(EditorApplication.timeSinceStartup);
                IsChatting = true;
            });
        }

        private static bool HasFocusWithin(TextField field, Focusable target) =>
            target is VisualElement element && (element == field || field.Contains(element));

        private static void Tick()
        {
            double now = EditorApplication.timeSinceStartup;
            if (now < _nextSample) return;
            _nextSample = now + 0.25;
            var input = new LastInputInfo { Size = InputInfoSize };
            if (IsWindows) GetLastInputInfo(ref input);
            string activity = Activity.Sample(now, InternalEditorUtility.isApplicationActive, input.Timestamp, _focusedChat?.panel != null);
            IsChatting = activity == "chat";
            LocalCoordinatorClient coordinator = DrawingSettingsWindow.ExistingCoordinator;
            CoordinatorState state = coordinator?.State;
            if (state?.phase != "active" || state.app != "joined")
            {
                _sessionId = _lastPublished = null;
                return;
            }
            if (_sessionId != state.server?.sessionId)
            {
                _sessionId = state.server?.sessionId;
                _lastPublished = null;
            }
            if (_lastPublished == activity && (activity == "idle" || now - _lastSent < 10)) return;
            if (coordinator.TryPublishActivity(activity))
            {
                _lastPublished = activity;
                _lastSent = now;
            }
        }
    }
}
