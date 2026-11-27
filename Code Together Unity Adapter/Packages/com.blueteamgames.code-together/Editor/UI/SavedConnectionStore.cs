using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;

namespace BlueTeamGames.CodeTogether
{
    [DataContract]
    internal sealed class SavedConnection
    {
        [DataMember] internal string url;
        [DataMember] internal string name;
        [DataMember] internal string sessionId;
        [DataMember(EmitDefaultValue = false)] internal long visitedAt;
    }

    internal sealed class SavedConnectionStore
    {
        private readonly string _profile;

        internal SavedConnectionStore(string profile) => _profile = profile;

        internal static string Normalize(string address)
        {
            if (string.IsNullOrWhiteSpace(address) || address.IndexOfAny(new[] { '?', '#' }) >= 0 ||
                !Uri.TryCreate(address, UriKind.Absolute, out Uri uri) ||
                (uri.Scheme != "ws" && uri.Scheme != "wss") || uri.Host.Length == 0 || uri.Port == 0 || uri.UserInfo.Length != 0)
                return null;

            return uri.GetLeftPart(UriPartial.Authority) + (uri.AbsolutePath == "/" ? string.Empty : uri.AbsolutePath);
        }

        internal List<SavedConnection> Read(bool favorites)
        {
            string folder = Folder(favorites);
            var servers = new List<SavedConnection>();
            if (!Directory.Exists(folder)) return servers;

            string[] files = Directory.GetFiles(folder, "*.json");
            for (int i = 0; i < files.Length; i++)
            {
                string path = files[i];
                if (Path.GetFileName(path).Length != 69) continue;
                try
                {
                    var server = LocalCoordinatorProtocol.Read<SavedConnection>(File.ReadAllText(path));
                    string url = Normalize(server?.url);
                    if (url == null || server.name == null || server.sessionId == null || (!favorites && server.visitedAt <= 0) ||
                        Path.GetFileName(path) != Filename(url)) continue;
                    server.url = url;
                    servers.Add(server);
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is SerializationException || error is System.Xml.XmlException) { }
            }
            if (favorites)
                servers.Sort((left, right) =>
                {
                    int order = StringComparer.OrdinalIgnoreCase.Compare(left.name, right.name);
                    return order != 0 ? order : StringComparer.Ordinal.Compare(left.url, right.url);
                });
            else
                servers.Sort((left, right) => left.visitedAt != right.visitedAt ? right.visitedAt.CompareTo(left.visitedAt) : StringComparer.Ordinal.Compare(left.url, right.url));
            return servers;
        }

        internal void SetFavorite(SavedConnection server)
        {
            string url = Normalize(server.url) ?? throw new ArgumentException("Invalid server address.");
            string folder = Folder(true);
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, Filename(url));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var favorite = new SavedConnection { url = url, name = server.name, sessionId = server.sessionId };
                File.WriteAllText(temporary, LocalCoordinatorProtocol.Write(favorite));
                try { File.Move(temporary, path); }
                catch (IOException) when (File.Exists(path)) { }
            }
            finally { File.Delete(temporary); }
        }

        internal void Remove(string address, bool favorite)
        {
            string url = Normalize(address) ?? throw new ArgumentException("Invalid server address.");
            string folder = Folder(favorite);
            if (Directory.Exists(folder))
                File.Delete(Path.Combine(folder, Filename(url)));
        }

        private string Folder(bool favorite) => Path.Combine(_profile, favorite ? "favorites" : "visited");

        internal static string Filename(string url)
        {
            using var hash = SHA256.Create();
            return LocalCoordinatorProtocol.Hex(hash.ComputeHash(Encoding.UTF8.GetBytes(url))) + ".json";
        }
    }
}
