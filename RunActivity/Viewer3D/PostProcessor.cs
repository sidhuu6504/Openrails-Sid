using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Orts.Viewer3D
{
    internal readonly struct SolarAtmosphere
    {
        public readonly float Sunrise;
        public readonly float Sunset;
        public readonly float SunStrength;
        public readonly float Haze;

        public SolarAtmosphere(double clockTime, float sunHeight, float overcast, float fogVisibility, float precipitation)
        {
            float hours = (float)((clockTime / 3600d % 24d + 24d) % 24d);
            float dry = 1f - Fade(0.001f, 0.025f, precipitation);
            float sunAboveHorizon = Fade(-0.014f, 0.055f, sunHeight);
            float lowSun = sunAboveHorizon * (1f - Fade(0.22f, 0.42f, sunHeight));
            float filteredLight = dry * (1f - Fade(0.20f, 0.75f, overcast));
            Haze = FogWeather.DensityAtVisibility(fogVisibility);

            // Keep morning scattering through 08:45 and blend into daylight over the next half hour.
            Sunrise = Fade(5.25f, 6f, hours) * (1f - Fade(FogWeather.MorningFadeStartHour, FogWeather.MorningFadeEndHour, hours)) *
                Fade(-0.065f, 0.045f, sunHeight) * filteredLight;
            Sunset = Fade(17.5f, 17.85f, hours) * lowSun * dry * (1f - 0.75f * Fade(0.35f, 0.95f, overcast));
            float morningSun = sunAboveHorizon * (1f - 0.55f * Fade(0.22f, 0.62f, sunHeight));
            // Very dense fog diffuses the light without leaving a sharp, unattenuated disc.
            SunStrength = (Sunrise * morningSun + Sunset * (1f - Fade(0.30f, 0.85f, overcast))) *
                (1f - 0.80f * Fade(0.32f, 0.85f, Haze));
        }

        static float Fade(float start, float end, float value) =>
            MathHelper.SmoothStep(0f, 1f, (value - start) / (end - start));
    }

    internal readonly record struct SceneColorGrade(Vector4 Levels, float Tint);

    public class PostProcessor : IDisposable
    {
        private const int DistantOccluder = 1;
        private static readonly (float DistanceM, int Alpha)[] SceneDepthBands =
        {
            (110f, 125), (48f, 80), (18f, 40), (6f, 0)
        };
        private readonly GraphicsDevice graphicsDevice;
        private readonly SpriteBatch spriteBatch;
        private readonly Texture2D whitePixel;
        private readonly Effect postEffect;
        private readonly BlendState alphaOnly = new BlendState { ColorWriteChannels = ColorWriteChannels.Alpha };
        private readonly BlendState noColor = new BlendState { ColorWriteChannels = ColorWriteChannels.None };
        private readonly DepthStencilState markDistant = new DepthStencilState
        {
            DepthBufferWriteEnable = false,
            DepthBufferFunction = CompareFunction.Greater,
            StencilEnable = true,
            StencilWriteMask = DistantOccluder,
            ReferenceStencil = DistantOccluder,
            StencilPass = StencilOperation.Replace
        };
        private readonly DepthStencilState readSky = new DepthStencilState
        {
            DepthBufferWriteEnable = false,
            DepthBufferFunction = CompareFunction.Equal,
            StencilEnable = true,
            StencilMask = DistantOccluder,
            ReferenceStencil = 0,
            StencilFunction = CompareFunction.Equal
        };
        private readonly DepthStencilState readForeground = new DepthStencilState
        {
            DepthBufferWriteEnable = false,
            DepthBufferFunction = CompareFunction.Greater
        };

        private RenderTarget2D solarScattering;
        private RenderTarget2D sceneGeometry;
        private RenderTarget2D reflectionHits;
        private readonly BlendState reflectionBlend = new BlendState
        {
            ColorSourceBlend = Blend.One,
            ColorDestinationBlend = Blend.InverseSourceAlpha,
            ColorWriteChannels = ColorWriteChannels.Red | ColorWriteChannels.Green | ColorWriteChannels.Blue,
        };
        private bool drawsSun;
        private bool usesSceneMask;

        public bool IsReady => postEffect != null;

        public PostProcessor(GraphicsDevice device)
        {
            graphicsDevice = device;
            spriteBatch = new SpriteBatch(device);
            string shaderPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Content", "PostProcess.mgfx");
            if (File.Exists(shaderPath))
            {
                postEffect = new Effect(device, File.ReadAllBytes(shaderPath));
                whitePixel = new Texture2D(device, 1, 1);
                whitePixel.SetData(new[] { Color.White });
            }
        }

        internal void Prepare(RenderTarget2D scene, Vector3 sun, Matrix view, Matrix projection, SolarAtmosphere atmosphere, Vector4 fogMedium, bool sceneEdgeAntialiasing)
        {
            drawsSun = usesSceneMask = false;
            if (!IsReady) return;

            var parameters = postEffect.Parameters;
            parameters["PixelSize"].SetValue(new Vector2(1f / scene.Width, 1f / scene.Height));
            parameters["SceneEdgeAA"]?.SetValue(sceneEdgeAntialiasing ? 1f : 0f);

            float sunStrength = 0f;
            float sunset = 0f;
            float viewportWeight = 0f;
            Vector2 sunUV = new Vector2(0.5f);
            // The scene target has alpha and its stencil survives the distant-mountain depth clear.
            if (scene.DepthStencilFormat == DepthFormat.Depth24Stencil8 &&
                (atmosphere.SunStrength > 0.001f || atmosphere.Sunset > 0.001f) && sun.LengthSquared() > 0.0001f)
            {
                sun.Normalize();
                view.Translation = Vector3.Zero;
                Matrix viewProjection = view * projection;
                parameters["InverseViewProjection"].SetValue(Matrix.Invert(viewProjection));
                parameters["SunDirection"].SetValue(sun);
                sunStrength = atmosphere.SunStrength;
                sunset = atmosphere.Sunset;

                Vector4 sunClip = Vector4.Transform(new Vector4(sun, 0f), viewProjection);
                if (sunClip.W > 0.01f)
                {
                    sunUV = new Vector2(sunClip.X / sunClip.W + 1f, 1f - sunClip.Y / sunClip.W) * 0.5f;
                    float edge = Math.Min(Math.Min(sunUV.X, 1f - sunUV.X), Math.Min(sunUV.Y, 1f - sunUV.Y));
                    viewportWeight = MathHelper.SmoothStep(0f, 1f, (edge + 0.035f) / 0.075f);
                    parameters["SunDiscUV"].SetValue(new Vector2(Math.Abs(projection.M11), Math.Abs(projection.M22)) *
                        (0.0018f / sunClip.W));
                }
            }
            drawsSun = sunStrength > 0.001f;
            usesSceneMask = drawsSun || sunset > 0.001f;
            parameters["SunScreenPos"].SetValue(sunUV);
            parameters["SunViewportWeight"].SetValue(viewportWeight);
            parameters["SunStrength"].SetValue(drawsSun ? sunStrength : 0f);
            parameters["SunsetStrength"].SetValue(sunset);
            parameters["Haze"].SetValue(Math.Max(atmosphere.Haze, atmosphere.Sunrise * 0.12f));
            parameters["FogMedium"]?.SetValue(fogMedium);
        }

        internal void SetSunOcclusion(Vector3 cameraPosition, Vector3 shaftFoot, Matrix view, Texture2D[] maps, Matrix[] transforms, float[] limits)
        {
            if (!drawsSun) return;

            var parameters = postEffect.Parameters;
            parameters["SunCameraPosition"].SetValue(cameraPosition);
            parameters["SunCameraForward"].SetValue(-new Vector3(view.M13, view.M23, view.M33));
            parameters["SunShaftFoot"].SetValue(shaftFoot);
            bool hasMaps = maps != null && maps.Length > 0;
            parameters["SunShadowLimits"].SetValue(hasMaps
                ? new Vector2(limits[0], limits[Math.Min(1, maps.Length - 1)]) : Vector2.Zero);
            if (hasMaps)
            {
                int farIndex = Math.Min(1, maps.Length - 1);
                parameters["SunShadowNearTexture"].SetValue(maps[0]);
                parameters["SunShadowFarTexture"].SetValue(maps[farIndex]);
                parameters["SunShadowNearTransform"].SetValue(transforms[0]);
                parameters["SunShadowFarTransform"].SetValue(transforms[farIndex]);
            }
            else
            {
                parameters["SunShadowNearTexture"].SetValue(whitePixel);
                parameters["SunShadowFarTexture"].SetValue(whitePixel);
            }
        }

        internal void MarkDistantOccluders(RenderTarget2D scene)
        {
            if (!usesSceneMask) return;

            var blend = graphicsDevice.BlendState;
            var depth = graphicsDevice.DepthStencilState;
            var rasterizer = graphicsDevice.RasterizerState;
            var sampler = graphicsDevice.SamplerStates[0];
            var texture = graphicsDevice.Textures[0];
            try
            {
                Stamp(scene, noColor, markDistant, Color.White, 1f);
            }
            finally
            {
                // The main terrain pass follows a depth clear and inherits the previous depth state.
                graphicsDevice.BlendState = blend;
                graphicsDevice.DepthStencilState = depth;
                graphicsDevice.RasterizerState = rasterizer;
                graphicsDevice.SamplerStates[0] = sampler;
                graphicsDevice.Textures[0] = texture;
            }
        }

        internal void WriteSceneMask(RenderTarget2D scene, Matrix projection)
        {
            if (!usesSceneMask) return;

            // Encode conservative eye-depth intervals without touching scene RGB.
            Stamp(scene, alphaOnly, DepthStencilState.None, new Color(0, 0, 0, 175), 0f);
            Stamp(scene, alphaOnly, readSky, Color.White, 1f);
            if (drawsSun)
            {
                foreach (var (distanceM, alpha) in SceneDepthBands)
                {
                    Vector4 occluder = Vector4.Transform(new Vector4(0f, 0f, -distanceM, 1f), projection);
                    float depth = MathHelper.Clamp(occluder.Z / occluder.W, 0f, 1f);
                    Stamp(scene, alphaOnly, readForeground, new Color(0, 0, 0, alpha), depth);
                }
            }
            graphicsDevice.DepthStencilState = DepthStencilState.Default;
        }

        private void Stamp(RenderTarget2D scene, BlendState blend, DepthStencilState depth, Color color, float layerDepth)
        {
            spriteBatch.Begin(SpriteSortMode.Immediate, blend, SamplerState.PointClamp, depth, RasterizerState.CullNone);
            spriteBatch.Draw(whitePixel, new Rectangle(0, 0, scene.Width, scene.Height), null, color, 0f,
                Vector2.Zero, SpriteEffects.None, layerDepth);
            spriteBatch.End();
        }

        internal bool BeginSceneReflections(RenderTarget2D scene)
        {
            if (postEffect?.Techniques["SceneReflection"] == null)
                return false;

            if (sceneGeometry == null || sceneGeometry.IsDisposed || sceneGeometry.Width != scene.Width ||
                sceneGeometry.Height != scene.Height || sceneGeometry.MultiSampleCount != scene.MultiSampleCount)
            {
                sceneGeometry?.Dispose();
                sceneGeometry = new RenderTarget2D(graphicsDevice, scene.Width, scene.Height, false,
                    SurfaceFormat.HalfVector4, DepthFormat.None, scene.MultiSampleCount, RenderTargetUsage.PreserveContents);
            }

            for (int slot = 0; slot < 16; slot++)
                if (ReferenceEquals(graphicsDevice.Textures[slot], sceneGeometry))
                    graphicsDevice.Textures[slot] = null;
            graphicsDevice.SetRenderTarget(sceneGeometry);
            graphicsDevice.Clear(ClearOptions.Target, Color.Transparent, 1f, 0);
            graphicsDevice.SetRenderTargets(new RenderTargetBinding(scene), new RenderTargetBinding(sceneGeometry));
            return true;
        }

        internal void DrawSceneReflections(RenderTarget2D scene, Matrix projection, float strength, RouteLightFile appearance, bool optimizeDistantEffects)
        {
            int width = Math.Max(1, (scene.Width + 1) / 2);
            int height = Math.Max(1, (scene.Height + 1) / 2);
            if (reflectionHits == null || reflectionHits.IsDisposed || reflectionHits.Width != width || reflectionHits.Height != height)
            {
                reflectionHits?.Dispose();
                reflectionHits = new RenderTarget2D(graphicsDevice, width, height, false, SurfaceFormat.Color,
                    DepthFormat.None, 0, RenderTargetUsage.DiscardContents);
            }

            graphicsDevice.SetRenderTarget(reflectionHits);
            postEffect.Parameters["SceneGeometry"].SetValue(sceneGeometry);
            postEffect.Parameters["ReflectionProjection"].SetValue(projection);
            postEffect.Parameters["ReflectionInverseProjection"].SetValue(Matrix.Invert(projection));
            postEffect.Parameters["ReflectionStrength"].SetValue(strength);
            postEffect.Parameters["LimitDistantReflections"]?.SetValue(optimizeDistantEffects ? 1f : 0f);
            postEffect.Parameters["RouteSceneBlur"]?.SetValue(new Vector2(
                appearance?.TrainWet?.Values.X ?? 1f, appearance?.TerrainWet?.Values.X ?? 1f));
            postEffect.CurrentTechnique = postEffect.Techniques["SceneReflection"];
            DrawFullscreen(scene, width, height);

            // Restore the opaque scene and its depth before drawing glass, rain and particles.
            for (int slot = 0; slot < 16; slot++)
                if (ReferenceEquals(graphicsDevice.Textures[slot], scene) || ReferenceEquals(graphicsDevice.Textures[slot], sceneGeometry))
                    graphicsDevice.Textures[slot] = null;
            graphicsDevice.SetRenderTarget(scene);
            postEffect.CurrentTechnique = postEffect.Techniques["ResolveSceneReflection"];
            spriteBatch.Begin(SpriteSortMode.Immediate, reflectionBlend, SamplerState.LinearClamp,
                DepthStencilState.None, RasterizerState.CullNone, postEffect);
            spriteBatch.Draw(reflectionHits, new Rectangle(0, 0, scene.Width, scene.Height), Color.White);
            spriteBatch.End();
            postEffect.Parameters["SceneGeometry"].SetValue((Texture2D)null);
            graphicsDevice.Textures[0] = null;
            graphicsDevice.Textures[4] = null;
            graphicsDevice.BlendState = BlendState.Opaque;
            graphicsDevice.DepthStencilState = DepthStencilState.Default;
            graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
        }

        internal void Draw(RenderTarget2D scene, SceneColorGrade? grade)
        {
            if (!IsReady) return;

            if (drawsSun)
            {
                int width = Math.Max(1, (scene.Width + 3) / 4);
                int height = Math.Max(1, (scene.Height + 3) / 4);
                postEffect.Parameters["SolarTexture"].SetValue(whitePixel);
                if (solarScattering == null || solarScattering.Width != width || solarScattering.Height != height)
                {
                    if (ReferenceEquals(graphicsDevice.Textures[1], solarScattering)) graphicsDevice.Textures[1] = null;
                    solarScattering?.Dispose();
                    solarScattering = new RenderTarget2D(graphicsDevice, width, height);
                }
                graphicsDevice.SetRenderTarget(solarScattering);
                postEffect.CurrentTechnique = postEffect.Techniques["ScatterSun"];
                DrawFullscreen(scene, width, height);
                graphicsDevice.SetRenderTarget(null);
                postEffect.Parameters["SolarTexture"].SetValue(solarScattering);
                // These targets become render destinations again in the next frame.
                graphicsDevice.Textures[2] = null;
                graphicsDevice.Textures[3] = null;
            }
            else
                postEffect.Parameters["SolarTexture"].SetValue(whitePixel);

            postEffect.CurrentTechnique = grade == null
                ? postEffect.Techniques["Composite"] : postEffect.Techniques["GradedComposite"];
            if (grade.HasValue)
            {
                postEffect.Parameters["ColorGrade"].SetValue(grade.Value.Levels);
                postEffect.Parameters["ColorGradeTint"].SetValue(grade.Value.Tint);
            }
            DrawFullscreen(scene, scene.Width, scene.Height);

            graphicsDevice.DepthStencilState = DepthStencilState.Default;
            graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
        }

        private void DrawFullscreen(Texture2D source, int width, int height)
        {
            spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.LinearClamp,
                DepthStencilState.None, RasterizerState.CullNone, postEffect);
            spriteBatch.Draw(source, new Rectangle(0, 0, width, height), Color.White);
            spriteBatch.End();
        }

        public void Dispose()
        {
            spriteBatch.Dispose();
            postEffect?.Dispose();
            whitePixel?.Dispose();
            solarScattering?.Dispose();
            sceneGeometry?.Dispose();
            reflectionHits?.Dispose();
            reflectionBlend.Dispose();
            alphaOnly.Dispose();
            noColor.Dispose();
            markDistant.Dispose();
            readSky.Dispose();
            readForeground.Dispose();
        }
    }
}
