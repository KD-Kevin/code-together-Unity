using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace BlueTeamGames.CodeTogether
{
    internal static class LocalCoordinatorProtocol
    {
        internal const int Version = 1;
        private const string IdentityContext = "shared-perspective-local-session-v1";

        internal static string FindProfileDirectory()
        {
            string directory = Environment.GetEnvironmentVariable("SHARED_PERSPECTIVE_PROFILE_DIR");
            if (directory != null)
                return directory;

            string discovery = Environment.GetEnvironmentVariable("SHARED_PERSPECTIVE_DISCOVERY_DIR");
            if (!string.IsNullOrEmpty(discovery))
                return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(discovery)), "profile");

            string local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (string.IsNullOrEmpty(local))
                local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(local, "Shared Perspective", "profile");
        }

        internal static string FindDiscoveryDirectory()
        {
            string directory = Environment.GetEnvironmentVariable("SHARED_PERSPECTIVE_DISCOVERY_DIR");
            if (!string.IsNullOrEmpty(directory)) return directory;
            string local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (string.IsNullOrEmpty(local)) local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(local, "Shared Perspective", "sessions");
        }

        internal static byte[] DeriveKey(string secret)
        {
            if (!IsNonce(secret))
                throw new InvalidDataException("Shared Perspective's identity file is invalid.");

            byte[] bytes = new byte[32];
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = Convert.ToByte(secret.Substring(i * 2, 2), 16);
            using var hmac = new HMACSHA256(bytes);
            return hmac.ComputeHash(Encoding.UTF8.GetBytes(IdentityContext));
        }

        internal static string PipeName(byte[] key)
        {
            using var hash = SHA256.Create();
            return "shared-perspective-" + Hex(hash.ComputeHash(Encoding.UTF8.GetBytes(Hex(key)))).Substring(0, 32);
        }

        internal static string Proof(byte[] key, string role, string clientNonce, string serverNonce)
        {
            using var hmac = new HMACSHA256(key);
            return Hex(hmac.ComputeHash(Encoding.UTF8.GetBytes(role + ":" + clientNonce + ":" + serverNonce)));
        }

        internal static bool IsNonce(string value)
        {
            if (value?.Length != 64)
                return false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if ((c < '0' || c > '9') && (c < 'a' || c > 'f'))
                    return false;
            }
            return true;
        }

        internal static bool ProofMatches(string received, string expected)
        {
            if (!IsNonce(received))
                return false;
            int mismatch = 0;
            for (int i = 0; i < expected.Length; i++)
                mismatch |= received[i] ^ expected[i];
            return mismatch == 0;
        }

        internal static string Hex(byte[] bytes)
        {
            return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        }

        internal static string Write<T>(T value)
        {
            using var stream = new MemoryStream();
            new DataContractJsonSerializer(typeof(T)).WriteObject(stream, value);
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        internal static T Read<T>(string json)
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
            return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream);
        }
    }

    [DataContract]
    internal sealed class CoordinatorFrame
    {
        [DataMember(EmitDefaultValue = false)] internal string type;
        [DataMember(EmitDefaultValue = false)] internal int version;
        [DataMember(EmitDefaultValue = false)] internal string nonce;
        [DataMember(EmitDefaultValue = false)] internal string proof;
        [DataMember(EmitDefaultValue = false)] internal int id;
        [DataMember(EmitDefaultValue = false)] internal bool ok;
        [DataMember(EmitDefaultValue = false)] internal string reason;
        [DataMember(EmitDefaultValue = false)] internal CoordinatorState state;
        [DataMember(EmitDefaultValue = false)] internal CoordinatorParticipant[] users;
        [DataMember(EmitDefaultValue = false)] internal CoordinatorJoinResult result;
        internal CoordinatorSessionMessage Message;
    }

    [DataContract]
    internal sealed class CoordinatorRequest
    {
        [DataMember] internal int id;
        [DataMember] internal string op;
        [DataMember(EmitDefaultValue = false)] internal CoordinatorJoin options;
        [DataMember(EmitDefaultValue = false)] internal CoordinatorSessionMessage message;
    }

    [DataContract]
    internal sealed class CoordinatorSessionMessage
    {
        [DataMember] internal string type = "user.profile.update";
        [DataMember] internal string route = "server";
        [DataMember(EmitDefaultValue = false)] internal uint? sourceUserId;
        [DataMember(EmitDefaultValue = false)] internal uint? sourceClientId;
        [DataMember(EmitDefaultValue = false)] internal uint? targetClientId;
        [DataMember(EmitDefaultValue = false)] internal int? requestId;
        [DataMember(EmitDefaultValue = false)] internal CoordinatorSessionPayload data;
    }

    [DataContract]
    [KnownType(typeof(CoordinatorColorChange))]
    internal class CoordinatorSessionPayload
    {
        [DataMember(EmitDefaultValue = false)] internal string username;
        [DataMember(EmitDefaultValue = false)] internal string text;
        [DataMember(EmitDefaultValue = false)] internal string key;
        [DataMember(EmitDefaultValue = false)] internal string value;
        [DataMember(EmitDefaultValue = false)] internal string reason;
        [DataMember(EmitDefaultValue = false)] internal string state;
        [DataMember(EmitDefaultValue = false)] internal uint? userId;
        [DataMember(EmitDefaultValue = false)] internal string[][] entries;
        [DataMember(EmitDefaultValue = false)] internal string scene;
        [DataMember(EmitDefaultValue = false)] internal bool? owned;
        [DataMember(EmitDefaultValue = false)] internal string mode, transfer, revision, @base;
        [DataMember(EmitDefaultValue = false)] internal uint? clientId;
        [DataMember(EmitDefaultValue = false)] internal int? part, parts, size, prefix, suffix;
        [DataMember(EmitDefaultValue = false)] internal float? x;
        [DataMember(EmitDefaultValue = false)] internal float? y;
        [DataMember(EmitDefaultValue = false)] internal float? z;
        [DataMember(EmitDefaultValue = false)] internal float? qx;
        [DataMember(EmitDefaultValue = false)] internal float? qy;
        [DataMember(EmitDefaultValue = false)] internal float? qz;
        [DataMember(EmitDefaultValue = false)] internal float? qw;
        [DataMember(EmitDefaultValue = false)] internal bool removed;
        [DataMember(EmitDefaultValue = false)] internal string operation, memberId, list, duration, role;
        [DataMember(EmitDefaultValue = false)] internal bool hasOwner;
        [DataMember(EmitDefaultValue = false)] internal CoordinatorModerationMember[] members, allowList, denyList, bans;
    }

    [DataContract]
    internal sealed class CoordinatorModerationMember
    {
        [DataMember] internal string memberId, name, role;
        [DataMember] internal bool isLocal;
        [DataMember] internal long expiresAt;
    }

    [DataContract]
    internal sealed class CoordinatorColorChange : CoordinatorSessionPayload
    {
        [DataMember] internal string color;
    }

    [DataContract]
    internal sealed class CoordinatorChatEvent
    {
        [DataMember] internal CoordinatorSessionMessage message { get; set; }

        internal static CoordinatorSessionMessage Parse(string line)
        {
            CoordinatorSessionMessage message = ReadMessage(line);
            return message?.type == "chat.message" && message.sourceUserId.HasValue && SessionChatLine.IsValid(message.data?.text)
                ? message : null;
        }

        internal static CoordinatorSessionMessage ReadMessage(string line)
        {
            try { return LocalCoordinatorProtocol.Read<CoordinatorChatEvent>(line)?.message; }
            catch (Exception error) when (error is SerializationException || error is System.Xml.XmlException) { return null; }
        }
    }

    [DataContract]
    internal sealed class SessionChatLine
    {
        internal const int MaxLength = 4000;
        internal static SessionChatLine Server(string text) => new SessionChatLine(0, "Server", null, text);
        [DataMember] internal readonly uint UserId;
        [DataMember] internal readonly string Name;
        [DataMember] internal readonly string Color;
        [DataMember] internal readonly string Text;
        [DataMember(EmitDefaultValue = false)] internal readonly string AiNickname;

        internal SessionChatLine(uint userId, string name, string color, string text, string aiNickname = null)
        {
            UserId = userId;
            Name = name;
            Color = color;
            Text = text;
            AiNickname = aiNickname;
        }

        internal static bool IsValid(string text) => !string.IsNullOrWhiteSpace(text) && text.Length <= MaxLength;
    }

    [DataContract]
    internal sealed class ReloadChatHistory
    {
        [DataMember] internal string SessionId;
        [DataMember] internal uint UserId;
        [DataMember] internal SessionChatLine[] Lines;

        internal bool Matches(CoordinatorState state, uint? userId) =>
            state?.phase == "active" && state.app == "joined" && state.server?.sessionId == SessionId && userId == UserId;
    }

    [DataContract]
    internal sealed class CoordinatorJoinResult
    {
        [DataMember] internal uint? clientId;
        [DataMember] internal bool accepted;
        [DataMember] internal uint? userId;
        [DataMember] internal string[][] sessionData;
    }

    [DataContract]
    internal sealed class CoordinatorParticipant
    {
        [DataMember] internal uint userId;
        [DataMember] internal string username;
        [DataMember] internal string color;
        [DataMember] internal string activity;
        [DataMember] internal string participantKind;
        [DataMember] internal CoordinatorParticipantApp[] clients;
    }

    [DataContract]
    internal sealed class CoordinatorParticipantApp
    {
        [DataMember] internal string ownerApp;
        [DataMember] internal uint clientId;
    }

    [DataContract]
    internal sealed class CoordinatorState
    {
        [DataMember] internal string phase;
        [DataMember] internal string app;
        [DataMember(EmitDefaultValue = false)] internal CoordinatorServer server;
    }

    [DataContract]
    internal sealed class CoordinatorServer
    {
        [DataMember] internal string name;
        [DataMember] internal string url;
        [DataMember] internal string sessionId;
    }

    [DataContract]
    internal sealed class CoordinatorJoin
    {
        [DataMember] internal string ownerApp = "unity";
        [DataMember] internal string[] capabilities = { "chat", "activity" };
        [DataMember(EmitDefaultValue = false)] internal string url;
        [DataMember(EmitDefaultValue = false)] internal string sessionId;
        [DataMember(EmitDefaultValue = false)] internal string username;
        [DataMember(EmitDefaultValue = false)] internal string color;
        [DataMember(EmitDefaultValue = false)] internal string password;
    }
}
