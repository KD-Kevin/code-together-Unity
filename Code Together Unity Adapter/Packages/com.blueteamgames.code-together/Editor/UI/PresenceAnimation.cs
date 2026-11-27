using System;
using System.Runtime.Serialization;
using UnityEditor;
using UnityEngine;

namespace BlueTeamGames.CodeTogether
{
    internal enum PresencePose { Idle, Ide, Engine, GameStyle, Away, Chatting }

    internal sealed class PresencePoseClock
    {
        private const double IdleGraceSeconds = 1;
        private const double AwayAfterSeconds = 300;
        private double? _idleSince;
        private PresencePose _lastActivePose = PresencePose.Idle;

        internal PresencePose Update(PresencePose reported, bool idle, double now)
        {
            if (!idle)
            {
                _idleSince = null;
                return _lastActivePose = reported;
            }
            _idleSince ??= now;
            double elapsed = now - _idleSince.Value;
            if (elapsed < IdleGraceSeconds) return _lastActivePose;
            return elapsed >= AwayAfterSeconds ? PresencePose.Away : PresencePose.Idle;
        }
    }

    [DataContract]
    internal sealed class PresenceAnimationSheet
    {
        [DataMember] internal int version;
        [DataMember] internal string file;
        [DataMember] internal int frameWidth;
        [DataMember] internal int frameHeight;
        [DataMember] internal int columns;
        [DataMember] internal int rows;
        [DataMember] internal int frameCount;
        [DataMember] internal bool loop;
        [DataMember] internal int[] frameDurationsMs;
        private int[] _frameEnds;
        private int _totalMs;
        internal int DurationMs => _totalMs;

        internal bool Prepare(int textureWidth, int textureHeight)
        {
            if (version != 1 || file != "sprite-sheet.png" || frameWidth <= 0 || frameHeight <= 0 || rows <= 0 || columns <= 0 ||
                (long)frameWidth * columns != textureWidth || (long)frameHeight * rows != textureHeight || frameCount <= 0 ||
                frameCount > (long)rows * columns || frameDurationsMs?.Length != frameCount) return false;

            var ends = new int[frameCount];
            int total = 0;
            for (int i = 0; i < frameCount; i++)
            {
                int duration = frameDurationsMs[i];
                if (duration <= 0 || duration > int.MaxValue - total) return false;
                total += duration;
                ends[i] = total;
            }
            _totalMs = total;
            _frameEnds = ends;
            return true;
        }

        internal int FrameAt(double elapsedMs)
        {
            if (elapsedMs <= 0) return 0;
            if (!loop && elapsedMs >= _totalMs) return frameCount - 1;
            int elapsed = (int)(elapsedMs % _totalMs);
            int index = Array.BinarySearch(_frameEnds, elapsed + 1);
            return index < 0 ? ~index : index;
        }

        internal Rect SourceRect(int frame) => new Rect(frame % columns * frameWidth, frame / columns * frameHeight, frameWidth, frameHeight);
    }

    internal sealed class PresenceAnimation
    {
        private const string AnimationPath = "Packages/com.blueteamgames.code-together/Editor/Animations/";
        private static readonly string[] PoseNames = { "IDLE", "IDE", "ENGINE", "GAMESTYLE", "AWAY", "CHATTING" };
        private static readonly PresenceAnimation[] Core = new PresenceAnimation[PoseNames.Length];
        private static readonly bool[] TriedCore = new bool[PoseNames.Length];
        private static readonly PresenceAnimation[,] Transitions = new PresenceAnimation[PoseNames.Length + 1, PoseNames.Length];

        internal readonly Texture2D Texture;
        internal readonly PresenceAnimationSheet Sheet;

        internal PresenceAnimation(Texture2D texture, PresenceAnimationSheet sheet)
        {
            Texture = texture;
            Sheet = sheet;
        }

        internal static PresenceAnimation LoadCore(PresencePose pose)
        {
            int index = (int)pose;
            if (!TriedCore[index])
            {
                TriedCore[index] = true;
                Core[index] = Load(AnimationPath + "Core/" + PoseNames[index], true);
            }
            return Core[index];
        }

        internal static PresenceAnimation LoadTransition(PresencePose? from, PresencePose to)
        {
            if (from == to) return null;
            int source = from.HasValue ? (int)from.Value : PoseNames.Length;
            int target = (int)to;
            if (Transitions[source, target] == null)
            {
                string folder = from.HasValue ? PoseNames[source] + "_to_" + PoseNames[target] : "ENTER_SESSION/" + PoseNames[target];
                Transitions[source, target] = Load(AnimationPath + "Transitions/" + folder, false);
            }
            return Transitions[source, target];
        }

