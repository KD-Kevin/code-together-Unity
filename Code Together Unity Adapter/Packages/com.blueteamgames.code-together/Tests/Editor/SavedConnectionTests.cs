using System;
using System.IO;
using NUnit.Framework;

namespace BlueTeamGames.CodeTogether.Tests
{
    public sealed class SavedConnectionTests
    {
        [TestCase(null, false, false, "still connecting")]
        [TestCase("active", false, false, "Leave the current session")]
        [TestCase("idle", false, true, "Stop the running host")]
        [TestCase("idle", true, false, "current connection action")]
        [TestCase("idle", false, false, null)]
        public void RehostReportsWhyItCannotStart(string phase, bool busy, bool running, string expected)
        {
            string reason = DrawingSettingsWindow.GetHostingBlock(phase, busy, running);
            if (expected == null) Assert.That(reason, Is.Null);
            else Assert.That(reason, Does.Contain(expected));
        }

        [Test]
        public void SharedHistorySortsAndFavoriteRemovalKeepsTheVisit()
        {
            string profile = Path.Combine(Path.GetTempPath(), "CodeTogetherConnections-" + Guid.NewGuid().ToString("N"));
            string visited = Path.Combine(profile, "visited");
            Directory.CreateDirectory(visited);
            var store = new SavedConnectionStore(profile);
            try
            {
                string first = "ws://studio.local:8080";
                string latest = "wss://studio.local/team";
                string initialFile = Path.Combine(visited, SavedConnectionStore.Filename(first));
                string latestFile = Path.Combine(visited, SavedConnectionStore.Filename(latest));
                File.WriteAllText(initialFile, "{\"url\":\"ws://studio.local:8080\",\"name\":\"First\",\"sessionId\":\"old\",\"visitedAt\":1000}");
                File.WriteAllText(latestFile, "{\"url\":\"wss://studio.local/team\",\"name\":\"Latest\",\"sessionId\":\"new\",\"visitedAt\":2000}");

                var history = store.Read(false);
                Assert.That(history.Count, Is.EqualTo(2));
                Assert.That(history[0].url, Is.EqualTo(latest));
                store.SetFavorite(history[0]);
                store.SetFavorite(history[0]);
                Assert.That(store.Read(true).Count, Is.EqualTo(1));
                store.Remove(latest, false);
                Assert.That(store.Read(false)[0].url, Is.EqualTo(first));
                Assert.That(store.Read(true)[0].url, Is.EqualTo(latest));
                store.SetFavorite(history[1]);
                store.Remove(first, true);
                Assert.That(store.Read(false)[0].url, Is.EqualTo(first));
                Assert.That(store.Read(true).Count, Is.EqualTo(1));
            }
            finally
            {
                Directory.Delete(profile, true);
            }
        }

        [Test]
        public void EndpointsUseSharedPerspectiveCanonicalAddresses()
        {
            Assert.That(SavedConnectionStore.Normalize("ws://Studio.Local:80/"), Is.EqualTo("ws://studio.local"));
            Assert.That(SavedConnectionStore.Normalize("wss://example.com:443/team"), Is.EqualTo("wss://example.com/team"));
            Assert.That(SavedConnectionStore.Normalize("ws://[2001:db8::1]:8080/"), Is.EqualTo("ws://[2001:db8::1]:8080"));
            Assert.That(SavedConnectionStore.Normalize("ws://studio.local:0"), Is.Null);
            Assert.That(SavedConnectionStore.Normalize("ws://user:secret@studio.local"), Is.Null);
            Assert.That(SavedConnectionStore.Normalize("wss://studio.local/path?token=secret"), Is.Null);
        }

        [Test]
        public void ConnectionPreferencesShareTheProfileAndLegacyCannotReplaceAnExistingValue()
        {
            string profile = Path.Combine(Path.GetTempPath(), "CodeTogetherPreferences-" + Guid.NewGuid().ToString("N"));
            var unity = new SharedConnectionPreferences(profile);
            var otherAdapter = new SharedConnectionPreferences(profile);
            try
            {
                Assert.That(unity.Write(SharedConnectionPreferences.LastEndpoint, "ws://studio.local:8080"), Is.True);
                Assert.That(otherAdapter.Read(SharedConnectionPreferences.LastEndpoint), Is.EqualTo("ws://studio.local:8080"));
                Assert.That(unity.Write(SharedConnectionPreferences.LastEndpoint, "ws://previous.local", false), Is.False);
                Assert.That(otherAdapter.Write(SharedConnectionPreferences.RuntimeFolder, "E:/Shared Perspective/server"), Is.True);
                Assert.That(unity.Read(SharedConnectionPreferences.RuntimeFolder), Is.EqualTo("E:/Shared Perspective/server"));
                Assert.That(unity.Read(SharedConnectionPreferences.LastEndpoint), Is.EqualTo("ws://studio.local:8080"));
                Assert.That(unity.Write(SharedConnectionPreferences.SceneChat, "true"), Is.True);
                Assert.That(otherAdapter.Read(SharedConnectionPreferences.SceneChat), Is.EqualTo("true"));
                Assert.That(otherAdapter.Write(SharedConnectionPreferences.SceneChat, "false"), Is.True);
                Assert.That(unity.Read(SharedConnectionPreferences.SceneChat), Is.EqualTo("false"));
                Assert.That(otherAdapter.Write(SharedConnectionPreferences.ChatAtBottom, "true"), Is.True);
                Assert.That(unity.Read(SharedConnectionPreferences.ChatAtBottom), Is.EqualTo("true"));
                Assert.That(unity.Read(SharedConnectionPreferences.SceneChat), Is.EqualTo("false"));
            }
            finally
            {
                if (Directory.Exists(profile)) Directory.Delete(profile, true);
            }
        }

