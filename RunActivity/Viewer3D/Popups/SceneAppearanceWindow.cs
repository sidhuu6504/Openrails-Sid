using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orts.Formats.Msts;

namespace Orts.Viewer3D.Popups
{
    internal sealed class SceneAppearanceWindow : Window
    {
        static readonly string[] Controls =
        {
            "Brightness", "Contrast", "Saturation", "Temperature (cool to warm)",
            "Tint (green to magenta)", "Night darkness", "Moonlight",
        };

        readonly Action back;
        int firstControl;
        bool night;
        WeatherType weather;

        public SceneAppearanceWindow(WindowManager owner, Action back)
            : base(owner, DecorationSize.X + owner.TextFontDefault.Height * 33,
                DecorationSize.Y + owner.TextFontDefault.Height * 15, Viewer.Catalog.GetString("Options"))
        {
            this.back = back;
        }

        // Keep the activity save format compatible with earlier builds.
        protected internal override void Save(BinaryWriter outf) { }
        protected internal override void Restore(BinaryReader inf) { }

        public void Open()
        {
            var viewer = Owner.Viewer;
            weather = viewer.Simulator.WeatherType;
            float sunHeight = viewer.Settings.UseMSTSEnv
                ? viewer.World.MSTSSky.mstsskysolarDirection.Y : viewer.World.Sky.SolarDirection.Y;
            night = SceneAppearance.IsNight(sunHeight);
            firstControl = SceneAppearance.FirstControl(weather, night);
            int line = Owner.TextFontDefault.Height;
            SizeTo(Location.Width, DecorationSize.Y + line * (night ? 19 : 15));
            Layout();
            Visible = true;
        }

        protected override ControlLayout Layout(ControlLayout layout)
        {
            var rows = base.Layout(layout).AddLayoutVertical();
            int line = Owner.TextFontDefault.Height;
            var weatherLabel = weather switch
            {
                WeatherType.Rain => Viewer.Catalog.GetString("Rain"),
                WeatherType.Snow => Viewer.Catalog.GetString("Snow"),
                _ => Viewer.Catalog.GetString("Clear"),
            };
            var dayLabel = night ? Viewer.Catalog.GetString("Night") : Viewer.Catalog.GetString("Day");
            rows.Add(new Label(rows.RemainingWidth, line, $"{weatherLabel}  /  {dayLabel}", LabelAlignment.Center));
            rows.AddHorizontalSeparator();
            int labelWidth = rows.RemainingWidth * 55 / 100;
            int count = night ? SceneAppearance.ControlCount : SceneAppearance.ColorControlCount;
            for (int i = 0; i < count; i++)
            {
                int index = firstControl + i;
                var row = rows.AddLayoutHorizontal(line * 2);
                row.Add(new Label(labelWidth, line * 2, Viewer.Catalog.GetString(Controls[i])));
                row.Add(new ColorSlider(row.RemainingWidth, line * 2, () => Read(index),
                    value => Write(index, value), SaveProfile));
            }

            rows.AddHorizontalSeparator();
            var actions = rows.AddLayoutHorizontal(line * 2);
            var reset = new Label(actions.RemainingWidth / 2, line * 2, Viewer.Catalog.GetString("Reset current profile"), LabelAlignment.Center);
            reset.Click += (_, _) =>
            {
                var profiles = CopyProfiles();
                Array.Clear(profiles, firstControl, SceneAppearance.ControlCount);
                Owner.Viewer.Settings.SceneAppearanceProfiles = profiles;
                SaveProfile();
            };
            actions.Add(reset);
            var close = new Label(actions.RemainingWidth, line * 2, Viewer.Catalog.GetString("Back"), LabelAlignment.Center);
            close.Click += (_, _) => back();
            actions.Add(close);
            return rows;
        }

        int Read(int index) => SceneAppearance.Read(Owner.Viewer.Settings.SceneAppearanceProfiles, index);

        int[] CopyProfiles()
        {
            var current = Owner.Viewer.Settings.SceneAppearanceProfiles;
            var copy = new int[SceneAppearance.ProfileCount * SceneAppearance.ControlCount];
            if (current != null)
                Array.Copy(current, copy, Math.Min(current.Length, copy.Length));
            return copy;
        }

        void Write(int index, int value)
        {
            var profiles = CopyProfiles();
            profiles[index] = value;
            Owner.Viewer.Settings.SceneAppearanceProfiles = profiles;
        }

        void SaveProfile() => Owner.Viewer.Settings.Save(nameof(Owner.Viewer.Settings.SceneAppearanceProfiles));

        sealed class ColorSlider : Label
        {
            readonly Func<int> read;
            readonly Action<int> write;
            readonly Action save;
            bool dragging;

            int Padding => Position.Height / 4;
            int BarLeft => Position.X + Padding;
            int BarWidth => Math.Max(1, Position.Width - Position.Height * 2);

            public ColorSlider(int width, int height, Func<int> read, Action<int> write, Action save)
                : base(width, height, string.Empty)
            {
                this.read = read;
                this.write = write;
                this.save = save;
            }

            internal override void Draw(SpriteBatch spriteBatch, Point offset)
            {
                int value = read();
                int x = offset.X + BarLeft;
                int y = offset.Y + Position.Center.Y;
                int center = x + BarWidth / 2;
                int thumb = x + (value + 100) * BarWidth / 200;
                var texture = WindowManager.WhiteTexture;
                spriteBatch.Draw(texture, new Rectangle(x, y - 2, BarWidth, 4), Microsoft.Xna.Framework.Color.DimGray);
                if (thumb != center)
                    spriteBatch.Draw(texture, new Rectangle(Math.Min(thumb, center), y - 2, Math.Abs(thumb - center), 4), Microsoft.Xna.Framework.Color.SkyBlue);
                spriteBatch.Draw(texture, new Rectangle(center, y - 5, 1, 10), Microsoft.Xna.Framework.Color.LightGray);
                spriteBatch.Draw(texture, new Rectangle(thumb - 3, y - 7, 7, 14), Microsoft.Xna.Framework.Color.White);

                int textX = BarLeft + BarWidth + Padding;
                Font.Draw(spriteBatch, new Rectangle(textX, Position.Y, Position.Right - textX, Position.Height),
                    offset, value.ToString("+0;-0;0"), LabelAlignment.Right, Microsoft.Xna.Framework.Color.White);
            }

            internal override bool HandleMouseDown(WindowMouseEvent e)
            {
                dragging = e.MousePosition.X <= BarLeft + BarWidth + Padding;
                if (dragging) SetFromMouse(e.MousePosition.X);
                return dragging;
            }

            internal override bool HandleMouseMove(WindowMouseEvent e)
            {
                if (!dragging || !UserInput.IsMouseLeftButtonDown) return false;
                SetFromMouse(e.MousePosition.X);
                return true;
            }

            internal override bool HandleMouseUp(WindowMouseEvent e)
            {
                if (!dragging) return false;
                dragging = false;
                SetFromMouse(e.MousePosition.X);
                save();
                return true;
            }

            void SetFromMouse(int x)
            {
                float fraction = Math.Clamp((x - BarLeft) / (float)BarWidth, 0f, 1f);
                int value = (int)Math.Round(fraction * 200f) - 100;
                if (value != read()) write(value);
            }
        }
    }
}