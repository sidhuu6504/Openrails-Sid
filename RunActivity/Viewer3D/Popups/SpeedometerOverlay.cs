using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orts.Formats.Msts;
using Orts.Simulation.Physics;
using ORTS.Common;
using Drawing = System.Drawing;
using FontStyle = System.Drawing.FontStyle;
using TrainObjectItem = Orts.Simulation.Physics.Train.TrainObjectItem;

namespace Orts.Viewer3D.Popups
{
    internal sealed class SpeedometerOverlay : IDisposable
    {
        const int Width = 272;
        const int Height = 272;
        const int DialMaximumKph = 180;
        const float PreviewDistanceM = 5000;
        const float DialStartDegrees = 145;
        const float DialSweepDegrees = 250;
        const int ResizeGripSize = 18;

        static readonly Rectangle DigitalDisplay = new Rectangle(94, 160, 84, 22);
        static readonly Rectangle CurrentValue = new Rectangle(17, 235, 100, 20);
        static readonly Rectangle UpcomingValue = new Rectangle(136, 235, 119, 20);
        static readonly Vector2 DialCenter = new Vector2(Width / 2f, 108);
        static readonly Color TextColor = new Color(230, 237, 240);
        static readonly Color SecondaryTextColor = new Color(173, 191, 195);
        static readonly Color DividerColor = new Color(119, 150, 152, 100);
        static readonly Color SpeedColor = new Color(177, 246, 143);

        readonly Viewer viewer;
        readonly WindowTextFont labelFont;
        readonly WindowTextFont digitalUnitFont;
        Texture2D panelTexture;
        Texture2D discTexture;
        Texture2D needleTexture;
        Texture2D digitTexture;
        Texture2D ledGlowTexture;
        int digitWidth;
        int digitHeight;

        // The updater publishes a complete reading for the render thread.
        sealed record Readings(float SpeedMpS, float NeedleKph, float CurrentLimitMpS, float NextLimitMpS, float NextDistanceM, Rectangle Bounds);
        volatile Readings readings;
        Train previousTrain;

        enum PointerMode { None, Move, Resize }
        PointerMode pointerMode;
        Point pointerOrigin;
        Rectangle originalBounds;
        Point? position;
        float sizeMultiplier = 1f;

        internal bool Visible { get; set; }
        internal bool HasFrame => readings != null;

        internal SpeedometerOverlay(WindowManager owner)
        {
            viewer = owner.Viewer;
            labelFont = owner.TextManager.GetExact("Arial", 9, FontStyle.Bold);
            digitalUnitFont = owner.TextManager.GetExact("Arial", 7.5f, FontStyle.Regular);
        }

        static float DefaultScale(Point screen) => MathHelper.Clamp(Math.Min(screen.X / 1920f, screen.Y / 1080f), 0.7f, 1.35f);

        Rectangle GetBounds(Point screen)
        {
            if (screen.X <= 0 || screen.Y <= 0)
                return Rectangle.Empty;

            var scale = Math.Min(DefaultScale(screen) * sizeMultiplier, Math.Min(screen.X / (float)Width, screen.Y / (float)Height));
            var width = Math.Max(1, (int)Math.Round(Width * scale));
            var height = Math.Max(1, (int)Math.Round(Height * scale));
            var x = position?.X ?? screen.X - width - (int)Math.Round(24 * scale);
            var y = position?.Y ?? screen.Y - height - (int)Math.Round(56 * scale);
            return new Rectangle(Math.Clamp(x, 0, screen.X - width), Math.Clamp(y, 0, screen.Y - height), width, height);
        }

        internal bool ContainsPointer(Point screen, Point pointer) =>
            Visible && (pointerMode != PointerMode.None || GetBounds(screen).Contains(pointer));

