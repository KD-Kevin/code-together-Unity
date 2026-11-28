using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BlueTeamGames.CodeTogether
{
    internal sealed class LocalCoordinatorClient : IDisposable
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false);
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private readonly object _gate = new object();
        private StreamWriter _writer;
        private int _requestId;
        private int _pendingId;
        private volatile CoordinatorState _state;
        private volatile CoordinatorParticipant[] _participants;
        private volatile SessionChatLine[] _chatLog = Array.Empty<SessionChatLine>();
        private ReloadChatHistory _reloadHistory;
        private CoordinatorJoinResult _joined;
        private readonly Dictionary<string, string> _sessionData = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Queue<ScenePingMessage> _scenePings = new Queue<ScenePingMessage>();
        private readonly Queue<CoordinatorSessionMessage> _sceneSync = new Queue<CoordinatorSessionMessage>();
        private CoordinatorSessionPayload _moderation;
        private string _moderationError;
        internal CoordinatorSessionPayload Moderation => Volatile.Read(ref _moderation);
        internal string ModerationError => Volatile.Read(ref _moderationError);

        internal bool TryModerate(string operation, string memberId = null, string list = null, string duration = null)
        {
            Volatile.Write(ref _moderationError, null);
            return TrySendMessage(new CoordinatorSessionMessage { type = "session.moderation",
                data = new CoordinatorSessionPayload { operation = operation, memberId = memberId, list = list, duration = duration } });
        }
        private readonly Queue<CoordinatorSessionPayload> _sceneGuides = new Queue<CoordinatorSessionPayload>();
        private readonly Dictionary<uint, SceneViewPose> _sceneViews = new Dictionary<uint, SceneViewPose>();
        private readonly Dictionary<uint, Dictionary<string, string>> _userData = new Dictionary<uint, Dictionary<string, string>>();
        private long _pingSent;
        private int _pingRequest;
        private volatile string _problem;
        internal CoordinatorState State => _state;
        internal string Problem => _problem;
        internal CoordinatorParticipant[] Participants => _participants;
        internal SessionChatLine[] ChatLog => _chatLog;
        internal uint? LocalUserId => Volatile.Read(ref _joined)?.userId;
        internal uint? LocalClientId => Volatile.Read(ref _joined)?.clientId;
        internal bool Busy => Volatile.Read(ref _pendingId) != 0;
        internal bool IsScreenshotPreview { get; }

        internal bool SupportsSceneGuides
        {
            get { lock (_gate) return _state?.app == "joined" && _sessionData.TryGetValue(UnityGuideSync.Event, out string value) && value == "1"; }
        }

        internal bool TryReadSceneGuide(out CoordinatorSessionPayload data)
        {
            lock (_gate)
            {
                if (_sceneGuides.Count != 0)
                {
                    data = _sceneGuides.Dequeue();
                    return true;
                }
                data = null;
                return false;
            }
        }

        internal bool SupportsSceneSync
        {
            get { lock (_gate) return _state?.app == "joined" && _sessionData.TryGetValue(UnitySceneSync.Event, out string value) && value == "1"; }
        }

        internal bool TryReadSceneSync(out CoordinatorSessionMessage message)
        {
            lock (_gate)
            {
                if (_sceneSync.Count != 0)
                {
                    message = _sceneSync.Dequeue();
                    return true;
                }
                message = null;
                return false;
            }
        }

        internal bool SupportsScenePing
        {
            get { lock (_gate) return _state?.app == "joined" && _sessionData.TryGetValue(ScenePingMessage.Event, out string value) && value == "1"; }
        }

        internal bool SupportsSceneViewPresence
        {
            get { lock (_gate) return _state?.app == "joined" && _sessionData.TryGetValue(SceneViewPose.Event, out string value) && value == "1"; }
        }

        internal void TakeSceneViews(List<SceneViewPose> poses)
        {
            poses.Clear();
            lock (_gate)
            {
                var updates = _sceneViews.Values.GetEnumerator();
                while (updates.MoveNext()) poses.Add(updates.Current);
                _sceneViews.Clear();
            }
        }

        internal bool TryReadScenePing(out ScenePingMessage ping)
        {
            lock (_gate)
            {
                if (_scenePings.Count != 0)
                {
                    ping = _scenePings.Dequeue();
                    return true;
                }
                ping = default;
                return false;
            }
        }

        internal int? SessionMaxPlayers
        {
            get
            {
                lock (_gate)
                    return _state?.app == "joined" && _sessionData.TryGetValue(ManagedServerCatalog.MaxPlayersKey, out string value) &&
                        int.TryParse(value, out int count) && count >= ManagedServerCatalog.MinPlayers ? count : null;
            }
        }

        internal LocalCoordinatorClient(string directory, ReloadChatHistory reloadHistory = null)
        {
            _reloadHistory = reloadHistory;
            _ = Task.Run(() => Listen(directory, _lifetime.Token));
        }

        internal LocalCoordinatorClient() => IsScreenshotPreview = true;

        internal void SetScreenshotState(CoordinatorState state, CoordinatorParticipant[] people, CoordinatorSessionPayload moderation,
            SessionChatLine[] chat, bool supportsSync, string problem)
        {
            if (!IsScreenshotPreview) throw new InvalidOperationException("Screenshot state requires a preview client.");
            lock (_gate)
            {
                _state = state;
                _problem = problem;
                bool joined = state.phase == "active" && state.app == "joined";
                _joined = joined ? new CoordinatorJoinResult { userId = 1, clientId = 1, accepted = true } : null;
                _participants = joined ? people : null;
                _moderation = state.phase == "active" ? moderation : null;
                _chatLog = joined ? chat : Array.Empty<SessionChatLine>();
                _sceneViews.Clear();
                _sessionData.Clear();
                if (!joined) return;
                _sessionData[SceneViewPose.Event] = "1";
                _sessionData[ManagedServerCatalog.MaxPlayersKey] = "16";
                if (supportsSync) _sessionData[UnitySceneSync.Event] = "1";
            }
        }

        internal void AddScreenshotPose(SceneViewPose pose)
        {
            if (!IsScreenshotPreview) return;
            lock (_gate) _sceneViews[pose.ClientId] = pose;
        }

        internal ReloadChatHistory CaptureChatHistory(string sessionId)
        {
            lock (_gate)
            {
                uint? userId = LocalUserId;
                if (_state?.phase != "active" || _state.app != "joined" || _state.server?.sessionId != sessionId ||
                    !userId.HasValue || _chatLog.Length == 0) return null;
                return new ReloadChatHistory { SessionId = sessionId, UserId = userId.Value, Lines = _chatLog };
            }
        }

        internal void Request(string operation, CoordinatorJoin options = null) =>
            TryRequest(new CoordinatorRequest { op = operation, options = options });

        internal bool TryResume(CoordinatorJoin options)
        {
            CoordinatorState state = _state;
            return state?.phase == "active" && state.app == "idle" && state.server?.sessionId == options.sessionId &&
                TryRequest(new CoordinatorRequest { op = "join", options = options });
        }

        internal void DisconnectApp()
        {
            lock (_gate) _writer?.BaseStream.Dispose();
        }

        internal bool TryUpdateUsername(string username)
        {
            if (!LocalDisplayName.TryNormalize(username, out string normalized)) return false;
            return TryRequest(new CoordinatorRequest
            {
                op = "send",
                message = new CoordinatorSessionMessage { data = new CoordinatorSessionPayload { username = normalized } }
            }, true);
        }

        internal bool TrySendChat(string text, string route = "all", uint? targetClient = null)
        {
            if (!SessionChatLine.IsValid(text)) return false;
            return TrySendMessage(new CoordinatorSessionMessage { type = "chat.message", route = route, targetClientId = targetClient,
                data = new CoordinatorSessionPayload { text = text.Trim() } });
        }

        internal bool TrySendMessage(CoordinatorSessionMessage message) =>
            TryRequest(new CoordinatorRequest { op = "send", message = message }, true);

        internal bool TryUpdateSessionColor(string color) =>
            TrySendMessage(new CoordinatorSessionMessage { data = new CoordinatorColorChange { color = color } });

        internal bool TryPublishActivity(string activity) =>
            TrySendMessage(new CoordinatorSessionMessage
            {
                type = "activity.update",
                data = new CoordinatorSessionPayload { state = activity }
            });

        private bool TryRequest(CoordinatorRequest frame, bool joinedOnly = false)
        {
            lock (_gate)
            {
                CoordinatorState state = _state;
                if (_writer == null || _pendingId != 0 || (joinedOnly && (state?.phase != "active" || state.app != "joined")))
                    return false;

                _problem = null;
                frame.id = ++_requestId;
                if (frame.message?.type == "session.ping")
                {
                    _pingRequest = frame.id;
                    _pingSent = Stopwatch.GetTimestamp();
                }
                if (frame.message != null) frame.message.requestId = frame.id;
                Volatile.Write(ref _pendingId, frame.id);
                StreamWriter writer = _writer;
                _ = Task.Run(() => SendRequest(writer, frame));
                return true;
            }
        }

        private void SendRequest(StreamWriter writer, CoordinatorRequest frame)
        {
            try
            {
                writer.WriteLine(LocalCoordinatorProtocol.Write(frame));
                writer.Flush();
            }
            catch (Exception error) when (error is IOException || error is ObjectDisposedException || error is InvalidOperationException)
            {
                if (Interlocked.CompareExchange(ref _pendingId, 0, frame.id) == frame.id)
                    _problem = "The local coordinator disconnected. Try again.";
            }
        }

        private async Task Listen(string directory, CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    string identityPath = Path.Combine(directory, "identity.json");
                    byte[] key = LocalCoordinatorProtocol.DeriveKey(LocalCoordinatorProtocol.Read<string>(File.ReadAllText(identityPath, Utf8)));
                    using var pipe = new NamedPipeClientStream(".", LocalCoordinatorProtocol.PipeName(key), PipeDirection.InOut, PipeOptions.Asynchronous);
                    using var closePipe = token.Register(pipe.Dispose);
                    await pipe.ConnectAsync(500, token);
                    using var reader = new StreamReader(pipe, Utf8, false, 4096, true);
                    using var writer = new StreamWriter(pipe, Utf8, 4096, true) { NewLine = "\n" };
                    using (var handshake = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        handshake.CancelAfter(2500);
                        using var interrupt = handshake.Token.Register(pipe.Dispose);
                        string nonce = MakeNonce();
                        await Send(writer, new CoordinatorFrame { type = "hello", version = LocalCoordinatorProtocol.Version, nonce = nonce });
                        CoordinatorFrame reply = await Receive(reader);
                        if (reply?.type != "hello" || reply.version != LocalCoordinatorProtocol.Version || !LocalCoordinatorProtocol.IsNonce(reply.nonce) ||
                            !LocalCoordinatorProtocol.ProofMatches(reply.proof, LocalCoordinatorProtocol.Proof(key, "server", nonce, reply.nonce)))
                            throw new InvalidDataException("Shared Perspective coordinator could not be authenticated.");

                        await Send(writer, new CoordinatorFrame { type = "authenticate", proof = LocalCoordinatorProtocol.Proof(key, "app", nonce, reply.nonce) });
                        CoordinatorFrame initial = await Receive(reader);
                        if (initial?.type != "state" || initial.state == null)
                            throw new InvalidDataException("Shared Perspective coordinator did not report its state.");
                        lock (_gate)
                        {
                            _writer = writer;
                            _problem = null;
                            ApplyState(initial.state);
                        }
                    }

                    while (!token.IsCancellationRequested)
                    {
                        CoordinatorFrame frame = await Receive(reader);
                        if (frame == null)
                            break;
                        if (frame.type == "state")
                            ApplyState(frame.state);
                        else if (frame.type == "joined" && frame.result?.accepted == true)
                        {
                            Volatile.Write(ref _joined, frame.result);
                            lock (_gate) ReplaceData(_sessionData, frame.result.sessionData);
                        }
                        else if (frame.type == "roster")
                        {
                            _participants = frame.users;
                            lock (_gate) _chatLog = RefreshChatAuthors(_chatLog, frame.users);
                        }
                        else if (frame.Message != null && _state?.app == "joined")
                            ReceiveSessionMessage(frame.Message);
                        else if (frame.type == "problem")
                            _problem = frame.reason;
                        else if (frame.type == "result" && Interlocked.CompareExchange(ref _pendingId, 0, frame.id) == frame.id && !frame.ok)
                            _problem = frame.reason;
                    }
                }
                catch (InvalidDataException error) { _problem = error.Message; }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is TimeoutException ||
                    error is OperationCanceledException || error is ObjectDisposedException || error is SerializationException || error is PlatformNotSupportedException) { }
                finally
                {
                    lock (_gate)
                    {
                        _writer = null;
                        _state = null;
                        _participants = null;
                        _chatLog = Array.Empty<SessionChatLine>();
                        _sessionData.Clear();
                        _scenePings.Clear();
                        _sceneSync.Clear();
                        Volatile.Write(ref _moderation, null);
                        Volatile.Write(ref _moderationError, null);
                        _sceneGuides.Clear();
                        _sceneViews.Clear();
                        _userData.Clear();
                        _pingRequest = 0;
                        Volatile.Write(ref _joined, null);
                        Volatile.Write(ref _pendingId, 0);
                    }
                }

                try { await Task.Delay(1000, token); }
                catch (OperationCanceledException) { break; }
            }
        }

        private void ApplyState(CoordinatorState state)
        {
            lock (_gate)
            {
                bool ended = state?.phase == "idle" || state?.phase == "leaving";
                if (ended) _chatLog = Array.Empty<SessionChatLine>();
                if (ended || state?.app == "reconnecting")
                {
                    _participants = null;
                    Volatile.Write(ref _joined, null);
                    _sessionData.Clear();
                    _scenePings.Clear();
                    _sceneSync.Clear();
                    Volatile.Write(ref _moderation, null);
                    Volatile.Write(ref _moderationError, null);
                    _sceneGuides.Clear();
                    _sceneViews.Clear();
                    _userData.Clear();
                    _pingRequest = 0;
                }
                if (_reloadHistory != null)
                {
                    if (_reloadHistory.Matches(state, LocalUserId))
                    {
                        _chatLog = RefreshChatAuthors(_reloadHistory.Lines, _participants);
                        _reloadHistory = null;
                    }
                    else if (ended || state?.app == "joined" ||
                        (state?.server != null && state.server.sessionId != _reloadHistory.SessionId))
                    {
                        _reloadHistory = null;
                    }
                }
                _state = state;
            }
        }

        private void ReceiveSessionMessage(CoordinatorSessionMessage message)
        {
            lock (_gate)
            {
                CoordinatorSessionPayload data = message.data;
                switch (message.type)
                {
                    case "session.moderation.state":
                        Volatile.Write(ref _moderation, data);
                        break;
                    case "session.moderation.result":
                        Volatile.Write(ref _moderationError, data?.reason);
                        break;
                    case UnityGuideSync.Event when data != null:
                        if (_sceneGuides.Count >= 1024) _sceneGuides.Clear();
                        _sceneGuides.Enqueue(data);
                        break;
                    case UnitySceneSync.Event when data != null:
                        if (_sceneSync.Count >= 1024) _sceneSync.Clear();
                        _sceneSync.Enqueue(message);
                        break;
                    case SceneViewPose.Event when SceneViewPose.TryRead(message, out SceneViewPose pose):
                        _sceneViews[pose.ClientId] = pose;
                        break;
                    case ScenePingMessage.Event when ScenePingMessage.TryRead(message, out ScenePingMessage ping):
                        if (_scenePings.Count == 32) _scenePings.Dequeue();
                        _scenePings.Enqueue(ping);
                        break;
                    case "chat.message" when message.sourceUserId.HasValue && SessionChatLine.IsValid(data?.text):
                        CoordinatorParticipant author = FindParticipant(_participants, message.sourceUserId.Value);
                        AppendLine(new SessionChatLine(message.sourceUserId.Value, author?.username, author?.color, data.text));
                        break;
                    case "session.pong" when message.requestId == _pingRequest && _pingRequest != 0:
                        double milliseconds = (Stopwatch.GetTimestamp() - _pingSent) * 1000d / Stopwatch.Frequency;
                        _pingRequest = 0;
                        AppendLine(SessionChatLine.Server($"Pong: {milliseconds:0} ms"));
                        break;
                    case "session.error" when !string.IsNullOrEmpty(data?.reason):
                        AppendLine(SessionChatLine.Server(data.reason));
                        break;
                    case "session.data.changed":
                        ChangeData(_sessionData, data);
                        break;
                    case "user.data.snapshot":
                    case "user.data.changed":
                        if (data?.userId == null) break;
                        if (!_userData.TryGetValue(data.userId.Value, out Dictionary<string, string> user))
                            _userData[data.userId.Value] = user = new Dictionary<string, string>(StringComparer.Ordinal);
                        if (message.type == "user.data.snapshot") ReplaceData(user, data.entries);
                        else ChangeData(user, data);
                        break;
                }
            }
        }

        internal void AddLocalChat(string text)
        {
            lock (_gate) AppendLine(SessionChatLine.Server(text));
        }

        private readonly List<(LocalAiChat.Agent Agent, double Time)> _summonedAi = new();
        private CoordinatorJoinResult _aiMembership;

        internal void CopySummonedAi(List<(LocalAiChat.Agent Agent, double Time)> destination)
        {
            destination.Clear();
            lock (_gate)
            {
                if (_state?.phase != "active" || _state.app != "joined" || !ReferenceEquals(_aiMembership, Volatile.Read(ref _joined)))
                {
                    _summonedAi.Clear();
                    _aiMembership = null;
                    return;
                }
                destination.AddRange(_summonedAi);
            }
        }

        internal Action<string> CaptureLocalAiReply(string nickname, LocalAiChat.Agent agent = null)
        {
            lock (_gate)
            {
                CoordinatorJoinResult membership = Volatile.Read(ref _joined);
                string sessionId = _state?.server?.sessionId;
                if (_state?.phase != "active" || _state.app != "joined" || sessionId == null || membership?.userId == null) return null;
                if (agent != null && AiCompanionPresence.ProviderFor(agent.Model) != null)
                {
                    if (!ReferenceEquals(_aiMembership, membership))
                    {
                        _summonedAi.Clear();
                        _aiMembership = membership;
                    }
                    if (!_summonedAi.Exists(item => ReferenceEquals(item.Agent, agent)))
                        _summonedAi.Add((agent, UnityEditor.EditorApplication.timeSinceStartup));
                }
                uint userId = membership.userId.Value;
                return text =>
                {
                    if (string.IsNullOrWhiteSpace(text)) return;
                    lock (_gate)
                    {
                        if (!ReferenceEquals(membership, Volatile.Read(ref _joined)) || _state?.app != "joined" || _state.server?.sessionId != sessionId) return;
                        CoordinatorParticipant author = FindParticipant(_participants, userId);
                        AppendLine(new SessionChatLine(userId, author?.username, author?.color, text, nickname));
                    }
                };
            }
        }

        internal string ReadChatData(string key, uint? userId)
        {
            lock (_gate)
            {
                Dictionary<string, string> data = _sessionData;
                if (userId.HasValue && !_userData.TryGetValue(userId.Value, out data)) return "No data for that user.";
                if (key.Length != 0) return data.TryGetValue(key, out string value) ? value : "Key not found.";
                return data.Count == 0 ? "No data." : string.Join("\n", System.Linq.Enumerable.Select(data, entry => entry.Key + ": " + entry.Value));
            }
        }

        private static void ReplaceData(Dictionary<string, string> data, string[][] entries)
        {
            data.Clear();
            if (entries == null) return;
            for (int i = 0; i < entries.Length; i++)
                if (entries[i]?.Length == 2 && entries[i][0] != null) data[entries[i][0]] = entries[i][1];
        }

        private static void ChangeData(Dictionary<string, string> data, CoordinatorSessionPayload change)
        {
            if (change?.key == null) return;
            if (change.value == null) data.Remove(change.key);
            else data[change.key] = change.value;
        }

        private void AppendLine(SessionChatLine message)
        {
            const int maxLines = 100;
            SessionChatLine[] previous = _chatLog;
            int retained = Math.Min(previous.Length, maxLines - 1);
            var next = new SessionChatLine[retained + 1];
            Array.Copy(previous, previous.Length - retained, next, 0, retained);
            next[retained] = message;
            _chatLog = next;
        }

        internal static SessionChatLine[] RefreshChatAuthors(SessionChatLine[] messages, CoordinatorParticipant[] participants)
        {
            if (participants == null || participants.Length == 0) return messages;
            SessionChatLine[] updated = null;
            for (int i = 0; i < messages.Length; i++)
            {
                SessionChatLine line = messages[i];
                if (line.UserId == 0) continue;
                CoordinatorParticipant author = FindParticipant(participants, line.UserId);
                if (author == null || (author.username == line.Name && author.color == line.Color)) continue;
                updated ??= (SessionChatLine[])messages.Clone();
                updated[i] = new SessionChatLine(line.UserId, author.username, author.color, line.Text, line.AiNickname);
            }
            return updated ?? messages;
        }

        private static CoordinatorParticipant FindParticipant(CoordinatorParticipant[] participants, uint userId)
        {
            for (int i = 0; participants != null && i < participants.Length; i++)
                if (participants[i]?.userId == userId) return participants[i];
            return null;
        }

        private static async Task Send(StreamWriter writer, CoordinatorFrame frame)
        {
            await writer.WriteLineAsync(LocalCoordinatorProtocol.Write(frame));
            await writer.FlushAsync();
        }

        private static async Task<CoordinatorFrame> Receive(StreamReader reader)
        {
            string line = await reader.ReadLineAsync();
            if (line?.Length > 2 * 1024 * 1024)
                throw new InvalidDataException("Shared Perspective coordinator sent an oversized frame.");
            if (line == null) return null;
            CoordinatorFrame frame = LocalCoordinatorProtocol.Read<CoordinatorFrame>(line);
            if (frame?.type == "message") frame.Message = CoordinatorChatEvent.ReadMessage(line);
            return frame;
        }

        private static string MakeNonce()
        {
            byte[] bytes = new byte[32];
            using var random = RandomNumberGenerator.Create();
            random.GetBytes(bytes);
            return LocalCoordinatorProtocol.Hex(bytes);
        }

        public void Dispose() => _lifetime.Cancel();
    }
}
