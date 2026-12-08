using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CatInWindows
{
    internal sealed class PetMenuStyle : ToolStripProfessionalRenderer
    {
        static readonly Color Paper = Color.FromArgb(255, 252, 247);
        static readonly Color Ink = Color.FromArgb(56, 50, 46);
        static readonly Color IconInk = Color.FromArgb(97, 86, 78);
        static readonly Color Hover = Color.FromArgb(243, 232, 220);
        static readonly Color Edge = Color.FromArgb(204, 195, 184);
        static readonly Color Divider = Color.FromArgb(226, 217, 207);
        static readonly Color Accent = Color.FromArgb(158, 78, 46);
        int dpi;

        PetMenuStyle() { RoundedEdges = false; }

        internal static void Apply(ContextMenuStrip menu)
        {
            var fonts = new Dictionary<int, Font>();
            menu.Disposed += delegate { foreach (Font font in fonts.Values) font.Dispose(); };
            Configure(menu, true, fonts);
        }

        static void Configure(ToolStripDropDownMenu menu, bool root, Dictionary<int, Font> fonts)
        {
            var style = new PetMenuStyle();
            var system = new ToolStripSystemRenderer();
            bool systemPalette = false;
            var slider = menu.Items.Count == 1 ? menu.Items[0] as PetSizeSlider : null;
            menu.DropShadowEnabled = true;
            menu.ShowImageMargin = false;
            menu.ShowCheckMargin = slider == null;
            Action update = delegate
            {
                bool contrast = SystemInformation.HighContrast;
                int dpi = PopupDpi(menu);
                ToolStripRenderer renderer = contrast ? (ToolStripRenderer)system : style;
                // Automatically generated drop-downs may report their owner's
                // renderer even when an explicit renderer has been assigned.
                if (style.dpi == dpi && systemPalette == contrast)
                {
                    style.Shape(menu);
                    return;
                }
                style.dpi = dpi;
                systemPalette = contrast;
                menu.SuspendLayout();
                menu.Renderer = renderer;
                Font font = SystemFonts.MenuFont;
                if (!contrast && !fonts.TryGetValue(dpi, out font))
                {
                    float pixels = Math.Max(9.5f, SystemFonts.MenuFont.SizeInPoints) * dpi / 72f;
                    font = new Font("Microsoft YaHei UI", pixels, FontStyle.Regular, GraphicsUnit.Pixel);
                    fonts.Add(dpi, font);
                }
                menu.Font = font;
                menu.BackColor = contrast ? SystemColors.Menu : Paper;
                menu.ForeColor = contrast ? SystemColors.MenuText : Ink;
                int width = style.Px(root ? 190 : slider != null ? 228 : 165);
                int rowHeight = Math.Max(style.Px(root ? 32 : 28), menu.Font.Height + style.Px(8));
                foreach (ToolStripItem item in menu.Items)
                    if (item is ToolStripMenuItem)
                        width = Math.Max(width, TextRenderer.MeasureText(item.Text, menu.Font).Width + style.Px(root ? 68 : 42));
                menu.MinimumSize = new Size(width, 0);
                if (slider != null)
                {
                    menu.Padding = new Padding(style.Px(1));
                    slider.ApplyStyle(width, style.Px(12), style.Px(28), font, menu.BackColor, menu.ForeColor);
                }
                // A ToolStripDropDownMenu's auto-sized rows can be narrower than
                // its MinimumSize. Give the whole painted row one click target.
                foreach (ToolStripItem item in menu.Items)
                    if (item is ToolStripMenuItem)
                    {
                        item.AutoSize = false;
                        item.Size = new Size(width, rowHeight);
                        item.Margin = new Padding(0, item == menu.Items[0] ? style.Px(3) : 0, 0,
                            item == menu.Items[menu.Items.Count - 1] ? style.Px(3) : 0);
                    }
                menu.ResumeLayout(true);
                style.Shape(menu);
            };
            menu.Opening += delegate { update(); };
            menu.SizeChanged += delegate { style.Shape(menu); };
            menu.HandleCreated += delegate { style.Shape(menu); };
            update();
            foreach (ToolStripItem entry in menu.Items)
            {
                var item = entry as ToolStripMenuItem;
                if (item != null && item.HasDropDownItems)
                    Configure((ToolStripDropDownMenu)item.DropDown, false, fonts);
            }
        }

        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point point, uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

        static int PopupDpi(ToolStripDropDownMenu menu)
        {
            Point point = Cursor.Position;
            if (menu.OwnerItem != null && menu.OwnerItem.Owner != null && menu.OwnerItem.Owner.Visible)
                point = menu.OwnerItem.Owner.PointToScreen(menu.OwnerItem.Bounds.Location);
            uint x, y;
            return GetDpiForMonitor(MonitorFromPoint(point, 2), 0, out x, out y) == 0 && x > 0
                ? (int)x : Math.Max(96, menu.DeviceDpi);
        }

        int Px(int value) { return (int)Math.Round(value * dpi / 96.0); }
        float Scale { get { return dpi / 96f; } }

        static GraphicsPath Round(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        void Shape(ToolStripDropDownMenu menu)
        {
            if (dpi == 0 || menu.Width < 2 || menu.Height < 2) return;
            if (SystemInformation.HighContrast) { menu.Region = null; return; }
            using (var outline = Round(menu.ClientRectangle, Px(9)))
                menu.Region = new Region(outline);
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            e.Graphics.Clear(Paper);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (e.ToolStrip.Width < 2 || e.ToolStrip.Height < 2) return;
            var saved = e.Graphics.Save();
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Edge, Scale))
            using (var rim = Round(new RectangleF(.5f * Scale, .5f * Scale,
                e.ToolStrip.Width - Scale, e.ToolStrip.Height - Scale), Px(9)))
                e.Graphics.DrawPath(pen, rim);
            e.Graphics.Restore(saved);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            var item = (ToolStripMenuItem)e.Item;
            var g = e.Graphics;
            var saved = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if ((item.Selected || item.Pressed) && item.Enabled && item.Width > Px(12) && item.Height > Px(5))
                using (var fill = new SolidBrush(Hover))
                using (var box = Round(new RectangleF(Px(4), Px(1), item.Width - Px(8), item.Height - Px(2)), Px(5)))
                    g.FillPath(fill, box);
            if (item.Owner is ContextMenuStrip)
            {
                bool rtl = item.RightToLeft == RightToLeft.Yes;
                int iconX = rtl ? item.Width - Px(28) : Px(12);
                g.TranslateTransform(iconX, (item.Height - Px(16)) / 2f);
                g.ScaleTransform(Scale, Scale);
                using (var pen = new Pen(item.Enabled ? IconInk : SystemColors.GrayText, 1.45f))
                {
                    pen.LineJoin = LineJoin.Round;
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    Icon(g, pen, item.Name);
                }
            }
            g.Restore(saved);
        }

        // Each symbol uses a 16-unit box. Stateful commands keep their symbol
        // when a checkmark is present at the opposite edge of the row.
        static void Icon(Graphics g, Pen p, string id)
        {
            switch (id)
            {
                case "actions":
                    for (int row = 0; row < 3; row++)
                    {
                        g.DrawLine(p, 2, 4 + row * 4, 3, 4 + row * 4);
                        g.DrawLine(p, 6, 4 + row * 4, 14, 4 + row * 4);
                    }
                    break;
                case "demo":
                    g.DrawPolygon(p, new[] { new Point(4, 2), new Point(13, 8), new Point(4, 14) });
                    break;
                case "pause":
                    g.DrawLine(p, 5, 3, 5, 13);
                    g.DrawLine(p, 11, 3, 11, 13);
                    break;
                case "size":
                    g.DrawLines(p, new[] { new Point(2, 7), new Point(2, 2), new Point(7, 2) });
                    g.DrawLines(p, new[] { new Point(14, 9), new Point(14, 14), new Point(9, 14) });
                    g.DrawLine(p, 3, 3, 6, 6);
                    g.DrawLine(p, 13, 13, 10, 10);
                    break;
                case "position":
                    g.DrawRectangle(p, 1.5f, 2.5f, 13, 10.5f);
                    using (var fill = new SolidBrush(p.Color)) g.FillRectangle(fill, 9, 8, 3.5f, 3);
                    break;
                case "feedback":
                    using (var board = Round(new RectangleF(.9f, 3.2f, 14.2f, 9.7f), 1.8f)) g.DrawPath(p, board);
                    for (int i = 0; i < 4; i++) g.DrawLine(p, 3.8f + i * 2.7f, 6.6f, 4 + i * 2.7f, 6.6f);
                    g.DrawLine(p, 5.2f, 9.8f, 10.8f, 9.8f);
                    break;
                case "clickThrough":
                    g.DrawPolygon(p, new[] { new Point(3, 1), new Point(13, 9), new Point(8, 9), new Point(6, 14) });
                    break;
                case "startup":
                    g.DrawArc(p, 2.5f, 3, 11, 11, -55, 290);
                    g.DrawLine(p, 8, 1.5f, 8, 8);
                    break;
                case "exit":
                    g.DrawArc(p, 2.2f, 2.4f, 11.6f, 11.6f, -54, 288);
                    g.DrawLine(p, 8, 1, 8, 7);
                    break;
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            bool root = e.Item.Owner is ContextMenuStrip;
            var bounds = new Rectangle(Px(root ? 37 : 32), 0, Math.Max(1, e.Item.Width - Px(root ? 68 : 42)), e.Item.Height);
            bool rtl = e.Item.RightToLeft == RightToLeft.Yes;
            if (rtl) bounds.X = e.Item.Width - bounds.Right;
            var flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPadding | (rtl ? TextFormatFlags.Right | TextFormatFlags.RightToLeft : TextFormatFlags.Left);
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, bounds, e.Item.Enabled ? Ink : SystemColors.GrayText, flags);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            bool root = e.Item.Owner is ContextMenuStrip;
            bool rtl = e.Item.RightToLeft == RightToLeft.Yes;
            float x = root != rtl ? e.Item.Width - Px(21) : Px(16);
            float y = e.Item.Height / 2f;
            var g = e.Graphics;
            var saved = g.Save();
            g.TranslateTransform(x, y);
            g.ScaleTransform(Scale, Scale);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var fill = new SolidBrush(Accent))
            using (var tick = new Pen(Color.White, 1.45f))
            {
                g.FillEllipse(fill, -6.5f, -6.5f, 13, 13);
                tick.StartCap = tick.EndCap = LineCap.Round;
                tick.LineJoin = LineJoin.Round;
                g.DrawLines(tick, new[] { new PointF(-3.3f,.1f), new PointF(-1,2.5f), new PointF(3.4f,-2.5f) });
            }
            g.Restore(saved);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            if (e.Direction != ArrowDirection.Left && e.Direction != ArrowDirection.Right)
            { base.OnRenderArrow(e); return; }
            bool left = e.Direction == ArrowDirection.Left;
            float x = left ? Px(20) : e.Item.Width - Px(20), y = e.Item.Height / 2f;
            float side = (left ? -1 : 1) * Scale;
            var saved = e.Graphics.Save();
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(IconInk, 1.45f * Scale))
            {
                p.StartCap = p.EndCap = LineCap.Round;
                p.LineJoin = LineJoin.Round;
                e.Graphics.DrawLines(p, new[] { new PointF(x-1.5f*side, y-3*Scale),
                    new PointF(x+1.5f*side,y), new PointF(x-1.5f*side,y+3*Scale) });
            }
            e.Graphics.Restore(saved);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using (var p = new Pen(Divider, Scale))
                e.Graphics.DrawLine(p, Px(12), e.Item.Height / 2, e.Item.Width - Px(12), e.Item.Height / 2);
        }
    }
}
