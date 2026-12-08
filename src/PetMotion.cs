using System;
using System.Collections.Generic;

namespace CatInWindows
{
    internal sealed class PetMotion
    {
        private static readonly string[] MainNames = {
            "", "踩奶", "拍红绒球", "伸懒腰起身", "打完哈欠", "低头舔前爪", "后爪挠耳朵",
            "翻肚皮撒娇", "扑抓后落地", "打字轻敲前爪", "目光追随", "轻点前爪",
            "坐姿慢眨眼", "卧姿呼吸动耳", "侧面慢走", "完整打哈欠", "起跳扑抓落地", "晃动时头晕"
        };

        internal static readonly string[] Names = CreateNames();
        private static string[] CreateNames()
        {
            string[] names = new string[InteractionClips.LastClip + 1];
            MainNames.CopyTo(names, 0);
            for (int id = MainNames.Length; id < names.Length; ++id) names[id] = InteractionClips.Label(id);
            return names;
        }

        private const int Ball = 2, Belly = 7, Jump = 8, AlternateJump = 16;
        private const double GazeStillSeconds = 3.5;
        private enum Mode { Idle, Typing, Gaze, PlayingWithCat, Manual, Demo, Dizzy }
        private enum GazePhase { Look, Turn, Return }
        private Mode mode;
        private GazePhase gazePhase;
        private int facing, target;
        private double lastPointerMotion, lastTick, targetChanged, gazeOffset, gazeSpeed;
        private bool clockwise, shakeAvailable;
        private readonly ShuffleBag idleActions, clickActions;
        private bool useAlternateJump;
        private double started, lastKey;
        internal int Clip { get; private set; }
        internal bool Idle { get { return mode == Mode.Idle; } }
        internal bool Demo { get { return mode == Mode.Demo; } }
        internal bool Tracking { get { return mode == Mode.Gaze; } }
        internal bool GazeLeaving { get { return Tracking && target < 0; } }
        internal bool Dizzy { get { return Clip == InteractionClips.Dizzy; } }
        private bool CanReact { get { return !Demo && mode != Mode.Manual && !Dizzy; } }

        internal PetMotion(int seed)
        {
            var random = new Random(seed);
            idleActions = new ShuffleBag(random, 1, 3, 4, 5, 6, 11, 12, 13, 14, 15);
            clickActions = new ShuffleBag(random, Ball, Belly, Jump);
            useAlternateJump = random.Next(2) == 0;
            Reset(0);
        }

        private void Begin(Mode next, int id, double now)
        {
            mode = next;
            Clip = id;
            started = now;
        }

        private void Interrupt(Mode next, int id, double now)
        {
            // An interrupted idle GIF still gets a full play before the next round.
            if (Idle) idleActions.Defer(Clip);
            Begin(next, id, now);
        }

        internal void Reset(double now)
        {
            // Startup and resume both reset the clock. Keep any already selected idle.
            int id = Idle && Clip != 0 ? Clip : idleActions.Take();
            shakeAvailable = false;
            Begin(Mode.Idle, id, now);
        }

        internal void Key(double now)
        {
            if (!CanReact) return;
            lastKey = now;
            if (mode != Mode.Typing) Interrupt(Mode.Typing, 9, now);
        }

        internal void PointerEntered(double now, int direction)
        {
            if (!Idle || !InteractionClips.IsDirection(direction)) return;
            facing = target = direction;
            lastPointerMotion = lastTick = targetChanged = now;
            gazePhase = GazePhase.Look;
            gazeOffset = 0;
            gazeSpeed = 2.5;
            clockwise = true;
            Interrupt(Mode.Gaze, InteractionClips.Gaze(direction), now);
        }

        internal void TrackPointer(int direction)
        {
            TrackPointer(direction, lastTick);
        }

        internal void TrackPointer(int direction, double now)
        {
            if (!Tracking || GazeLeaving) return;
            if (direction != -1 && !InteractionClips.IsDirection(direction)) return;
            if (target != direction) targetChanged = now;
            target = direction;
            lastPointerMotion = Math.Max(now, lastPointerMotion);
        }

        internal void BeginDrag(double now)
        {
            shakeAvailable = !Dizzy;
            if (Tracking) Begin(Mode.Idle, idleActions.Take(), now);
        }

        internal bool Shake(double now)
        {
            if (!shakeAvailable || !CanReact) return false;
            shakeAvailable = false;
            Interrupt(Mode.Dizzy, InteractionClips.Dizzy, now);
            return true;
        }

        internal void EndDrag() { shakeAvailable = false; }

