using NUnit.Framework;

namespace BlueTeamGames.CodeTogether.Tests
{
    public sealed class LocalCoordinatorProtocolTests
    {
        [Test]
        public void DefaultAiUsesSelectedModelAndNamedCommandsCanAddressAnother()
        {
            static System.Threading.Tasks.Task<string> Reply(string prompt) => System.Threading.Tasks.Task.FromResult(prompt);
            using var chat = LocalAiChat.Register("ChatGPT", "Unity Assistant", Reply);
            using var claude = LocalAiChat.Register("Claude", "Scene Reviewer", Reply);
            using var gemini = LocalAiChat.Register("Gemini", "", Reply);
            Assert.That(LocalAiChat.Find("aI", null)?.Nickname, Is.EqualTo("Unity Assistant"));
            Assert.That(LocalAiChat.Find("Ai", "SCENE REVIEWER")?.Model, Is.EqualTo("Claude"));
            Assert.That(LocalAiChat.Find("UNITY ASSISTANT", "Scene Reviewer")?.Model, Is.EqualTo("ChatGPT"));
            Assert.That(LocalAiChat.Find("gemini", null)?.Nickname, Is.EqualTo("Gemini"));
            Assert.Throws<System.ArgumentException>(() => LocalAiChat.Register("Grok", "scene reviewer", Reply));
            Assert.Throws<System.ArgumentException>(() => LocalAiChat.Register("Grok", "aI", Reply));
            claude.Dispose();
            Assert.That(LocalAiChat.Find("AI", "Scene Reviewer"), Is.Null);
            Assert.That(LocalAiChat.Find("Ai", "Unity Assistant")?.Model, Is.EqualTo("ChatGPT"));
        }

        [Test]
        public async System.Threading.Tasks.Task SuccessfulAgentReplyPublishesScenePreviewAndFailureLeavesItAlone()
        {
            long startingId = LocalAiChat.LatestReply.Id;
            using var success = LocalAiChat.Register("Toast test", _ => System.Threading.Tasks.Task.FromResult("A reply"));
            using var failure = LocalAiChat.Register("Error test", _ => throw new System.InvalidOperationException("Not a reply"));
            string visible = null;
            await LocalAiChat.Find("Toast test", null).Ask("Prompt", value => visible = value);
            Assert.That(visible, Is.EqualTo("A reply"));
            Assert.That(LocalAiChat.LatestReply, Is.EqualTo((startingId + 1, "Toast test", "A reply")));
            await LocalAiChat.Find("Error test", null).Ask("Prompt", value => visible = value);
            Assert.That(visible, Is.EqualTo("The local AI request failed."));
            Assert.That(LocalAiChat.LatestReply.Id, Is.EqualTo(startingId + 1));
        }

        [Test]
        public void OriginalPingImportsWithSamplesAvailableForWindowsPlayback()
        {
            const string path = "Packages/com.blueteamgames.code-together/Editor/Sounds/Ping/bong_001.ogg";
            var clip = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.AudioClip>(path);
            Assert.That(clip != null, Is.True);
            Assert.That(clip.length, Is.EqualTo(0.123f).Within(0.01f));
            if (clip.loadState == UnityEngine.AudioDataLoadState.Unloaded) Assert.That(clip.LoadAudioData(), Is.True);
            var samples = new float[clip.samples * clip.channels];
            Assert.That(clip.GetData(samples, 0), Is.True);
            Assert.That(System.Array.Exists(samples, sample => System.Math.Abs(sample) > 0.5f), Is.True);
        }

        [Test]
        public void OriginalPingWindowsBufferContainsTheCueBetweenSilentPadding()
        {
            const string path = "Packages/com.blueteamgames.code-together/Editor/Sounds/Ping/bong_001.wav.bytes";
            var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.TextAsset>(path);
            Assert.That(asset != null, Is.True);
            byte[] wave = asset.bytes;
            Assert.That(WindowsNotificationAudio.Duration(wave), Is.EqualTo(0.393).Within(0.001));
            int start = 44 + 5292 * sizeof(short);
            int end = wave.Length - 6615 * sizeof(short);
            for (int i = 44; i < start; i++) Assert.That(wave[i], Is.Zero);
            for (int i = end; i < wave.Length; i++) Assert.That(wave[i], Is.Zero);
            bool audible = false;
            for (int i = start; i < end; i += sizeof(short))
                audible |= System.Math.Abs((int)System.BitConverter.ToInt16(wave, i)) > 16000;
            Assert.That(audible, Is.True);
        }

