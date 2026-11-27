using System;
using System.IO;
using System.Runtime.Serialization;
using System.Text;

namespace BlueTeamGames.CodeTogether
{
    internal sealed class SharedConnectionPreferences
    {
        internal const string LastEndpoint = "code-together.connection.last-endpoint";
        internal const string RuntimeFolder = "code-together.connection.runtime-folder";
        internal const string SceneChat = "code-together.chat.scene-view";
        internal const string ChatAtBottom = "code-together.chat.at-bottom";
        internal const string AiAtBottom = "code-together.ai.at-bottom";
        internal const string SceneAi = "code-together.ai.scene-view";
        internal const string PresenceDots = "code-together.presence.minimized";
        internal static SharedConnectionPreferences Current => new SharedConnectionPreferences(LocalCoordinatorProtocol.FindProfileDirectory());
        private readonly SharedProfileStore _files;

        internal SharedConnectionPreferences(string profile) => _files = new SharedProfileStore(Path.Combine(profile, "preferences"));

        internal string Read(string key)
        {
            string value = _files.Read(Filename(key));
            if (value == null) return null;
            try { return LocalCoordinatorProtocol.Read<string>(value); }
            catch (Exception error) when (error is SerializationException || error is System.Xml.XmlException) { return null; }
        }

        internal bool Write(string key, string value, bool replace = true) =>
            _files.TryWrite(Filename(key), LocalCoordinatorProtocol.Write(value), replace);

        internal string ReadJson(string key) => _files.Read(Filename(key));
        internal bool WriteJson(string key, string value, bool replace = true) => _files.TryWrite(Filename(key), value, replace);

        private static string Filename(string key) => LocalCoordinatorProtocol.Hex(Encoding.UTF8.GetBytes(key)) + ".json";
    }
}