        [CallOnThread("Updater")]
        internal bool HandlePointer(Point screen, Point pointer, bool canStart)
        {
            if (!Visible)
            {
                pointerMode = PointerMode.None;
                return false;
            }

            if (pointerMode == PointerMode.None)
            {
                if (!canStart || !UserInput.IsMouseLeftButtonPressed)
                    return false;

                var bounds = GetBounds(screen);
                if (!bounds.Contains(pointer))
                    return false;

                var grip = ResizeGripSize * bounds.Width / (float)Width;
                pointerMode = pointer.X >= bounds.Right - grip && pointer.Y >= bounds.Bottom - grip
                    ? PointerMode.Resize
                    : PointerMode.Move;
                pointerOrigin = pointer;
                originalBounds = bounds;
            }

            if (!UserInput.IsMouseLeftButtonDown)
            {
                pointerMode = PointerMode.None;
                return true;
            }

            var offset = pointer - pointerOrigin;
            if (pointerMode == PointerMode.Move)
                position = originalBounds.Location + offset;
            else
            {
                var deltaScale = (offset.X * Width + offset.Y * Height) / (float)(Width * Width + Height * Height);
                sizeMultiplier = MathHelper.Clamp((originalBounds.Width / (float)Width + deltaScale) / DefaultScale(screen), 0.65f, 1.75f);
                position = originalBounds.Location;
            }

            // Keep the saved corner inside the viewport even when a drag reaches the screen edge.
            if (position != null)
                position = GetBounds(screen).Location;
            return true;
        }

        [CallOnThread("Updater")]
        internal void PrepareFrame(ElapsedTime elapsedTime, Point screen)
        {
            var train = Visible ? viewer.PlayerTrain : null;
            if (train == null)
            {
                previousTrain = null;
                readings = null;
                return;
            }

            var speedMpS = Math.Abs(train.SpeedMpS);
            var targetKph = MathHelper.Clamp(MpS.ToKpH(speedMpS), 0, DialMaximumKph);
            var previous = readings;
            var needleKph = targetKph;
            if (previous != null && previousTrain == train)
            {
                var response = 1f - (float)Math.Exp(-elapsedTime.RealSeconds / 0.12f);
                needleKph = MathHelper.Lerp(previous.NeedleKph, targetKph, response);
                if (Math.Abs(needleKph - targetKph) < 0.05f)
                    needleKph = targetKph;
            }
            previousTrain = train;

            var currentLimit = train.AllowedMaxSpeedMpS;
            if (train.TrainMaxSpeedMpS > 0)
                currentLimit = Math.Min(currentLimit, train.TrainMaxSpeedMpS);

            // Use the same direction-dependent speed posts and signalling data as the track monitor.
            if (train.PlayerTrainSpeedposts == null)
                train.GetTrainInfo();
            var direction = train.SpeedMpS < -0.01f || (speedMpS <= 0.01f && train.MUDirection == Direction.Reverse) ? 1 : 0;
            float nextLimit = 0;
            float nextDistance = PreviewDistanceM;

            void ConsiderLimit(TrainObjectItem item)
            {
                var distance = item.DistanceToTrainM;
                var limit = item.AllowedSpeedMpS;
                if (!(distance > 0 && distance <= nextDistance && limit > 0 && float.IsFinite(limit)) || item.IsWarning)
                    return;
                if (train.TrainMaxSpeedMpS > 0)
                    limit = Math.Min(limit, train.TrainMaxSpeedMpS);
                if (Math.Abs(limit - currentLimit) < 0.05f || (nextLimit > 0 && distance == nextDistance && limit >= nextLimit))
                    return;
                nextLimit = limit;
                nextDistance = distance;
            }

            if (train.PlayerTrainSpeedposts?[direction] is { } speedPosts)
                foreach (var item in speedPosts)
                    ConsiderLimit(item);
            if (train.PlayerTrainSignals?[direction] is { } signals)
                foreach (var group in signals)
                    if (group.Key == SignalFunction.NORMAL || group.Key.MstsFunction == MstsSignalFunction.SPEED)
                        foreach (var item in group.Value)
                            if (item.SignalState != TrackMonitorSignalAspect.Stop)
                                ConsiderLimit(item);

            readings = new Readings(speedMpS, needleKph, currentLimit, nextLimit, nextDistance, GetBounds(screen));
        }

