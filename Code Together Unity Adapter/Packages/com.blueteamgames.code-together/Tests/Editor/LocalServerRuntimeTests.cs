using System;
using System.Diagnostics;
using System.IO;
using NUnit.Framework;

namespace BlueTeamGames.CodeTogether.Tests
{
    public sealed class LocalServerRuntimeTests
    {
        [Test]
        public void LeavingStopsOnlyTheMatchingHostedSession()
        {
            string id = Guid.NewGuid().ToString("D");
            var host = new ManagedServerRecord { SessionId = id, Status = "8090", Running = true };
            var session = new CoordinatorServer { sessionId = id, url = "ws://127.0.0.1:8090" };
            Assert.That(ManagedServerCatalog.IsHostingSession(host, session, ""), Is.True);
            session.sessionId = Guid.NewGuid().ToString("D");
            Assert.That(ManagedServerCatalog.IsHostingSession(host, session, ""), Is.False);
            session.sessionId = id;
            host.Standalone = true;
            Assert.That(ManagedServerCatalog.IsHostingSession(host, session, ""), Is.False);
        }

        [TestCase("Team Session", 0, true)]
        [TestCase(" Team Session ", 65535, true)]
        [TestCase(" ", 8080, false)]
        [TestCase("Team\nSession", 8080, false)]
        [TestCase("Team Session", -1, false)]
        [TestCase("Team Session", 65536, false)]
        public void ValidatesServerNameAndPort(string name, int port, bool isValid)
        {
            Assert.That(ManagedServerCatalog.Validate(name, port) == null, Is.EqualTo(isValid));
        }

        [Test]
        public void HiddenLaunchKeepsPasswordOutOfArgumentsAndManifest()
        {
            string root = Path.Combine(Path.GetTempPath(), "Code Together Runtime " + Guid.NewGuid().ToString("N"));
            string server = Path.Combine(root, "Shared Perspective", "server");
            string source = Path.Combine(server, "src");
            string tsx = Path.Combine(server, "node_modules", "tsx", "dist");
            Directory.CreateDirectory(source);
            Directory.CreateDirectory(tsx);
            string sharedServer = Path.Combine(source, "SharedServer.ts");
            string coordinator = Path.Combine(source, "local-session.ts");
            string loader = Path.Combine(tsx, "loader.mjs");
            try
            {
                File.WriteAllText(sharedServer, "");
                File.WriteAllText(coordinator, "");
                Assert.That(LocalServerRuntime.Locate(root), Is.Null);
                File.WriteAllText(loader, "");

                LocalServerRuntime runtime = LocalServerRuntime.Locate(root);
                Assert.That(runtime.ServerDirectory, Is.EqualTo(server));
                ProcessStartInfo command = runtime.ServerCommand("C:\\Package\\ManagedServer.mjs", "C:\\Local Data\\Server", 0, "Our \"Session\"", "test-secret", 8);
                Assert.That(command.CreateNoWindow, Is.True);
                Assert.That(command.UseShellExecute, Is.False);
                Assert.That(command.Arguments, Does.Contain("\"0\" \"Our \\\"Session\\\"\""));
                Assert.That(command.Arguments, Does.EndWith(" \"8\""));
                Assert.That(ManagedServerCatalog.Validate("Our Session", 0, 1), Is.Not.Null);
                Assert.That(ManagedServerCatalog.Validate("Our Session", 0, 2), Is.Null);
                Assert.That(ManagedServerCatalog.Validate("Our Session", 0, 16), Is.Null);
                Assert.That(ManagedServerCatalog.Validate("Our Session", 0, 48), Is.Null);
                Assert.That(command.Arguments, Does.Not.Contain("standalone"));
                Assert.That(command.Arguments, Does.Not.Contain("test-secret"));
                Assert.That(command.EnvironmentVariables["CODE_TOGETHER_SERVER_PASSWORD"], Is.EqualTo("test-secret"));
                Assert.That(runtime.CoordinatorCommand().Arguments, Does.Contain("local-session.ts"));
                Assert.That(runtime.CoordinatorCommand().EnvironmentVariables.ContainsKey("CODE_TOGETHER_SERVER_PASSWORD"), Is.False);
                Assert.That(LocalCoordinatorProtocol.Write(new ManagedServerRecord { Name = "Our Session" }), Does.Not.Contain("password").IgnoreCase);
                Assert.That(LocalServerRuntime.Quote("C:\\Local Data\\"), Is.EqualTo("\"C:\\Local Data\\\\\""));
            }
            finally
            {
                File.Delete(sharedServer);
                File.Delete(coordinator);
                File.Delete(loader);
                Directory.Delete(tsx);
                Directory.Delete(Path.GetDirectoryName(tsx));
                Directory.Delete(Path.Combine(server, "node_modules"));
                Directory.Delete(source);
                Directory.Delete(server);
                Directory.Delete(Path.GetDirectoryName(server));
                Directory.Delete(root);
            }
        }

        [Test]
        public void ServerRecordRequiresTheOriginalProcessStartTime()
        {
            using var process = Process.GetCurrentProcess();
            var record = new ManagedServerRecord { Pid = process.Id, Started = process.StartTime.ToUniversalTime().Ticks, Status = "8090" };
            Assert.That(ManagedServerCatalog.IsRunning(record), Is.True);
            Assert.That(record.Port, Is.EqualTo(8090));
            record.Started--;
            Assert.That(ManagedServerCatalog.IsRunning(record), Is.False);
            record.Status = "This port is already in use.";
            Assert.That(record.Port, Is.Zero);
        }
    }
}
