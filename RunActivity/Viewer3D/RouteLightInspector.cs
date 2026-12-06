using System;
using System.Globalization;
using System.Windows.Forms;
using ORTS.Common;
using DrawingColor = System.Drawing.Color;
using DrawingPoint = System.Drawing.Point;
using DrawingSize = System.Drawing.Size;

namespace Orts.Viewer3D
{
    internal sealed class RouteLightInspector : TableLayoutPanel
    {
        readonly RouteLightViewport selection;
        readonly FlowLayoutPanel content;
        readonly Label title;
        readonly Label status;
        readonly Button save;
        readonly Button remove;
        readonly NumericUpDown[] position = new NumericUpDown[5];
        readonly ComboBox preset;
        readonly TextBox colour;
        RouteLightColourPicker picker;
        readonly CheckBox spot;
        readonly CheckBox night;
        readonly NumericUpDown intensity;
        readonly NumericUpDown radius;
        readonly TrackBar fogScattering;
        readonly TrackBar fogReach;
        readonly TrackBar fogRadius;
        readonly TrackBar fogAngle;
        readonly NumericUpDown heading;
        readonly NumericUpDown tilt;
        readonly NumericUpDown beam;
        bool filling;
        bool confirmRemove;
        int seenVersion = -1;

        public RouteLightInspector(RouteLightViewport selection, Action saveChanges)
        {
            this.selection = selection;
            Dock = DockStyle.Right;
            Width = 225;
            ColumnCount = 1;
            RowCount = 3;
            Padding = new Padding(7);
            BackColor = System.Drawing.SystemColors.Control;
            RowStyles.Add(new RowStyle(SizeType.AutoSize));
            RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            RowStyles.Add(new RowStyle(SizeType.AutoSize));

            title = new Label { AutoSize = true, MaximumSize = new DrawingSize(195, 0), Text = "Select lights" };
            Controls.Add(title, 0, 0);
            content = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
                WrapContents = false, AutoScroll = true, Enabled = false,
            };
            Controls.Add(content, 0, 1);

            var fields = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Margin = new Padding(0) };
            content.Controls.Add(fields);
            var labels = new[] { "Tile X", "Tile Z", "X (m)", "Y (m)", "Z (m)" };
            for (int i = 0; i < labels.Length; i++)
            {
                int limit = i < 2 ? 100000 : i == 3 ? 10000 : 1024;
                position[i] = Number(fields, labels[i], -limit, limit, i < 2 ? 0 : 3, i < 2 ? 1m : 0.1m, _ => ChangePosition());
            }