        [CallOnThread("Render")]
        internal void Draw(SpriteBatch batch)
        {
            var data = readings;
            if (data == null || data.Bounds.Width == 0)
                return;

            if (panelTexture == null)
            {
                panelTexture = CreateRoundedTexture(Width, Height, 18);
                discTexture = CreateRoundedTexture(192, 192, 96);
                needleTexture = CreateNeedleTexture();
                LoadDigitTexture();
            }

            var night = viewer.IsNighttime;
            if (night)
                ledGlowTexture ??= CreateLedGlowTexture();
            var majorMarkColor = night ? new Color(153, 195, 159) : TextColor;
            var minorMarkColor = night ? new Color(92, 132, 100) : SecondaryTextColor;
            var footerTextColor = night ? new Color(146, 162, 156) : TextColor;
            var footerLabelColor = night ? new Color(109, 130, 121) : SecondaryTextColor;
            var dividerColor = night ? new Color(77, 111, 96, 95) : DividerColor;

            var bounds = data.Bounds;
            var transform = Matrix.CreateScale(bounds.Width / (float)Width, bounds.Height / (float)Height, 1) *
                Matrix.CreateTranslation(bounds.X, bounds.Y, 0);
            batch.Begin(SpriteSortMode.Immediate, BlendState.NonPremultiplied, SamplerState.LinearClamp,
                DepthStencilState.None, RasterizerState.CullNone, transformMatrix: transform);

            batch.Draw(panelTexture, Vector2.Zero, night ? new Color(7, 12, 14, 195) : new Color(12, 20, 23, 195));
            DrawDisc(batch, DialCenter, 98, night ? new Color(45, 72, 57, 170) : new Color(112, 137, 142, 180));
            DrawDisc(batch, DialCenter, 96, night ? new Color(12, 22, 18, 236) : new Color(23, 34, 38, 236));
            if (night)
                DrawNightLeds(batch);

            for (int speed = 0; speed <= DialMaximumKph; speed += 5)
            {
                var angle = DialAngle(speed);
                var radial = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                var majorTick = speed % 20 == 0;
                var tickLength = majorTick ? 10 : 5;
                DrawLine(batch, DialCenter + radial * (90 - tickLength), angle, tickLength,
                    majorTick ? 2 : 1, majorTick ? majorMarkColor : minorMarkColor);
                if (majorTick)
                {
                    var label = DialCenter + radial * 68;
                    DrawLabel(batch, new Rectangle((int)label.X - 18, (int)label.Y - labelFont.Height / 2, 36, labelFont.Height),
                        speed.ToString(), LabelAlignment.Center, majorMarkColor);
                }
            }

            var needleAngle = DialAngle(data.NeedleKph);
            batch.Draw(needleTexture, DialCenter, null, night ? new Color(164, 188, 169) : Color.White, needleAngle,
                new Vector2(0, needleTexture.Height / 2f), 0.5f, SpriteEffects.None, 0);
            DrawDisc(batch, DialCenter, 7, minorMarkColor);
            DrawDisc(batch, DialCenter, 6, Color.Black);
            DrawDisc(batch, DialCenter, 2, minorMarkColor);

            batch.Draw(WindowManager.WhiteTexture, DigitalDisplay, night ? new Color(18, 37, 23) : new Color(27, 53, 32));
            DrawSpeed(batch, DigitalDisplay, data.SpeedMpS, LabelAlignment.Center, night ? new Color(141, 204, 121) : SpeedColor, digitalUnitFont);
            batch.Draw(WindowManager.WhiteTexture, new Rectangle(16, 210, Width - 32, 1), dividerColor);
            batch.Draw(WindowManager.WhiteTexture, new Rectangle(125, 220, 1, 38), dividerColor);
            DrawLabel(batch, new Rectangle(CurrentValue.X, 219, CurrentValue.Width, labelFont.Height),
                Viewer.Catalog.GetString("Current limit"), LabelAlignment.Left, footerLabelColor);
            DrawLabel(batch, new Rectangle(UpcomingValue.X, 219, UpcomingValue.Width, labelFont.Height),
                Viewer.Catalog.GetString("Upcoming limit"), LabelAlignment.Right, footerLabelColor);
            DrawSpeed(batch, CurrentValue, data.CurrentLimitMpS > 0 ? data.CurrentLimitMpS : float.NaN, LabelAlignment.Left, footerTextColor);
            DrawSpeed(batch, UpcomingValue, data.NextLimitMpS > 0 ? data.NextLimitMpS : float.NaN, LabelAlignment.Right, footerTextColor);
            if (data.NextLimitMpS > 0)
                DrawLabel(batch, new Rectangle(UpcomingValue.X, 254, UpcomingValue.Width, labelFont.Height),
                    FormatDistance(data.NextDistanceM), LabelAlignment.Right, footerLabelColor);
            for (int mark = 4; mark <= 12; mark += 4)
                DrawLine(batch, new Vector2(Width - 5 - mark, Height - 5), -MathHelper.PiOver4, mark * 1.4142f, 1, dividerColor);
            batch.End();
        }

