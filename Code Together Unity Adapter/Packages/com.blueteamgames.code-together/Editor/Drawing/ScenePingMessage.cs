using System;
using UnityEngine;

namespace BlueTeamGames.CodeTogether
{
    internal readonly struct ScenePingMessage
    {
        internal const string Event = "code-together.context-ping";
        internal const string SceneEvent = "code-together.context-scene";
        internal readonly uint UserId;
        internal readonly string Scene;
        internal readonly Vector3 Position;

        internal ScenePingMessage(uint userId, string scene, Vector3 position)
        {
            UserId = userId;
            Scene = scene;
            Position = position;
        }

        internal static bool TryRead(CoordinatorSessionMessage message, out ScenePingMessage ping)
        {
            ping = default;
            CoordinatorSessionPayload data = message?.data;
            if (message?.type != Event || message.route != "target" || message.sourceUserId.GetValueOrDefault() == 0 ||
                !Guid.TryParseExact(data?.scene, "N", out _) || !ValidCoordinate(data.x) || !ValidCoordinate(data.y) || !ValidCoordinate(data.z)) return false;
            ping = new ScenePingMessage(message.sourceUserId.Value, data.scene, new Vector3(data.x.Value, data.y.Value, data.z.Value));
            return true;
        }

        private static bool ValidCoordinate(float? value) => value.HasValue && Math.Abs(value.Value) <= 1e7f;
    }
}