        private double TickGaze(double now, Func<int, double> duration)
        {
            double age = gazeOffset + Math.Max(0, now - started) * gazeSpeed;
            double length = duration(Clip);
            if (gazePhase == GazePhase.Return)
            {
                if (age < length) return age;
                Begin(Mode.Idle, idleActions.Take(), now);
                return 0;
            }
            // An intermediate pose can hand off as soon as the head has arrived.
            // A settled target retains the quieter trailing frames of its own film.
            double end = length * InteractionClips.Handoff(Clip);
            if (age < end) return age;
            double reached = started + (end - gazeOffset) / gazeSpeed;
            if (target == facing && now >= Math.Max(lastPointerMotion + GazeStillSeconds, reached + .55))
                target = -1;
            double held = gazePhase == GazePhase.Look ? length * InteractionClips.ReturnStart(facing) : length - .001;
            if (target == facing) return Math.Min(age, held);

            if (target < 0)
            {
                int baseClip = InteractionClips.Gaze(facing);
                gazeOffset = gazePhase == GazePhase.Look ? Math.Min(age, held) :
                    duration(baseClip) * InteractionClips.ReturnStart(facing);
                gazePhase = GazePhase.Return;
                gazeSpeed = 1;
                Begin(Mode.Gaze, baseClip, now);
                return gazeOffset;
            }

            // Target is the latest pointer direction, not a queue of past
            // motions. Finish each recorded turn before choosing the next edge.
            int steps = (target - facing + 8) % 8;
            if (steps != 4) clockwise = steps < 4;
            int turn = InteractionClips.Turn(facing, clockwise);
            // Pace each whole edge once when it starts. A cross-screen move
            // travels quickly through intermediate poses and eases into its
            // final neighbour. Retargeting cannot jump an active film's clock.
            int distance = Math.Min(steps, 8 - steps);
            double edgeSeconds = .53 - .075 * (distance - 1);
            double turnLength = duration(turn);
            gazeOffset = turnLength * InteractionClips.TurnStart(turn);
            gazeSpeed = (turnLength * InteractionClips.Handoff(turn) - gazeOffset) / edgeSeconds;
            facing = InteractionClips.NextDirection(facing, clockwise);
            gazePhase = GazePhase.Turn;
            // Preserve the fraction of a refresh that ran past the joint. A
            // direction selected after a long hold starts from its own beginning.
            double carry = Math.Min(.035, Math.Max(0, now - Math.Max(reached, targetChanged)));
            Begin(Mode.Gaze, turn, now - carry);
            return gazeOffset + carry * gazeSpeed;
        }

        internal void PetClick(double now)
        {
            if (!CanReact) return;
            int id = clickActions.Take();
            if (id == Jump)
            {
                if (useAlternateJump) id = AlternateJump;
                useAlternateJump = !useAlternateJump;
            }
            Interrupt(Mode.PlayingWithCat, id, now);
        }

        internal void Play(int id, double now)
        {
            if (id < 1 || id >= Names.Length) throw new ArgumentOutOfRangeException("id");
            Interrupt(Mode.Manual, id, now);
        }

        internal void StartDemo(double now)
        {
            Interrupt(Mode.Demo, 1, now);
        }

        internal double Tick(double now, Func<int, double> duration)
        {
            lastTick = now;
            if (Tracking) return TickGaze(now, duration);
            double length = duration(Clip);
            double age = Math.Max(0, now - started);
            if (age < length) return age;
            if (mode == Mode.Typing)
            {
                // Finish the typing cycle containing the last key, allowing a short inter-key pause.
                double cycles = Math.Max(1, Math.Ceiling((lastKey - started + .35) / length));
                if (age < cycles * length) return age;
            }
            if (Demo && Clip < Names.Length - 1) Begin(Mode.Demo, Clip + 1, now);
            else Begin(Mode.Idle, idleActions.Take(), now);
            return 0;
        }

        private sealed class ShuffleBag
        {
            private readonly Random random;
            private readonly int[] actions;
            private readonly Queue<int> pending = new Queue<int>();
            private int last;

            internal ShuffleBag(Random random, params int[] actions)
            {
                this.random = random;
                this.actions = actions;
            }

            internal int Take()
            {
                if (pending.Count == 0)
                {
                    for (int i = actions.Length - 1; i > 0; --i) Swap(i, random.Next(i + 1));
                    if (actions[0] == last) Swap(0, random.Next(1, actions.Length));
                    foreach (int action in actions) pending.Enqueue(action);
                }
                last = pending.Dequeue();
                return last;
            }

            internal void Defer(int id) { pending.Enqueue(id); }

            private void Swap(int a, int b)
            {
                int first = actions[a];
                actions[a] = actions[b];
                actions[b] = first;
            }
        }
    }
}