        static string FormatDistance(float distanceM) => distanceM > 1000
            ? $"{distanceM / 1000:F1} {FormatStrings.km}"
            : $"{Math.Ceiling(distanceM):F0} {FormatStrings.m}";

        static float DialAngle(float speedKph)
            => MathHelper.ToRadians(DialStartDegrees + DialSweepDegrees * speedKph / DialMaximumKph);

        void DrawLabel(SpriteBatch batch, Rectangle box, string text, LabelAlignment align, Color color, WindowTextFont font = null)
        {
            font ??= labelFont;
            font.Draw(batch, new Rectangle(box.X, box.Y + (box.Height - font.Height) / 2, box.Width, font.Height),
                Point.Zero, text, align, color);
        }

        void DrawSpeed(SpriteBatch batch, Rectangle box, float speedMpS, LabelAlignment align, Color color, WindowTextFont unitFont = null)
        {
            unitFont ??= labelFont;
            if (!float.IsFinite(speedMpS))
            {
                DrawLabel(batch, box, Viewer.Catalog.GetString("None"), align, color, unitFont);
                return;
            }

            var number = FormatStrings.FormatSpeedLimitNoUoM(speedMpS, true);
            var suffix = $" {FormatStrings.kmph}";
            if (digitTexture == null)
            {
                DrawLabel(batch, box, number + suffix, align, color, unitFont);
                return;
            }

            var suffixWidth = unitFont.MeasureString(suffix);
            var scale = Math.Min((float)box.Height / digitHeight, (float)(box.Width - suffixWidth) / (digitWidth * number.Length));
            var numberWidth = digitWidth * number.Length * scale;
            var remainingWidth = box.Width - numberWidth - suffixWidth;
            var x = box.X + (align == LabelAlignment.Right ? remainingWidth : align == LabelAlignment.Center ? remainingWidth / 2 : 0);
            var y = box.Y + (box.Height - digitHeight * scale) / 2;
            foreach (var digit in number)
            {
                batch.Draw(digitTexture, new Vector2(x, y), new Rectangle((digit - '0') * digitWidth, 0, digitWidth, digitHeight),
                    color, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
                x += digitWidth * scale;
            }
            unitFont.Draw(batch, new Point((int)x, box.Y + (box.Height - unitFont.Height) / 2), suffix, color);
        }

        void LoadDigitTexture()
        {
            var fontPath = Path.Combine(viewer.ContentPath, "taximeter.ttf");
            if (!File.Exists(fontPath))
                return;

            // Read the bundled typeface into this process. Other controls keep using WindowTextFont.
            using var fonts = new Drawing.Text.PrivateFontCollection();
            fonts.AddFontFile(fontPath);
            using var family = fonts.Families[0];
            using var font = new Drawing.Font(family, 32, FontStyle.Regular, Drawing.GraphicsUnit.Pixel);
            using var format = Drawing.StringFormat.GenericTypographic;
            using (var sample = new Drawing.Bitmap(1, 1))
            using (var measure = Drawing.Graphics.FromImage(sample))
            {
                for (var digit = '0'; digit <= '9'; digit++)
                    digitWidth = Math.Max(digitWidth, (int)Math.Ceiling(measure.MeasureString(digit.ToString(), font, int.MaxValue, format).Width) + 2);
                digitHeight = font.Height + 2;
            }

            using var atlas = new Drawing.Bitmap(10 * digitWidth, digitHeight, Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var graphics = Drawing.Graphics.FromImage(atlas))
            {
                graphics.TextRenderingHint = Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                for (var digit = 0; digit < 10; digit++)
                    graphics.DrawString(digit.ToString(), font, Drawing.Brushes.White, digit * digitWidth + 1, 1, format);
            }
            using var png = new MemoryStream();
            atlas.Save(png, Drawing.Imaging.ImageFormat.Png);
            png.Position = 0;
            digitTexture = Texture2D.FromStream(viewer.GraphicsDevice, png);
        }

        static void DrawLine(SpriteBatch batch, Vector2 start, float angle, float length, float thickness, Color color)
            => batch.Draw(WindowManager.WhiteTexture, start, null, color, angle, new Vector2(0, 0.5f),
                new Vector2(length, thickness), SpriteEffects.None, 0);

        void DrawDisc(SpriteBatch batch, Vector2 center, int radius, Color color)
            => batch.Draw(discTexture, new Rectangle((int)center.X - radius, (int)center.Y - radius, radius * 2, radius * 2), color);

        void DrawNightLeds(SpriteBatch batch)
        {
            const int ledCount = 5;
            const int glowRadius = 8;
            for (var index = 0; index < ledCount; index++)
            {
                var angle = DialAngle(index * DialMaximumKph / (ledCount - 1f));
                var center = DialCenter + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * 93;
                var glow = new Rectangle((int)center.X - glowRadius, (int)center.Y - glowRadius, glowRadius * 2, glowRadius * 2);
                batch.Draw(ledGlowTexture, glow, new Color(91, 182, 104, 58));
                DrawDisc(batch, center, 4, new Color(58, 255, 86));
                DrawDisc(batch, center, 2, new Color(196, 255, 205));
            }
        }

        Texture2D CreateLedGlowTexture()
        {
            const int size = 32;
            const float radius = size / 2f;
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    var distance = new Vector2(x + 0.5f - radius, y + 0.5f - radius).Length();
                    var falloff = MathHelper.Clamp(1 - distance / radius, 0, 1);
                    pixels[y * size + x] = new Color(255, 255, 255, (int)(255 * falloff * falloff));
                }
            var texture = new Texture2D(viewer.GraphicsDevice, size, size);
            texture.SetData(pixels);
            return texture;
        }

