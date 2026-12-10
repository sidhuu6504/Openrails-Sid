using Orts.Viewer3D.Processes;
using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ORTS.Common;

namespace Orts.Viewer3D
{
    // One storm clock per activity, shared by the two render frames.
    internal sealed class StormLightning
    {
        static readonly Vector3 Blue = new Vector3(0.68f, 0.75f, 1f);
        static readonly Vector3 Violet = new Vector3(0.82f, 0.69f, 1f);
        static readonly Vector3 White = new Vector3(0.98f, 0.95f, 1f);

        // The strongest burst in the reference lasts about 1.2 seconds. Its
        // first group is cool, followed by three brighter, near-white flashes.
        static readonly Pulse[] ReferenceBurst =
        {
            new Pulse(0.000f, 0.095f, 0.020f, 0.84f, Blue),
            new Pulse(0.095f, 0.270f, 0.055f, 0.49f, Violet),
            new Pulse(0.335f, 0.110f, 0.050f, 0.77f, Violet),
            new Pulse(0.466f, 0.095f, 0.036f, 0.42f, Blue),
            new Pulse(0.734f, 0.095f, 0.030f, 1.00f, White),
            new Pulse(0.850f, 0.080f, 0.025f, 0.65f, White),
            new Pulse(1.003f, 0.217f, 0.033f, 0.60f, White),
        };

        readonly Random random = FpsInvestigation.Active ? new Random(1729) : new Random();
        readonly Pulse[] pulses = new Pulse[ReferenceBurst.Length];
        int pulseCount;
        double nextStrike = double.NaN;
        double previousTime;
        double start;
        float radius;
        WorldLocation origin;

        readonly struct Pulse
        {
            internal readonly float Start, Duration, Attack, Peak;
            internal readonly Vector3 Tint;

            internal Pulse(float start, float duration, float attack, float peak, Vector3 tint)
            {
                Start = start;
                Duration = duration;
                Attack = attack;
                Peak = peak;
                Tint = tint;
            }

            internal float BrightnessAt(float elapsed)
            {
                float age = elapsed - Start;
                if (age <= 0 || age >= Duration) return 0;
                float attack = MathHelper.SmoothStep(0, 1, age / Attack);
                float decay = MathHelper.SmoothStep(0, 1, (Duration - age) / (Duration - Attack));
                return Peak * attack * decay;
            }
        }

        internal readonly struct Flash
        {
            internal readonly float Brightness, Radius;
            internal readonly Vector3 Origin, Tint;

            internal Flash(float brightness, Vector3 origin, float radius, Vector3 tint)
            {
                Brightness = brightness;
                Origin = origin;
                Radius = radius;
                Tint = tint;
            }
        }

        float Range(float min, float max) => MathHelper.Lerp(min, max, (float)random.NextDouble());

        internal static Flash BenchmarkFlash(double age, Camera camera)
        {
            if (age < 0 || age > 1.22 || camera == null) return default;
            float brightness = 0;
            Vector3 tint = default;
            foreach (var pulse in ReferenceBurst)
            {
                float value = pulse.BrightnessAt((float)age);
                if (value <= brightness) continue;
                brightness = value;
                tint = pulse.Tint;
            }
            if (brightness <= 0) return default;
            var forward = Matrix.Invert(camera.XnaView).Forward;
            var center = camera.XnaLocation(camera.CameraWorldLocation);
            return new Flash(brightness, center + forward * 360f + Vector3.Up * 65f, 290f, tint);
        }

