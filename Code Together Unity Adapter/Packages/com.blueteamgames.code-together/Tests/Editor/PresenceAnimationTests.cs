using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace BlueTeamGames.CodeTogether.Tests
{
    public sealed class PresenceAnimationTests
    {
        [Test]
        public void SheetUsesVariableFrameDurationsAndTopLeftGrid()
        {
            var sheet = new PresenceAnimationSheet
            {
                version = 1, file = "sprite-sheet.png", frameWidth = 256, frameHeight = 256,
                columns = 2, rows = 2, frameCount = 3, loop = true,
                frameDurationsMs = new[] { 80, 125, 40 }
            };
            Assert.That(sheet.Prepare(512, 512), Is.True);
            Assert.That(sheet.SourceRect(2), Is.EqualTo(new Rect(0, 256, 256, 256)));
            Assert.That(sheet.FrameAt(79), Is.Zero);
            Assert.That(sheet.FrameAt(80), Is.EqualTo(1));
            Assert.That(sheet.FrameAt(204), Is.EqualTo(1));
            Assert.That(sheet.FrameAt(205), Is.EqualTo(2));
            Assert.That(sheet.FrameAt(245), Is.Zero);
            sheet.loop = false;
            Assert.That(sheet.FrameAt(500), Is.EqualTo(2));
            Assert.That(sheet.Prepare(512, 256), Is.False);
        }

        [Test]
        public void PresenceMapsLiveActivityAndKeepsAmbiguousEngineActivityInEngine()
        {
            Assert.That(PresenceAnimation.ResolvePose("idle", null), Is.EqualTo(PresencePose.Idle));
            Assert.That(PresenceAnimation.ResolvePose("ide", null), Is.EqualTo(PresencePose.Ide));
            Assert.That(PresenceAnimation.ResolvePose("chat", null), Is.EqualTo(PresencePose.Chatting));
            Assert.That(PresenceAnimation.ResolvePose("away", null), Is.EqualTo(PresencePose.Away));
            Assert.That(PresenceAnimation.ResolvePose("gamestyle", null), Is.EqualTo(PresencePose.GameStyle));
            var gameStyle = new CoordinatorParticipantApp { ownerApp = "game-style" };
            Assert.That(PresenceAnimation.ResolvePose("engine", new[] { gameStyle }), Is.EqualTo(PresencePose.GameStyle));
            Assert.That(PresenceAnimation.ResolvePose("engine", new[] { gameStyle, new CoordinatorParticipantApp { ownerApp = "unity" } }), Is.EqualTo(PresencePose.Engine));
        }

        [Test]
        public void AwayStartsAfterContinuousIdleAndResetsOnActivity()
        {
            var clock = new PresencePoseClock();
            Assert.That(clock.Update(PresencePose.Idle, true, 10), Is.EqualTo(PresencePose.Idle));
            Assert.That(clock.Update(PresencePose.Idle, true, 309.9), Is.EqualTo(PresencePose.Idle));
            Assert.That(clock.Update(PresencePose.Idle, true, 310), Is.EqualTo(PresencePose.Away));
            Assert.That(clock.Update(PresencePose.Chatting, false, 311), Is.EqualTo(PresencePose.Chatting));
            Assert.That(clock.Update(PresencePose.Idle, true, 312), Is.EqualTo(PresencePose.Chatting));
            Assert.That(clock.Update(PresencePose.Idle, true, 313), Is.EqualTo(PresencePose.Idle));
        }

        [Test]
        public void ShortIdleHandoffUsesTheDirectEngineToIdeTransition()
        {
            var clock = new PresencePoseClock();
            PresenceAnimation entry = MakeClip(false), direct = MakeClip(false), core = MakeClip(true);
            var player = new PresencePlayback((from, to) => from == null ? entry :
                from == PresencePose.Engine && to == PresencePose.Ide ? direct : null, _ => core);
            player.SetPose(clock.Update(PresencePose.Engine, false, 0), false, 0);
            player.Advance(1);

            player.SetPose(clock.Update(PresencePose.Idle, true, 2), false, 2);
            Assert.That(player.Pose, Is.EqualTo(PresencePose.Engine));
            Assert.That(player.Clip, Is.SameAs(core));
            player.SetPose(clock.Update(PresencePose.Ide, false, 2.75), false, 2.75);
            Assert.That(player.Pose, Is.EqualTo(PresencePose.Ide));
            Assert.That(player.Clip, Is.SameAs(direct));

            Assert.That(clock.Update(PresencePose.Idle, true, 3), Is.EqualTo(PresencePose.Ide));
            Assert.That(clock.Update(PresencePose.Idle, true, 4), Is.EqualTo(PresencePose.Idle));
        }

        [Test]
        public void UnityCanImportEveryPackagedCoreAnimation()
        {
            var poses = (PresencePose[])Enum.GetValues(typeof(PresencePose));
            for (int i = 0; i < poses.Length; i++)
            {
                PresenceAnimation animation = PresenceAnimation.LoadCore(poses[i]);
                Assert.That(animation, Is.Not.Null, poses[i].ToString());
                Assert.That(animation.Sheet.loop, Is.True);
                Assert.That(animation.Sheet.frameCount, Is.GreaterThan(1));
            }
        }

        [Test]
        public void EntryAndActivityTransitionsPlayOnceThenHandOffToTheCurrentLoop()
        {
            PresenceAnimation entry = MakeClip(false), change = MakeClip(false), core = MakeClip(true);
            var player = new PresencePlayback((from, to) => from == null ? entry : change, _ => core);
            player.SetPose(PresencePose.Idle, false, 0);
            Assert.That(player.Clip, Is.SameAs(entry));
            Assert.That(player.Advance(0.125), Is.EqualTo(1));
            player.SetPose(PresencePose.Idle, false, 0.125);
            Assert.That(player.Advance(0.25), Is.Zero);
            Assert.That(player.Clip, Is.SameAs(core));

            player.SetPose(PresencePose.Engine, false, 1);
            Assert.That(player.Clip, Is.SameAs(change));
            Assert.That(player.Advance(1.375), Is.EqualTo(1));
            Assert.That(player.Clip, Is.SameAs(core));
        }

        [Test]
        public void LatestPoseWinsAndExpandingDotsResumesWithoutReplayingATransition()
        {
            PresenceAnimation transition = MakeClip(false), core = MakeClip(true);
            int requested = 0;
            var player = new PresencePlayback((from, to) =>
            {
                requested++;
                return to == PresencePose.Chatting ? null : transition;
            }, _ => core);
            player.SetPose(PresencePose.Engine, false, 0);
            player.Advance(0.25);
            player.SetPose(PresencePose.Chatting, false, 0.375);
            Assert.That(player.Pose, Is.EqualTo(PresencePose.Chatting));
            Assert.That(player.Clip, Is.SameAs(core));

            player.SetPose(PresencePose.Ide, false, 0.5);
            Assert.That(player.Clip, Is.SameAs(transition));
            player.ShowMode(true, 0.625);
            Assert.That(player.Advance(0.625), Is.EqualTo(-1));
            player.SetPose(PresencePose.Idle, true, 1);
            player.ShowMode(false, 1.5);
            Assert.That(player.Advance(1.5), Is.Zero);
            Assert.That(player.Clip, Is.SameAs(core));
            Assert.That(requested, Is.EqualTo(3));
        }

        [Test]
        public void HostEntryFinishesBeforeIdleToEngineAndTheEngineLoopKeepsAdvancing()
        {
            PresenceAnimation entry = MakeClip(false), idleToEngine = MakeClip(false), engine = MakeClip(true);
            var player = new PresencePlayback((from, to) => from == null ? entry :
                from == PresencePose.Idle && to == PresencePose.Engine ? idleToEngine : null, _ => engine);
            player.SetPose(PresencePose.Idle, false, 0);
            player.SetPose(PresencePose.Engine, false, 0.0625);

            Assert.That(player.Advance(0.125), Is.EqualTo(1));
            Assert.That(player.Clip, Is.SameAs(entry));
            Assert.That(player.Advance(0.25), Is.Zero);
            Assert.That(player.Clip, Is.SameAs(idleToEngine));
            Assert.That(player.Advance(0.375), Is.EqualTo(1));
            Assert.That(player.Advance(0.5), Is.Zero);
            Assert.That(player.Clip, Is.SameAs(engine));
            Assert.That(player.Advance(0.625), Is.EqualTo(1));
            Assert.That(player.Advance(0.75), Is.Zero);
        }

        [Test]
        public void HostCardChangesAtlasAndFrameFromEntryThroughEngine()
        {
            var host = new CoordinatorParticipant { userId = 1, username = "Host", activity = "idle", color = "#3F7BFF" };
            var card = new DrawingSettingsWindow.PresenceAvatar();
            Image image = card.Q<Image>(className: "ct-presence-avatar");
            PresenceAnimation entry = PresenceAnimation.LoadTransition(null, PresencePose.Idle);
            PresenceAnimation transition = PresenceAnimation.LoadTransition(PresencePose.Idle, PresencePose.Engine);
            PresenceAnimation engine = PresenceAnimation.LoadCore(PresencePose.Engine);
            Assert.That(entry, Is.Not.Null);
            Assert.That(transition, Is.Not.Null);
            Assert.That(engine, Is.Not.Null);

            card.UpdatePerson(host, host.userId, false, 0);
            Assert.That(image.image, Is.SameAs(entry.Texture));
            Rect first = image.sourceRect;
            host.activity = "engine";
            card.UpdatePerson(host, host.userId, false, 0.05);
            card.DrawFrame(0.1);
            Assert.That(image.image, Is.SameAs(entry.Texture));
            Assert.That(image.sourceRect, Is.Not.EqualTo(first));

            double endOfEntry = entry.Sheet.DurationMs / 1000.0;
            card.DrawFrame(endOfEntry + 0.01);
            Assert.That(image.image, Is.SameAs(transition.Texture));
            double endOfTransition = endOfEntry + transition.Sheet.DurationMs / 1000.0;
            card.DrawFrame(endOfTransition + 0.01);
            Assert.That(image.image, Is.SameAs(engine.Texture));
            first = image.sourceRect;
            card.DrawFrame(endOfTransition + 0.15);
            Assert.That(image.sourceRect, Is.Not.EqualTo(first));
        }

        [Test]
        public void UnityCanImportThePackagedEntryAndActivityTransitions()
        {
            var poses = (PresencePose[])Enum.GetValues(typeof(PresencePose));
            for (int i = 0; i < poses.Length; i++)
            {
                AssertTransition(null, poses[i]);
                Assert.That(PresenceAnimation.LoadTransition(poses[i], poses[i]), Is.Null);
                for (int j = 0; j < poses.Length; j++)
                {
                    if (i != j && poses[i] != PresencePose.Chatting) AssertTransition(poses[i], poses[j]);
                }
            }
        }

        private static void AssertTransition(PresencePose? from, PresencePose to)
        {
            PresenceAnimation clip = PresenceAnimation.LoadTransition(from, to);
            Assert.That(clip, Is.Not.Null, $"{from?.ToString() ?? "Entry"} to {to}");
            Assert.That(clip.Sheet.loop, Is.False);
            Assert.That(clip.Sheet.DurationMs, Is.Positive);
        }

        private static PresenceAnimation MakeClip(bool loop)
        {
            var sheet = new PresenceAnimationSheet
            {
                version = 1, file = "sprite-sheet.png", frameWidth = 16, frameHeight = 16,
                columns = 2, rows = 1, frameCount = 2, loop = loop, frameDurationsMs = new[] { 125, 125 }
            };
            Assert.That(sheet.Prepare(32, 16), Is.True);
            return new PresenceAnimation(null, sheet);
        }
    }
}
