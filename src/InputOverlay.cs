using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace CatInWindows
{
    // Artwork uses the same 214-unit square as the GIF stage. The board stays
    // readable when the cat turns; only the mouse changes its place on the desk.
    internal sealed class InputOverlay : FrameworkElement
    {
        const double Stage = 214, Unit = 7.35, Row = 5.2;
        static readonly Brush Case = Shade("#565760", "#43444C"), Edge = Paint("#35353B"), Lip = Paint("#787880");
        static readonly Brush Key = Shade("#FBF2E2", "#E5D8C6"), Special = Shade("#DFD6C9", "#C4B9AB"), Legend = Paint("#514C4A");
        static readonly Brush Hot = Paint("#FFAE83"), Pressed = Paint("#FF824E"), HotEdge = Paint("#9A452D"), HotInk = Paint("#402B26");
        static readonly Brush MouseShell = Shade("#F3E9D7", "#D4C6AF"), MouseRight = Shade("#E8DECD", "#D5C8B5"), MouseLight = Paint("#F9F1E2");
        static readonly Brush WheelDark = Paint("#55535B"), Shadow = Paint("#38302F33");
        static readonly Pen Perimeter = Stroke(Edge, .95), Seam = Stroke(Lip, .62), PressedLine = Stroke(HotEdge, .65);
        static readonly Pen Axle = Stroke(WheelDark, .65), Trim = Stroke(MouseLight, .7);
        static readonly Typeface Type = new Typeface(new FontFamily("Segoe UI, Microsoft YaHei UI, Microsoft YaHei"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        static readonly Geometry BoardShape = Shape("M 24.5,177 Q 24.7,174.9 27.2,174.9 L 190.4,174.9 Q 192.7,174.9 192.9,177 L 193.3,205.6 Q 193.7,209 190.2,209 L 22.3,209 Q 18.8,209 19.4,205.8 Z");
        static readonly Geometry MouseBody = Shape("M 13.3,1.3 C 19.8,.6 25,5.4 25.6,12.4 L 26.6,22.4 C 27.4,29.2 23.3,34.8 16,35.6 C 8.8,36.2 3.3,31.7 2.6,25.1 L 1.7,15 C .9,7.9 5.4,2 13.3,1.3 Z");
        static readonly Geometry LeftButton = Shape("M 13.2,2 C 6.7,2.8 2,7.7 2.6,14.6 L 2.9,17.5 Q 8.2,18.1 14.7,15.2 L 13.2,2 Z");
        static readonly Geometry RightButton = Shape("M 14.15,1.95 C 20.3,1.8 24,6.6 24.8,12.5 L 25.15,15.1 Q 20.5,17.25 15.5,15.15 Z");
        static readonly Geometry ButtonSeam = Shape("M 2.9,17.6 Q 9.1,18.6 15.0,15.4 Q 20.7,17.8 25.2,15.2 M 15.0,15.3 L 13.6,2.05");
        static readonly Geometry LowerShine = Shape("M 6.0,27.2 Q 7.5,32.6 13.4,33.4");
        static readonly Geometry BackButton = Shape("M 2.7,24.4 L 3.3,28.6 Q 3.5,29.4 4.2,29.1 L 4.5,28.6 L 3.8,24.4 Z");
        static readonly Geometry ForwardButton = Shape("M 2.1,18.8 L 2.6,23.1 L 3.8,23.2 L 3.3,18.8 Q 2.7,18.1 2.1,18.8 Z");
        static readonly List<Cap> Caps = MakeCaps();

        readonly InputFeedback feedback;
        internal readonly FrameworkElement Props;
        DrawingGroup board;
        InputDeviceKind device;
        bool mirrorMouse;
        double frameTime, pixelsPerDip;
        int revision = -1;
        string cueText;
        FormattedText cueRun;

        internal InputOverlay(InputFeedback feedback)
        {
            this.feedback = feedback;
            IsHitTestVisible = false;
            Focusable = false;
            Props = new PropLayer(this);
        }

        // The desktop image stays transparent between these two WPF layers.
        // Paws can cover the back of the device while the key name stays legible.
        sealed class PropLayer : FrameworkElement
        {
            readonly InputOverlay owner;
            internal PropLayer(InputOverlay owner)
            {
                this.owner = owner;
                IsHitTestVisible = false;
                Focusable = false;
            }

            protected override void OnRender(DrawingContext dc)
            {
                owner.RenderDevice(dc, this, false);
            }
        }

        internal void Refresh(double now, int clipId, bool mirrored)
        {
            frameTime = now;
            InputDeviceKind next = feedback.Device(now);
            if (next == InputDeviceKind.None)
            {
                if (clipId == 9) next = InputDeviceKind.Keyboard;
                else if (clipId == 10 || clipId == 11 || InteractionClips.IsGaze(clipId)) next = InputDeviceKind.Mouse;
            }
            int state = feedback.VisualRevision(now);
            bool swap = next == InputDeviceKind.Mouse && mirrored;
            if (next == device && swap == mirrorMouse && state == revision) return;
            device = next;
            mirrorMouse = swap;
            revision = state;
            string label = device == InputDeviceKind.Keyboard ? feedback.KeyLabel(now) :
                           device == InputDeviceKind.Mouse ? feedback.MouseLabel(now) : null;
            if (!String.Equals(cueText, label, StringComparison.Ordinal))
            {
                cueText = label;
                cueRun = null;
            }
            Props.InvalidateVisual();
            InvalidateVisual();
        }

        static SolidColorBrush Paint(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        static LinearGradientBrush Shade(string top, string bottom)
        {
            var brush = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(top),
                (Color)ColorConverter.ConvertFromString(bottom), new Point(.35, 0), new Point(.6, 1));
            brush.Freeze();
            return brush;
        }

        static Pen Stroke(Brush brush, double thickness)
        {
            var pen = new Pen(brush, thickness);
            pen.LineJoin = PenLineJoin.Round;
            pen.StartLineCap = pen.EndLineCap = PenLineCap.Round;
            pen.Freeze();
            return pen;
        }

        static Geometry Shape(string data)
        {
            var shape = Geometry.Parse(data);
            shape.Freeze();
            return shape;
        }

        static FormattedText Text(string value, double size, Brush ink, double pixelScale)
        {
            return new FormattedText(value, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Type, size, ink, pixelScale);
        }

        sealed class Cap
        {
            internal int Code;
            internal Rect Box;
            internal string Legend;
            internal bool Accent;
        }

        // Positions in keyboard units. Widths reproduce the stagger and the
        // larger keys instead of assigning each character a uniform grid cell.
        static void Add(List<Cap> caps, int row, double start, int code, string legend, double width, bool accent, int rows)
        {
            double skew = (5 - row) * .52;
            caps.Add(new Cap {
                Code = code, Legend = legend, Accent = accent,
                Box = new Rect(22.7 + skew + start * Unit, 176.8 + row * Row + (row == 0 ? 0 : 1.0),
                    width * Unit - 1.02, (rows * Row - 1.0) - (row == 0 ? .65 : 0))
            });
        }

        static void Run(List<Cap> caps, int row, double start, int[] codes, string[] labels)
        {
            for (int i = 0; i < codes.Length; ++i)
                Add(caps, row, start + i, codes[i], labels[i], 1, false, 1);
        }

        static void Letters(List<Cap> caps, int row, double start, string letters)
        {
            for (int i = 0; i < letters.Length; ++i)
                Add(caps, row, start + i, letters[i], letters.Substring(i, 1), 1, false, 1);
        }

        static List<Cap> MakeCaps()
        {
            var c = new List<Cap>(106);
            Add(c, 0, 0, 0x1B, "esc", 1, true, 1);
            for (int n = 0; n < 12; n++)
                Add(c, 0, 1.7 + n + (n / 4) * .6, 0x70 + n, "F" + (n + 1).ToString(CultureInfo.InvariantCulture), 1, false, 1);
            Run(c, 1, 0, new int[] {0xC0,'1','2','3','4','5','6','7','8','9','0',0xBD,0xBB},
                new string[] {"~","1","2","3","4","5","6","7","8","9","0","−","+"});
            Add(c, 1, 13, 0x08, "←", 2, true, 1);
            Add(c, 2, 0, 9, "tab", 1.5, true, 1);
            Letters(c, 2, 1.5, "QWERTYUIOP");
            Run(c, 2, 11.5, new int[] {0xDB,0xDD}, new string[] {"[","]"});
            Add(c, 2, 13.5, 0xDC, "\\", 1.5, false, 1);
            Add(c, 3, 0, 0x14, "caps", 1.75, true, 1);
            Letters(c, 3, 1.75, "ASDFGHJKL");
            Run(c, 3, 10.75, new int[] {0xBA,0xDE}, new string[] {";","'"});
            Add(c, 3, 12.75, 0x0D, "enter", 2.25, true, 1);
            Add(c, 4, 0, 0xA0, "shift", 2.25, true, 1);
            Letters(c, 4, 2.25, "ZXCVBNM");
            Run(c, 4, 9.25, new int[] {0xBC,0xBE,0xBF}, new string[] {",",".","/"});
            Add(c, 4, 12.25, 0xA1, "shift", 2.75, true, 1);
            Add(c, 5, 0, 0xA2, "ctrl", 1.25, true, 1);
            Add(c, 5, 1.25, 0x5B, "◆", 1.25, true, 1);
            Add(c, 5, 2.5, 0xA4, "alt", 1.25, true, 1);
            Add(c, 5, 3.75, 0x20, "", 6.25, false, 1);
            Add(c, 5, 10, 0xA5, "alt", 1.25, true, 1);
            Add(c, 5, 11.25, 0x5C, "◆", 1.25, true, 1);
            Add(c, 5, 12.5, 0x5D, "≡", 1.25, true, 1);
            Add(c, 5, 13.75, 0xA3, "ctrl", 1.25, true, 1);
            const double nav = 15.4, pad = 18.8;
            Run(c, 0, nav, new int[] {0x2C,0x91,0x13}, new string[] {"pr","sl","Ⅱ"});
            Run(c, 1, nav, new int[] {0x2D,0x24,0x21}, new string[] {"ins","↖","↑"});
            Run(c, 2, nav, new int[] {0x2E,0x23,0x22}, new string[] {"del","end","↓"});
            Add(c, 4, nav + 1, 0x26, "↑", 1, true, 1);
            Run(c, 5, nav, new int[] {0x25,0x28,0x27}, new string[] {"←","↓","→"});
            Run(c, 1, pad, new int[] {0x90,0x6F,0x6A,0x6D}, new string[] {"num","/","*","−"});
            Run(c, 2, pad, new int[] {0x67,0x68,0x69}, new string[] {"7","8","9"});
            Run(c, 3, pad, new int[] {0x64,0x65,0x66}, new string[] {"4","5","6"});
            Run(c, 4, pad, new int[] {0x61,0x62,0x63}, new string[] {"1","2","3"});
            Add(c, 2, pad + 3, 0x6B, "+", 1, true, 2);
            Add(c, 4, pad + 3, 0x100, "↵", 1, true, 2);
            Add(c, 5, pad, 0x60, "0", 2, false, 1);
            Add(c, 5, pad + 2, 0x6E, ".", 1, false, 1);
            return c;
        }

        static void DrawCap(DrawingContext dc, Cap cap, bool pressed, double pixelScale)
        {
            Rect r = cap.Box;
            dc.DrawRoundedRectangle(pressed ? Pressed : (cap.Accent ? Special : Key), pressed ? PressedLine : null, r, .85, .85);
            if (cap.Legend.Length == 0) return;
            FormattedText text = Text(cap.Legend, cap.Legend.Length > 1 ? 2.5 : 3.35, pressed ? HotInk : Legend, pixelScale);
            dc.DrawText(text, new Point(r.X + (r.Width - text.Width) / 2, r.Y + (r.Height - text.Height) / 2 - .05));
        }

        static DrawingGroup DrawBoard(double pixelScale)
        {
            var drawing = new DrawingGroup();
            using (DrawingContext dc = drawing.Open())
            {
                dc.PushTransform(new TranslateTransform(0, 1.4));
                dc.DrawGeometry(Shadow, null, BoardShape);
                dc.Pop();
                dc.DrawGeometry(Case, Perimeter, BoardShape);
                dc.DrawLine(Seam, new Point(21.4, 207.1), new Point(190.5, 207.1));
                foreach (Cap cap in Caps) DrawCap(dc, cap, false, pixelScale);
            }
            drawing.Freeze();
            return drawing;
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            RenderDevice(dc, this, true);
        }

        void RenderDevice(DrawingContext dc, FrameworkElement layer, bool cueOnly)
        {
            if (device == InputDeviceKind.None || layer.ActualWidth <= 0 || layer.ActualHeight <= 0) return;
            double dpi = VisualTreeHelper.GetDpi(layer).PixelsPerDip;
            if (dpi != pixelsPerDip)
            {
                pixelsPerDip = dpi;
                board = null;
                cueRun = null;
            }
            double scale = Math.Min(layer.ActualWidth, layer.ActualHeight) / Stage;
            dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, (layer.ActualWidth - Stage * scale) / 2, (layer.ActualHeight - Stage * scale) / 2));
            double mouseX = mirrorMouse ? 49 : 137;
            if (cueOnly)
            {
                if (device == InputDeviceKind.Keyboard) DrawCue(dc, 191, 164, true);
                else DrawCue(dc, mirrorMouse ? mouseX - 3 : mouseX + 30, 187, mirrorMouse);
            }
            else if (device == InputDeviceKind.Keyboard)
            {
                if (board == null) board = DrawBoard(dpi);
                dc.PushTransform(new TranslateTransform(0, -2));
                dc.DrawDrawing(board);
                foreach (Cap cap in Caps)
                    if (feedback.KeyLit(cap.Code, frameTime)) DrawCap(dc, cap, true, dpi);
                dc.Pop();
            }
            else
            {
                dc.PushTransform(new TranslateTransform(mouseX, 159));
                DrawMouse(dc);
                dc.Pop();
            }
            dc.Pop();
        }

        void DrawCue(DrawingContext dc, double anchorX, double y, bool alignRight)
        {
            if (String.IsNullOrEmpty(cueText)) return;
            if (cueRun == null) cueRun = Text(cueText, 11, HotInk, pixelsPerDip);
            // Long chords fit within the stage, even at the outside mouse edge.
            double width = Math.Min(199, cueRun.Width + 13), height = Math.Max(16, cueRun.Height + .5);
            double x = Math.Max(3.5, Math.Min(Stage - width - 3.5, alignRight ? anchorX - width : anchorX));
            var pill = new Rect(x, y - height / 2, width, height);
            dc.DrawRoundedRectangle(Hot, PressedLine, pill, 4.3, 4.3);
            Point center = new Point(pill.X + width / 2, y);
            double fit = Math.Min(1, (width - 8) / cueRun.Width);
            dc.PushTransform(new ScaleTransform(fit, fit, center.X, center.Y));
            dc.DrawText(cueRun, new Point(center.X - cueRun.Width / 2, y - cueRun.Height / 2 - .35));
            dc.Pop();
        }

        void DrawMouse(DrawingContext dc)
        {
            dc.PushTransform(new TranslateTransform(.2, 1.2));
            dc.DrawGeometry(Shadow, null, MouseBody);
            dc.Pop();
            dc.DrawGeometry(MouseShell, Perimeter, MouseBody);
            dc.DrawGeometry(feedback.MouseLit(1, frameTime) ? Pressed : MouseLight, null, LeftButton);
            dc.DrawGeometry(feedback.MouseLit(2, frameTime) ? Pressed : MouseRight, null, RightButton);
            dc.DrawGeometry(null, Axle, ButtonSeam);
            dc.DrawGeometry(null, Trim, LowerShine);
            dc.DrawGeometry(feedback.MouseLit(5, frameTime) ? Hot : WheelDark, null, BackButton);
            dc.DrawGeometry(feedback.MouseLit(6, frameTime) ? Hot : WheelDark, null, ForwardButton);
            int turn = feedback.Wheel(frameTime);
            dc.PushTransform(new RotateTransform(-5, 14.3, 10.3));
            var slot = new Rect(12.6, 6.3, 3.4, 7.9);
            dc.DrawRoundedRectangle(feedback.MouseLit(4, frameTime) || turn != 0 ? Hot : WheelDark, Axle, slot, 1.55, 1.55);
            Pen ribs = turn != 0 || feedback.MouseLit(4, frameTime) ? PressedLine : Seam;
            for (int i = 0; i < 3; ++i)
                dc.DrawLine(ribs, new Point(13.4, 8.8 + i * 1.3), new Point(15.3, 8.8 + i * 1.3));
            dc.Pop();
        }
    }
}
