using System.Drawing;
using System.Windows.Forms;

namespace CatInWindows
{
    internal sealed class PetSizeSlider : ToolStripControlHost
    {
        internal readonly TrackBar Slider;
        private readonly Label valueLabel;

        internal PetSizeSlider(int percent) : base(new TableLayoutPanel())
        {
            Name = "sizeSlider";
            AutoSize = false;
            Margin = Padding.Empty;
            Padding = Padding.Empty;

            var panel = (TableLayoutPanel)Control;
            panel.ColumnCount = 2;
            panel.RowCount = 3;
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.Controls.Add(Caption("当前大小", AnchorStyles.Left), 0, 0);
            valueLabel = Caption(percent + "%", AnchorStyles.Right);
            panel.Controls.Add(valueLabel, 1, 0);

            Slider = new TrackBar
            {
                AccessibleName = "小猫显示大小（百分比）",
                Minimum = Preferences.MinimumScale, Maximum = Preferences.MaximumScale, Value = percent,
                SmallChange = 1, LargeChange = 10, TickStyle = TickStyle.None,
                AutoSize = false, Dock = DockStyle.Fill, Margin = Padding.Empty
            };
            Slider.ValueChanged += delegate { valueLabel.Text = Slider.Value + "%"; };
            panel.Controls.Add(Slider, 0, 1);
            panel.SetColumnSpan(Slider, 2);
            panel.Controls.Add(Caption(Slider.Minimum + "%", AnchorStyles.Left), 0, 2);
            panel.Controls.Add(Caption(Slider.Maximum + "%", AnchorStyles.Right), 1, 2);
        }

        private static Label Caption(string text, AnchorStyles side)
        {
            return new Label { Text = text, AutoSize = true, Anchor = side, Margin = Padding.Empty };
        }

        internal void ApplyStyle(int width, int inset, int trackHeight, Font font, Color background, Color foreground)
        {
            Control.Font = font;
            Control.BackColor = Slider.BackColor = background;
            Control.ForeColor = foreground;
            Control.Padding = new Padding(inset, inset / 2, inset, inset / 2);
            Size = new Size(width, Control.Padding.Vertical + 2 * font.Height + trackHeight);
        }
    }
}