        [Test]
        public void NotificationWavePreservesChannelsAndAppliesOnlyConfiguredVolume()
        {
            byte[] wave = WindowsNotificationAudio.EncodeWave(new[] { 1f, -1f, 0.5f, 0f }, 2, 24000, 0.5f);
            Assert.That(System.Text.Encoding.ASCII.GetString(wave, 0, 4), Is.EqualTo("RIFF"));
            Assert.That(System.Text.Encoding.ASCII.GetString(wave, 8, 4), Is.EqualTo("WAVE"));
            Assert.That(System.BitConverter.ToInt16(wave, 22), Is.EqualTo(2));
            Assert.That(System.BitConverter.ToInt32(wave, 24), Is.EqualTo(24000));
            Assert.That(System.BitConverter.ToInt32(wave, 40), Is.EqualTo(8));
            Assert.That(System.BitConverter.ToInt16(wave, 44), Is.EqualTo(16384));
            Assert.That(System.BitConverter.ToInt16(wave, 46), Is.EqualTo(-16384));
            Assert.That(System.BitConverter.ToInt16(wave, 48), Is.EqualTo(8192));
            Assert.That(System.BitConverter.ToInt16(wave, 50), Is.Zero);
            WindowsNotificationAudio.ScaleWave(wave, 0.25f);
            Assert.That(System.BitConverter.ToInt32(wave, 40), Is.EqualTo(8));
            Assert.That(System.BitConverter.ToInt16(wave, 44), Is.EqualTo(4096));
            Assert.That(System.BitConverter.ToInt16(wave, 46), Is.EqualTo(-4096));
        }

        [Test]
        public void AudioTreatsReloadAsTheSameSessionAndReportsRealMembershipChanges()
        {
            var audio = new NotificationSession("original");
            var state = new CoordinatorState { phase = "active", app = "idle", server = new CoordinatorServer { sessionId = "original" } };
            Assert.That(audio.Observe(null, true, out _, out _), Is.False);
            Assert.That(audio.Observe(state, true, out _, out _), Is.False);
            state.app = "reconnecting";
            Assert.That(audio.Observe(state, false, out _, out _), Is.False);
            state.app = "joined";
            Assert.That(audio.Observe(state, false, out bool joined, out bool left), Is.True);
            Assert.That(joined || left, Is.False);
            Assert.That(audio.Id, Is.EqualTo("original"));

            Assert.That(audio.Observe(new CoordinatorState { phase = "idle" }, false, out joined, out left), Is.True);
            Assert.That(left, Is.True);
            Assert.That(joined, Is.False);
            Assert.That(audio.Observe(state, false, out joined, out left), Is.True);
            Assert.That(joined, Is.True);
            Assert.That(left, Is.False);
            state.server.sessionId = "another";
            Assert.That(audio.Observe(state, false, out joined, out left), Is.True);
            Assert.That(joined && left, Is.True);
        }

        [Test]
        public void AudioPreferencesShareIndependentClipAndVolumeKeys()
        {
            string profile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "CodeTogetherAudio-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                var store = new SharedConnectionPreferences(profile);
                var writer = new SharedAudioPreferences(store);
                var reader = new SharedAudioPreferences(new SharedConnectionPreferences(profile));
                Assert.That(writer.SaveClip(AdapterSound.Join, "question_003.ogg"), Is.True);
                Assert.That(writer.SaveVolume(AdapterSound.Ping, 0.25f), Is.True);
                Assert.That(writer.SaveVolume(AdapterSound.Disconnect, 0f), Is.True);
                Assert.That(writer.SaveVolume(AdapterSound.Ping, 0.5f, false), Is.False);
                Assert.That(writer.SaveVolume(AdapterSound.Ping, float.NaN), Is.False);
                Assert.That(store.Read("code-together.audio.join.clip"), Is.EqualTo("question_003.ogg"));
                Assert.That(store.ReadJson("code-together.audio.ping.volume"), Is.EqualTo("0.25"));
                Assert.That(reader.Clip(AdapterSound.Join), Is.EqualTo("question_003.ogg"));
                Assert.That(reader.Volume(AdapterSound.Join), Is.EqualTo(SharedAudioPreferences.DefaultVolume));
                Assert.That(reader.Volume(AdapterSound.Ping), Is.EqualTo(0.25f));
                Assert.That(reader.Volume(AdapterSound.Disconnect), Is.Zero);
            }
            finally
            {
                if (System.IO.Directory.Exists(profile)) System.IO.Directory.Delete(profile, true);
            }
        }

