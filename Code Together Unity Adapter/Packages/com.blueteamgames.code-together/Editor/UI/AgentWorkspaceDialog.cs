using System;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace BlueTeamGames.CodeTogether
{
    internal sealed class AgentWorkspaceDialog : EditorWindow
    {
        private static readonly string[] Providers = { "ChatGPT", "Claude", "Gemini", "Grok" };
        private bool _configureProvider;
        private bool _busy;
        private int _provider;
        private string _url = "http://127.0.0.1:47621";
        private string _secret = "";
        private string _feedback;

        internal static void Open(bool configureProvider, string provider = null)
        {
            var window = CreateInstance<AgentWorkspaceDialog>();
            window._configureProvider = configureProvider;
            window._provider = Math.Max(0, Array.IndexOf(Providers, provider));
            window.titleContent = new GUIContent(configureProvider ? "Provider API Keys" : "Join Existing Workspace");
            window.minSize = new Vector2(420, 195);
            window.ShowUtility();
        }

        private void OnGUI()
        {
            GUILayout.Space(10);
            string help = _configureProvider
                ? "Add a provider key for this connector run. It stays in memory and clears when the connector stops."
                : "Use the address and application token supplied by the existing workspace.";
            EditorGUILayout.HelpBox(help, MessageType.Info);
            GUILayout.Space(6);

            using (new EditorGUI.DisabledScope(_busy))
            {
                if (_configureProvider) _provider = EditorGUILayout.Popup("Provider", _provider, Providers);
                else _url = EditorGUILayout.TextField("Workspace address", _url);
                _secret = EditorGUILayout.PasswordField(_configureProvider ? "API key" : "Application token", _secret);
                GUILayout.Space(5);
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.FlexibleSpace();
                    if (_configureProvider && GUILayout.Button("Clear Key")) _ = Submit(true);
                    using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(_secret)))
                        if (GUILayout.Button(_configureProvider ? "Use Key" : "Join Workspace")) _ = Submit(false);
                }
            }

            if (_busy) EditorGUILayout.LabelField("Connecting…");
            else if (!string.IsNullOrEmpty(_feedback)) EditorGUILayout.HelpBox(_feedback, MessageType.Info);
        }

        private async Task Submit(bool clear)
        {
            if (_busy) return;
            _busy = true;
            try
            {
                if (_configureProvider)
                {
                    await AgentWorkspaceConnector.ConfigureProvider(Providers[_provider], clear ? "" : _secret.Trim());
                    _secret = "";
                    _feedback = clear ? "Temporary key cleared." : "Key added for this connector run.";
                }
                else
                {
                    await AgentWorkspaceConnector.Attach(_url, _secret);
                    if (AgentWorkspaceConnector.Current != null && this != null)
                    {
                        _secret = "";
                        Close();
                    }
                    else _feedback = AgentWorkspaceConnector.Status ?? "Could not join this workspace.";
                }
            }
            catch (InvalidOperationException error) { _feedback = error.Message; }
            catch (Exception) { _feedback = "The local workspace did not respond."; }
            finally
            {
                _busy = false;
                if (this != null) Repaint();
            }
        }
    }
}
