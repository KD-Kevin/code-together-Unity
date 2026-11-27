using System;
using UnityEditor;
using UnityEngine.UIElements;

namespace BlueTeamGames.CodeTogether
{
    internal sealed partial class DrawingSettingsWindow
    {
        private static void BuildSessionModeration(VisualElement page, LocalCoordinatorClient coordinator)
        {
            Foldout permissions = AddCard(page, "Permissions");
            Foldout allowed = AddCard(page, "Allow List");
            Foldout blocked = AddCard(page, "Deny List");
            Foldout bans = AddCard(page, "Active Bans");
            allowed.SetValueWithoutNotify(false);
            blocked.SetValueWithoutNotify(false);
            bans.SetValueWithoutNotify(false);
            var status = new Label { enableRichText = false };
            status.AddToClassList("ct-note");
            permissions.Add(status);
            var members = new VisualElement();
            permissions.Add(members);
            CoordinatorSessionPayload displayed = null;
            long nextExpiration = long.MaxValue;
            bool initialized = false;
            string localError = null;

            void Send(string operation, string id, string list = null, string duration = null)
            {
                localError = coordinator.TryModerate(operation, id, list, duration) ? null : "Could not send the request. Check your session connection.";
            }

            void ShowBanMenu(CoordinatorModerationMember member)
            {
                var menu = new GenericMenu();
                menu.AddItem(new UnityEngine.GUIContent("1 hour"), false, () => Send("ban", member.memberId, duration: "hour"));
                menu.AddItem(new UnityEngine.GUIContent("1 day"), false, () => Send("ban", member.memberId, duration: "day"));
                menu.AddItem(new UnityEngine.GUIContent("1 week"), false, () => Send("ban", member.memberId, duration: "week"));
                menu.AddItem(new UnityEngine.GUIContent("1 month (30 days)"), false, () => Send("ban", member.memberId, duration: "month"));
                menu.AddItem(new UnityEngine.GUIContent("Permanent"), false, () => Send("ban", member.memberId, duration: "permanent"));
                menu.ShowAsContext();
            }

            void FillList(Foldout list, string key, CoordinatorModerationMember[] source, long now, string protectedMemberId = null)
            {
                list.Clear();
                for (int i = 0; source != null && i < source.Length; i++)
                {
                    CoordinatorModerationMember member = source[i];
                    if (key == "bans" && member.expiresAt <= now) continue;
                    if (key == "bans") nextExpiration = Math.Min(nextExpiration, member.expiresAt);
                    string label = key == "bans" ? $"{member.name} · Until {DateTimeOffset.FromUnixTimeMilliseconds(member.expiresAt).ToLocalTime():g}" : member.name;
                    VisualElement actions = AddModerationRow(list, label, member.memberId);
                    if (member.memberId != protectedMemberId)
                        AddModerationButton(actions, "Remove", () => Send("remove", member.memberId, key));
                }
                if (list.contentContainer.childCount == 0) AddNote(list, "No entries.");
            }

            void Refresh()
            {
                bool joined = coordinator?.State?.app == "joined";
                CoordinatorSessionPayload state = joined ? coordinator.Moderation : null;
                bool canManage = state?.role == "owner" || state?.role == "admin";
                permissions.style.display = joined ? DisplayStyle.Flex : DisplayStyle.None;
                DisplayStyle listDisplay = canManage ? DisplayStyle.Flex : DisplayStyle.None;
                allowed.style.display = listDisplay;
                blocked.style.display = listDisplay;
                bans.style.display = listDisplay;
                string message = localError ?? coordinator?.ModerationError ?? (state == null ? "Moderation requires an updated Shared Perspective host." :
                    canManage ? "" : "Your session role is Member.");
                if (status.text != message) status.text = message;
                status.style.display = string.IsNullOrEmpty(message) ? DisplayStyle.None : DisplayStyle.Flex;
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                if (initialized && ReferenceEquals(state, displayed) && now < nextExpiration) return;
                initialized = true;
                displayed = state;
                nextExpiration = long.MaxValue;
                members.Clear();
                if (!canManage)
                {
                    allowed.Clear();
                    blocked.Clear();
                    bans.Clear();
                    return;
                }
                bool owner = state.role == "owner";
                string localMemberId = null;
                for (int i = 0; state.members != null && i < state.members.Length; i++)
                {
                    CoordinatorModerationMember member = state.members[i];
                    if (member.isLocal) localMemberId = member.memberId;
                    string role = member.role == "owner" ? "Owner / Host" : member.role == "admin" ? "Admin" : "Member";
                    VisualElement actions = AddModerationRow(members, $"{member.name} · {role}{(member.isLocal ? " (You)" : "")}", member.memberId, stackActions: true);
                    if (state.mode == "standalone" && member.role != "owner" && (owner || !state.hasOwner))
                        AddModerationButton(actions, "Make Owner", () =>
                        {
                            if (EditorUtility.DisplayDialog("Make Owner", $"Set {member.name} as the session owner?", "Make Owner", "Cancel"))
                                Send("owner", member.memberId);
                        });
                    if (member.isLocal || member.role == "owner") continue;
                    if (owner)
                    {
                        bool admin = member.role == "admin";
                        AddModerationButton(actions, admin ? "Demote" : "Make Admin", () => Send(admin ? "demote" : "promote", member.memberId));
                    }
                    if (state.allowList == null || !Array.Exists(state.allowList, entry => entry.memberId == member.memberId))
                        AddModerationButton(actions, "Allow", () => Send("allow", member.memberId));
                    if (owner || member.role != "admin")
                        AddModerationButton(actions, "Ban", () => ShowBanMenu(member));
                }
                FillList(allowed, "allowList", state.allowList, now, localMemberId);
                FillList(blocked, "denyList", state.denyList, now);
                FillList(bans, "bans", state.bans, now);
            }

            Refresh();
            permissions.schedule.Execute(Refresh).Every(250);
        }

        private static VisualElement AddModerationRow(VisualElement parent, string text, string memberId, bool stackActions = false)
        {
            var row = new VisualElement();
            row.AddToClassList("ct-saved-connection");
            var name = new Label(text) { enableRichText = false, tooltip = stackActions ? memberId : $"{text}\n{memberId}" };
            name.AddToClassList("ct-saved-connection-name");
            row.Add(name);
            var actions = new VisualElement();
            actions.AddToClassList("ct-saved-connection-actions");
            if (stackActions)
            {
                row.AddToClassList("ct-scene-activity-row");
                actions.AddToClassList("ct-scene-activity-actions");
            }
            else
            {
                var spacer = new VisualElement();
                spacer.AddToClassList("ct-saved-connection-spacer");
                row.Add(spacer);
            }
            row.Add(actions);
            parent.Add(row);
            return actions;
        }

        private static void AddModerationButton(VisualElement parent, string label, Action action)
        {
            var button = new Button(action) { text = label };
            button.AddToClassList("ct-secondary");
            parent.Add(button);
        }
    }
}
