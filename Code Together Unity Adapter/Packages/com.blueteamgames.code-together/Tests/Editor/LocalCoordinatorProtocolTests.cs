using NUnit.Framework;

namespace BlueTeamGames.CodeTogether.Tests
{
    public sealed class LocalCoordinatorProtocolTests
    {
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
            string json = LocalCoordinatorProtocol.Write(new CoordinatorFrame { id = 1, op = "join", options = new CoordinatorJoin() });
            Assert.That(json, Does.Not.Contain("url"));
            Assert.That(json, Does.Not.Contain("password"));
            CoordinatorFrame message = LocalCoordinatorProtocol.Read<CoordinatorFrame>(json);
            Assert.That(message.options.ownerApp, Is.EqualTo("unity"));
            Assert.That(message.options.capabilities, Is.EqualTo(new[] { "chat", "activity" }));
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
