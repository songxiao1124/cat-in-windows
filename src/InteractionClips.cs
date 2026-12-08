using System;
using System.Globalization;

namespace CatInWindows
{
    // Directions are clockwise in screen coordinates. Each ordered pair has
    // its own filmed turn; the counter-clockwise sequence uses separate files.
    internal static class InteractionClips
    {
        internal const int Dizzy = 17;
        internal const int FirstGaze = 18, FirstTurn = 26, LastClip = 41;
        private static readonly string[] Compass = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
        private static readonly string[] Labels = { "上", "右上", "右", "右下", "下", "左下", "左", "左上" };

        internal static bool IsGaze(int id) { return id >= FirstGaze && id <= LastClip; }
        // Fractions of the recorded clips. The leading/trailing quiet period
        // differs for each ordered pair. Leave a few frames of ease at each end.
        // Pairs in each row are clockwise then counter-clockwise, starting at N.
        private static readonly double[] LookArrived = { .43, .34, .40, .36, .27, .30, .36, .56 };
        private static readonly double[] LookReturn = { .72, .75, .72, .73, .53, .72, .74, .73 };
        private static readonly double[] TurnIn = {
            .13, .16,  .04, .01,  .07, .04,  .12, .12,
            .15, .25,  .08, .15,  .16, .15,  .03, .17
        };
        private static readonly double[] TurnOut = {
            .93, .86,  .81, .84,  .94, .82,  .87, .97,
            .96, .91,  .90, .83,  .96, .96,  .92, .85
        };
        internal static double TurnStart(int id) { return TurnIn[id - FirstTurn]; }
        internal static double Handoff(int id)
        {
            return id < FirstTurn ? LookArrived[id - FirstGaze] : TurnOut[id - FirstTurn];
        }
        internal static double ReturnStart(int direction) { return LookReturn[direction]; }
        internal static bool IsDirection(int value) { return value >= 0 && value < Compass.Length; }
        internal static int Gaze(int direction) { return FirstGaze + direction; }
        internal static int Turn(int from, bool clockwise) { return FirstTurn + from * 2 + (clockwise ? 0 : 1); }
        internal static int NextDirection(int from, bool clockwise) { return (from + (clockwise ? 1 : 7)) % 8; }

        internal static int Direction(double dx, double dy, int previous)
        {
            if (dx == 0 && dy == 0) return IsDirection(previous) ? previous : -1;
            double sector = Math.Atan2(dx, -dy) / (Math.PI / 4);
            if (sector < 0) sector += 8;
            if (IsDirection(previous))
            {
                double difference = Math.Abs(sector - previous);
                // Five extra degrees on each side of the current sector stop
                // hand jitter at a diagonal boundary from sending new turns.
                if (Math.Min(difference, 8 - difference) < .5 + 5.0 / 45) return previous;
            }
            return (int)Math.Floor(sector + .5) % 8;
        }

        private static string Tag(int direction)
        {
            return (direction + 1).ToString("00", CultureInfo.InvariantCulture) + "-" + Compass[direction];
        }

        internal static string AssetPath(int id)
        {
            if (!IsGaze(id)) throw new ArgumentOutOfRangeException("id");
            if (id < FirstTurn) return "gaze/gaze-" + Tag(id - FirstGaze) + ".gif";
            int from = (id - FirstTurn) / 2;
            return "transitions/turn-" + Tag(from) + "-to-" + Tag(NextDirection(from, (id - FirstTurn) % 2 == 0)) + ".gif";
        }

        internal static string Label(int id)
        {
            if (!IsGaze(id)) throw new ArgumentOutOfRangeException("id");
            if (id < FirstTurn) return "看向" + Labels[id - FirstGaze] + "方";
            int from = (id - FirstTurn) / 2;
            return Labels[from] + " → " + Labels[NextDirection(from, (id - FirstTurn) % 2 == 0)];
        }
    }
}