        internal Flash Update(double time, float rain, Camera camera)
        {
            if (rain < 0.60f || time < previousTime)
            {
                pulseCount = 0;
                nextStrike = double.NaN;
            }
            previousTime = time;
            if (rain < 0.60f || camera == null) return default;
            if (double.IsNaN(nextStrike)) nextStrike = time + Range(3, 8);

            if (time >= nextStrike)
            {
                start = time;
                float selection = Range(0f, 1f);
                bool fullBurst = selection < 0.22f;
                bool distant = selection >= 0.78f;
                pulseCount = fullBurst ? ReferenceBurst.Length : distant ? 1 : random.Next(2, ReferenceBurst.Length);
                int first = random.Next(ReferenceBurst.Length - pulseCount + 1);
                float timeScale = fullBurst ? Range(0.88f, 1f) : Range(0.74f, 0.98f);
                float intensity = fullBurst ? Range(0.85f, 1f) : distant ? Range(0.22f, 0.43f) : Range(0.48f, 0.82f);
                float duration = 0f;
                for (int i = 0; i < pulseCount; ++i)
                {
                    var sample = ReferenceBurst[first + i];
                    float onset = (sample.Start - ReferenceBurst[first].Start) * timeScale;
                    float length = sample.Duration * timeScale;
                    var tint = distant ? Vector3.Lerp(sample.Tint, Blue, 0.45f) : sample.Tint;
                    pulses[i] = new Pulse(onset, length, sample.Attack * timeScale,
                        intensity * sample.Peak * Range(0.88f, 1f), tint);
                    duration = Math.Max(duration, onset + length);
                }
                float gapScale = MathHelper.Lerp(1.35f, 1f, (rain - 0.60f) / 0.40f);
                nextStrike = time + duration + Range(5, 14) * gapScale;

                var forward = Matrix.Invert(camera.XnaView).Forward;
                float yaw = MathF.Atan2(forward.X, -forward.Z) + Range(-0.62f, 0.62f);
                float distance = fullBurst ? Range(260, 440) : distant ? Range(600, 930) : Range(380, 670);
                radius = distance * Range(0.64f, 0.91f);
                origin = camera.CameraWorldLocation;
                origin.Location += new Vector3(MathF.Sin(yaw) * distance, Range(48, 115), MathF.Cos(yaw) * distance);
                origin.Normalize();
            }

            float age = (float)(time - start);
            float brightness = 0;
            Vector3 flashTint = Vector3.Zero;
            for (int i = 0; i < pulseCount; ++i)
            {
                float level = pulses[i].BrightnessAt(age);
                if (level <= brightness) continue;
                brightness = level;
                flashTint = pulses[i].Tint;
            }

            return brightness > 0 ? new Flash(brightness, camera.XnaLocation(origin), radius, flashTint) : default;
        }
    }

    internal sealed class StormLightningRenderer
    {
        const int SkySteps = 8;
        readonly BasicEffect effect;
        readonly VertexPositionColor[] sky = new VertexPositionColor[SkySteps * SkySteps * 6];

        internal StormLightningRenderer(GraphicsDevice device)
        {
            effect = new BasicEffect(device) { VertexColorEnabled = true };
        }

        internal void Draw(StormLightning.Flash flash, Matrix view, Matrix projection)
        {
            if (flash.Brightness <= 0f) return;
            var device = effect.GraphicsDevice;
            var blend = device.BlendState;
            var depth = device.DepthStencilState;
            var rasterizer = device.RasterizerState;

            device.BlendState = BlendState.Additive;
            device.DepthStencilState = DepthStencilState.None;
            device.RasterizerState = RasterizerState.CullNone;
            DrawSky(flash, view * projection);
            device.BlendState = blend;
            device.DepthStencilState = depth;
            device.RasterizerState = rasterizer;
        }

        void DrawSky(StormLightning.Flash flash, Matrix viewProjection)
        {
            var clip = Vector4.Transform(flash.Origin, viewProjection);
            var center = clip.W > 0.01f ? new Vector2(clip.X, clip.Y) / clip.W : new Vector2(0, 0.65f);
            center = Vector2.Clamp(center, new Vector2(-1.2f, -0.4f), new Vector2(1.2f, 1.25f));

            VertexPositionColor Vertex(int x, int y)
            {
                var point = new Vector2(2f * x / SkySteps - 1f, 2f * y / SkySteps - 1f);
                var delta = (point - center) * new Vector2(0.8f, 0.65f);
                float falloff = MathF.Exp(-2.2f * delta.LengthSquared());
                var color = new Color(new Vector4(flash.Tint, flash.Brightness * (0.055f + 0.81f * falloff)));
                return new VertexPositionColor(new Vector3(point, 0.5f), color);
            }

            int i = 0;
            for (int y = 0; y < SkySteps; ++y)
            for (int x = 0; x < SkySteps; ++x)
            {
                var upperLeft = Vertex(x, y + 1);
                var lowerRight = Vertex(x + 1, y);
                sky[i++] = Vertex(x, y);
                sky[i++] = upperLeft;
                sky[i++] = lowerRight;
                sky[i++] = lowerRight;
                sky[i++] = upperLeft;
                sky[i++] = Vertex(x + 1, y + 1);
            }

            effect.TextureEnabled = false;
            effect.View = effect.Projection = Matrix.Identity;
            effect.CurrentTechnique.Passes[0].Apply();
            effect.GraphicsDevice.DrawUserPrimitives(PrimitiveType.TriangleList, sky, 0, sky.Length / 3);
        }
    }
}
