using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ORTS.Common;

namespace Orts.Viewer3D
{
    // One storm clock per activity, shared by the two render frames.
    internal sealed class StormLightning
    {
        readonly Random random = new Random();
        readonly Pulse[] pulses = new Pulse[6];
        int pulseCount;
        double nextStrike = double.NaN;
        double previousTime;
        double start;
        float radius;
        WorldLocation origin;

        readonly struct Pulse
        {
            internal readonly float Start, Duration, Peak;
            internal Pulse(float start, float duration, float peak)
            {
                Start = start;
                Duration = duration;
                Peak = peak;
            }

            internal float BrightnessAt(float elapsed)
            {
                float phase = (elapsed - Start) / Duration;
                if (phase <= 0 || phase >= 1) return 0;
                float attack = MathHelper.SmoothStep(0, 1, phase / 0.24f);
                float decay = MathHelper.SmoothStep(0, 1, (1 - phase) / 0.76f);
                return Peak * attack * decay;
            }
        }

        internal readonly struct Flash
        {
            internal readonly float Brightness, Radius;
            internal readonly Vector3 Origin;

            internal Flash(float brightness, Vector3 origin, float radius)
            {
                Brightness = brightness;
                Origin = origin;
                Radius = radius;
            }
        }

        float Range(float min, float max) => MathHelper.Lerp(min, max, (float)random.NextDouble());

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
                pulseCount = random.Next(5, 7);
                bool strong = random.NextDouble() < 0.48;
                float intensity = strong ? Range(0.66f, 1.04f) : Range(0.28f, 0.54f);
                int strongest = random.Next(pulseCount);
                float offset = 0;
                for (int i = 0; i < pulseCount; ++i)
                {
                    float duration = Range(0.29f, 0.46f);
                    pulses[i] = new Pulse(offset, duration, intensity * (i == strongest ? 1 : Range(0.30f, 0.84f)));
                    offset += duration + Range(0.10f, 0.17f);
                }
                float gapScale = MathHelper.Lerp(1.35f, 1f, (rain - 0.60f) / 0.40f);
                nextStrike = time + offset + Range(5, 14) * gapScale;

                var forward = Matrix.Invert(camera.XnaView).Forward;
                float yaw = MathF.Atan2(forward.X, -forward.Z) + Range(-0.62f, 0.62f);
                float distance = strong ? Range(260, 550) : Range(570, 930);
                radius = distance * Range(0.64f, 0.91f);
                origin = camera.CameraWorldLocation;
                origin.Location += new Vector3(MathF.Sin(yaw) * distance, Range(48, 115), MathF.Cos(yaw) * distance);
                origin.Normalize();
            }

            float age = (float)(time - start);
            float brightness = 0;
            for (int i = 0; i < pulseCount; ++i)
                brightness = Math.Max(brightness, pulses[i].BrightnessAt(age));

            return brightness > 0 ? new Flash(brightness, camera.XnaLocation(origin), radius) : default;
        }
    }

    internal sealed class StormLightningRenderer
    {
        const int SkySteps = 8;
        readonly BasicEffect effect;
        readonly VertexPositionColor[] sky = new VertexPositionColor[SkySteps * SkySteps * 6];
        static readonly Vector3 Tint = new Vector3(0.70f, 0.83f, 1f);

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
                var color = new Color(new Vector4(Tint, flash.Brightness * (0.045f + 0.38f * falloff)));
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