        internal static PresenceAnimation LoadAgentCore(string provider, string state) =>
            Load(AnimationPath + "Agents/" + provider + "/Core/" + state, true);

        internal static PresenceAnimation LoadAgentTransition(string provider, string from, string to) =>
            Load(AnimationPath + "Agents/" + provider + "/Transitions/" + from + "_to_" + to, false);

        private static PresenceAnimation Load(string path, bool loop)
        {
            var data = AssetDatabase.LoadAssetAtPath<TextAsset>(path + "/sprite-sheet.json");
            if (data == null) return null;
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path + "/sprite-sheet.png");
            if (texture == null) return null;
            try
            {
                var sheet = LocalCoordinatorProtocol.Read<PresenceAnimationSheet>(data.text);
                if (sheet != null && sheet.loop == loop && sheet.Prepare(texture.width, texture.height))
                    return new PresenceAnimation(texture, sheet);
            }
            catch (SerializationException) { }
            return null;
        }

        internal static PresencePose ResolvePose(string activity, CoordinatorParticipantApp[] apps)
        {
            switch (activity)
            {
                case "ide": return PresencePose.Ide;
                case "chat":
                case "chatting": return PresencePose.Chatting;
                case "away": return PresencePose.Away;
                case "gamestyle":
                case "game-style": return PresencePose.GameStyle;
                case "engine":
                    bool gameStyle = false;
                    for (int i = 0; apps != null && i < apps.Length; i++)
                    {
                        switch (apps[i]?.ownerApp)
                        {
                            case "unity":
                            case "unreal":
                            case "godot": return PresencePose.Engine;
                            case "gamestyle":
                            case "game-style": gameStyle = true; break;
                        }
                    }
                    return gameStyle ? PresencePose.GameStyle : PresencePose.Engine;
                default: return PresencePose.Idle;
            }
        }
    }

    internal sealed class PresencePlayback
    {
        private readonly Func<PresencePose?, PresencePose, PresenceAnimation> _loadTransition;
        private readonly Func<PresencePose, PresenceAnimation> _loadCore;
        private double _startedAt;
        private PresencePose? _entryPose;

        internal PresencePose? Pose { get; private set; }
        internal PresenceAnimation Clip { get; private set; }

        internal PresencePlayback() : this(PresenceAnimation.LoadTransition, PresenceAnimation.LoadCore) { }

        internal PresencePlayback(Func<PresencePose?, PresencePose, PresenceAnimation> loadTransition, Func<PresencePose, PresenceAnimation> loadCore)
        {
            _loadTransition = loadTransition;
            _loadCore = loadCore;
        }

        internal void SetPose(PresencePose pose, bool dots, double now)
        {
            if (Pose == pose) return;
            PresencePose? previous = Pose;
            Pose = pose;
            if (dots) ShowMode(true, now);
            else if (!_entryPose.HasValue)
            {
                StartClip(previous, pose, now);
                if (!previous.HasValue && Clip != null && !Clip.Sheet.loop) _entryPose = pose;
            }
        }

        internal void ShowMode(bool dots, double now)
        {
            if (dots)
            {
                Clip = null;
                _entryPose = null;
            }
            else if (Clip == null && Pose.HasValue)
            {
                Clip = _loadCore(Pose.Value);
                _startedAt = now;
            }
        }

        internal int Advance(double now)
        {
            if (Clip == null) return -1;
            double elapsedMs = (now - _startedAt) * 1000;
            if (!Clip.Sheet.loop && elapsedMs >= Clip.Sheet.DurationMs)
            {
                _startedAt += Clip.Sheet.DurationMs / 1000.0;
                PresencePose? entry = _entryPose;
                _entryPose = null;
                if (entry.HasValue && entry != Pose)
                {
                    StartClip(entry, Pose.Value, _startedAt);
                    return Advance(now);
                }
                Clip = _loadCore(Pose.Value);
                elapsedMs = (now - _startedAt) * 1000;
            }
            return Clip == null ? -1 : Clip.Sheet.FrameAt(elapsedMs);
        }

        private void StartClip(PresencePose? from, PresencePose to, double now)
        {
            Clip = _loadTransition(from, to) ?? _loadCore(to);
            _startedAt = now;
        }
    }
}
