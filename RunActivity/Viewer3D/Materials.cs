using Orts.Viewer3D.Processes;
// COPYRIGHT 2009, 2010, 2011, 2012, 2013, 2014 by the Open Rails project.
// 
// This file is part of Open Rails.
// 
// Open Rails is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
// 
// Open Rails is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
// 
// You should have received a copy of the GNU General Public License
// along with Open Rails.  If not, see <http://www.gnu.org/licenses/>.

// This file is the responsibility of the 3D & Environment Team. 

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orts.Viewer3D.Common;
using Orts.Viewer3D.Popups;
using ORTS.Common;
using Color = Microsoft.Xna.Framework.Color;
using Point = Microsoft.Xna.Framework.Point;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace Orts.Viewer3D
{
    [CallOnThread("Loader")]
    public class SharedTextureManager
    {
        const int SelectorDirectoryMaxDepth = 5;
        readonly HashSet<string> SelectorDirectoryNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Autumn",
            "AutumnSnow",
            "Snow",
            "Spring",
            "SpringSnow",
            "Winter",
            "WinterSnow",
        };

        readonly Viewer Viewer;
        readonly GraphicsDevice GraphicsDevice;
        Dictionary<string, Texture2D> Textures = new Dictionary<string, Texture2D>();
        Dictionary<string, bool> TextureMarks = new Dictionary<string, bool>();

        internal static bool HighlightMissingTextures = false;

        [CallOnThread("Render")]
        internal SharedTextureManager(Viewer viewer, GraphicsDevice graphicsDevice)
        {
            Viewer = viewer;
            GraphicsDevice = graphicsDevice;
            if (Viewer.Settings?.SuppressShapeWarnings == false) HighlightMissingTextures = true;
        }

        /// <summary>
        /// Loads a game texture file; DO NOT use with internal data, use <see cref="LoadInternal(GraphicsDevice, string)"/> instead.
        /// </summary>
        /// <returns>The <see cref="Texture2D"/> created from the given <paramref name="path"/> or a missing placeholder.</returns>
        public Texture2D Get(string path, bool required = false)
        {
            return Get(path, SharedMaterialManager.MissingTexture, required);
        }

        /// <summary>
        /// Loads a game texture file; DO NOT use with internal data, use <see cref="LoadInternal(GraphicsDevice, string)"/> instead.
        /// </summary>
        /// <returns>The <see cref="Texture2D"/> created from the given <paramref name="path"/> or a missing placeholder.</returns>
        public Texture2D Get(string path, Texture2D defaultTexture, bool required = false)
        {
            if (Thread.CurrentThread.Name != "Loader Process")
                Trace.TraceError("SharedTextureManager.Get incorrectly called by {0}; must be Loader Process or crashes will occur.", Thread.CurrentThread.Name);

            if (string.IsNullOrEmpty(path)) return defaultTexture;

            var textureKey = path.ToLowerInvariant();
            if (Textures.ContainsKey(textureKey)) return Textures[textureKey];

            // DO NOT add additional formats here without explicit approval
            // - DDS is used for newer, Open Rails-specific content
            // - ACE is used for older, MSTS-specific content
            switch (Path.GetExtension(textureKey))
            {
                case ".dds":
                case ".ace":
                    try
                    {
                        var depthPath = path;
                        for (var depth = 0; depth < SelectorDirectoryMaxDepth; depth++)
                        {
                            var dds = Path.ChangeExtension(depthPath, ".dds");
                            var ace = Path.ChangeExtension(depthPath, ".ace");
                            if (File.Exists(dds))
                            {
                                DDSLib.DDSFromFile(dds, GraphicsDevice, true, out Texture2D texture);
                                return Textures[textureKey] = texture;
                            }
                            if (File.Exists(ace))
                            {
                                return Textures[textureKey] = Formats.Msts.AceFile.Texture2DFromFile(GraphicsDevice, ace);
                            }
                            if (defaultTexture != SharedMaterialManager.MissingTexture)
                            {
                                // This texture has been set to use a non-standard default texture,
                                // use this default texture instead of searching other folders
                                return defaultTexture;
                            }
                            // When a texture is not found, there is no special missing texture defined,
                            // and it is in a selector directory (e.g. "Snow"), we go up a level and
                            // try again. This repeats a fixed number of times, or until we run
                            // out of known selector directories.
                            var directory = Path.GetDirectoryName(depthPath);
                            if (string.IsNullOrEmpty(directory) || !SelectorDirectoryNames.Contains(Path.GetFileName(directory))) break;
                            depthPath = Path.Combine(Path.GetDirectoryName(directory), Path.GetFileName(depthPath));
                        }
                        if (required) Trace.TraceWarning("Ignored missing texture file: {0}", path);
                    }
                    catch (Exception error)
                    {
                        Trace.WriteLine(new FileLoadException(path, error));
                    }
                    return defaultTexture;
                default:
                    Trace.TraceWarning("Ignored unsupported texture file: {0}", path);
                    return defaultTexture;
            }
        }

        // Internal callers expect a new `Texture2D` for every load so we must also provide a new missing texture for each.
        internal static Texture2D GetInternalMissingTexture(GraphicsDevice graphicsDevice)
        {
            var texture = new Texture2D(graphicsDevice, 1, 1);
            if (HighlightMissingTextures) texture.SetData(new[] { Color.Magenta });
            else texture.SetData(new[] { Color.Gray });
            return texture;
        }

        /// <summary>
        /// Loads an internal texture file; DO NOT use with game data, use <see cref="Get(string, bool)"/> instead.
        /// </summary>
        /// <returns>The <see cref="Texture2D"/> created from the given <paramref name="path"/> or a missing placeholder.</returns>
        public static Texture2D LoadInternal(GraphicsDevice graphicsDevice, string path)
        {
            if (!File.Exists(path))
            {
                Trace.TraceError("Missing internal file: {0}", path);
                return GetInternalMissingTexture(graphicsDevice);
            }

            // DO NOT add additional formats here without explicit approval
            // - BMP is used for ETCS/DMI
            // - PNG is used for everything else
            switch (Path.GetExtension(path))
            {
                case ".bmp":
                case ".png":
                    return Texture2D.FromFile(graphicsDevice, path);
                default:
                    Trace.TraceError("Unsupported internal file: {0}", path);
                    return GetInternalMissingTexture(graphicsDevice);
            }
        }

        /// <summary>
        /// Loads an internal texture file; DO NOT use with game data, use <see cref="Get(string, bool)"/> instead.
        /// </summary>
        /// <returns>The <see cref="Texture2D"/> created from the given <paramref name="path"/> or a missing placeholder.</returns>
        public static Texture2D LoadInternal(GraphicsDevice graphicsDevice, string path, Microsoft.Xna.Framework.Rectangle MapRectangle)
        {
            if (string.IsNullOrEmpty(path)) return SharedMaterialManager.MissingTexture;

            path = path.ToLowerInvariant();
            var ext = Path.GetExtension(path);

            using (var stream = File.OpenRead(path))
            {
                if (ext == ".bmp" || ext == ".png")
                {
                    using (var image = System.Drawing.Image.FromStream(stream))
                    {
                        using (var memoryStream = new MemoryStream())
                        {
                            var mapRectangle = new System.Drawing.Rectangle
                            {
                                Height = MapRectangle.Height,
                                Width = MapRectangle.Width,
                                X = MapRectangle.X,
                                Y = MapRectangle.Y
                            };
                            var imageRect = new Bitmap(image).Clone(mapRectangle, image.PixelFormat);
                            imageRect.Save(memoryStream, System.Drawing.Imaging.ImageFormat.Png);
                            memoryStream.Seek(0, SeekOrigin.Begin);
                            return Texture2D.FromStream(graphicsDevice, memoryStream);
                        }
                    }
                }
                else
                {
                    Trace.TraceWarning("Unsupported texture format: {0}", path);
                    return SharedMaterialManager.MissingTexture;
                }
            }
        }

        public void Mark()
        {
            TextureMarks.Clear();
            foreach (var path in Textures.Keys)
                TextureMarks.Add(path, false);
        }

        public void Mark(Texture2D texture)
        {
            foreach (var key in Textures.Keys)
            {
                if (Textures[key] == texture)
                {
                    TextureMarks[key] = true;
                    break;
                }
            }
        }

        public void Sweep()
        {
            foreach (var path in TextureMarks.Where(kvp => !kvp.Value).Select(kvp => kvp.Key))
            {
                Textures[path].Dispose();
                Textures.Remove(path);
            }
        }

        [CallOnThread("Updater")]
        public string GetStatus()
        {
            return Viewer.Catalog.GetPluralStringFmt("{0:F0} texture", "{0:F0} textures", Textures.Keys.Count);
        }
    }

    [CallOnThread("Loader")]
    public class SharedMaterialManager
    {
        internal readonly RenderFrame.WaterReflectionCapture RiverReflection = new RenderFrame.WaterReflectionCapture();
        internal readonly RenderFrame.WaterReflectionCapture PuddleReflection = new RenderFrame.WaterReflectionCapture();
        readonly Viewer Viewer;
        RouteLightRenderer routeLights;

        internal RouteLightFile RouteAppearance { get; private set; }
        internal float SceneMoonlight { get; private set; } = 1f;
        internal void ReloadRouteLights(RouteLightFile file, bool logLoad = true)
        {
            routeLights = new RouteLightRenderer(file, Viewer.Tiles, logLoad);
            RouteAppearance = file;
        }
        IDictionary<(string, string, int, float, Effect), Material> Materials = new Dictionary<(string, string, int, float, Effect), Material>();
        IDictionary<(string, string, int, float, Effect), bool> MaterialMarks = new Dictionary<(string, string, int, float, Effect), bool>();

        public readonly LightConeShader LightConeShader;
        public readonly LightGlowShader LightGlowShader;
        internal readonly PantographSparkMaterial PantographSparkMaterial;
        internal readonly FogLightRenderer FogLightRenderer;
        internal readonly StormLightning Lightning = new StormLightning();
        StormLightningRenderer lightningRenderer;
        internal StormLightningRenderer GetLightningRenderer(GraphicsDevice device) =>
            lightningRenderer ??= new StormLightningRenderer(device);
        Texture2D cabDropAtlas;
        internal Texture2D GetCabDropAtlas(GraphicsDevice device) =>
            cabDropAtlas ??= SharedTextureManager.LoadInternal(device, Path.Combine(Viewer.ContentPath, "CabGlassDrops.png"));
        public readonly ParticleEmitterShader ParticleEmitterShader;
        public readonly PopupWindowShader PopupWindowShader;
        public readonly PrecipitationShader PrecipitationShader;
        public readonly SceneryShader SceneryShader;
        internal readonly CabInteriorLightShader CabInteriorLights;
        public readonly ShadowMapShader ShadowMapShader;
        public readonly SkyShader SkyShader;
        internal readonly WaterShader WaterShader;
        internal readonly Texture2D WaterNormalTexture;
        internal bool RenderingWaterReflection { get; set; }
        internal Color SceneFogColor { get; private set; }
        internal float SceneFogDepth { get; private set; } = 10000f;
        public readonly DebugShader DebugShader;
        public readonly CabShader CabShader;

        public static Texture2D MissingTexture;
        public static Texture2D DefaultSnowTexture;
        public static Texture2D DefaultDMSnowTexture;

        [CallOnThread("Render")]
        public SharedMaterialManager(Viewer viewer)
        {
            Viewer = viewer;
            // TODO: Move to Loader process.
            LightConeShader = new LightConeShader(viewer.RenderProcess.GraphicsDevice);
            LightGlowShader = new LightGlowShader(viewer.RenderProcess.GraphicsDevice);
            PantographSparkMaterial = new PantographSparkMaterial(viewer, viewer.RenderProcess.GraphicsDevice);
            FogLightRenderer = new FogLightRenderer(viewer.RenderProcess.GraphicsDevice);
            ParticleEmitterShader = new ParticleEmitterShader(viewer.RenderProcess.GraphicsDevice);
            PopupWindowShader = new PopupWindowShader(viewer, viewer.RenderProcess.GraphicsDevice);
            PrecipitationShader = new PrecipitationShader(viewer.RenderProcess.GraphicsDevice);
            SceneryShader = new SceneryShader(viewer.RenderProcess.GraphicsDevice);
            if (!Program.RouteLightEditing)
            {
                try { ReloadRouteLights(PlatformRouteLights.Load(viewer.Simulator)); }
                catch (Exception error) when (error is InvalidDataException || error is IOException || error is UnauthorizedAccessException || error is InvalidOperationException)
                {
                    Trace.TraceWarning("Route lights could not be loaded: {0}", error.Message);
                }
            }
            CabInteriorLights = new CabInteriorLightShader(viewer.RenderProcess.GraphicsDevice);
            var microtexPath = viewer.Simulator.RoutePath + @"\TERRTEX\microtex";
            try
            {
                if (File.Exists(microtexPath + ".dds"))
                {
                    DDSLib.DDSFromFile(microtexPath + ".dds", viewer.GraphicsDevice, true, out Texture2D microtex);
                    SceneryShader.OverlayTexture = microtex;
                }
                else if (File.Exists(microtexPath + ".ace"))
                {
                    SceneryShader.OverlayTexture = Formats.Msts.AceFile.Texture2DFromFile(viewer.GraphicsDevice, microtexPath + ".ace");
                }
            }
            catch (InvalidDataException error)
            {
                Trace.TraceWarning("Skipped texture with error: {1} in {0}", microtexPath, error.Message);
            }
            catch (Exception error)
            {
                Trace.WriteLine(new FileLoadException(microtexPath, error));
            }
            ShadowMapShader = new ShadowMapShader(viewer.RenderProcess.GraphicsDevice);
            SkyShader = new SkyShader(viewer.RenderProcess.GraphicsDevice);
            if (viewer.RenderProcess.GraphicsDevice.GraphicsProfile == GraphicsProfile.HiDef)
            {
                WaterShader = new WaterShader(viewer.RenderProcess.GraphicsDevice);
                WaterNormalTexture = SharedTextureManager.LoadInternal(viewer.RenderProcess.GraphicsDevice,
                    Path.Combine(viewer.ContentPath, "WaterNormal.png"));
            }
            DebugShader = new DebugShader(viewer.RenderProcess.GraphicsDevice);
            CabShader = new CabShader(viewer.RenderProcess.GraphicsDevice, Vector4.One, Vector4.One, Vector3.One, Vector3.One);

            MissingTexture = SharedTextureManager.GetInternalMissingTexture(viewer.RenderProcess.GraphicsDevice);

            // Managing default snow textures
            var defaultSnowTexturePath = viewer.Simulator.RoutePath + @"\TERRTEX\SNOW\ORTSDefaultSnow.ace";
            DefaultSnowTexture = Viewer.TextureManager.Get(defaultSnowTexturePath);
            var defaultDMSnowTexturePath = viewer.Simulator.RoutePath + @"\TERRTEX\SNOW\ORTSDefaultDMSnow.ace";
            DefaultDMSnowTexture = Viewer.TextureManager.Get(defaultDMSnowTexturePath);

        }

        public Material Load(string materialName, string textureName = null, int options = 0, float mipMapBias = 0f, Effect effect = null)
        {
            var materialKey = (materialName, textureName?.ToLowerInvariant(), options, mipMapBias, effect);
            if (!Materials.ContainsKey(materialKey))
            {
                switch (materialName)
                {
                    case "Debug":
                        Materials[materialKey] = new HUDGraphMaterial(Viewer);
                        break;
                    case "DebugNormals":
                        Materials[materialKey] = new DebugNormalMaterial(Viewer);
                        break;
                    case "Forest":
                        Materials[materialKey] = new ForestMaterial(Viewer, textureName);
                        break;
                    case "Label3D":
                        Materials[materialKey] = new Label3DMaterial(Viewer);
                        break;
                    case "LightCone":
                        Materials[materialKey] = new LightConeMaterial(Viewer);
                        break;
                    case "LightGlow":
                        Materials[materialKey] = new LightGlowMaterial(Viewer, textureName);
                        break;
                    case "PopupWindow":
                        Materials[materialKey] = new PopupWindowMaterial(Viewer);
                        break;
                    case "ParticleEmitter":
                        Materials[materialKey] = new ParticleEmitterMaterial(Viewer, textureName);
                        break;
                    case "Precipitation":
                        Materials[materialKey] = new PrecipitationMaterial(Viewer);
                        break;
                    case "Scenery":
                        Materials[materialKey] = new SceneryMaterial(Viewer, textureName, (SceneryMaterialOptions)options, mipMapBias);
                        break;
                    case "ShadowMap":
                        Materials[materialKey] = new ShadowMapMaterial(Viewer);
                        break;
                    case "SignalLight":
                        Materials[materialKey] = new SignalLightMaterial(Viewer, textureName);
                        break;
                    case "SignalLightGlow":
                        Materials[materialKey] = new SignalLightGlowMaterial(Viewer);
                        break;
                    case "Sky":
                        Materials[materialKey] = new SkyMaterial(Viewer);
                        break;
                    case "MSTSSky":
                        Materials[materialKey] = new MSTSSkyMaterial(Viewer);
                        break;
                    case "SpriteBatch":
                        Materials[materialKey] = new SpriteBatchMaterial(Viewer, effect: effect);
                        break;
                    case "Terrain":
                        Materials[materialKey] = new TerrainMaterial(Viewer, textureName, SharedMaterialManager.MissingTexture);
                        break;
                    case "TerrainShared":
                        Materials[materialKey] = new TerrainSharedMaterial(Viewer, textureName);
                        break;
                    case "TerrainSharedDistantMountain":
                        Materials[materialKey] = new TerrainSharedDistantMountain(Viewer, textureName);
                        break;
                    case "Transfer":
                        Materials[materialKey] = new TransferMaterial(Viewer, textureName);
                        break;
                    case "Water":
                        Materials[materialKey] = new WaterMaterial(Viewer, textureName);
                        break;
                    case "Screen":
                        Materials[materialKey] = new ScreenMaterial(Viewer, textureName, options);
                        break;
                    default:
                        Trace.TraceInformation("Skipped unknown material type {0}", materialName);
                        Materials[materialKey] = new YellowMaterial(Viewer);
                        break;
                }
            }
            return Materials[materialKey];
        }

        public bool LoadNightTextures()
        {
            int count = 0;
            foreach (SceneryMaterial material in from material in Materials.Values
                                                 where material is SceneryMaterial
                                                 select material)
            {
                if (material.LoadNightTexture())
                    count++;
                if (count >= 20)
                {
                    count = 0;
                    // retest if there is enough free memory left;
                    var remainingMemorySpace = Viewer.LoadMemoryThreshold - Viewer.Game.HostProcess.CPUMemoryWorkingSet;
                    if (remainingMemorySpace < 0)
                    {
                        return false; // too bad, no more space, other night textures won't be loaded
                    }
                }
            }
            return true;
        }

        public bool LoadDayTextures()
        {
            int count = 0;
            foreach (SceneryMaterial material in from material in Materials.Values
                                                 where material is SceneryMaterial
                                                 select material)
            {
                if (material.LoadDayTexture())
                    count++;
                if (count >= 20)
                {
                    count = 0;
                    // retest if there is enough free memory left;
                    var remainingMemorySpace = Viewer.LoadMemoryThreshold - Viewer.Game.HostProcess.CPUMemoryWorkingSet;
                    if (remainingMemorySpace < 0)
                    {
                        return false; // too bad, no more space, other night textures won't be loaded
                    }
                }
            }
            return true;
        }

        public void Mark()
        {
            MaterialMarks.Clear();
            foreach (var kvp in Materials)
            {
                kvp.Value.MarkKey = kvp.Key;
                MaterialMarks.Add(kvp.Key, false);
            }
        }

        public void Mark(Material material)
        {
            MaterialMarks[material.MarkKey] = true;
        }

        public void Sweep()
        {
            foreach (var path in MaterialMarks.Where(kvp => !kvp.Value).Select(kvp => kvp.Key))
                Materials.Remove(path);
        }

        public void LoadPrep()
        {
            if (Viewer.Settings.UseMSTSEnv == false)
            {
                Viewer.World.Sky.LoadPrep();
                sunDirection = Viewer.World.Sky.SolarDirection;
            }
            else
            {
                Viewer.World.MSTSSky.LoadPrep();
                sunDirection = Viewer.World.MSTSSky.mstsskysolarDirection;
            }
        }


        [CallOnThread("Updater")]
        public string GetStatus()
        {
            return Viewer.Catalog.GetPluralStringFmt("{0:F0} material", "{0:F0} materials", Materials.Keys.Count);
        }

        static readonly Vector3 DayFogColor = new Vector3(0.82f, 0.83f, 0.84f);
        static readonly Vector3 NightFogColor = new Vector3(0.05f);
        static readonly Vector3 DenseNightFogTint = new Vector3(0.15f, 0.157f, 0.17f);

        internal static Color GetFogColor(float daylight, float overcast, float visibilityM)
        {
            float night = 1f - daylight;
            float cloudDimming = 1f - 0.5f * overcast;
            float haze = FogWeather.DensityAtVisibility(visibilityM) * night * night;
            var color = Vector3.Lerp(NightFogColor, DayFogColor, daylight) * cloudDimming +
                DenseNightFogTint * (haze * (1f - 0.15f * overcast));
            return new Color((int)(color.X * 255), (int)(color.Y * 255), (int)(color.Z * 255));
        }

        internal Vector3 sunDirection;
        internal Vector3 SceneLunarDirection { get; private set; }
        internal double SceneClockTime { get; private set; }
        bool lastLightState;
        double fadeStartTimer;
        float fadeDuration = -1;
        float clampValue = 1;
        float distance = 1000;
        readonly Vector4[] projectedPositions = new Vector4[LightViewer.MaxProjectedLights];
        readonly Vector4[] projectedDirections = new Vector4[LightViewer.MaxProjectedLights];
        readonly Vector4[] projectedColors = new Vector4[LightViewer.MaxProjectedLights];
        readonly List<LightViewer.ProjectedLight> projectedCandidates = new List<LightViewer.ProjectedLight>();

        void UpdateProjectedLights(RenderFrame frame)
        {
            projectedCandidates.Clear();
            projectedCandidates.AddRange(frame.PantographSparkLights);
            var cameraPosition = Viewer.Camera.XnaLocation(Viewer.Camera.CameraWorldLocation);
            float daylight = MathHelper.Clamp((sunDirection.Y + 0.05f) / 0.2f, 0, 1);
            float intensityScale = MathHelper.Lerp(1, 0.5f, daylight);
            // The loader replaces this dictionary; hold one reference throughout enumeration.
            var cars = Viewer.World.Trains.Cars;
            foreach (var car in cars.Values)
            {
                var drawer = car.lightDrawer;
                if (drawer == null)
                    continue;
                var snapshot = drawer.ProjectedLights;
                var tileOffset = new Vector3((snapshot.TileX - Viewer.Camera.TileX) * 2048f,
                    0, -(snapshot.TileZ - Viewer.Camera.TileZ) * 2048f);
                foreach (var source in snapshot.Lights)
                {
                    var light = source;
                    light.Position += tileOffset;
                    // Reference scales all RGBA components, without reducing daytime range.
                    light.Color *= intensityScale;
                    if (light.Color.W <= 0 || light.Distance <= 0)
                        continue;
                    // A source beyond viewing distance can still illuminate visible surfaces.
                    float reach = Viewer.Settings.ViewingDistance + light.Distance;
                    if (Vector3.DistanceSquared(light.Position, cameraPosition) > reach * reach)
                        continue;
                    projectedCandidates.Add(light);
                }
            }
            // At most 128 cones across all loaded trains, nearest source first.
            projectedCandidates.Sort((a, b) => Vector3.DistanceSquared(a.Position, cameraPosition)
                .CompareTo(Vector3.DistanceSquared(b.Position, cameraPosition)));
            int count = Math.Min(projectedCandidates.Count, LightViewer.MaxProjectedLights);
            for (int i = 0; i < count; i++)
            {
                var light = projectedCandidates[i];
                // The sign identifies headlights whose cast travels through the fog.
                float reciprocalRange = 1f / light.Distance;
                if (light.IsHeadlight)
                {
                    light.Color.W *= LightViewer.HeadlightCastScale;
                    if (SceneryShader.SupportsHeadlightFog)
                        reciprocalRange = -reciprocalRange;
                }
                projectedPositions[i] = new Vector4(light.Position, reciprocalRange);
                projectedDirections[i] = new Vector4(light.Direction,
                    light.IsCoupledSpill ? -reciprocalRange : 0.5f * (1 - light.MinDotProduct));
                projectedColors[i] = light.Color;
            }
            // Always upload the count, including zero, to clear lights after switching trains.
            FpsInvestigation.ProjectedLights = count;
            SceneryShader.SetProjectedLights(FpsInvestigation.Off("cast") ? 0 : count, projectedPositions, projectedDirections, projectedColors);
        }

        readonly Vector4[] signalCastPositions = new Vector4[SignalShape.MaxSignalCastLights];
        readonly Vector4[] signalCastDirections = new Vector4[SignalShape.MaxSignalCastLights];
        readonly Vector4[] signalCastColors = new Vector4[SignalShape.MaxSignalCastLights];
        readonly List<SignalShape.CastLight> signalCastCandidates = new List<SignalShape.CastLight>();

        void UpdateSignalCastLights()
        {
            if (!SceneryShader.SupportsSignalCastLights) return;
            SignalShape.CollectCastLights(Viewer, signalCastCandidates);
            var camera = Viewer.Camera.XnaLocation(Viewer.Camera.CameraWorldLocation);
            float reach = Viewer.Settings.ViewingDistance + SignalShape.SignalCastRange;
            signalCastCandidates.RemoveAll(light => light.Color.W <= 0 ||
                Vector3.DistanceSquared(light.Position, camera) > reach * reach);
            signalCastCandidates.Sort((a, b) => Vector3.DistanceSquared(a.Position, camera)
                .CompareTo(Vector3.DistanceSquared(b.Position, camera)));
            int count = Math.Min(signalCastCandidates.Count, SignalShape.MaxSignalCastLights);
            for (int i = 0; i < count; i++)
            {
                var light = signalCastCandidates[i];
                signalCastPositions[i] = new Vector4(light.Position, 1f / SignalShape.SignalCastRange);
                signalCastDirections[i] = new Vector4(light.Forward, 0f);
                var color = light.Color;
                color.W *= SignalShape.SignalCastIntensity;
                signalCastColors[i] = color;
            }
            FpsInvestigation.SignalLights = count;
            SceneryShader.SetSignalCastLights(FpsInvestigation.Off("cast") ? 0 : count, signalCastPositions, signalCastDirections, signalCastColors);
        }

        internal void UpdateShaders(RenderFrame frame)
        {
            sunDirection = frame.SolarDirection;
            SceneLunarDirection = frame.LunarDirection;
            SceneClockTime = frame.ClockTime;

            SceneryShader.SetLightVector_ZFar(sunDirection, Viewer.Settings.ViewingDistance);
            var night = frame.Appearance;
            SceneMoonlight = night.Moonlight;
            float moonHeight = SceneLunarDirection.Y;
            float moonAmbient = 0f;
            if (night.Moonlight != 1f && float.IsFinite(moonHeight) && moonHeight > 0f)
            {
                float moonVisibility = MathHelper.SmoothStep(0f, 1f, Math.Clamp(moonHeight / 0.3f, 0f, 1f))
                    * (1f - frame.OvercastFactor) * (1f - frame.RainStrength);
                moonAmbient = 0.08f * (night.Moonlight - 1f) * moonVisibility;
            }
            SceneryShader.SetNightAmbient(night.Darkness, moonAmbient);
            float visibility = frame.FogVisibilityM;
            SceneryShader.SetHeadlightFog(frame.FogMedium.Y, frame.CabHeadlightView);
            SceneryShader.SetWetWeather(new Vector4(frame.RainStrength, (float)(Viewer.RealTime % 3600.0),
                (Viewer.Camera.TileX & 15) * 2048, -(Viewer.Camera.TileZ & 15) * 2048));
            UpdateSignalCastLights();
            if (routeLights != null) frame.ApplyRouteLights(routeLights, SceneryShader, sunDirection.Y);

            if (SceneryShader.SupportsProjectedLights)
            {
                UpdateProjectedLights(frame);
            }
            else
            {
                // Headlight illumination
                if (Viewer.PlayerLocomotiveViewer != null
                    && Viewer.PlayerLocomotiveViewer.lightDrawer != null
                    && Viewer.PlayerLocomotiveViewer.lightDrawer.HasLightCone)
                {
                    var lightDrawer = Viewer.PlayerLocomotiveViewer.lightDrawer;
                    var lightState = lightDrawer.IsLightConeActive;
                    if (lightState != lastLightState)
                    {
                        if (lightDrawer.LightConeFadeIn > 0)
                        {
                            fadeStartTimer = Viewer.Simulator.GameTime;
                            fadeDuration = lightDrawer.LightConeFadeIn;
                        }
                        else if (lightDrawer.LightConeFadeOut > 0)
                        {
                            fadeStartTimer = Viewer.Simulator.GameTime;
                            fadeDuration = -lightDrawer.LightConeFadeOut;
                        }
                        lastLightState = lightState;
                    }
                    else if (!lastLightState && fadeDuration < 0 && Viewer.Simulator.GameTime > fadeStartTimer - fadeDuration)
                    {
                        fadeDuration = 0;
                    }
                    if (!lightState && fadeDuration == 0)
                        // This occurs when switching locos and needs to be handled or we get lingering light.
                        SceneryShader.SetHeadlightOff();
                    else
                    {
                        if (sunDirection.Y <= -0.05)
                        {
                            clampValue = 1; // at nighttime max headlight
                            distance = lightDrawer.LightConeDistance; // and max distance
                        }
                        else if (sunDirection.Y >= 0.15)
                        {
                            clampValue = 0.5f; // at daytime min headlight
                            distance = lightDrawer.LightConeDistance * 0.1f; // and min distance

                        }
                        else
                        {
                            clampValue = 1 - 2.5f * (sunDirection.Y + 0.05f); // in the meantime interpolate
                            distance = lightDrawer.LightConeDistance * (1 - 4.5f * (sunDirection.Y + 0.05f)); //ditto
                        }
                        SceneryShader.SetHeadlight(ref lightDrawer.LightConePosition, ref lightDrawer.LightConeDirection, distance, lightDrawer.LightConeMinDotProduct, (float)(Viewer.Simulator.GameTime - fadeStartTimer), fadeDuration, clampValue, ref lightDrawer.LightConeColor);
                    }
                }
                else
                {
                    SceneryShader.SetHeadlightOff();
                }
            }

            float daylight = MathHelper.Clamp((sunDirection.Y + 0.05f) / 0.20f, 0f, 1f);
            float overcast = frame.OvercastFactor;
            var fogColor = GetFogColor(daylight, overcast, visibility);
            float storm = MathHelper.Clamp((overcast - 0.50f) * 2f, 0f, 1f) *
                MathHelper.SmoothStep(0f, 1f, frame.RainAtmosphere / 0.4f);
            float stormGrey = 0.55f * MathHelper.Clamp(sunDirection.Y * 4f + 0.1f, 0f, 1f);
            fogColor = Color.Lerp(fogColor, new Color(new Vector3(stormGrey)), storm);
            // Even at maximum night fog, leave some contrast in the first few metres.
            float sceneFogDepth = MathHelper.Lerp(visibility, MathF.Max(visibility, 28f), 1f - daylight);
            SceneFogColor = fogColor;
            SceneFogDepth = sceneFogDepth;
            SceneryShader.Overcast = overcast;
            var lightning = frame.Lightning;
            SceneryShader.Parameters["LightningFlash"]?.SetValue(lightning.Brightness);
            if (lightning.Brightness > 0f)
            {
                SceneryShader.Parameters["LightningTint"]?.SetValue(lightning.Tint);
                SceneryShader.Parameters["LightningVolume"]?.SetValue(new Vector4(lightning.Origin, 1f / lightning.Radius));
            }
            SkyShader.Overcast = overcast;
            var sunlight = frame.SunAtmosphere;
            float sunriseHaze = sunlight.Sunrise * MathHelper.SmoothStep(0.34f, 1f, sunlight.Haze / 0.55f);
            SceneryShader.Parameters["TwilightFog"]?.SetValue(new Vector2(
                sunriseHaze, sunlight.Sunset));
            SceneryShader.Parameters["FogMedium"]?.SetValue(frame.FogMedium);
            float mistStrength = frame.FogMedium.Y;
            // The sky uses the fully developed part of the same foreground mist.
            SkyShader.Parameters["SkyMistOpacity"]?.SetValue(1f - MathF.Pow(2f, -0.52f * mistStrength));
            ParticleEmitterShader.Parameters["FogMedium"]?.SetValue(frame.FogMedium);
            SkyShader.Parameters["Sunrise"]?.SetValue(new Vector2(sunriseHaze, sunlight.Sunrise));
            SceneryShader.SetFog(sceneFogDepth, ref fogColor);
            ParticleEmitterShader.SetFog(sceneFogDepth, ref fogColor);
            var fogRgb = fogColor.ToVector3();
            float fogLightLevel = MathF.Min(1f, MathF.Max(fogRgb.X, MathF.Max(fogRgb.Y, fogRgb.Z)) / 0.80f);
            var skyFogColor = new Color(Vector3.Lerp(fogRgb, new Vector3(0.87f, 0.88f, 0.89f) * fogLightLevel,
                0.65f * MathHelper.Clamp(mistStrength, 0f, 1f) * daylight));
            SkyShader.SetFog(visibility, ref skyFogColor, 1f - daylight);
            SceneryShader.ViewerPos = Viewer.Camera.XnaLocation(Viewer.Camera.CameraWorldLocation);
        }
    }

    public abstract class Material
    {
        public readonly Viewer Viewer;
        public readonly string Key;
        internal (string, string, int, float, Effect) MarkKey;

        protected Material(Viewer viewer, string key)
        {
            Viewer = viewer;
            Key = key;
        }

        public override string ToString()
        {
            if (String.IsNullOrEmpty(Key))
                return GetType().Name;
            return String.Format("{0}({1})", GetType().Name, Key);
        }

        public virtual void SetState(GraphicsDevice graphicsDevice, Material previousMaterial) { }
        public virtual void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix) { }
        public virtual void ResetState(GraphicsDevice graphicsDevice) { }

        public virtual bool GetBlending() { return false; }
        public virtual Texture2D GetShadowTexture() { return null; }
        public virtual SamplerState GetShadowTextureAddressMode() { return SamplerState.LinearWrap; }
        public int KeyLengthRemainder() //used as a "pseudorandom" number
        {
            if (String.IsNullOrEmpty(Key))
                return 0;
            return Key.Length % 10;
        }

        [CallOnThread("Loader")]
        public virtual void Mark()
        {
            Viewer.MaterialManager.Mark(this);
        }
    }

    public class EmptyMaterial : Material
    {
        public EmptyMaterial(Viewer viewer)
            : base(viewer, null)
        {
        }
    }

    public class BasicMaterial : Material
    {
        public BasicMaterial(Viewer viewer, string key)
            : base(viewer, key)
        {
        }

        public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {
            foreach (var item in renderItems)
                item.RenderPrimitive.Draw(graphicsDevice);
        }
    }

    public class BasicBlendedMaterial : BasicMaterial
    {
        public BasicBlendedMaterial(Viewer viewer, string key)
            : base(viewer, key)
        {
        }

        public override bool GetBlending()
        {
            return true;
        }
    }

    public class SpriteBatchMaterial : BasicBlendedMaterial
    {
        public readonly SpriteBatch SpriteBatch;

        readonly BlendState BlendState = BlendState.NonPremultiplied;
        readonly Effect Effect;

        public SpriteBatchMaterial(Viewer viewer, Effect effect = null)
            : base(viewer, null)
        {
            SpriteBatch = new SpriteBatch(Viewer.RenderProcess.GraphicsDevice);
            Effect = effect;
        }

        public SpriteBatchMaterial(Viewer viewer, BlendState blendState, Effect effect = null)
            : this(viewer, effect: effect)
        {
            BlendState = blendState;
        }

        public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
        {
            SpriteBatch.Begin(SpriteSortMode.Deferred, BlendState, effect: Effect);
        }

        public override void ResetState(GraphicsDevice graphicsDevice)
        {
            SpriteBatch.End();

            graphicsDevice.BlendState = BlendState.Opaque;
            graphicsDevice.DepthStencilState = DepthStencilState.Default;
        }
    }

    [Flags]
    public enum SceneryMaterialOptions
    {
        None = 0,
        // Diffuse
        Diffuse = 0x1,
        // Alpha test
        AlphaTest = 0x2,
        // Blending
        AlphaBlendingNone = 0x0,
        AlphaBlendingBlend = 0x4,
        AlphaBlendingAdd = 0x8,
        AlphaBlendingMask = 0xC,
        // Shader
        ShaderImage = 0x00,
        ShaderDarkShade = 0x10,
        ShaderHalfBright = 0x20,
        ShaderFullBright = 0x30,
        ShaderVegetation = 0x40,
        ShaderMask = 0x70,
        // Lighting
        Specular0 = 0x000,
        Specular25 = 0x080,
        Specular750 = 0x100,
        SpecularMask = 0x180,
        // Texture address mode
        TextureAddressModeWrap = 0x000,
        TextureAddressModeMirror = 0x200,
        TextureAddressModeClamp = 0x400,
        TextureAddressModeBorder = 0x600,
        TextureAddressModeMask = 0x600,
        // Night texture
        NightTexture = 0x800,
        // Texture to be shown in tunnels and underground (used for 3D cab night textures)
        UndergroundTexture = 0x40000000,
    }

    public class SceneryMaterial : Material
    {
        readonly SceneryMaterialOptions Options;
        readonly float MipMapBias;
        protected Texture2D Texture;
        private readonly string TexturePath;
        readonly bool wetGround;

        internal float WetSurfaceKind(ShapeFlags flags) =>
            (flags & ShapeFlags.Interior) != 0 ? 0f :
            (flags & ShapeFlags.Train) != 0 ? 1f :
            (flags & ShapeFlags.Track) != 0 ? 2f :
            (flags & ShapeFlags.PlatformSurface) != 0 ? 5f :
            wetGround || (flags & ShapeFlags.WetGround) != 0 ? 3f : 0f;
        protected Texture2D NightTexture;
        byte AceAlphaBits;   // the number of bits in the ace file's alpha channel 
        IEnumerator<EffectPass> ShaderPassesDarkShade;
        IEnumerator<EffectPass> ShaderPassesFullBright;
        IEnumerator<EffectPass> ShaderPassesHalfBright;
        IEnumerator<EffectPass> ShaderPassesImage;
        IEnumerator<EffectPass> ShaderPassesVegetation;
        IEnumerator<EffectPass> ShaderPasses;
        public static readonly DepthStencilState DepthReadCompareLess = new DepthStencilState
        {
            DepthBufferWriteEnable = false,
            DepthBufferFunction = CompareFunction.Less,
        };
        private static readonly Dictionary<TextureAddressMode, Dictionary<float, SamplerState>> SamplerStates = new Dictionary<TextureAddressMode, Dictionary<float, SamplerState>>();

        public SceneryMaterial(Viewer viewer, string texturePath, SceneryMaterialOptions options, float mipMapBias)
            : base(viewer, String.Format("{0}:{1:X}:{2}", texturePath, options, mipMapBias))
        {
            Options = options;
            MipMapBias = mipMapBias;
            TexturePath = texturePath;
            wetGround = StaticShape.IsWetGroundPath(texturePath);
            Texture = SharedMaterialManager.MissingTexture;
            NightTexture = SharedMaterialManager.MissingTexture;
            // <CSComment> if "trainset" is in the path (true for night textures for 3DCabs) deferred load of night textures is disabled 
            if (!String.IsNullOrEmpty(texturePath) && (Options & SceneryMaterialOptions.NightTexture) != 0 && ((!viewer.IsDaytime && !viewer.IsNighttime)
                || TexturePath.Contains(@"\trainset\")))
            {
                var nightTexturePath = Helpers.GetNightTextureFile(Viewer.Simulator, texturePath);
                if (!String.IsNullOrEmpty(nightTexturePath))
                    NightTexture = Viewer.TextureManager.Get(nightTexturePath);
                Texture = Viewer.TextureManager.Get(texturePath, true);
            }
            else if ((Options & SceneryMaterialOptions.NightTexture) != 0 && viewer.IsDaytime)
            {
                viewer.NightTexturesNotLoaded = true;
                Texture = Viewer.TextureManager.Get(texturePath, true);
            }

            else if ((Options & SceneryMaterialOptions.NightTexture) != 0 && viewer.IsNighttime)
            {
                var nightTexturePath = Helpers.GetNightTextureFile(Viewer.Simulator, texturePath);
                if (!String.IsNullOrEmpty(nightTexturePath))
                    NightTexture = Viewer.TextureManager.Get(nightTexturePath);
                if (NightTexture != SharedMaterialManager.MissingTexture)
                {
                    viewer.DayTexturesNotLoaded = true;
                }
            }
            else Texture = Viewer.TextureManager.Get(texturePath, true);

            // Record the number of bits in the alpha channel of the original ace file
            var texture = SharedMaterialManager.MissingTexture;
            if (Texture != SharedMaterialManager.MissingTexture && Texture != null) texture = Texture;
            else if (NightTexture != SharedMaterialManager.MissingTexture && NightTexture != null) texture = NightTexture;
            if (texture.Tag != null && texture.Tag.GetType() == typeof(Orts.Formats.Msts.AceInfo))
                AceAlphaBits = ((Orts.Formats.Msts.AceInfo)texture.Tag).AlphaBits;
            else
                AceAlphaBits = 0;

        }

        public bool LoadNightTexture()
        {
            bool oneMore = false;
            if (((Options & SceneryMaterialOptions.NightTexture) != 0) && (NightTexture == SharedMaterialManager.MissingTexture))
            {
                var nightTexturePath = Helpers.GetNightTextureFile(Viewer.Simulator, TexturePath);
                if (!String.IsNullOrEmpty(nightTexturePath))
                {
                    NightTexture = Viewer.TextureManager.Get(nightTexturePath);
                    oneMore = true;
                }
            }
            return oneMore;
        }

        public bool LoadDayTexture()
        {
            bool oneMore = false;
            if (Texture == SharedMaterialManager.MissingTexture && !String.IsNullOrEmpty(TexturePath))
            {
                Texture = Viewer.TextureManager.Get(TexturePath);
                oneMore = true;
            }
            return oneMore;
        }

        public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
        {
            graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;

            var shader = Viewer.MaterialManager.SceneryShader;
            var level9_3 = Viewer.Settings.IsDirectXFeatureLevelIncluded(ORTS.Settings.UserSettings.DirectXFeature.Level9_3);
            if (ShaderPassesDarkShade == null) ShaderPassesDarkShade = shader.Techniques[level9_3 ? "DarkShadeLevel9_3" : "DarkShadeLevel9_1"].Passes.GetEnumerator();
            if (ShaderPassesFullBright == null) ShaderPassesFullBright = shader.Techniques[level9_3 ? "FullBrightLevel9_3" : "FullBrightLevel9_1"].Passes.GetEnumerator();
            if (ShaderPassesHalfBright == null) ShaderPassesHalfBright = shader.Techniques[level9_3 ? "HalfBrightLevel9_3" : "HalfBrightLevel9_1"].Passes.GetEnumerator();
            if (ShaderPassesImage == null) ShaderPassesImage = shader.Techniques[level9_3 ? "ImageLevel9_3" : "ImageLevel9_1"].Passes.GetEnumerator();
            if (ShaderPassesVegetation == null) ShaderPassesVegetation = shader.Techniques[level9_3 ? "VegetationLevel9_3" : "VegetationLevel9_1"].Passes.GetEnumerator();

            shader.LightingDiffuse = (Options & SceneryMaterialOptions.Diffuse) != 0 ? 1 : 0;

            // Set up for alpha blending and alpha test 

            if (GetBlending())
            {
                // Skip blend for near transparent alpha's (eliminates sorting issues for many simple alpha'd textures )
                if (previousMaterial == null  // Search for opaque pixels in alpha blended polygons
                    && (Options & SceneryMaterialOptions.AlphaBlendingMask) != SceneryMaterialOptions.AlphaBlendingAdd)
                {
                    // Enable alpha blending for everything: this allows distance scenery to appear smoothly.
                    graphicsDevice.BlendState = BlendState.NonPremultiplied;
                    graphicsDevice.DepthStencilState = DepthStencilState.Default;
                    shader.ReferenceAlpha = 250;
                }
                else // Alpha blended pixels only
                {
                    shader.ReferenceAlpha = 10;  // ie default lightcone's are 9 in full transparent areas

                    // Set up for blending
                    if ((Options & SceneryMaterialOptions.AlphaBlendingMask) == SceneryMaterialOptions.AlphaBlendingBlend)
                    {
                        graphicsDevice.BlendState = BlendState.NonPremultiplied;
                        graphicsDevice.DepthStencilState = DepthReadCompareLess; // To avoid processing already drawn opaque pixels
                    }
                    else
                    {
                        graphicsDevice.BlendState = BlendState.Additive;
                        graphicsDevice.DepthStencilState = DepthStencilState.DepthRead;
                    }
                }
            }
            else
            {
                graphicsDevice.BlendState = BlendState.Opaque;
                if ((Options & SceneryMaterialOptions.AlphaTest) != 0)
                {
                    // Transparency testing is enabled
                    shader.ReferenceAlpha = 200;  // setting this to 128, chain link fences become solid at distance, at 200, they become
                }
                else
                {
                    // Solid rendering.
                    shader.ReferenceAlpha = -1;
                }
            }


            switch (Options & SceneryMaterialOptions.ShaderMask)
            {
                case SceneryMaterialOptions.ShaderImage:
                    shader.CurrentTechnique = shader.Techniques[level9_3 ? "ImageLevel9_3" : "ImageLevel9_1"];
                    ShaderPasses = ShaderPassesImage;
                    break;
                case SceneryMaterialOptions.ShaderDarkShade:
                    shader.CurrentTechnique = shader.Techniques[level9_3 ? "DarkShadeLevel9_3" : "DarkShadeLevel9_1"];
                    ShaderPasses = ShaderPassesDarkShade;
                    break;
                case SceneryMaterialOptions.ShaderHalfBright:
                    shader.CurrentTechnique = shader.Techniques[level9_3 ? "HalfBrightLevel9_3" : "HalfBrightLevel9_1"];
                    ShaderPasses = ShaderPassesHalfBright;
                    break;
                case SceneryMaterialOptions.ShaderFullBright:
                    shader.CurrentTechnique = shader.Techniques[level9_3 ? "FullBrightLevel9_3" : "FullBrightLevel9_1"];
                    ShaderPasses = ShaderPassesFullBright;
                    break;
                case SceneryMaterialOptions.ShaderVegetation:
                case SceneryMaterialOptions.ShaderVegetation | SceneryMaterialOptions.ShaderFullBright:
                    shader.CurrentTechnique = shader.Techniques[level9_3 ? "VegetationLevel9_3" : "VegetationLevel9_1"];
                    ShaderPasses = ShaderPassesVegetation;
                    break;
                default:
                    throw new InvalidDataException("Options has unexpected SceneryMaterialOptions.ShaderMask value.");
            }

            switch (Options & SceneryMaterialOptions.SpecularMask)
            {
                case SceneryMaterialOptions.Specular0:
                    shader.LightingSpecular = 0;
                    break;
                case SceneryMaterialOptions.Specular25:
                    shader.LightingSpecular = 25;
                    break;
                case SceneryMaterialOptions.Specular750:
                    shader.LightingSpecular = 750;
                    break;
                default:
                    throw new InvalidDataException("Options has unexpected SceneryMaterialOptions.SpecularMask value.");
            }

            if (NightTexture != null && NightTexture != SharedMaterialManager.MissingTexture && (((Options & SceneryMaterialOptions.UndergroundTexture) != 0 &&
                (Viewer.MaterialManager.sunDirection.Y < -0.085f || Viewer.Camera.IsUnderground)) || Viewer.MaterialManager.sunDirection.Y < 0.0f - ((float)KeyLengthRemainder()) / 5000f))
            {
                shader.ImageTexture = NightTexture;
                shader.ImageTextureIsNight = true;
            }
            else
            {
                shader.ImageTexture = Texture;
                shader.ImageTextureIsNight = false;
            }
        }

        public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {
            var shader = Viewer.MaterialManager.SceneryShader;

            ShaderPasses.Reset();
            while (ShaderPasses.MoveNext())
            {
                foreach (var item in renderItems)
                {
                    shader.SetMatrix(item.XNAMatrix, ref XNAViewMatrix, ref XNAProjectionMatrix);
                    shader.ZBias = item.RenderPrimitive.ZBias;
                    shader.SetSignalCastReceiver(item.Flags);
                    shader.SetWetSurface(!Viewer.MaterialManager.RenderingWaterReflection && item.RainDraw == null
                        ? WetSurfaceKind(item.Flags) : 0f);
                    shader.SetShadowReceiver(item.ShadowOwner, (item.Flags & ShapeFlags.Train) != 0 && CastsShadow);
                    shader.Parameters["CabRainPaneCount"]?.SetValue(0);
                    if (!FpsInvestigation.Off("cab") && item.RainDraw is CabRain.DrawState rain && GetBlending() && !graphicsDevice.DepthStencilState.DepthBufferWriteEnable)
                        rain.Rain.Bind(shader, graphicsDevice, TexturePath, rain.CabWorld,
                            (item.RenderPrimitive as ShapePrimitive)?.HierarchyIndex ?? -1, item.XNAMatrix,
                            Viewer.MaterialManager.GetCabDropAtlas(graphicsDevice));
                    ShaderPasses.Current.Apply();

                    // SamplerStates can only be set after the ShaderPasses.Current.Apply().
                    graphicsDevice.SamplerStates[0] = GetShadowTextureAddressMode();

                    var profileBefore = FpsInvestigation.BeginDraw(graphicsDevice);
                    item.RenderPrimitive.Draw(graphicsDevice);
                    FpsInvestigation.EndDraw(graphicsDevice, profileBefore, item, FpsInvestigation.Section);
                    if (item.ItemData is CabLightDraw lamps)
                    {
                        float cutoff = GetBlending() ? 250f / 255 : (Options & SceneryMaterialOptions.AlphaTest) != 0 ? 200f / 255 : -1;
                        Viewer.MaterialManager.CabInteriorLights.Draw(lamps, item, ref XNAViewMatrix, ref XNAProjectionMatrix,
                            Texture == SharedMaterialManager.MissingTexture ? NightTexture ?? Texture : Texture, cutoff, graphicsDevice.SamplerStates[0]);
                    }
                }
            }
            shader.SetSignalCastReceiver(ShapeFlags.None);
            shader.SetWetSurface(0f);
            shader.SetShadowReceiver(0);
            shader.Parameters["CabRainPaneCount"]?.SetValue(0);
        }

        public override void ResetState(GraphicsDevice graphicsDevice)
        {
            var shader = Viewer.MaterialManager.SceneryShader;
            shader.ImageTextureIsNight = false;
            shader.LightingDiffuse = 1;
            shader.LightingSpecular = 0;
            shader.ReferenceAlpha = 0;

            graphicsDevice.BlendState = BlendState.Opaque;
            graphicsDevice.DepthStencilState = DepthStencilState.Default;
        }

        /// <summary>
        /// Return true if this material requires alpha blending
        /// </summary>
        /// <returns></returns>
        public override bool GetBlending()
        {
            bool alphaTestRequested = (Options & SceneryMaterialOptions.AlphaTest) != 0;            // the artist requested alpha testing for this material
            bool alphaBlendRequested = (Options & SceneryMaterialOptions.AlphaBlendingMask) != 0;   // the artist specified a blend capable shader

            return alphaBlendRequested                                   // the material is using a blend capable shader   
                    && (AceAlphaBits > 1                                    // and the original ace has more than 1 bit of alpha
                          || (AceAlphaBits == 1 && !alphaTestRequested));    //  or its just 1 bit, but with no alphatesting, we must blend it anyway

            // To summarize, assuming we are using a blend capable shader ..
            //     0 bits of alpha - never blend
            //     1 bit of alpha - only blend if the alpha test wasn't requested
            //     >1 bit of alpha - always blend
        }

        internal bool CastsShadow => (Options & SceneryMaterialOptions.AlphaBlendingMask) != SceneryMaterialOptions.AlphaBlendingAdd;
        internal bool DoubleSidedShadow => (Options & (SceneryMaterialOptions.AlphaTest | SceneryMaterialOptions.AlphaBlendingMask)) != 0 ||
            (Options & SceneryMaterialOptions.ShaderMask) == SceneryMaterialOptions.ShaderVegetation;
        internal float ShadowAlphaCutoff => DoubleSidedShadow ? 0.5f : 0.78f;

        public override Texture2D GetShadowTexture()
        {
            var timeOffset = ((float)KeyLengthRemainder()) / 5000f; // TODO for later use for pseudorandom texture switch time
            if (NightTexture != null && NightTexture != SharedMaterialManager.MissingTexture && (((Options & SceneryMaterialOptions.UndergroundTexture) != 0 &&
                (Viewer.MaterialManager.sunDirection.Y < -0.085f || Viewer.Camera.IsUnderground)) || Viewer.MaterialManager.sunDirection.Y < 0.0f - ((float)KeyLengthRemainder()) / 5000f))
                return NightTexture;

            return Texture;
        }

        public override SamplerState GetShadowTextureAddressMode()
        {
            var mipMapBias = MipMapBias < -1 ? -1 : MipMapBias;
            TextureAddressMode textureAddressMode;
            switch (Options & SceneryMaterialOptions.TextureAddressModeMask)
            {
                case SceneryMaterialOptions.TextureAddressModeWrap:
                    textureAddressMode = TextureAddressMode.Wrap; break;
                case SceneryMaterialOptions.TextureAddressModeMirror:
                    textureAddressMode = TextureAddressMode.Mirror; break;
                case SceneryMaterialOptions.TextureAddressModeClamp:
                    textureAddressMode = TextureAddressMode.Clamp; break;
                case SceneryMaterialOptions.TextureAddressModeBorder:
                    textureAddressMode = TextureAddressMode.Border; break;
                default:
                    throw new InvalidDataException("Options has unexpected SceneryMaterialOptions.TextureAddressModeMask value.");
            }

            if (!SamplerStates.ContainsKey(textureAddressMode))
                SamplerStates.Add(textureAddressMode, new Dictionary<float, SamplerState>());

            if (!SamplerStates[textureAddressMode].ContainsKey(mipMapBias))
                SamplerStates[textureAddressMode].Add(mipMapBias, new SamplerState
                {
                    AddressU = textureAddressMode,
                    AddressV = textureAddressMode,
                    Filter = TextureFilter.Anisotropic,
                    MaxAnisotropy = 16,
                    MipMapLevelOfDetailBias = mipMapBias
                });

            return SamplerStates[textureAddressMode][mipMapBias];

        }

        public override void Mark()
        {
            Viewer.TextureManager.Mark(Texture);
            Viewer.TextureManager.Mark(NightTexture);
            base.Mark();
        }
    }

    public class ShadowMapMaterial : Material
    {
        IEnumerator<EffectPass> ShaderPassesShadowMap;
        IEnumerator<EffectPass> ShaderPassesShadowMapForest;
        IEnumerator<EffectPass> ShaderPassesShadowMapBlocker;
        IEnumerator<EffectPass> ShaderPasses;
        IEnumerator<EffectPass> ShaderPassesBlur;
        readonly EffectPass uninstancedCasterPass;
        readonly EffectPass uninstancedBlockerPass;
        VertexBuffer BlurVertexBuffer;
        Mode currentMode;
        bool useOwners;
        float wireExpansion;

        internal void ConfigureCasters(bool owners, float mapExtent, int resolution)
        {
            useOwners = owners;
            wireExpansion = MathHelper.Clamp(0.45f * mapExtent / resolution - 0.009f, 0f, 0.025f);
        }

        public enum Mode
        {
            Normal,
            Forest,
            Blocker,
            RoutePick,
        }

        public ShadowMapMaterial(Viewer viewer)
            : base(viewer, null)
        {
            foreach (var technique in Viewer.MaterialManager.ShadowMapShader.Techniques)
            {
                if (technique.Name == "ShadowMapUninstanced")
                    uninstancedCasterPass = technique.Passes[0];
                else if (technique.Name == "ShadowMapBlockerUninstanced")
                    uninstancedBlockerPass = technique.Passes[0];
            }
            var shadowMapResolution = Viewer.Settings.ShadowMapResolution;
            BlurVertexBuffer = new VertexBuffer(Viewer.RenderProcess.GraphicsDevice, typeof(VertexPositionTexture), 4, BufferUsage.WriteOnly);
            BlurVertexBuffer.SetData(new[] {
                new VertexPositionTexture(new Vector3(-1, +1, 0), new Vector2(0, 0)),
                new VertexPositionTexture(new Vector3(-1, -1, 0), new Vector2(0, shadowMapResolution)),
                new VertexPositionTexture(new Vector3(+1, +1, 0), new Vector2(shadowMapResolution, 0)),
                new VertexPositionTexture(new Vector3(+1, -1, 0), new Vector2(shadowMapResolution, shadowMapResolution)),
            });
        }

        public void SetState(GraphicsDevice graphicsDevice, Mode mode)
        {
            currentMode = mode;
            var shader = Viewer.MaterialManager.ShadowMapShader;
            shader.CurrentTechnique = shader.Techniques[mode == Mode.Forest ? "ShadowMapForest" : mode == Mode.Blocker ? "ShadowMapBlocker" : "ShadowMap"];
            if (ShaderPassesShadowMap == null) ShaderPassesShadowMap = shader.Techniques["ShadowMap"].Passes.GetEnumerator();
            if (ShaderPassesShadowMapForest == null) ShaderPassesShadowMapForest = shader.Techniques["ShadowMapForest"].Passes.GetEnumerator();
            if (ShaderPassesShadowMapBlocker == null) ShaderPassesShadowMapBlocker = shader.Techniques["ShadowMapBlocker"].Passes.GetEnumerator();
            ShaderPasses = mode == Mode.Forest ? ShaderPassesShadowMapForest : mode == Mode.Blocker ? ShaderPassesShadowMapBlocker : ShaderPassesShadowMap;

            graphicsDevice.RasterizerState = mode == Mode.Blocker ? RasterizerState.CullClockwise : RasterizerState.CullCounterClockwise;
        }

        public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {
            var shader = Viewer.MaterialManager.ShadowMapShader;
            var viewproj = XNAViewMatrix * XNAProjectionMatrix;

            shader.SetData(ref XNAViewMatrix);
            ShaderPasses.Reset();
            while (ShaderPasses.MoveNext())
            {
                foreach (var item in renderItems)
                {
                    var wvp = item.XNAMatrix * viewproj;
                    var isWire = (item.Flags & ShapeFlags.Wire) != 0;
                    var doubleSided = isWire || item.Material is SceneryMaterial scenery && scenery.DoubleSidedShadow;
                    graphicsDevice.RasterizerState = currentMode == Mode.Blocker ? RasterizerState.CullClockwise :
                        doubleSided || currentMode == Mode.Forest || currentMode == Mode.RoutePick ? RasterizerState.CullNone : RasterizerState.CullCounterClockwise;
                    var shadowTexture = item.Material.GetShadowTexture();
                    shader.SetData(ref wvp, shadowTexture);
                    float alphaCutoff = item.Material is SceneryMaterial surface ? surface.ShadowAlphaCutoff : 0.5f;
                    if (currentMode == Mode.RoutePick && shadowTexture == null) alphaCutoff = 0;
                    shader.SetCaster(item.ShadowOwner, isWire ? wireExpansion : 0f, useOwners, alphaCutoff);
                    // These concrete primitives bind the shared identity instance matrix.
                    var primitiveType = item.RenderPrimitive.GetType();
                    var pass = ShaderPasses.Current;
                    if (primitiveType == typeof(ShapePrimitive) || primitiveType == typeof(TerrainPrimitive))
                    {
                        if (currentMode == Mode.Normal)
                            pass = uninstancedCasterPass ?? pass;
                        else if (currentMode == Mode.Blocker)
                            pass = uninstancedBlockerPass ?? pass;
                    }
                    pass.Apply();
                    // SamplerStates can only be set after the ShaderPasses.Current.Apply().
                    graphicsDevice.SamplerStates[0] = item.Material.GetShadowTextureAddressMode();
                    var profileBefore = FpsInvestigation.BeginDraw(graphicsDevice);
                    item.RenderPrimitive.Draw(graphicsDevice);
                    FpsInvestigation.EndDraw(graphicsDevice, profileBefore, item, 3);
                }
            }
        }

        public RenderTarget2D ApplyBlur(GraphicsDevice graphicsDevice, RenderTarget2D shadowMap, RenderTarget2D renderTarget)
        {
            var wvp = Matrix.Identity;

            var shader = Viewer.MaterialManager.ShadowMapShader;
            shader.CurrentTechnique = shader.Techniques["ShadowMapBlur"];
            shader.SetBlurData(ref wvp);
            if (ShaderPassesBlur == null) ShaderPassesBlur = shader.CurrentTechnique.Passes.GetEnumerator();

            graphicsDevice.RasterizerState = RasterizerState.CullNone;
            graphicsDevice.DepthStencilState = DepthStencilState.None;
            graphicsDevice.SetVertexBuffer(BlurVertexBuffer);

            ShaderPassesBlur.Reset();
            while (ShaderPassesBlur.MoveNext())
            {
                shader.SetBlurData(renderTarget);
                ShaderPassesBlur.Current.Apply();
                graphicsDevice.SetRenderTarget(shadowMap);
                graphicsDevice.DrawPrimitives(PrimitiveType.TriangleStrip, 0, 2);

                graphicsDevice.SetRenderTarget(null);
            }

            graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
            graphicsDevice.DepthStencilState = DepthStencilState.Default;

            return shadowMap;
        }

        public override void ResetState(GraphicsDevice graphicsDevice)
        {
            graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
        }
    }

    public class PopupWindowMaterial : Material
    {
        IEnumerator<EffectPass> ShaderPassesPopupWindow;
        IEnumerator<EffectPass> ShaderPassesPopupWindowGlass;
        IEnumerator<EffectPass> ShaderPasses;

        public PopupWindowMaterial(Viewer viewer)
            : base(viewer, null)
        {
        }

        public void SetState(GraphicsDevice graphicsDevice, Texture2D screen)
        {
            var shader = Viewer.MaterialManager.PopupWindowShader;
            shader.CurrentTechnique = screen == null ? shader.Techniques["PopupWindow"] : shader.Techniques["PopupWindowGlass"];
            if (ShaderPassesPopupWindow == null) ShaderPassesPopupWindow = shader.Techniques["PopupWindow"].Passes.GetEnumerator();
            if (ShaderPassesPopupWindowGlass == null) ShaderPassesPopupWindowGlass = shader.Techniques["PopupWindowGlass"].Passes.GetEnumerator();
            ShaderPasses = screen == null ? ShaderPassesPopupWindow : ShaderPassesPopupWindowGlass;
            shader.Screen = screen;
            shader.GlassColor = Color.Black;

            graphicsDevice.BlendState = BlendState.NonPremultiplied;
            graphicsDevice.RasterizerState = RasterizerState.CullNone;
            graphicsDevice.DepthStencilState = DepthStencilState.None;
        }

        public void Render(GraphicsDevice graphicsDevice, RenderPrimitive renderPrimitive, ref Matrix XNAWorldMatrix, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {
            var shader = Viewer.MaterialManager.PopupWindowShader;

            Matrix wvp = XNAWorldMatrix * XNAViewMatrix * XNAProjectionMatrix;
            shader.SetMatrix(XNAWorldMatrix, ref wvp);

            ShaderPasses.Reset();
            while (ShaderPasses.MoveNext())
            {
                ShaderPasses.Current.Apply();
                renderPrimitive.Draw(graphicsDevice);
            }
        }

        public override void ResetState(GraphicsDevice graphicsDevice)
        {
            graphicsDevice.BlendState = BlendState.Opaque;
            graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
            graphicsDevice.DepthStencilState = DepthStencilState.Default;
        }

        public override bool GetBlending()
        {
            return true;
        }
    }

    public class ScreenMaterial : SceneryMaterial
    {
        RollingStock.CabViewControlRenderer ScreenRenderer;
        public readonly int HierarchyIndex;

        public ScreenMaterial(Viewer viewer, string key, int hierarchyIndex)
            : base(viewer, key, SceneryMaterialOptions.ShaderFullBright, 0)
        {
            HierarchyIndex = hierarchyIndex;
        }

        public void Set2DRenderer(RollingStock.CabViewControlRenderer cabViewControlRenderer)
        {
            ScreenRenderer = cabViewControlRenderer;
            Texture = new RenderTarget2D(Viewer.GraphicsDevice,
                (int)ScreenRenderer.Control.Width, (int)ScreenRenderer.Control.Height, false, SurfaceFormat.Color, DepthFormat.None, 8, RenderTargetUsage.DiscardContents);
        }

        public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {
            if (ScreenRenderer != null)
            {
                var originalRenderTargets = graphicsDevice.GetRenderTargets();
                graphicsDevice.SetRenderTarget(Texture as RenderTarget2D);
                ScreenRenderer.ControlView.SpriteBatch.Begin();
                ScreenRenderer.Draw(graphicsDevice);
                ScreenRenderer.ControlView.SpriteBatch.End();
                graphicsDevice.SetRenderTargets(originalRenderTargets);
            }

            Viewer.MaterialManager.SceneryShader.ImageTexture = Texture;

            base.Render(graphicsDevice, renderItems, ref XNAViewMatrix, ref XNAProjectionMatrix);
        }
    }

    public class YellowMaterial : Material
    {
        static BasicEffect basicEffect;

        public YellowMaterial(Viewer viewer)
            : base(viewer, null)
        {
            if (basicEffect == null)
            {
                basicEffect = new BasicEffect(Viewer.RenderProcess.GraphicsDevice);
                basicEffect.Alpha = 1.0f;
                basicEffect.DiffuseColor = new Vector3(197.0f / 255.0f, 203.0f / 255.0f, 37.0f / 255.0f);
                basicEffect.SpecularColor = new Vector3(0.25f, 0.25f, 0.25f);
                basicEffect.SpecularPower = 5.0f;
                basicEffect.AmbientLightColor = new Vector3(0.2f, 0.2f, 0.2f);

                basicEffect.DirectionalLight0.Enabled = true;
                basicEffect.DirectionalLight0.DiffuseColor = Vector3.One * 0.8f;
                basicEffect.DirectionalLight0.Direction = Vector3.Normalize(new Vector3(1.0f, -1.0f, -1.0f));
                basicEffect.DirectionalLight0.SpecularColor = Vector3.One;

                basicEffect.DirectionalLight1.Enabled = true;
                basicEffect.DirectionalLight1.DiffuseColor = new Vector3(0.5f, 0.5f, 0.5f);
                basicEffect.DirectionalLight1.Direction = Vector3.Normalize(new Vector3(-1.0f, -1.0f, 1.0f));
                basicEffect.DirectionalLight1.SpecularColor = new Vector3(0.5f, 0.5f, 0.5f);

                basicEffect.LightingEnabled = true;
            }
        }

        public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
        {
        }

        public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {

            basicEffect.View = XNAViewMatrix;
            basicEffect.Projection = XNAProjectionMatrix;

            foreach (EffectPass pass in basicEffect.CurrentTechnique.Passes)
            {
                foreach (var item in renderItems)
                {
                    basicEffect.World = item.XNAMatrix;
                    pass.Apply();
                    item.RenderPrimitive.Draw(graphicsDevice);
                }
            }
        }
    }

    public class SolidColorMaterial : Material
    {
        BasicEffect basicEffect;

        public SolidColorMaterial(Viewer viewer, float a, float r, float g, float b)
            : base(viewer, null)
        {
            if (basicEffect == null)
            {
                basicEffect = new BasicEffect(Viewer.RenderProcess.GraphicsDevice);
                basicEffect.Alpha = a;
                basicEffect.DiffuseColor = new Vector3(r, g, b);
                basicEffect.SpecularColor = new Vector3(0.25f, 0.25f, 0.25f);
                basicEffect.SpecularPower = 5.0f;
                basicEffect.AmbientLightColor = new Vector3(0.2f, 0.2f, 0.2f);

                basicEffect.DirectionalLight0.Enabled = true;
                basicEffect.DirectionalLight0.DiffuseColor = Vector3.One * 0.8f;
                basicEffect.DirectionalLight0.Direction = Vector3.Normalize(new Vector3(1.0f, -1.0f, -1.0f));
                basicEffect.DirectionalLight0.SpecularColor = Vector3.One;

                basicEffect.DirectionalLight1.Enabled = true;
                basicEffect.DirectionalLight1.DiffuseColor = new Vector3(0.5f, 0.5f, 0.5f);
                basicEffect.DirectionalLight1.Direction = Vector3.Normalize(new Vector3(-1.0f, -1.0f, 1.0f));
                basicEffect.DirectionalLight1.SpecularColor = new Vector3(0.5f, 0.5f, 0.5f);

                basicEffect.LightingEnabled = true;
            }
        }

        public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
        {
        }

        public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {

            basicEffect.View = XNAViewMatrix;
            basicEffect.Projection = XNAProjectionMatrix;

            foreach (EffectPass pass in basicEffect.CurrentTechnique.Passes)
            {
                foreach (var item in renderItems)
                {
                    basicEffect.World = item.XNAMatrix;
                    pass.Apply();
                    item.RenderPrimitive.Draw(graphicsDevice);
                }
            }
        }
    }

    public class Label3DMaterial : SpriteBatchMaterial
    {
        public readonly Texture2D Texture;
        public readonly WindowTextFont Font;
        public readonly WindowTextFont BigFont;

        readonly List<Rectangle> TextBoxes = new List<Rectangle>();

        public Label3DMaterial(Viewer viewer)
            : base(viewer)
        {
            Texture = new Texture2D(SpriteBatch.GraphicsDevice, 1, 1, false, SurfaceFormat.Color);
            Texture.SetData(new[] { Color.White });
            Font = Viewer.WindowManager.TextManager.GetScaled("Arial", 12, System.Drawing.FontStyle.Bold, 1);
            BigFont = Viewer.WindowManager.TextManager.GetScaled("Arial", 24, System.Drawing.FontStyle.Bold, 2);
        }

        public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
        {
            SpriteBatch.Begin(SpriteSortMode.Immediate, BlendState.NonPremultiplied);
            SpriteBatch.GraphicsDevice.DepthStencilState = DepthStencilState.Default;
        }

        public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {
            TextBoxes.Clear();
            base.Render(graphicsDevice, renderItems, ref XNAViewMatrix, ref XNAProjectionMatrix);
        }

        public override bool GetBlending()
        {
            return true;
        }

        public Point GetTextLocation(int x, int y, string text)
        {
            // Start with a box in the location specified.
            var textBox = new Rectangle(x, y, Font.MeasureString(text), Font.Height);
            textBox.X -= textBox.Width / 2;
            textBox.Inflate(5, 2);
            // Find all the existing boxes which overlap with the new box, as if its top was extended upwards to infinity.
            var boxes = TextBoxes.Where(box => box.Top <= textBox.Bottom && box.Right >= textBox.Left && box.Left <= textBox.Right).OrderBy(box => -box.Top);
            // For each possible colliding box, if it does collide, shift the new box above it.
            foreach (var box in boxes)
                if (box.Top <= textBox.Bottom && box.Bottom >= textBox.Top)
                    textBox.Y = box.Top - textBox.Height;
            // And we're done.
            TextBoxes.Add(textBox);
            return new Point(textBox.X + 5, textBox.Y + 2);
        }
    }

    public class DebugNormalMaterial : Material
    {
        IEnumerator<EffectPass> ShaderPassesGraph;

        public DebugNormalMaterial(Viewer viewer)
            : base(viewer, null)
        {
        }

        public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
        {
            var shader = Viewer.MaterialManager.DebugShader;
            shader.CurrentTechnique = shader.Techniques["Normal"];
            if (ShaderPassesGraph == null) ShaderPassesGraph = shader.Techniques["Normal"].Passes.GetEnumerator();
        }

        public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {
            var shader = Viewer.MaterialManager.DebugShader;
            var viewproj = XNAViewMatrix * XNAProjectionMatrix;

            ShaderPassesGraph.Reset();
            while (ShaderPassesGraph.MoveNext())
            {
                foreach (var item in renderItems)
                {
                    shader.SetMatrix(item.XNAMatrix, ref viewproj);
                    ShaderPassesGraph.Current.Apply();
                    item.RenderPrimitive.Draw(graphicsDevice);
                }
            }
        }
    }
}