        [Test]
        public void ScenePingRequiresAnAttributedTargetedMessageAndFiniteCoordinates()
        {
            var message = new CoordinatorSessionMessage { type = ScenePingMessage.Event, route = "target", sourceUserId = 7,
                data = new CoordinatorSessionPayload { scene = "22aae828220741259263c877935836af", x = 4f, y = 0f, z = -1.25f } };
            var wire = LocalCoordinatorProtocol.Read<CoordinatorSessionMessage>(LocalCoordinatorProtocol.Write(message));
            Assert.That(ScenePingMessage.TryRead(wire, out ScenePingMessage ping), Is.True);
            Assert.That(ping.UserId, Is.EqualTo(7));
            Assert.That(ping.Position.z, Is.EqualTo(-1.25f));
            wire.data.x = float.NaN;
            Assert.That(ScenePingMessage.TryRead(wire, out _), Is.False);
            wire.data.x = 4f;
            wire.route = "others";
            Assert.That(ScenePingMessage.TryRead(wire, out _), Is.False);
            wire.route = "target";
            wire.data.scene = "different-scene";
            Assert.That(ScenePingMessage.TryRead(wire, out _), Is.False);
        }

        [Test]
        public void SceneViewPoseRoundTripsTransformAndRequiresAnAttributedValidPose()
        {
            const string scene = "22aae828220741259263c877935836af";
            var message = SceneViewPose.Publish(scene, new UnityEngine.Vector3(4f, 0f, -5f), new UnityEngine.Quaternion(0f, 0.6f, 0f, 0.8f));
            Assert.That(message.route, Is.EqualTo("server"));
            message.route = "target";
            message.sourceUserId = 7;
            message.sourceClientId = 11;
            var wire = LocalCoordinatorProtocol.Read<CoordinatorSessionMessage>(LocalCoordinatorProtocol.Write(message));
            Assert.That(SceneViewPose.TryRead(wire, out SceneViewPose pose), Is.True);
            Assert.That(pose.UserId, Is.EqualTo(7));
            Assert.That(pose.ClientId, Is.EqualTo(11));
            Assert.That(pose.Scene, Is.EqualTo(scene));
            Assert.That(pose.Position.z, Is.EqualTo(-5f));
            Assert.That(pose.Rotation.y, Is.EqualTo(0.6f).Within(0.0001f));
            wire.data.qw = 0f;
            Assert.That(SceneViewPose.TryRead(wire, out _), Is.False);
            wire.data.qw = 0.8f;
            wire.data.x = float.PositiveInfinity;
            Assert.That(SceneViewPose.TryRead(wire, out _), Is.False);
            wire.data = new CoordinatorSessionPayload { scene = scene, removed = true };
            Assert.That(SceneViewPose.TryRead(wire, out SceneViewPose removal), Is.True);
            Assert.That(removal.Removed, Is.True);
            wire.sourceClientId = null;
            Assert.That(SceneViewPose.TryRead(wire, out _), Is.False);
            Assert.That(SceneViewPose.Publish(string.Empty, default, default).data.x, Is.Null);
        }

        [Test]
        public void SceneViewSmoothingIsFrameRateIndependentAndZeroSnaps()
        {
            float singleStep = SceneViewPose.LerpWeight(14f, 0.1f);
            float halfStep = SceneViewPose.LerpWeight(14f, 0.05f);
            Assert.That(1f - (1f - halfStep) * (1f - halfStep), Is.EqualTo(singleStep).Within(0.0001f));
            Assert.That(SceneViewPose.LerpWeight(18f, 0.1f), Is.GreaterThan(singleStep));
            Assert.That(SceneViewPose.LerpWeight(0f, 0.1f), Is.EqualTo(1f));
        }