            preset = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 116 };
            preset.Items.AddRange(new object[] { "Custom", "Street light", "Platform light" });
            WideField(fields, "Preset", preset);
            preset.SelectedIndexChanged += (_, _) =>
            {
                if (filling || preset.SelectedIndex < 1) return;
                bool street = preset.SelectedIndex == 1;
                selection.UpdateSelected(light =>
                {
                    light.Rgb = street ? 0xFFDAA0 : 0xEEF1FF;
                    light.Intensity = street ? 3 : 2.5f;
                    light.Radius = street ? 30 : 18;
                    light.Spot = true;
                    light.Tilt = 90;
                    light.BeamAngle = street ? 100 : 115;
                    light.NightOnly = true;
                });
                Populate();
            };

            var selectColour = new Button { Text = "Choose colour…", Width = 116 };
            WideField(fields, "Colour", selectColour);
            selectColour.Click += (_, _) =>
            {
                if (selection.First is not RouteLight light) return;
                if (picker != null && !picker.IsDisposed)
                {
                    picker.Activate();
                    return;
                }
                picker = new RouteLightColourPicker(light.Rgb, rgb => colour.Text = $"#{rgb:X6}");
                picker.Show(FindForm());
            };
            colour = new TextBox { Width = 116, MaxLength = 7, AccessibleName = "Hex colour" };
            WideField(fields, "Hex", colour);
            colour.TextChanged += (_, _) =>
            {
                string text = colour.Text.TrimStart('#');
                if (text.Length != 6 ||
                    !int.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb)) return;
                colour.BackColor = DrawingColor.FromArgb(unchecked((int)0xFF000000) | rgb);
                colour.ForeColor = colour.BackColor.GetBrightness() < 0.5f ? DrawingColor.White : DrawingColor.Black;
                Change(light => light.Rgb = rgb);
            };
            intensity = Number(fields, "Intensity", 0, 12, 2, 0.05m, value => Change(light => light.Intensity = (float)value));
            radius = Number(fields, "Radius (m)", 1, 120, 2, 0.5m, value => Change(light => light.Radius = (float)value));
            var fogField = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Width = 190, Margin = new Padding(0) };
            fogScattering = Slider(fogField, "Fog intensity", 200, 100, value => $"{value}%",
                value => Change(light => light.FogScattering = value / 100f));
            fogReach = Slider(fogField, "Fog beam reach", RouteLight.MaxFogReach, 0, value => value == 0 ? "Ground" : $"{value} m",
                value => Change(light => light.FogReach = value));
            fogRadius = Slider(fogField, "Fog radius", RouteLight.MaxFogRadius, 0, value => value == 0 ? "20 m (Auto)" : $"{value} m",
                value => Change(light => light.FogRadius = value));
            // The first notch after Auto is 10°, so every slider position maps to a usable aperture.
            fogAngle = Slider(fogField, "Fog cone angle", RouteLight.MaxFogAngle - 9, 0, value => value == 0 ? "160° (Auto)" : $"{value + 9}°",
                value => Change(light => light.FogAngle = value == 0 ? 0 : value + 9));
            fields.Controls.Add(fogField);
            fields.SetColumnSpan(fogField, 3);
            spot = new CheckBox { Text = "Directional beam", AutoSize = true };
            fields.Controls.Add(spot);
            fields.SetColumnSpan(spot, 3);
            heading = Number(fields, "Heading (°)", 0, 360, 1, 1m, value => Change(light => light.Heading = (float)value));
            tilt = Number(fields, "Tilt (°)", -90, 90, 1, 0.5m, value => Change(light => light.Tilt = (float)value));
            beam = Number(fields, "Beam (°)", 10, 160, 1, 0.5m, value => Change(light => light.BeamAngle = (float)value));
            night = new CheckBox { Text = "Night only", AutoSize = true };
            fields.Controls.Add(night);
            fields.SetColumnSpan(night, 3);
            spot.CheckedChanged += (_, _) =>
            {
                Change(light => light.Spot = spot.Checked);
                fogReach.Enabled = fogAngle.Enabled = spot.Checked;
            };
            night.CheckedChanged += (_, _) => Change(light => light.NightOnly = night.Checked);

            var footer = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            status = new Label { AutoSize = true, MaximumSize = new DrawingSize(195, 0) };
            save = new Button { Text = "Save changes", AutoSize = true, Enabled = false };
            save.Click += (_, _) => saveChanges();
            remove = new Button { Text = "Remove selected", AutoSize = true, Enabled = false };
            remove.Click += (_, _) =>
            {
                if (confirmRemove)
                {
                    selection.RemoveSelected();
                    RefreshSelection();
                }
                else
                {
                    confirmRemove = true;
                    remove.Text = "Confirm remove";
                }
            };
            footer.Controls.Add(status);
            footer.Controls.Add(save);
            footer.Controls.Add(remove);
            Controls.Add(footer, 0, 2);
        }

        static TrackBar Slider(TableLayoutPanel fields, string name, int maximum, int initial,
            Func<int, string> format, Action<int> change)
        {
            var row = new TableLayoutPanel { Width = 190, Height = 41, ColumnCount = 2, Margin = new Padding(0, 2, 0, 0) };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
            var value = new Label { Text = format(initial), AutoSize = true, Anchor = AnchorStyles.Right };
            row.Controls.Add(new Label { Text = name, AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
            row.Controls.Add(value, 1, 0);
            var slider = new TrackBar
            {
                AccessibleName = name, Minimum = 0, Maximum = maximum, Value = initial,
                SmallChange = 1, LargeChange = Math.Max(1, maximum / 20), TickStyle = TickStyle.None,
                AutoSize = false, Height = 25, Dock = DockStyle.Fill, Margin = new Padding(3, 0, 3, 1),
            };
            row.Controls.Add(slider, 0, 1);
            row.SetColumnSpan(slider, 2);
            fields.Controls.Add(row);
            slider.ValueChanged += (_, _) =>
            {
                value.Text = format(slider.Value);
                change(slider.Value);
            };
            return slider;
        }

        NumericUpDown Number(TableLayoutPanel fields, string name, int min, int max, int decimals, decimal step, Action<decimal> apply)
        {
            var number = new NumericUpDown
            {
                AccessibleName = name, Width = 70, Minimum = min, Maximum = max,
                DecimalPlaces = decimals, Increment = step,
            };
            var handle = new Label
            {
                Text = "↔", AccessibleName = "Drag " + name, Width = 24, Height = 22,
                TextAlign = System.Drawing.ContentAlignment.MiddleCenter, BorderStyle = BorderStyle.FixedSingle,
                Cursor = Cursors.SizeWE, Margin = new Padding(1, 3, 1, 1),
            };
            fields.Controls.Add(new Label { Text = name, AutoSize = true, Anchor = AnchorStyles.Left });
            fields.Controls.Add(number);
            fields.Controls.Add(handle);

            decimal? last = null;
            void Read()
            {
                if (!ReadNumber(number, out decimal value)) return;
                if (last == value) return;
                last = value;
                if (!filling) apply(value);
            }
            number.TextChanged += (_, _) => Read();
            number.ValueChanged += (_, _) => Read();
            int startX = 0;
            decimal startValue = 0;
            handle.MouseDown += (_, args) =>
            {
                if (args.Button != MouseButtons.Left) return;
                startX = handle.PointToScreen(new DrawingPoint(args.X, args.Y)).X;
                if (!ReadNumber(number, out startValue)) startValue = number.Value;
                handle.Capture = true;
            };
            handle.MouseMove += (_, args) =>
            {
                if (!handle.Capture || args.Button != MouseButtons.Left) return;
                int pixels = handle.PointToScreen(new DrawingPoint(args.X, args.Y)).X - startX;
                decimal speed = (Control.ModifierKeys & Keys.Shift) != 0 ? 4 : 1;
                decimal value = Math.Clamp(startValue + pixels / 2 * step * speed, number.Minimum, number.Maximum);
                number.Value = value;
            };
            handle.MouseUp += (_, _) => handle.Capture = false;
            return number;
        }

        static bool ReadNumber(NumericUpDown number, out decimal value) =>
            decimal.TryParse(number.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out value) &&
            value >= number.Minimum && value <= number.Maximum;

        static void WideField(TableLayoutPanel fields, string label, Control control)
        {
            fields.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left });
            fields.Controls.Add(control);
            fields.SetColumnSpan(control, 2);
        }

        void Change(Action<RouteLight> update)
        {
            if (!filling) selection.UpdateSelected(update);
        }

        void ChangePosition()
        {
            if (filling || selection.Count == 0) return;
            var values = new decimal[position.Length];
            for (int i = 0; i < values.Length; i++)
                if (!ReadNumber(position[i], out values[i])) return;
            selection.MoveTo(new WorldLocation((int)values[0], (int)values[1], (float)values[2], (float)values[3], (float)values[4]));
            // Keep typed text intact while the current field is still being edited.
            seenVersion = selection.Version;
        }

        public void RefreshSelection()
        {
            if (seenVersion == selection.Version) return;
            seenVersion = selection.Version;
            if (picker != null && !picker.IsDisposed) picker.Close();
            confirmRemove = false;
            remove.Text = "Remove selected";
            Populate();
        }

        void Populate()
        {
            filling = true;
            try
            {
                int count = selection.Count;
                var first = selection.First;
                title.Text = count == 0 ? "Select lights" : count == 1 ? first.Platform ?? "1 light selected" :
                    $"{count} lights selected\nPosition shows the group centre.";
                content.Enabled = remove.Enabled = count > 0;
                if (first == null) return;

                selection.TryGetPivot(out var pivot);
                Set(position[0], pivot.TileX);
                Set(position[1], pivot.TileZ);
                Set(position[2], (decimal)pivot.Location.X);
                Set(position[3], (decimal)pivot.Location.Y);
                Set(position[4], (decimal)pivot.Location.Z);
                preset.SelectedIndex = 0;
                colour.Text = $"#{first.Rgb:X6}";
                Set(intensity, (decimal)first.Intensity);
                Set(radius, (decimal)first.Radius);
                fogScattering.Value = (int)MathF.Round(first.FogScattering * 100f);
                fogReach.Value = first.FogReach;
                fogRadius.Value = first.FogRadius;
                fogAngle.Value = first.FogAngle == 0 ? 0 : first.FogAngle - 9;
                fogReach.Enabled = fogAngle.Enabled = first.Spot;
                Set(heading, (decimal)first.Heading);
                Set(tilt, (decimal)first.Tilt);
                Set(beam, (decimal)first.BeamAngle);
                spot.Checked = first.Spot;
                night.Checked = first.NightOnly;
            }
            finally { filling = false; }
        }

        static void Set(NumericUpDown number, decimal value) =>
            number.Value = Math.Clamp(value, number.Minimum, number.Maximum);

        public void SetStatus(bool dirty, string message = null)
        {
            save.Enabled = dirty;
            status.Text = message ?? (dirty ? "Unsaved changes" : "");
        }
    }
}
