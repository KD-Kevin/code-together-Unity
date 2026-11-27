using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.Serialization;
using System.Threading;
using UnityEditor;
using UnityEngine;

namespace BlueTeamGames.CodeTogether
{
    internal static class ReloadSessionKeeper
    {
        private const string SessionKey = "CodeTogether.Reload.SessionId";
        private const string TokenKey = "CodeTogether.Reload.Token";
        private const string ResumeKey = "CodeTogether.Reload.Pending";
        private const string ChatKey = "CodeTogether.Reload.Chat";
        private const string ScriptPath = "Packages/com.blueteamgames.code-together/Editor/UI/ReloadSessionKeeper.mjs";
        private static double _nextKeepAlive;
        internal static bool IsResuming => SessionState.GetBool(ResumeKey, false);
        internal static string PendingSessionId
        {
            get
            {
                string id = SessionState.GetString(SessionKey, "");
                return IsResuming && id.Length != 0 ? id : null;
            }
        }

        internal static void BeginReload(LocalCoordinatorClient client)
        {
            CoordinatorState state = client?.State;
            if (state?.phase != "active" || state.app != "joined" || !Guid.TryParseExact(state.server?.sessionId, "D", out _)) return;
            ReloadChatHistory history = client.CaptureChatHistory(state.server.sessionId);
            SessionState.SetBool(ResumeKey, true);
            if (!KeepAlive(state.server.sessionId))
                UnityEngine.Debug.LogWarning("Code Together could not preserve the active connection for script reload. It will try to reattach to the same session.");
            if (history != null) SessionState.SetString(ChatKey, LocalCoordinatorProtocol.Write(history));
            else SessionState.EraseString(ChatKey);
        }

        internal static ReloadChatHistory PendingChatHistory()
        {
            if (!IsResuming) return null;
            string serialized = SessionState.GetString(ChatKey, "");
            if (serialized.Length == 0) return null;
            try
            {
                ReloadChatHistory history = LocalCoordinatorProtocol.Read<ReloadChatHistory>(serialized);
                return history?.Lines != null && history.SessionId == SessionState.GetString(SessionKey, "") ? history : null;
            }
            catch (Exception error) when (error is SerializationException || error is System.Xml.XmlException) { return null; }
        }

        private static bool KeepAlive(string sessionId)
        {
            if (SessionState.GetString(SessionKey, "") != sessionId)
            {
                ReleaseCurrent();
                SessionState.SetString(SessionKey, sessionId);
            }
            string previous = DirectoryFor(SessionState.GetString(TokenKey, ""));
            if (previous != null)
            {
                string ready = Path.Combine(previous, "ready");
                try
                {
                    if (File.Exists(ready))
                    {
                        File.SetLastWriteTimeUtc(ready, DateTime.UtcNow);
                        return true;
                    }
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
                Release(previous);
                SessionState.EraseString(TokenKey);
            }
            string folder = SharedConnectionPreferences.Current.Read(SharedConnectionPreferences.RuntimeFolder);
            LocalServerRuntime runtime = LocalServerRuntime.Find(folder, Application.dataPath);
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(ScriptPath);
            string script = package == null ? Path.GetFullPath(ScriptPath) : Path.Combine(package.resolvedPath, "Editor", "UI", "ReloadSessionKeeper.mjs");
            string token = Guid.NewGuid().ToString("N");
            string directory = DirectoryFor(token);
            using var editor = Process.GetCurrentProcess();
            if (runtime != null && Start(runtime, script, directory, sessionId, editor.Id))
            {
                SessionState.SetString(TokenKey, token);
                return true;
            }
            return false;
        }

        internal static bool Start(LocalServerRuntime runtime, string script, string directory, string sessionId, int editorPid)
        {
            if (!File.Exists(script)) return false;
            try
            {
                Directory.CreateDirectory(directory);
                using var keeper = Process.Start(runtime.ReloadKeeperCommand(script, directory, sessionId, editorPid));
                var waited = Stopwatch.StartNew();
                string ready = Path.Combine(directory, "ready");
                while (!File.Exists(ready) && !keeper.HasExited && waited.ElapsedMilliseconds < 2500)
                    Thread.Sleep(25);
                if (File.Exists(ready)) return true;
                if (!keeper.HasExited) Release(directory);
                else if (Directory.Exists(directory)) Directory.Delete(directory);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is Win32Exception || error is InvalidOperationException) { }
            return false;
        }

        [InitializeOnLoadMethod]
        private static void ResumeAfterReload()
        {
            if (Application.platform != RuntimePlatform.WindowsEditor) return;
            EditorApplication.update += Tick;
            EditorApplication.quitting += ReleaseCurrent;
            string sessionId = SessionState.GetString(SessionKey, "");
            if (!Guid.TryParseExact(sessionId, "D", out _)) return;
            string directory = DirectoryFor(SessionState.GetString(TokenKey, ""));
            if (!IsResuming && (directory == null || !File.Exists(Path.Combine(directory, "ready")))) return;
            SessionState.SetBool(ResumeKey, true);
            EditorApplication.delayCall += () =>
            {
                LocalCoordinatorClient client = DrawingSettingsWindow.GetCoordinator();
                var options = DrawingSettingsWindow.MakeJoinOptions(null, null);
                options.sessionId = sessionId;
                double deadline = EditorApplication.timeSinceStartup + 25;
                double retryAt = 0;
                void Resume()
                {
                    CoordinatorState state = client?.State;
                    bool joined = state?.phase == "active" && state.server?.sessionId == sessionId && state.app == "joined";
                    if (joined || client == null || EditorApplication.timeSinceStartup >= deadline ||
                        (state != null && (state.phase == "idle" || state.phase == "leaving" ||
                            (state.server != null && state.server.sessionId != sessionId))))
                    {
                        EditorApplication.update -= Resume;
                        SessionState.SetBool(ResumeKey, false);
                        SessionState.EraseString(ChatKey);
                        if (!joined) ReleaseCurrent();
                        return;
                    }
                    double now = EditorApplication.timeSinceStartup;
                    if (now >= retryAt && client.TryResume(options)) retryAt = now + 1;
                }
                EditorApplication.update += Resume;
            };
        }

        private static void Tick()
        {
            double now = EditorApplication.timeSinceStartup;
            if (now < _nextKeepAlive || IsResuming) return;
            _nextKeepAlive = now + 5;
            CoordinatorState state = DrawingSettingsWindow.ExistingCoordinatorState;
            if (state?.phase == "active" && state.app == "joined" && Guid.TryParseExact(state.server?.sessionId, "D", out _))
                KeepAlive(state.server.sessionId);
            else if (state != null && (state.phase != "active" || state.app == "idle"))
                ReleaseCurrent();
        }

        private static void ReleaseCurrent()
        {
            string directory = DirectoryFor(SessionState.GetString(TokenKey, ""));
            if (directory != null) Release(directory);
            SessionState.EraseString(TokenKey);
            SessionState.EraseString(SessionKey);
            SessionState.EraseString(ChatKey);
        }

        internal static void Release(string directory)
        {
            try
            {
                if (Directory.Exists(directory)) File.WriteAllText(Path.Combine(directory, "release"), string.Empty);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
        }

        private static string DirectoryFor(string token) => Guid.TryParseExact(token, "N", out _)
            ? Path.Combine(Path.GetTempPath(), "CodeTogether-Reload-" + token) : null;
    }
}