        [Test]
        public void ReloadChatHistoryRoundTripsAndRequiresTheSameSessionAndUser()
        {
            var snapshot = new ReloadChatHistory
            {
                SessionId = "current",
                UserId = 4,
                Lines = new[] { new SessionChatLine(4, "Author", "#123456", "Line one\nLine two"), SessionChatLine.Server("Pong"),
                    new SessionChatLine(4, "Author", "#123456", "Local response", "Studio Assistant") }
            };
            ReloadChatHistory restored = LocalCoordinatorProtocol.Read<ReloadChatHistory>(LocalCoordinatorProtocol.Write(snapshot));
            var state = new CoordinatorState { phase = "active", app = "joined", server = new CoordinatorServer { sessionId = "current" } };
            Assert.That(restored.Matches(state, 4), Is.True);
            Assert.That(restored.Matches(state, 5), Is.False);
            Assert.That(restored.Lines[0].Text, Is.EqualTo("Line one\nLine two"));
            Assert.That(restored.Lines[0].Name, Is.EqualTo("Author"));
            Assert.That(restored.Lines[0].Color, Is.EqualTo("#123456"));
            Assert.That(restored.Lines[1].Name, Is.EqualTo("Server"));
            Assert.That(restored.Lines[1].AiNickname, Is.Null);
            Assert.That(restored.Lines[2].AiNickname, Is.EqualTo("Studio Assistant"));
            state.app = "idle";
            Assert.That(restored.Matches(state, 4), Is.False);
            state.app = "joined";
            state.server.sessionId = "different";
            Assert.That(restored.Matches(state, 4), Is.False);
        }

        [Test]
        public void ChatActivityExpiresAfterTwentySecondsWithoutEdits()
        {
            var tracked = new EditorActivityTracker();
            Assert.That(tracked.Sample(0, true, 10, true), Is.EqualTo("idle"));
            tracked.NoteChat(2);
            Assert.That(tracked.Sample(21.9, true, 11, true), Is.EqualTo("chat"));
            Assert.That(tracked.Sample(22, true, 12, true), Is.EqualTo("idle"));
            tracked.NoteChat(24);
            Assert.That(tracked.Sample(25, true, 13, true), Is.EqualTo("chat"));
            Assert.That(tracked.Sample(25.5, true, 14), Is.EqualTo("engine"));
        }

        [Test]
        public void UnityEngineActivityExpiresAndUnfocusedInputDoesNotKeepItAlive()
        {
            var tracked = new EditorActivityTracker();
            Assert.That(tracked.Sample(0, true, 10), Is.EqualTo("idle"));
            Assert.That(tracked.Sample(1, true, 11), Is.EqualTo("engine"));
            Assert.That(tracked.Sample(15.9, true, 11), Is.EqualTo("engine"));
            Assert.That(tracked.Sample(16, true, 12), Is.EqualTo("engine"));
            Assert.That(tracked.Sample(30.9, true, 12), Is.EqualTo("engine"));
            Assert.That(tracked.Sample(31, true, 12), Is.EqualTo("idle"));
            Assert.That(tracked.Sample(32, false, 13), Is.EqualTo("idle"));
            Assert.That(tracked.Sample(33, true, 13), Is.EqualTo("idle"));
            Assert.That(tracked.Sample(34, true, 14), Is.EqualTo("engine"));
            Assert.That(tracked.Sample(35, false, 15), Is.EqualTo("idle"));
        }

        [Test]
        public void ChatHistoryUpdatesByUserIdAndKeepsServerAndDepartedAuthors()
        {
            var history = new[] { new SessionChatLine(2, "Old Name", "#123456", "First"),
                new SessionChatLine(3, "Old Name", "#654321", "Second"), SessionChatLine.Server("Pong"),
                new SessionChatLine(2, "Old Name", "#123456", "Local response", "Studio Assistant") };
            var people = new[] { new CoordinatorParticipant { userId = 2, username = "New Name", color = "#ABCDEF" } };
            SessionChatLine[] updated = LocalCoordinatorClient.RefreshChatAuthors(history, people);

            Assert.That(updated[0].Name, Is.EqualTo("New Name"));
            Assert.That(updated[0].Color, Is.EqualTo("#ABCDEF"));
            Assert.That(updated[0].Text, Is.SameAs(history[0].Text));
            Assert.That(updated[1], Is.SameAs(history[1]));
            Assert.That(updated[2], Is.SameAs(history[2]));
            Assert.That(updated[3].Color, Is.EqualTo(updated[0].Color));
            Assert.That(updated[3].AiNickname, Is.EqualTo("Studio Assistant"));
            Assert.That(LocalCoordinatorClient.RefreshChatAuthors(updated, people), Is.SameAs(updated));
        }

