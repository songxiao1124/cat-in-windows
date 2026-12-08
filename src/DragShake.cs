using System;

namespace CatInWindows
{
    // Screen-space samples keep a moving pet window out of the gesture calculation.
    internal sealed class DragShake
    {
        private const double MaxPause = .33;
        private const double ReversalWindow = .55;
        private Axis horizontal, vertical;
        private double lastTime;
        private bool fired;

        internal void Reset(int x, int y, int travelX, int travelY, double now)
        {
            horizontal = new Axis(x, travelX);
            vertical = new Axis(y, travelY);
            lastTime = now;
            fired = false;
        }

        internal bool Sample(int x, int y, double now)
        {
            if (fired) return false;
            if (now - lastTime > MaxPause || now < lastTime)
            {
                horizontal = new Axis(horizontal.Last, horizontal.Travel);
                vertical = new Axis(vertical.Last, vertical.Travel);
            }
            lastTime = now;
            bool shakeX = horizontal.Move(x, now);
            bool shakeY = vertical.Move(y, now);
            fired = shakeX || shakeY;
            return fired;
        }

        private struct Axis
        {
            internal readonly int Travel;
            internal int Last;
            private int extreme, direction;
            private double lastReversal;

            internal Axis(int origin, int travel)
            {
                Last = extreme = origin;
                Travel = Math.Max(1, travel);
                direction = 0;
                lastReversal = double.NegativeInfinity;
            }

            internal bool Move(int position, double now)
            {
                Last = position;
                double delta = (double)position - extreme;
                if (direction != 0 && delta * direction >= 0)
                {
                    extreme = position;
                    return false;
                }
                if (Math.Abs(delta) < Travel) return false;

                bool reversed = direction != 0;
                direction = Math.Sign(delta);
                extreme = position;
                if (!reversed) return false;
                bool quickReturn = now - lastReversal <= ReversalWindow;
                lastReversal = now;
                return quickReturn;
            }
        }
    }
}