        [TestCase(false, true, AdapterTab.User, false)]
        [TestCase(true, false, AdapterTab.User, false)]
        [TestCase(true, true, AdapterTab.User, true)]
        [TestCase(true, true, AdapterTab.Misc, true)]
        [TestCase(true, true, AdapterTab.Chat, false)]
        internal void ChatFooterShowsOnlyDuringAnEnabledSession(bool active, bool enabled, AdapterTab tab, bool visible)
        {
            Assert.That(DrawingSettingsWindow.ShowChatFooter(active, enabled, tab), Is.EqualTo(visible));
        }

        [Test]
        public void HostedHistoryMatchesSessionIdentityAndPreservesAutomaticPort()
        {
            string profile = Path.Combine(Path.GetTempPath(), "CodeTogetherHosted-" + Guid.NewGuid().ToString("N"));
            string hosted = Path.Combine(profile, "hosted");
            Directory.CreateDirectory(hosted);
            try
            {
                var history = new HostedConnectionHistory(profile, Path.Combine(profile, "sessions"));
                var saved = new SavedConnection { url = "ws://127.0.0.1:8080", name = "Studio", sessionId = Guid.NewGuid().ToString("D") };
                File.WriteAllText(Path.Combine(hosted, saved.sessionId + ".json"), "{\"name\":\"Studio\",\"port\":0}");
                Assert.That(history.Find(saved).port, Is.Zero);
                Assert.That(history.Find(saved).maxUsers, Is.EqualTo(16));
                File.WriteAllText(Path.Combine(hosted, saved.sessionId + ".json"), "{\"name\":\"Studio\",\"port\":0,\"maxUsers\":8}");
                Assert.That(history.Find(saved).maxUsers, Is.EqualTo(8));
                File.WriteAllText(Path.Combine(hosted, saved.sessionId + ".json"), "{\"name\":\"Studio\",\"port\":0,\"maxUsers\":48}");
                Assert.That(history.Find(saved).maxUsers, Is.EqualTo(48));
                saved.sessionId = Guid.NewGuid().ToString("D");
                Assert.That(history.Find(saved), Is.Null);
            }
            finally { Directory.Delete(profile, true); }
        }

        [Test]
        public void LegacyHostRequiresMatchingLocalVisitDuringItsLifetime()
        {
            string profile = Path.Combine(Path.GetTempPath(), "CodeTogetherHosted-" + Guid.NewGuid().ToString("N"));
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var saved = new SavedConnection { url = "ws://127.0.0.1:8080", name = "Studio", sessionId = Guid.NewGuid().ToString("D"), visitedAt = now };
            var host = new ManagedServerRecord { Name = "Studio", Status = "8080", Started = DateTimeOffset.FromUnixTimeMilliseconds(now - 1000).UtcDateTime.Ticks };
            var managed = new System.Collections.Generic.List<ManagedServerRecord> { host };
            var history = new HostedConnectionHistory(profile, Path.Combine(profile, "sessions"));
            try
            {
                history.ImportLegacy(saved, managed);
                Assert.That(history.Find(saved), Is.Null);
                host.StopRequestedAt = DateTimeOffset.FromUnixTimeMilliseconds(now + 1000).UtcDateTime.Ticks;
                history.ImportLegacy(saved, managed);
                Assert.That(history.Find(saved).port, Is.EqualTo(8080));
                saved.sessionId = Guid.NewGuid().ToString("D");
                saved.visitedAt = now + 2000;
                history.ImportLegacy(saved, managed);
                Assert.That(history.Find(saved), Is.Null);
            }
            finally
            {
                if (Directory.Exists(profile)) Directory.Delete(profile, true);
            }
        }

        [Test]
        public void StatusAcceptsServerGreetingsAndRejectsUnrelatedMessages()
        {
            const string greeting = "{\"type\":\"session.info\",\"route\":\"sender\",\"data\":{\"sessionId\":\"a6021821-8857-4b80-b293-ca3b76006636\",\"name\":\"Studio\",\"passwordRequired\":true,\"clientCount\":2}}";
            SavedConnectionProbe.ServerInfo status = SavedConnectionProbe.ReadGreeting(greeting);
            Assert.That(status.clientCount, Is.EqualTo(2));
            Assert.That(status.userCount, Is.Null);
            Assert.That(SavedConnectionProbe.ReadGreeting(greeting.Replace("\"clientCount\":2", "\"clientCount\":2,\"userCount\":1")).userCount, Is.EqualTo(1));
            Assert.That(SavedConnectionProbe.ReadGreeting(greeting.Replace("\"clientCount\":2", "\"clientCount\":2,\"userCount\":-1")).userCount, Is.Null);
            Assert.That(status.passwordRequired, Is.True);
            Assert.That(status.maxUsers, Is.Null);
            Assert.That(SavedConnectionProbe.ReadGreeting(greeting.Replace("\"clientCount\":2", "\"clientCount\":2,\"maxUsers\":8")).maxUsers, Is.EqualTo(8));
            Assert.That(SavedConnectionProbe.ReadGreeting(greeting.Replace("session.info", "chat")), Is.Null);
            Assert.That(SavedConnectionProbe.ReadGreeting(greeting.Replace(",\"clientCount\":2", "")), Is.Null);
            Assert.That(SavedConnectionProbe.ReadGreeting("not JSON"), Is.Null);
        }
    }
}
