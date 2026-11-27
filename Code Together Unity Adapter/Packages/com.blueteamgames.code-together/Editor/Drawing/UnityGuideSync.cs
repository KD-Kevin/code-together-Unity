using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace BlueTeamGames.CodeTogether
{
    [InitializeOnLoad]
    internal static class UnityGuideSync
    {
        internal const string Event = "code-together.scene-guide";
        internal const int MaxPoints = 2048;
        internal const string LocalOwner = "local";
        private static readonly SceneGuideStore Store = new(QueueChange, MaxPoints);
        private static readonly Queue<CoordinatorSessionPayload> Outgoing = new();
        private static readonly HashSet<string> Unsynced = new();
        private static readonly Dictionary<uint, Color> SessionColors = new();
        private static LocalCoordinatorClient _connection;
        private static string _session, _announced;
        private static bool _registering, _nextPage;
        private static double _deadline, _nextUpdate;
        private static CoordinatorParticipant[] _participants;

        static UnityGuideSync() => EditorApplication.update += Update;

        internal static SceneGuideStore ActiveStore => RefreshConnection() != null ? Store : null;

        private static LocalCoordinatorClient RefreshConnection()
        {
            LocalCoordinatorClient client = DrawingSettingsWindow.ExistingCoordinator;
            string session = client?.SupportsSceneGuides == true ? client.State?.server?.sessionId : null;
            if (_session != session || _connection != client)
            {
                bool visibleChange = _session != session && (Store.Guides.Count != 0 || SceneGuideOverlay.HasPreview || session == null);
                _connection = client;
                _session = session;
                _announced = null;
                _registering = _nextPage = false;
                Outgoing.Clear();
                Unsynced.Clear();
                SessionColors.Clear();
                _participants = null;
                Store.Clear();
                if (visibleChange) SceneViewInvalidation.Request();
            }
            return session == null ? null : client;
        }

        private static void QueueChange(SceneGuide guide, bool removed)
        {
            Outgoing.Enqueue(new CoordinatorSessionPayload
            {
                scene = guide.SceneId, transfer = guide.Id, state = removed ? "delete" : "put",
                text = removed ? null : Encode(guide.Path)
            });
        }

        private static void Update()
        {
            double now = EditorApplication.timeSinceStartup;
            if (now < _nextUpdate) return;
            _nextUpdate = now + 0.035;
            LocalCoordinatorClient client = RefreshConnection();
            CoordinatorParticipant[] participants = _connection?.Participants;
            if (_participants != participants)
            {
                _participants = participants;
                bool colorsChanged = false;
                for (int i = 0; participants != null && i < participants.Length; i++)
                {
                    CoordinatorParticipant person = participants[i];
                    if (person == null || !ColorUtility.TryParseHtmlString(person.color, out Color color)) continue;
                    if (SessionColors.TryGetValue(person.userId, out Color previous) && previous == color) continue;
                    SessionColors[person.userId] = color;
                    colorsChanged = true;
                }
                if (colorsChanged && (Store.Guides.Count != 0 || SceneGuideOverlay.HasPreview)) SceneViewInvalidation.Request();
            }
            if (client == null) return;

            int revision = Store.Revision;
            for (int i = 0; i < 16 && client.TryReadSceneGuide(out CoordinatorSessionPayload data); i++)
            {
                if (data.scene != _announced) continue;
                if (data.state == "replay")
                {
                    _registering = false;
                    Unsynced.Clear();
                    foreach (CoordinatorSessionPayload item in Outgoing)
                        if (item.scene == _announced) Unsynced.Add(item.transfer);
                    Store.Clear(_announced, guide => Unsynced.Contains(guide.Id));
                    Unsynced.Clear();
                    _nextPage = true;
                }
                else if (data.state == "more") _nextPage = true;
                else if (data.state == "put" && Guid.TryParseExact(data.transfer, "N", out _) && TryDecode(data.text, out Vector3[] path))
                {
                    if (HasPendingChange(data.transfer)) continue;
                    Store.Apply(data.scene, data.transfer,
                        new SceneGuide(data.scene, data.owned == true ? LocalOwner : "remote", path, data.transfer, data.userId, data.value));
                }
                else if (data.state is "delete" or "rejected")
                {
                    if (!HasPendingChange(data.transfer)) Store.Apply(data.scene, data.transfer, null);
                    if (data.state == "rejected") client.AddLocalChat(data.text);
                }
            }
            if (Store.Revision != revision) SceneViewInvalidation.Request();

            string wanted = Outgoing.Count == 0 ? SceneGuideOverlay.GetSceneId() : Outgoing.Peek().scene;
            if (_registering && now < _deadline) return;
            if (_registering || wanted != _announced)
            {
                if (!Send(client, new CoordinatorSessionPayload { scene = wanted, state = "location" })) return;
                if (!string.IsNullOrEmpty(_announced) && _announced != wanted)
                {
                    int before = Store.Revision;
                    Store.Clear(_announced);
                    if (Store.Revision != before) SceneViewInvalidation.Request();
                }
                _announced = wanted;
                _registering = wanted.Length != 0;
                _deadline = now + 4;
                _nextPage = false;
                return;
            }

            if (Outgoing.Count != 0)
            {
                if (Send(client, Outgoing.Peek())) Outgoing.Dequeue();
                return;
            }
            if (_nextPage && Send(client, new CoordinatorSessionPayload { scene = _announced, state = "next" })) _nextPage = false;
        }

        private static bool HasPendingChange(string id)
        {
            foreach (CoordinatorSessionPayload item in Outgoing)
                if (item.transfer == id) return true;
            return false;
        }

        private static bool Send(LocalCoordinatorClient client, CoordinatorSessionPayload data) =>
            client.TrySendMessage(new CoordinatorSessionMessage { type = Event, data = data });

        internal static Color LocalColor(Color favorite) => ParticipantColor(DrawingSettingsWindow.ExistingCoordinator?.LocalUserId, favorite);

        internal static Color GuideColor(SceneGuide guide, Color favorite)
        {
            if (guide.OwnerId == LocalOwner) return LocalColor(favorite);
            Color fallback = ColorUtility.TryParseHtmlString(guide.LastColor, out Color saved) ? saved : Color.white;
            return ParticipantColor(guide.UserId, fallback);
        }

        private static Color ParticipantColor(uint? userId, Color fallback) =>
            userId.HasValue && SessionColors.TryGetValue(userId.Value, out Color color) ? color : fallback;

        internal static string Encode(Vector3[] path)
        {
            var bytes = new byte[path.Length * 12];
            for (int i = 0; i < path.Length; i++)
            {
                int offset = i * 12;
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), BitConverter.SingleToInt32Bits(path[i].x));
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset + 4), BitConverter.SingleToInt32Bits(path[i].y));
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset + 8), BitConverter.SingleToInt32Bits(path[i].z));
            }
            return Convert.ToBase64String(bytes);
        }

        internal static bool TryDecode(string text, out Vector3[] path)
        {
            path = null;
            if (string.IsNullOrEmpty(text) || text.Length > MaxPoints * 16) return false;
            Span<byte> bytes = stackalloc byte[text.Length / 4 * 3];
            if (!Convert.TryFromBase64String(text, bytes, out int written) || written < 24 || written % 12 != 0) return false;
            var points = new Vector3[written / 12];
            for (int i = 0; i < points.Length; i++)
            {
                int offset = i * 12;
                float x = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(offset)));
                float y = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(offset + 4)));
                float z = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(offset + 8)));
                if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z)) return false;
                points[i] = new Vector3(x, y, z);
            }
            path = points;
            return true;
        }
    }
}

