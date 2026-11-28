using System;
using UnityEngine;

namespace BlueTeamGames.CodeTogether
{
    internal readonly struct SceneViewPose
    {
        internal const string Event = "code-together.scene-view";
        internal readonly uint ClientId;
        internal readonly uint UserId;
        internal readonly string Scene;
        internal readonly bool Removed;
        internal readonly Vector3 Position;
        internal readonly Quaternion Rotation;

        internal SceneViewPose(uint clientId, uint userId, string scene, bool removed, Vector3 position, Quaternion rotation)
        {
            ClientId = clientId;
            UserId = userId;
            Scene = scene;
            Removed = removed;
            Position = position;
            Rotation = rotation;
        }

        internal static CoordinatorSessionMessage Publish(string scene, Vector3 position, Quaternion rotation)
        {
            var data = new CoordinatorSessionPayload { scene = scene };
            if (scene.Length != 0)
            {
                data.x = position.x;
                data.y = position.y;
                data.z = position.z;
                data.qx = rotation.x;
                data.qy = rotation.y;
                data.qz = rotation.z;
                data.qw = rotation.w;
            }
            return new CoordinatorSessionMessage { type = Event, data = data };
        }

        internal static bool TryRead(CoordinatorSessionMessage message, out SceneViewPose pose)
        {
            pose = default;
            CoordinatorSessionPayload data = message?.data;
            if (message?.type != Event || message.route != "target" || message.sourceUserId.GetValueOrDefault() == 0 ||
                message.sourceClientId.GetValueOrDefault() == 0 || !Guid.TryParseExact(data?.scene, "N", out _)) return false;

            uint clientId = message.sourceClientId.Value;
            uint userId = message.sourceUserId.Value;
            if (data.removed)
            {
                pose = new SceneViewPose(clientId, userId, data.scene, true, default, default);
                return true;
            }
            if (!Within(data.x, 1e7f) || !Within(data.y, 1e7f) || !Within(data.z, 1e7f) ||
                !Within(data.qx, 1.01f) || !Within(data.qy, 1.01f) || !Within(data.qz, 1.01f) || !Within(data.qw, 1.01f)) return false;
            float x = data.qx.Value, y = data.qy.Value, z = data.qz.Value, w = data.qw.Value;
            float length = (float)Math.Sqrt(x * x + y * y + z * z + w * w);
            if (length < 0.99f || length > 1.01f) return false;
            var rotation = new Quaternion(x / length, y / length, z / length, w / length);
            pose = new SceneViewPose(clientId, userId, data.scene, false, new Vector3(data.x.Value, data.y.Value, data.z.Value), rotation);
            return true;
        }

        internal bool Matches(Vector3 position, Quaternion rotation) =>
            (position - Position).sqrMagnitude < 0.000001f && Mathf.Abs(Quaternion.Dot(rotation, Rotation)) >= 0.9999999f;

        internal static float LerpWeight(float rate, float deltaTime) => rate == 0f ? 1f : 1f - (float)Math.Exp(-rate * deltaTime);

        private static bool Within(float? value, float limit) => value.HasValue && Math.Abs(value.Value) <= limit;
    }
}
