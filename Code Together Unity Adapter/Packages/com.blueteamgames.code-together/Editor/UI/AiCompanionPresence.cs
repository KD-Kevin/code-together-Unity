using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace BlueTeamGames.CodeTogether
{
    internal sealed class AiCompanionPresence
    {
        private readonly VisualElement _row = new VisualElement { name = "presence-ai-companions", pickingMode = PickingMode.Ignore };
        private readonly List<(LocalAiChat.Agent Agent, double Time)> _summons = new();
        private readonly List<Companion> _avatars = new();

        internal AiCompanionPresence()
        {
            _row.style.flexDirection = FlexDirection.Row;
            _row.style.flexShrink = 0;
            _row.style.alignItems = Align.Center;
        }

        internal static string ProviderFor(string model)
        {
            if (string.IsNullOrEmpty(model)) return null;
            if (model.StartsWith("claude", StringComparison.OrdinalIgnoreCase)) return "Claude";
            if (model.StartsWith("gemini", StringComparison.OrdinalIgnoreCase)) return "Gemini";
            if (model.StartsWith("grok", StringComparison.OrdinalIgnoreCase)) return "Grok";
            if (model.StartsWith("chatgpt", StringComparison.OrdinalIgnoreCase) ||
                model.StartsWith("gpt-", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(model, "OpenAI", StringComparison.OrdinalIgnoreCase)) return "ChatGPT";
            return null;
        }

        internal void Refresh(LocalCoordinatorClient client, VisualElement parent, VisualElement owner, bool dots, double now)
        {
            _summons.Clear();
            client?.CopySummonedAi(_summons);
            for (int i = _avatars.Count - 1; i >= 0; i--)
            {
                Companion avatar = _avatars[i];
                if (owner != null && avatar.Agent.IsRegistered && _summons.Contains((avatar.Agent, avatar.SummonedAt))) continue;
                avatar.RemoveFromHierarchy();
                _avatars.RemoveAt(i);
            }
            for (int i = 0; owner != null && i < _summons.Count; i++)
            {
                var summon = _summons[i];
                if (!summon.Agent.IsRegistered || HasAvatar(summon.Agent)) continue;
                var avatar = new Companion(summon.Agent, summon.Time);
                _avatars.Add(avatar);
                _row.Add(avatar);
                avatar.ShowMode(dots, now);
            }

            if (_avatars.Count == 0)
            {
                _row.RemoveFromHierarchy();
                return;
            }
            if (_row.parent == parent && parent.IndexOf(_row) == parent.IndexOf(owner) + 1) return;
            _row.RemoveFromHierarchy();
            parent.Insert(parent.IndexOf(owner) + 1, _row);
        }

        private bool HasAvatar(LocalAiChat.Agent agent)
        {
            for (int i = 0; i < _avatars.Count; i++)
                if (_avatars[i].Agent == agent) return true;
            return false;
        }

        internal void Draw(double now)
        {
            for (int i = 0; i < _avatars.Count; i++) _avatars[i].Draw(now);
        }

        internal void ShowMode(bool dots, double now)
        {
            for (int i = 0; i < _avatars.Count; i++) _avatars[i].ShowMode(dots, now);
        }

        private sealed class Companion : VisualElement
        {
            internal readonly LocalAiChat.Agent Agent;
            internal readonly double SummonedAt;
            private readonly PresenceAnimation _summon;
            private readonly PresenceAnimation _idle;
            private readonly Image _image = new Image { scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
            private readonly VisualElement _dot = new VisualElement { pickingMode = PickingMode.Ignore };
            private PresenceAnimation _displayed;
            private int _frame = -1;
            private bool _dots;

            internal Companion(LocalAiChat.Agent agent, double summonedAt)
            {
                Agent = agent;
                SummonedAt = summonedAt;
                string provider = ProviderFor(agent.Model);
                _summon = PresenceAnimation.LoadAgentTransition(provider, "SUMMON", "IDLE");
                _idle = PresenceAnimation.LoadAgentCore(provider, "IDLE");
                AddToClassList("ct-presence-chip");
                _image.AddToClassList("ct-presence-avatar");
                Color tint = provider switch
                {
                    "Claude" => new Color32(249, 192, 148, 255),
                    "Gemini" => new Color32(168, 197, 255, 255),
                    "Grok" => new Color32(225, 221, 239, 255),
                    _ => new Color32(170, 228, 214, 255)
                };
                _image.tintColor = tint;
                _dot.AddToClassList("ct-presence-swatch");
                _dot.style.backgroundColor = tint;
                Add(_image);
                Add(_dot);
                var caption = new VisualElement();
                caption.AddToClassList("ct-presence-caption");
                var name = new Label(agent.Nickname) { enableRichText = false };
                name.AddToClassList("ct-presence-name");
                caption.Add(name);
                var activity = new Label("AI companion");
                activity.AddToClassList("ct-presence-activity");
                caption.Add(activity);
                Add(caption);
                tooltip = agent.Nickname + " (" + agent.Model + ")";
            }

            internal void ShowMode(bool dots, double now)
            {
                _dots = dots;
                _image.style.display = !dots && _idle != null ? DisplayStyle.Flex : DisplayStyle.None;
                _dot.style.display = dots || _idle == null ? DisplayStyle.Flex : DisplayStyle.None;
                Draw(now);
            }

            internal void Draw(double now)
            {
                if (_dots || _idle == null) return;
                double elapsed = (now - SummonedAt) * 1000;
                int entryDuration = _summon?.Sheet.DurationMs ?? 0;
                PresenceAnimation next = _summon != null && elapsed < entryDuration ? _summon : _idle;
                int frame = next.Sheet.FrameAt(next == _idle ? elapsed - entryDuration : elapsed);
                if (_displayed == next && _frame == frame) return;
                _displayed = next;
                _frame = frame;
                _image.image = next.Texture;
                _image.sourceRect = next.Sheet.SourceRect(frame);
                _image.MarkDirtyRepaint();
            }
        }
    }
}
