using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Orts.Viewer3D
{
    // Modeless so the game keeps drawing while colour is being adjusted.
    internal sealed class RouteLightColourPicker : Form
    {
        readonly ColourSurface surface;
        readonly TextBox hex;
        readonly Label feedback;

        public RouteLightColourPicker(int rgb, Action<int> changed)
        {
            Text = "Light colour";
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(300, 258);
            ShowInTaskbar = false;
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8), ColumnCount = 2, RowCount = 3 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);
            surface = new ColourSurface(Color.FromArgb(unchecked((int)0xFF000000) | rgb)) { Dock = DockStyle.Fill };
            layout.Controls.Add(surface, 0, 0);
            layout.SetColumnSpan(surface, 2);
            hex = new TextBox { ReadOnly = true, Text = $"#{rgb:X6}", AccessibleName = "Hex colour", Dock = DockStyle.Fill };
            layout.Controls.Add(hex, 0, 1);
            var copy = new Button { Text = "Copy hex", AutoSize = true };
            layout.Controls.Add(copy, 1, 1);
            feedback = new Label { AutoSize = true, Text = "Drag to choose a colour" };
            layout.Controls.Add(feedback, 0, 2);
            layout.SetColumnSpan(feedback, 2);
            copy.Click += (_, _) =>
            {
                try
                {
                    Clipboard.SetText(hex.Text);
                    feedback.Text = "Copied";
                }
                catch (System.Runtime.InteropServices.ExternalException)
                {
                    feedback.Text = "Clipboard busy";
                }
            };
            surface.Changed += value =>
            {
                hex.Text = $"#{value:X6}";
                feedback.Text = "Drag to choose a colour";
                changed(value);
            };
        }

        sealed class ColourSurface : Control
        {
            float hue;
            float saturation;
            float brightness;
            bool draggingHue;

            Rectangle Area => new Rectangle(3, 3, Math.Max(1, Width - 38), Math.Max(1, Height - 6));
            Rectangle HueBar => new Rectangle(Math.Max(5, Width - 27), 3, 23, Math.Max(1, Height - 6));
            public event Action<int> Changed;

            public ColourSurface(Color color)
            {
                DoubleBuffered = true;
                ResizeRedraw = true;
                Cursor = Cursors.Cross;
                hue = color.GetHue() / 360;
                float max = Math.Max(color.R, Math.Max(color.G, color.B));
                float min = Math.Min(color.R, Math.Min(color.G, color.B));
                brightness = max / 255;
                saturation = max > 0 ? (max - min) / max : 0;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                var area = Area;
                var bar = HueBar;
                var graphics = e.Graphics;
                using var sat = new LinearGradientBrush(area, Color.White, FromHsv(hue, 1, 1), LinearGradientMode.Horizontal);
                using var value = new LinearGradientBrush(area, Color.FromArgb(0, Color.Black), Color.Black, LinearGradientMode.Vertical);
                graphics.FillRectangle(sat, area);
                graphics.FillRectangle(value, area);

                using var spectrum = new LinearGradientBrush(bar, Color.Red, Color.Red, LinearGradientMode.Vertical)
                {
                    InterpolationColors = new ColorBlend
                    {
                        Colors = new[] { Color.Red, Color.Yellow, Color.Lime, Color.Cyan, Color.Blue, Color.Magenta, Color.Red },
                        Positions = new[] { 0f, 1f / 6, 2f / 6, 3f / 6, 4f / 6, 5f / 6, 1f },
                    },
                };
                graphics.FillRectangle(spectrum, bar);
                float x = area.Left + saturation * (area.Width - 1);
                float y = area.Top + (1 - brightness) * (area.Height - 1);
                graphics.DrawEllipse(Pens.Black, x - 5, y - 5, 10, 10);
                graphics.DrawEllipse(Pens.White, x - 4, y - 4, 8, 8);
                float hueY = bar.Top + hue * (bar.Height - 1);
                graphics.DrawRectangle(Pens.Black, bar.Left - 1, hueY - 3, bar.Width + 1, 6);
                graphics.DrawRectangle(Pens.White, bar.Left, hueY - 2, bar.Width - 1, 4);
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left || (!Area.Contains(e.Location) && !HueBar.Contains(e.Location))) return;
                draggingHue = HueBar.Contains(e.Location);
                Capture = true;
                SetColour(e.Location);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (Capture && e.Button == MouseButtons.Left) SetColour(e.Location);
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (e.Button != MouseButtons.Left || !Capture) return;
                SetColour(e.Location);
                Capture = false;
            }

            void SetColour(Point point)
            {
                var rect = draggingHue ? HueBar : Area;
                float vertical = Math.Clamp((point.Y - rect.Top) / (float)Math.Max(1, rect.Height - 1), 0, 1);
                if (draggingHue) hue = vertical;
                else
                {
                    saturation = Math.Clamp((point.X - rect.Left) / (float)Math.Max(1, rect.Width - 1), 0, 1);
                    brightness = 1 - vertical;
                }
                Changed?.Invoke(FromHsv(hue, saturation, brightness).ToArgb() & 0xFFFFFF);
                Invalidate();
            }

            static Color FromHsv(float hue, float saturation, float brightness)
            {
                float sector = (hue % 1) * 6;
                float chroma = brightness * saturation;
                float mid = chroma * (1 - Math.Abs(sector % 2 - 1));
                float offset = brightness - chroma;
                var (r, g, b) = (int)sector switch
                {
                    0 => (chroma, mid, 0f),
                    1 => (mid, chroma, 0f),
                    2 => (0f, chroma, mid),
                    3 => (0f, mid, chroma),
                    4 => (mid, 0f, chroma),
                    _ => (chroma, 0f, mid),
                };
                return Color.FromArgb((int)MathF.Round((r + offset) * 255),
                    (int)MathF.Round((g + offset) * 255), (int)MathF.Round((b + offset) * 255));
            }
        }
    }
}
