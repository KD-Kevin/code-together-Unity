using System;
using System.IO;
using System.Net.WebSockets;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BlueTeamGames.CodeTogether
{
    internal static class SavedConnectionProbe
    {
        [DataContract]
        private sealed class Greeting
        {
            [DataMember] internal string type { get; set; }
            [DataMember] internal string route { get; set; }
            [DataMember] internal ServerInfo data { get; set; }
        }

        [DataContract]
        internal sealed class ServerInfo
        {
            [DataMember] internal string sessionId;
            [DataMember] internal string name;
            [DataMember] internal bool? passwordRequired;
            [DataMember] internal int? clientCount;
            [DataMember] internal int? userCount;
            [DataMember] internal int? maxUsers;
        }

        internal static ServerInfo ReadGreeting(string json)
        {
            try
            {
                var greeting = LocalCoordinatorProtocol.Read<Greeting>(json);
                ServerInfo info = greeting?.data;
                if (info?.userCount < 0) info.userCount = null;
                return greeting?.type == "session.info" && greeting.route == "sender" &&
                    Guid.TryParseExact(info?.sessionId, "D", out _) && info.name != null && info.passwordRequired.HasValue &&
                    info.clientCount >= 0 ? info : null;
            }
            catch (Exception error) when (error is SerializationException || error is System.Xml.XmlException) { return null; }
        }

        internal static async Task<ServerInfo> Check(string url)
        {
            using var socket = new ClientWebSocket();
            using var timeout = new CancellationTokenSource(1800);
            try
            {
                await socket.ConnectAsync(new Uri(url), timeout.Token).ConfigureAwait(false);
                byte[] buffer = new byte[4096];
                using var message = new MemoryStream();
                WebSocketReceiveResult frame;
                do
                {
                    frame = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token).ConfigureAwait(false);
                    if (frame.MessageType != WebSocketMessageType.Text || message.Length + frame.Count > 65536) return null;
                    message.Write(buffer, 0, frame.Count);
                } while (!frame.EndOfMessage);

                return ReadGreeting(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length));
            }
            catch (Exception error) when (error is WebSocketException || error is OperationCanceledException || error is IOException || error is NotSupportedException)
            {
                return null;
            }
        }
    }
}