        Texture2D CreateNeedleTexture()
        {
            const int length = 164;
            const int width = 24;
            var pixels = new Color[length * width];
            for (int x = 0; x < length; x++)
            {
                var halfWidth = (width / 2f - 1) * (1 - (x + 0.5f) / length);
                for (int y = 0; y < width; y++)
                {
                    var edge = halfWidth - Math.Abs(y + 0.5f - width / 2f);
                    var coverage = MathHelper.Clamp(edge + 0.5f, 0, 1);
                    // A fine rim keeps the black tapered needle legible on the dark dial.
                    var rim = 1 - MathHelper.Clamp(edge / 2, 0, 1);
                    var tone = (int)(150 * rim);
                    pixels[y * length + x] = new Color(tone, tone, tone, (int)(255 * coverage));
                }
            }
            var texture = new Texture2D(viewer.GraphicsDevice, length, width);
            texture.SetData(pixels);
            return texture;
        }

        Texture2D CreateRoundedTexture(int width, int height, int radius)
        {
            var pixels = new Color[width * height];
            var straight = new Vector2(width / 2f - radius, height / 2f - radius);
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                {
                    var fromCenter = new Vector2(Math.Abs(x + 0.5f - width / 2f), Math.Abs(y + 0.5f - height / 2f));
                    var corner = Vector2.Max(Vector2.Zero, fromCenter - straight);
                    var alpha = (int)(255 * MathHelper.Clamp(radius + 0.5f - corner.Length(), 0, 1));
                    pixels[y * width + x] = new Color(255, 255, 255, alpha);
                }
            var texture = new Texture2D(viewer.GraphicsDevice, width, height);
            texture.SetData(pixels);
            return texture;
        }

        public void Dispose()
        {
            panelTexture?.Dispose();
            discTexture?.Dispose();
            needleTexture?.Dispose();
            digitTexture?.Dispose();
            ledGlowTexture?.Dispose();
        }
    }
}
