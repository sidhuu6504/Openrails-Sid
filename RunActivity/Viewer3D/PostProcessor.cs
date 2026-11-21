using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Orts.Viewer3D
{
    public class PostProcessor : IDisposable
    {
        private readonly GraphicsDevice graphicsDevice;
        private readonly SpriteBatch spriteBatch;
        private Effect postEffect;

        public bool IsReady => postEffect != null;

        public PostProcessor(GraphicsDevice device)
        {
            graphicsDevice = device;
            spriteBatch = new SpriteBatch(device);
            LoadShader();
        }

        private void LoadShader()
        {
            string mgfxPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Content", "PostProcess.mgfx");
            if (File.Exists(mgfxPath))
            {
                byte[] bytecode = File.ReadAllBytes(mgfxPath);
                postEffect = new Effect(graphicsDevice, bytecode);
            }
        }

        public void Draw(
            RenderTarget2D sourceTarget,
            Vector3 solarDirection,
            Matrix viewMatrix,
            Matrix projectionMatrix,
            double clockTimeSeconds,
            float overcastFactor,
            float fogDistance,
            float precipitationIntensity)
        {
            if (!IsReady || sourceTarget == null) return;

            postEffect.Parameters["PixelSize"]?.SetValue(new Vector2(1.0f / sourceTarget.Width, 1.0f / sourceTarget.Height));

            // 1. ഗെയിമിലെ സമയം മണിക്കൂറിലേക്ക് മാറ്റുന്നു (0.0 - 24.0)
            double hours = (clockTimeSeconds / 3600.0) % 24.0;
            if (hours < 0) hours += 24.0;

            // രാവിലെ 5:30 മുതൽ 8:00 AM വരെയും, വൈകുന്നേരം 4:00 PM മുതൽ 6:45 PM വരെയും മാത്രം ആക്റ്റീവ്
            float timeFactor = 0.0f;
            if (hours >= 5.5 && hours <= 8.0)
            {
                float fadeIn = MathHelper.Clamp((float)((hours - 5.5) / 0.35), 0f, 1f);
                float fadeOut = MathHelper.Clamp((float)((8.0 - hours) / 0.35), 0f, 1f);
                timeFactor = Math.Min(fadeIn, fadeOut);
            }
            else if (hours >= 16.0 && hours <= 18.75)
            {
                float fadeIn = MathHelper.Clamp((float)((hours - 16.0) / 0.35), 0f, 1f);
                float fadeOut = MathHelper.Clamp((float)((18.75 - hours) / 0.35), 0f, 1f);
                timeFactor = Math.Min(fadeIn, fadeOut);
            }

            // 2. കാലാവസ്ഥാ പരിശോധന (Clear Weather Only!)
            // Overcast (Ctrl + +) കൂട്ടുമ്പോൾ 0.15 മുതൽ മങ്ങാൻ തുടങ്ങുകയും 0.45 എത്തുമ്പോൾ പൂർണ്ണമായി ഓഫ് ആകുകയും ചെയ്യും
            float overcastClear = MathHelper.Clamp(1.0f - ((overcastFactor - 0.15f) / 0.30f), 0f, 1f);

            // Fog കൂട്ടുമ്പോൾ (FogDistance 3500m-ൽ താഴെ വരുമ്പോൾ) മങ്ങാൻ തുടങ്ങുകയും 1800m-ൽ പൂർണ്ണമായി ഓഫ് ആകുകയും ചെയ്യും
            float fogClear = MathHelper.Clamp((fogDistance - 1800f) / 1700f, 0f, 1f);

            // മഴ/മഞ്ഞ് പെയ്യുന്നുണ്ടെങ്കിൽ ഓഫ് ആകും
            float rainClear = precipitationIntensity > 0.001f ? 0.0f : 1.0f;

            float weatherFactor = overcastClear * fogClear * rainClear;

            Matrix viewRotation = viewMatrix;
            viewRotation.Translation = Vector3.Zero;
            Matrix viewProjection = viewRotation * projectionMatrix;
            float finalSunFactor = timeFactor * weatherFactor;
            Vector2 sunUV = new Vector2(0.5f);
            float sunViewportWeight = 0f;
            if (finalSunFactor > 0f && solarDirection.LengthSquared() > 0.0001f)
            {
                solarDirection.Normalize();
                Vector3 referenceUp = Math.Abs(solarDirection.Y) < 0.99f ? Vector3.Up : Vector3.Forward;
                Vector3 sunRight = Vector3.Normalize(Vector3.Cross(referenceUp, solarDirection));
                Vector3 sunUp = Vector3.Cross(solarDirection, sunRight);
                postEffect.Parameters["InverseViewProjection"]?.SetValue(Matrix.Invert(viewProjection));
                postEffect.Parameters["SunDirection"]?.SetValue(solarDirection);
                postEffect.Parameters["SunRight"]?.SetValue(sunRight);
                postEffect.Parameters["SunUp"]?.SetValue(sunUp);

                // Only the screen samples and lens reflections need a visible projected sun.
                Vector4 sunClip = Vector4.Transform(new Vector4(solarDirection, 0f), viewProjection);
                if (sunClip.W > 0.05f)
                {
                    sunUV = new Vector2(sunClip.X / sunClip.W + 1f, 1f - sunClip.Y / sunClip.W) * 0.5f;
                    float edgeDistance = Math.Min(Math.Min(sunUV.X, 1f - sunUV.X), Math.Min(sunUV.Y, 1f - sunUV.Y));
                    sunViewportWeight = MathHelper.SmoothStep(0f, 1f, (edgeDistance + 0.12f) / 0.20f);
                }
            }
            else
            {
                finalSunFactor = 0f;
            }
            postEffect.Parameters["SunScreenPos"]?.SetValue(sunUV);
            postEffect.Parameters["SunViewportWeight"]?.SetValue(sunViewportWeight);
            postEffect.Parameters["SunActiveFactor"]?.SetValue(finalSunFactor);

            spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone, postEffect);
            spriteBatch.Draw(sourceTarget, Vector2.Zero, Color.White);
            spriteBatch.End();

            graphicsDevice.DepthStencilState = DepthStencilState.Default;
            graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
        }

        public void Dispose()
        {
            spriteBatch?.Dispose();
            postEffect?.Dispose();
        }
    }
}
