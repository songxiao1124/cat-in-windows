using System;
using System.Collections.Generic;

namespace CatInWindows
{
    internal sealed class PetMotion
    {
        internal static readonly string[] Names = {
            "", "踩奶", "拍红绒球", "伸懒腰起身", "打完哈欠", "低头舔前爪", "后爪挠耳朵",
            "翻肚皮撒娇", "扑抓后落地", "打字轻敲前爪", "目光追随", "轻点前爪",
            "坐姿慢眨眼", "卧姿呼吸动耳", "侧面慢走", "完整打哈欠", "起跳扑抓落地"
        };

        private const int Ball = 2, Belly = 7, Jump = 8, AlternateJump = 16;
        private enum Mode { Idle, Typing, Gaze, PlayingWithCat, Manual, Demo }
        private Mode mode;
        private readonly ShuffleBag idleActions, clickActions;
        private bool useAlternateJump;
        private double started, lastKey;
        internal int Clip { get; private set; }
        internal bool Idle { get { return mode == Mode.Idle; } }
        internal bool Demo { get { return mode == Mode.Demo; } }
        private bool CanReact { get { return !Demo && mode != Mode.Manual; } }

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
            Begin(Mode.Idle, id, now);
        }

        internal void Key(double now)
        {
            if (!CanReact) return;
            lastKey = now;
            if (mode != Mode.Typing) Interrupt(Mode.Typing, 9, now);
        }

        internal void PointerEntered(double now)
        {
            if (Idle) Interrupt(Mode.Gaze, 10, now);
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
