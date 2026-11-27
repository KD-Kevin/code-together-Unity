using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace BlueTeamGames.CodeTogether.Tests
{
    public sealed class SceneViewPresenceTests
    {
        [Test]
        public void RemoteRobotUsesThePreparedPrefabAndTintsBothMaterialSlots()
        {
            var position = new Vector3(4f, 2f, -9f);
            var rotation = new Quaternion(0f, 0.6f, 0f, 0.8f);
            var message = SceneViewPose.Publish("22aae828220741259263c877935836af", position, rotation);
            message.route = "target";
            message.sourceUserId = 7;
            message.sourceClientId = 11;
            Assert.That(SceneViewPose.TryRead(message, out SceneViewPose pose), Is.True);

            UserRobotTint robot = SceneViewPresence.CreateRobot(pose);
            Assert.That(robot != null, Is.True);
            try
            {
                Assert.That(robot.transform.position, Is.EqualTo(position));
                Assert.That(Quaternion.Angle(robot.transform.rotation, rotation), Is.LessThan(0.05f));
                Transform[] objects = robot.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < objects.Length; i++)
                    Assert.That((objects[i].gameObject.hideFlags & HideFlags.DontSaveInEditor) != 0, Is.True);

                var serialized = new SerializedObject(robot);
                var body = (Renderer)serialized.FindProperty("_renderer").objectReferenceValue;
                int bodySlot = serialized.FindProperty("_materialSlot").intValue;
                var outline = (Renderer)serialized.FindProperty("_outlineRenderer").objectReferenceValue;
                var tint = new Color(0.15f, 0.4f, 0.8f);
                robot.SetColor(tint);
                int baseColor = Shader.PropertyToID("_BaseColor");
                var block = new MaterialPropertyBlock();
                body.GetPropertyBlock(block, bodySlot);
                Assert.That(block.GetColor(baseColor), Is.EqualTo(tint));
                body.GetPropertyBlock(block, 0);
                Assert.That(block.isEmpty, Is.True);
                outline.GetPropertyBlock(block, 0);
                Assert.That(block.GetColor(baseColor), Is.EqualTo(tint));
            }
            finally
            {
                if (robot != null) Object.DestroyImmediate(robot.gameObject);
            }
        }
    }
}
