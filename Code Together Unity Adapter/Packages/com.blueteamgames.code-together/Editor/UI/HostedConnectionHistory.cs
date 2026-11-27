using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;

namespace BlueTeamGames.CodeTogether
{
    [DataContract]
    internal sealed class HostedConnection
    {
        [DataMember(IsRequired = true)] internal string name;
        [DataMember(IsRequired = true)] internal int port;
        [DataMember(EmitDefaultValue = false)] internal bool passwordRequired;
        [DataMember(EmitDefaultValue = false)] internal int maxUsers;
    }

    internal sealed class HostedConnectionHistory
    {
        private readonly SharedProfileStore _hosted;
        private readonly string _discoveryDirectory;

        internal HostedConnectionHistory(string profile, string discoveryDirectory)
        {
            _hosted = new SharedProfileStore(Path.Combine(profile, "hosted"));
            _discoveryDirectory = discoveryDirectory;
        }

        internal HostedConnection Find(SavedConnection saved)
        {
            if (!Guid.TryParseExact(saved.sessionId, "D", out Guid sessionId)) return null;
            string data = _hosted.Read(sessionId.ToString("D") + ".json");
            if (data == null) return null;
            try
            {
                var entry = LocalCoordinatorProtocol.Read<HostedConnection>(data);
                if (entry == null || ManagedServerCatalog.Validate(entry.name, entry.port) != null) return null;
                entry.maxUsers = entry.maxUsers == 0 ? ManagedServerCatalog.DefaultMaxPlayers : Math.Max(ManagedServerCatalog.MinPlayers, entry.maxUsers);
                return entry;
            }
            catch (Exception error) when (error is SerializationException || error is System.Xml.XmlException) { return null; }
        }

        internal void ImportLegacy(SavedConnection saved, List<ManagedServerRecord> managed)
        {
            if (!Guid.TryParseExact(saved.sessionId, "D", out Guid sessionId) ||
                !Uri.TryCreate(saved.url, UriKind.Absolute, out Uri endpoint) ||
                endpoint.Scheme != "ws" || endpoint.Host != "127.0.0.1" || endpoint.AbsolutePath != "/" ||
                saved.visitedAt <= 0 || saved.visitedAt > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()) return;

            string file = sessionId.ToString("D") + ".json";
            if (_hosted.Read(file) != null) return;
            long visited = DateTimeOffset.FromUnixTimeMilliseconds(saved.visitedAt).UtcDateTime.Ticks;
            for (int i = 0; i < managed.Count; i++)
            {
                ManagedServerRecord record = managed[i];
                if (record.Standalone || record.Port != endpoint.Port || record.Name != saved.name || record.Started > visited ||
                    ManagedServerCatalog.Validate(record.Name, record.Port) != null) continue;
                bool stoppedAfterVisit = record.StopRequestedAt >= visited;
                bool registered = record.Running && File.Exists(Path.Combine(_discoveryDirectory, file));
                if (!stoppedAfterVisit && !registered) continue;
                _hosted.TryWrite(file, LocalCoordinatorProtocol.Write(new HostedConnection { name = record.Name, port = record.Port }), false);
                return;
            }
        }
    }
}
