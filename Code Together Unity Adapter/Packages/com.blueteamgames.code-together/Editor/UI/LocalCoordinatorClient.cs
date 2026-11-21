using System;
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
        private volatile string _problem;
        internal CoordinatorState State => _state;
        internal string Problem => _problem;
        internal bool Busy => Volatile.Read(ref _pendingId) != 0;

        internal LocalCoordinatorClient(string directory)
        {
            _ = Task.Run(() => Listen(directory, _lifetime.Token));
        }

        internal void Request(string operation, CoordinatorJoin options = null)
        {
            lock (_gate)
            {
                if (_writer == null || _pendingId != 0)
                    return;

                _problem = null;
                int id = ++_requestId;
                Volatile.Write(ref _pendingId, id);
                StreamWriter writer = _writer;
                _ = Task.Run(() => SendRequest(writer, new CoordinatorFrame { id = id, op = operation, options = options }));
            }
        }

        private void SendRequest(StreamWriter writer, CoordinatorFrame frame)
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
                            _state = initial.state;
                        }
                    }

                    while (!token.IsCancellationRequested)
                    {
                        CoordinatorFrame frame = await Receive(reader);
                        if (frame == null)
                            break;
                        if (frame.type == "state")
                            _state = frame.state;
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
                        Volatile.Write(ref _pendingId, 0);
                    }
                }

                try { await Task.Delay(1000, token); }
                catch (OperationCanceledException) { break; }
            }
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
            return line == null ? null : LocalCoordinatorProtocol.Read<CoordinatorFrame>(line);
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