        [Test]
        public void SessionColorCanBeReusedByItsOwnerButNotAnotherParticipant()
        {
            var people = new[] { new CoordinatorParticipant { userId = 1, color = "#123456" },
                new CoordinatorParticipant { userId = 2, color = "#aBcDeF" } };
            Assert.That(DrawingSettingsWindow.SessionColorIsAvailable(people, 1, "#123456"), Is.True);
            Assert.That(DrawingSettingsWindow.SessionColorIsAvailable(people, 1, "#ABCDEF"), Is.False);
            Assert.That(DrawingSettingsWindow.SessionColorIsAvailable(people, 1, "#654321"), Is.True);
        }

        [Test]
        public void ReloadResumeUsesSessionIdentityWithoutACredential()
        {
            const string sessionId = "1b49d366-32b2-48e1-8b08-45db8a9d25a2";
            string request = LocalCoordinatorProtocol.Write(new CoordinatorRequest
            {
                op = "join",
                options = new CoordinatorJoin { sessionId = sessionId }
            });
            Assert.That(request, Does.Contain(sessionId));
            Assert.That(request, Does.Not.Contain("password"));
            Assert.That(request, Does.Not.Contain("url"));
            Assert.That(SessionChatLine.Server("Pong").Name, Is.EqualTo("Server"));
        }

        [Test]
        public void SlashCommandsAcceptQuotedAndUnquotedNames()
        {
            Assert.That(SessionChatCommands.TryParse("/\"target\" 27 \"Hello there\"", out string command, out string rest), Is.True);
            Assert.That(command, Is.EqualTo("target"));
            Assert.That(rest, Is.EqualTo("27 \"Hello there\""));
            Assert.That(SessionChatCommands.TryParse("/ping", out command, out rest), Is.True);
            Assert.That(command, Is.EqualTo("ping"));
            Assert.That(rest, Is.Empty);
            Assert.That(SessionChatCommands.TryParse("/AI \"Build failed\"", out command, out rest), Is.True);
            Assert.That(command, Is.EqualTo("AI"));
            Assert.That(rest, Is.EqualTo("\"Build failed\""));
            Assert.That(SessionChatCommands.TryParse("/\"Studio Assistant\" \"Explain the build\"", out command, out rest), Is.True);
            Assert.That(command, Is.EqualTo("Studio Assistant"));
            Assert.That(rest, Is.EqualTo("\"Explain the build\""));
            Assert.That(SessionChatCommands.TryParse("/\"ping", out _, out _), Is.False);
            Assert.That(SessionChatCommands.TryParse("hello", out _, out _), Is.False);
        }

        [Test]
        public void UsernameUpdateUsesTheSharedSessionProfileMessage()
        {
            var frame = new CoordinatorRequest
            {
                op = "send",
                message = new CoordinatorSessionMessage { data = new CoordinatorSessionPayload { username = "New name" } }
            };
            string json = LocalCoordinatorProtocol.Write(frame);
            Assert.That(json, Does.Contain("\"op\":\"send\""));
            Assert.That(json, Does.Contain("\"type\":\"user.profile.update\""));
            Assert.That(json, Does.Contain("\"route\":\"server\""));
            Assert.That(json, Does.Contain("\"username\":\"New name\""));
            Assert.That(json, Does.Not.Contain("\"color\""));
        }

        [Test]
        public void ChatReadsOnlyValidServerMessages()
        {
            const string frame = "{\"type\":\"message\",\"message\":{\"type\":\"chat.message\",\"sourceUserId\":7,\"data\":{\"text\":\" Hello \"}}}";
            CoordinatorSessionMessage message = CoordinatorChatEvent.Parse(frame);
            Assert.That(message.sourceUserId, Is.EqualTo(7));
            Assert.That(message.data.text, Is.EqualTo(" Hello "));
            Assert.That(CoordinatorChatEvent.Parse(frame.Replace("chat.message", "user.profile")), Is.Null);
            Assert.That(CoordinatorChatEvent.Parse(frame.Replace(" Hello ", " ")), Is.Null);
            Assert.That(CoordinatorChatEvent.Parse(frame.Replace("{\"text\":\" Hello \"}", "\"not a text object\"")), Is.Null);
            Assert.That(SessionChatLine.IsValid(new string('x', SessionChatLine.MaxLength + 1)), Is.False);
        }

        [Test]
        public void SessionRosterKeepsUsersGroupedAcrossApps()
        {
            const string json = "{\"type\":\"roster\",\"users\":[{\"userId\":17,\"username\":\"Morgan\",\"color\":\"#2951a0\",\"activity\":\"engine\",\"participantKind\":\"human\",\"clients\":[{\"ownerApp\":\"unity\"},{\"ownerApp\":\"vscode\"},{\"ownerApp\":\"unity\"}]}]}";
            CoordinatorFrame frame = LocalCoordinatorProtocol.Read<CoordinatorFrame>(json);
            Assert.That(frame.users.Length, Is.EqualTo(1));
            Assert.That(frame.users[0].userId, Is.EqualTo(17));
            Assert.That(frame.users[0].username, Is.EqualTo("Morgan"));
            Assert.That(frame.users[0].color, Is.EqualTo("#2951a0"));
            Assert.That(frame.users[0].activity, Is.EqualTo("engine"));
            Assert.That(DrawingSettingsWindow.FormatParticipantApps(frame.users[0].clients), Is.EqualTo("Unity · VS Code"));
        }

        [Test]
        public void HandshakeMatchesTheNodeCoordinator()
        {
            byte[] key = LocalCoordinatorProtocol.DeriveKey(new string('1', 64));
            string clientNonce = new string('2', 64);
            string serverNonce = new string('3', 64);
            string proof = LocalCoordinatorProtocol.Proof(key, "server", clientNonce, serverNonce);

            Assert.That(LocalCoordinatorProtocol.PipeName(key), Is.EqualTo("shared-perspective-42652b1ee3c39a2daefc08b170c88cac"));
            Assert.That(proof, Is.EqualTo("1d6c3d07fb872f2e34664968e3bd1f0e1951bace5850cb30d5e026c7575398ab"));
            Assert.That(LocalCoordinatorProtocol.ProofMatches(proof, proof), Is.True);
            Assert.That(LocalCoordinatorProtocol.ProofMatches(proof, LocalCoordinatorProtocol.Proof(key, "app", clientNonce, serverNonce)), Is.False);
        }

        [Test]
        public void JoinCurrentOmitsEndpointAndPassword()
        {
            string json = LocalCoordinatorProtocol.Write(new CoordinatorRequest { id = 1, op = "join", options = new CoordinatorJoin() });
            Assert.That(json, Does.Not.Contain("url"));
            Assert.That(json, Does.Not.Contain("password"));
            CoordinatorRequest message = LocalCoordinatorProtocol.Read<CoordinatorRequest>(json);
            Assert.That(message.options.ownerApp, Is.EqualTo("unity"));
            Assert.That(message.options.capabilities, Is.EqualTo(new[] { "chat", "activity" }));
        }

        [Test]
        public void UnrelatedSessionMessagePayloadDoesNotInterruptRosterUpdates()
        {
            const string json = "{\"type\":\"message\",\"message\":{\"type\":\"chat.message\",\"route\":\"all\",\"data\":\"Hello\"}}";
            Assert.That(LocalCoordinatorProtocol.Read<CoordinatorFrame>(json).type, Is.EqualTo("message"));
        }

        [Test]
        public void ParsesSessionStateWithExtraCoordinatorFields()
        {
            const string json = "{\"type\":\"state\",\"state\":{\"phase\":\"active\",\"app\":\"idle\",\"server\":{\"name\":\"Studio\",\"url\":\"ws://localhost:8080\",\"sessionId\":\"example\"}}}";
            CoordinatorFrame message = LocalCoordinatorProtocol.Read<CoordinatorFrame>(json);
            Assert.That(message.state.phase, Is.EqualTo("active"));
            Assert.That(message.state.app, Is.EqualTo("idle"));
            Assert.That(message.state.server.name, Is.EqualTo("Studio"));
        }
    }
}
