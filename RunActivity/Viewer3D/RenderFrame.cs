// COPYRIGHT 2009, 2010, 2011, 2012, 2013 by the Open Rails project.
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

// Define this to check every material is resetting the RenderState correctly.
// #define DEBUG_RENDER_STATE

// Define this to enable sorting of blended render primitives. This is a
// complex feature and performance is not guaranteed.
#define RENDER_BLEND_SORTING

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orts.Viewer3D.Processes;
using ORTS.Common;
using ORTS.Common.Input;
using Game = Orts.Viewer3D.Processes.Game;

namespace Orts.Viewer3D
{
    public enum RenderPrimitiveSequence
    {
        CabOpaque,
        Sky,
        WorldOpaque,
        WorldBlended,
        Lights, // TODO: May not be needed once alpha sorting works.
        Precipitation, // TODO: May not be needed once alpha sorting works.
        Particles,
        InteriorOpaque,
        InteriorBlended,
        Labels,
        CabBlended,
        OverlayOpaque,
        OverlayBlended,
        // This value must be last.
        Sentinel
    }

    public enum RenderPrimitiveGroup
    {
        Cab,
        Sky,
        World,
        Lights, // TODO: May not be needed once alpha sorting works.
        Precipitation, // TODO: May not be needed once alpha sorting works.
        Particles,
        Interior,
        Labels,
        Overlay
    }

    public abstract class RenderPrimitive
    {
        public static readonly RenderPrimitiveSequence[] SequenceForBlended = new[] {
            RenderPrimitiveSequence.CabBlended,
            RenderPrimitiveSequence.Sky,
            RenderPrimitiveSequence.WorldBlended,
            RenderPrimitiveSequence.Lights,
            RenderPrimitiveSequence.Precipitation,
            RenderPrimitiveSequence.Particles,
            RenderPrimitiveSequence.InteriorBlended,
            RenderPrimitiveSequence.Labels,
            RenderPrimitiveSequence.OverlayBlended,
        };

        public static readonly RenderPrimitiveSequence[] SequenceForOpaque = new[] {
            RenderPrimitiveSequence.CabOpaque,
            RenderPrimitiveSequence.Sky,
            RenderPrimitiveSequence.WorldOpaque,
            RenderPrimitiveSequence.Lights,
            RenderPrimitiveSequence.Precipitation,
            RenderPrimitiveSequence.Particles,
            RenderPrimitiveSequence.InteriorOpaque,
            RenderPrimitiveSequence.Labels,
            RenderPrimitiveSequence.OverlayOpaque,
        };

        public float ZBias;
        public float SortIndex;

        public abstract void Draw(GraphicsDevice graphicsDevice);

        static VertexBuffer DummyVertexBuffer;
        static internal VertexBuffer GetDummyVertexBuffer(GraphicsDevice graphicsDevice)
        {
            if (DummyVertexBuffer == null)
            {
                var vertexBuffer = new VertexBuffer(graphicsDevice, new VertexDeclaration(ShapeInstanceData.SizeInBytes, ShapeInstanceData.VertexElements), 1, BufferUsage.WriteOnly);
                vertexBuffer.SetData(new Matrix[] { Matrix.Identity });
                DummyVertexBuffer = vertexBuffer;
            }
            return DummyVertexBuffer;
        }
    }

    [DebuggerDisplay("{Material} {RenderPrimitive} {Flags}")]
    public struct RenderItem
    {
        public Material Material;
        public RenderPrimitive RenderPrimitive;
        public Matrix XNAMatrix;
        public ShapeFlags Flags;
        public object ItemData;
        internal CabRain.DrawState RainDraw;
        internal int ShadowOwner;
        internal int RiverCaster;

        public RenderItem(Material material, RenderPrimitive renderPrimitive, ref Matrix xnaMatrix, ShapeFlags flags, object itemData = null)
        {
            Material = material;
            RenderPrimitive = renderPrimitive;
            XNAMatrix = xnaMatrix;
            Flags = flags;
            ItemData = itemData;
            RainDraw = null;
            ShadowOwner = 0;
            RiverCaster = 0;
        }

        public class Comparer : IComparer<RenderItem>
        {
            readonly Vector3 XNAViewerPos;

            public Comparer(Vector3 viewerPos)
            {
                XNAViewerPos = viewerPos;
                XNAViewerPos.Z *= -1;
            }

            #region IComparer<RenderItem> Members

            public int Compare(RenderItem x, RenderItem y)
            {
                var xd = (x.XNAMatrix.Translation - XNAViewerPos).Length();
                var yd = (y.XNAMatrix.Translation - XNAViewerPos).Length();
                if (x.Material is WaterMaterial && y.Material is WaterMaterial && Math.Abs(yd - xd) < 1.0 && x.XNAMatrix.Translation.Y < XNAViewerPos.Y)
                {
                    return Math.Sign(x.XNAMatrix.Translation.Y - y.XNAMatrix.Translation.Y);
                }
                if (Math.Abs(yd - xd) >= 0.001)
                    return Math.Sign(yd - xd);
                return Math.Sign(x.RenderPrimitive.SortIndex - y.RenderPrimitive.SortIndex);
            }

            #endregion
        }
    }

    public class RenderItemCollection : IList<RenderItem>, IEnumerator<RenderItem>
    {
        RenderItem[] Items = new RenderItem[4];
        int ItemCount;
        int EnumeratorIndex;

        public RenderItemCollection()
        {
        }

        public int Capacity => Items.Length;
        public int Count => ItemCount;

        public void Sort(IComparer<RenderItem> comparer)
        {
            Array.Sort(Items, 0, ItemCount, comparer);
        }

        #region IList<RenderItem> Members
        public int IndexOf(RenderItem item) => throw new NotSupportedException();
        public void Insert(int index, RenderItem item) => throw new NotSupportedException();
        public void RemoveAt(int index) => throw new NotSupportedException();

        public RenderItem this[int index]
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        #endregion

        #region ICollection<RenderItem> Members
        public void Add(RenderItem item)
        {
            if (ItemCount == Items.Length)
            {
                var items = new RenderItem[Items.Length * 2];
                Array.Copy(Items, 0, items, 0, Items.Length);
                Items = items;
            }
            Items[ItemCount] = item;
            ItemCount++;
        }

        public void Clear()
        {
            Array.Clear(Items, 0, ItemCount);
            ItemCount = 0;
        }

        public bool Contains(RenderItem item) => throw new NotSupportedException();
        public void CopyTo(RenderItem[] array, int arrayIndex) => throw new NotSupportedException();
        int ICollection<RenderItem>.Count => throw new NotSupportedException();
        public bool IsReadOnly => throw new NotSupportedException();
        public bool Remove(RenderItem item) => throw new NotSupportedException();
        #endregion

        #region IEnumerable<RenderItem> Members
        public IEnumerator<RenderItem> GetEnumerator()
        {
            Reset();
            return this;
        }
        #endregion

        #region IEnumerable Members
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        #endregion

        #region IEnumerator<RenderItem> Members
        public RenderItem Current => Items[EnumeratorIndex];
        #endregion

        #region IEnumerator Members
        object System.Collections.IEnumerator.Current => Current;

        public bool MoveNext()
        {
            EnumeratorIndex++;
            return EnumeratorIndex < ItemCount;
        }

        public void Reset()
        {
            EnumeratorIndex = -1;
        }
        #endregion

        #region IDisposable Members
        public void Dispose()
        {
        }
        #endregion
    }

    public class RenderFrame
    {
        readonly Game Game;

        // Shared shadow map data.
        static RenderTarget2D[] ShadowMap;
        static RenderTarget2D[] ShadowMapRenderTarget;
        static Vector3 SteppedSolarDirection = Vector3.UnitX;
        static ShadowCascadeSnapshot[] renderedCascades;
        static uint shadowFrameNumber;

        struct ShadowCascadeSnapshot
        {
            public uint Frame;
            public Point Tile;
            public Vector3 Camera, Direction, Sun;
            public Vector2 ProjectionScale;
            public float Limit;
            public Matrix Projection;
        }

        // Local shadow map data.
        Matrix[] ShadowMapLightView;
        Matrix[] ShadowMapLightProj;
        Matrix[] ShadowMapLightViewProjShadowProj;
        Matrix[] sampledShadowProjections;
        Point shadowCameraTile;
        Vector3 ShadowMapX;
        Vector3 ShadowMapY;
        Vector3[] ShadowMapCenter;
        Vector4[] ShadowReceiverBounds;

        internal RenderTarget2D RenderSurface;
        RenderTarget2D CabRainSceneTarget;
        const float PuddleRange = 500f;
        const double ReflectionRefreshSeconds = 0.05;
        readonly BoundingFrustum waterVisibilityFrustum = new BoundingFrustum(Matrix.Identity);
        readonly BoundingFrustum platformReflectionFrustum = new BoundingFrustum(Matrix.Identity);
        readonly Dictionary<Material, RenderItemCollection> platformReflectionExtras = new Dictionary<Material, RenderItemCollection>();
        Matrix platformReflectionProjection;
        Matrix platformReferenceView;
        bool wetPlatformCaptureEnabled;
        internal int WetRejectedDraws, WetRejectedPrimitives, WetTestedDraws, WetTestedPrimitives;
        internal int WetExtraRejectedDraws;

        void CountWetCaster(RenderItem item, bool extra)
        {
            if (item.RiverCaster == 0) return;
            WetTestedDraws++;
            WetTestedPrimitives += ((ShapePrimitive)item.RenderPrimitive).PrimitiveCount;
            if (!RiverCasters.IsRejected(item.RiverCaster)) return;
            WetRejectedDraws++;
            WetRejectedPrimitives += ((ShapePrimitive)item.RenderPrimitive).PrimitiveCount;
            if (extra) WetExtraRejectedDraws++;
        }
        internal readonly RiverCasterCulling RiverCasters = new();
        float platformReflectionDistanceSquared;
        float trackReflectionDistanceSquared;
        float trackReflectionHeight;
        internal readonly List<(Vector3 Position, bool White)> EditorSignalLenses = new();

        // Resides with the viewer so both render frames can use the same capture.
        internal sealed class WaterReflectionCapture : IDisposable
        {
            internal RenderTarget2D Target;
            internal Matrix CameraProjection;
            internal Matrix ViewProjection;
            internal Matrix ReflectedViewProjection;
            internal Vector3 Eye;
            internal Vector3 Forward;
            internal Point Tile;
            internal float Height;
            internal long Time;

            public void Dispose()
            {
                Target?.Dispose();
                Target = null;
            }
        }
        float platformReflectionHeight;
        float waterHeight;
        float waterDistanceSquared = float.PositiveInfinity;
        SpriteBatch CabRainSceneCopy;
        internal CabRain ActiveCabRain;
        SpriteBatchMaterial RenderSurfaceMaterial;
        PostProcessor PostProcessor;

        readonly Material DummyBlendedMaterial;
        readonly Dictionary<Material, RenderItemCollection>[] RenderItems = new Dictionary<Material, RenderItemCollection>[(int)RenderPrimitiveSequence.Sentinel];
        readonly RenderItemCollection[] RenderShadowSceneryItems;
        readonly RenderItemCollection[] RenderShadowForestItems;
        readonly RenderItemCollection[] RenderShadowTerrainItems;
        readonly RenderItemCollection RenderItemsSequence = new RenderItemCollection();
        readonly RenderItemCollection reflectionItems = new RenderItemCollection();
        // Shadow maps reused for a few frames need IDs that survive render-list resorting.
        // Zero bypasses ownership filtering and the clear value (65535) belongs to no caster.
        internal static int ShadowOwnerFor(object owner) =>
            1 + (int)((uint)System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(owner) % 65534u);
        internal int TrainShadowOwner;
        internal readonly List<LightViewer.ProjectedLight> PantographSparkLights = new List<LightViewer.ProjectedLight>();
        readonly List<FogLight> fogLights = new List<FogLight>();
        readonly List<FogLight> routeFogLights = new List<FogLight>();
        FogLightRenderer fogLightRenderer;
        float fogLightDaylight;
        internal bool HasFogLightScattering => FogMedium.Y > 0f;
        internal bool IsCabView => Camera?.Style is Camera.Styles.Cab or Camera.Styles.ThreeDimCab;
        internal Vector3 CabHeadlightView => IsCabView
            ? new Vector3(-XNACameraView.M13, -XNACameraView.M23, -XNACameraView.M33) : Vector3.Zero;

        public bool IsScreenChanged { get; internal set; }
        ShadowMapMaterial ShadowMapMaterial;
        SceneryShader SceneryShader;
        internal Vector3 SolarDirection { get; private set; }
        internal Vector3 LunarDirection { get; private set; }
        internal double ClockTime { get; private set; }
        internal float OvercastFactor { get; private set; }
        internal float RainStrength { get; private set; }
        internal float RainAtmosphere { get; private set; }
        internal StormLightning.Flash Lightning { get; private set; }
        SharedMaterialManager materials;
        internal SolarAtmosphere SunAtmosphere { get; private set; }
        internal SceneAppearance Appearance { get; private set; }
        internal float FogVisibilityM { get; private set; } = 10000f;
        internal Vector4 FogMedium { get; private set; }
        Camera Camera;
        Vector3 CameraLocation;
        Vector3 XNACameraLocation;
        Vector3 XNASunShaftFoot;
        Matrix XNACameraView;
        Matrix XNACameraProjection;

        public RenderFrame(Game game)
        {
            Game = game;
            DummyBlendedMaterial = new EmptyMaterial(null);

            for (int i = 0; i < RenderItems.Length; i++)
                RenderItems[i] = new Dictionary<Material, RenderItemCollection>();

            if (Game.Settings.DynamicShadows)
            {
                if (ShadowMap == null)
                {
                    var shadowMapSize = Game.Settings.ShadowMapResolution;
                    ShadowMap = new RenderTarget2D[RenderProcess.ShadowMapCount];
                    ShadowMapRenderTarget = new RenderTarget2D[RenderProcess.ShadowMapCount];
                    renderedCascades = new ShadowCascadeSnapshot[RenderProcess.ShadowMapCount];
                    for (var shadowMapIndex = 0; shadowMapIndex < RenderProcess.ShadowMapCount; shadowMapIndex++)
                    {
                        // Spend extra texels on close-up detail while keeping the distant maps at the configured size.
                        var resolution = shadowMapIndex == 0 && Game.RenderProcess.UseShadowOwners && shadowMapSize < 2048
                            ? Math.Min(shadowMapSize * 2, 2048) : shadowMapSize;
                        ShadowMapRenderTarget[shadowMapIndex] = new RenderTarget2D(Game.RenderProcess.GraphicsDevice, resolution, resolution, false, SurfaceFormat.Rg32, DepthFormat.Depth16, 0, RenderTargetUsage.PreserveContents);
                        if (!Game.RenderProcess.UseShadowOwners)
                            ShadowMap[shadowMapIndex] = new RenderTarget2D(Game.RenderProcess.GraphicsDevice, shadowMapSize, shadowMapSize, false, SurfaceFormat.Rg32, DepthFormat.Depth16, 0, RenderTargetUsage.PreserveContents);
                    }
                }

                ShadowMapLightView = new Matrix[RenderProcess.ShadowMapCount];
                ShadowMapLightProj = new Matrix[RenderProcess.ShadowMapCount];
                ShadowMapLightViewProjShadowProj = new Matrix[RenderProcess.ShadowMapCount];
                sampledShadowProjections = new Matrix[RenderProcess.ShadowMapCount];
                ShadowMapCenter = new Vector3[RenderProcess.ShadowMapCount];
                ShadowReceiverBounds = new Vector4[RenderProcess.ShadowMapCount];

                RenderShadowSceneryItems = new RenderItemCollection[RenderProcess.ShadowMapCount];
                RenderShadowForestItems = new RenderItemCollection[RenderProcess.ShadowMapCount];
                RenderShadowTerrainItems = new RenderItemCollection[RenderProcess.ShadowMapCount];
                for (var shadowMapIndex = 0; shadowMapIndex < RenderProcess.ShadowMapCount; shadowMapIndex++)
                {
                    RenderShadowSceneryItems[shadowMapIndex] = new RenderItemCollection();
                    RenderShadowForestItems[shadowMapIndex] = new RenderItemCollection();
                    RenderShadowTerrainItems[shadowMapIndex] = new RenderItemCollection();
                }
            }

            XNACameraView = Matrix.Identity;
            XNACameraProjection = Matrix.CreateOrthographic(game.RenderProcess.DisplaySize.X, game.RenderProcess.DisplaySize.Y, 1, 100);

            ScreenChanged();
        }

        void ScreenChanged()
        {
            RenderSurface = new RenderTarget2D(
                Game.RenderProcess.GraphicsDevice,
                Game.RenderProcess.GraphicsDevice.PresentationParameters.BackBufferWidth,
                Game.RenderProcess.GraphicsDevice.PresentationParameters.BackBufferHeight,
                false,
                Game.RenderProcess.GraphicsDevice.PresentationParameters.BackBufferFormat,
                Game.RenderProcess.GraphicsDevice.PresentationParameters.DepthStencilFormat,
                Game.RenderProcess.GraphicsDevice.PresentationParameters.MultiSampleCount,
                RenderTargetUsage.PreserveContents
            );
        }

        public void Clear()
        {
            ActiveCabRain = null;
            waterDistanceSquared = float.PositiveInfinity;
            platformReflectionDistanceSquared = float.PositiveInfinity;
            RiverCasters.Clear();
            trackReflectionDistanceSquared = float.PositiveInfinity;
            EditorSignalLenses.Clear();
            foreach (var items in platformReflectionExtras.Values)
                items.Clear();
            PantographSparkLights.Clear();
            fogLights.Clear();
            routeFogLights.Clear();
            FogMedium = Vector4.Zero;
            // Attempt to clean up unused materials over time (max 1 per RenderPrimitiveSequence).
            for (var i = 0; i < RenderItems.Length; i++)
            {
                foreach (var mat in RenderItems[i].Keys)
                {
                    if (RenderItems[i][mat].Count == 0)
                    {
                        RenderItems[i].Remove(mat);
                        break;
                    }
                }
            }

            // Clear out (reset) all of the RenderItem lists.
            for (var i = 0; i < RenderItems.Length; i++)
                foreach (var mat in RenderItems[i].Keys)
                    RenderItems[i][mat].Clear();

            // Clear out (reset) all of the shadow mapping RenderItem lists.
            if (Game.Settings.DynamicShadows)
            {
                for (var shadowMapIndex = 0; shadowMapIndex < RenderProcess.ShadowMapCount; shadowMapIndex++)
                {
                    RenderShadowSceneryItems[shadowMapIndex].Clear();
                    RenderShadowForestItems[shadowMapIndex].Clear();
                    RenderShadowTerrainItems[shadowMapIndex].Clear();
                }
            }
        }

        public void PrepareFrame(Viewer viewer)
        {
            if (RenderSurfaceMaterial == null && (viewer.RouteLightPreview == null || viewer.RouteLightPreview.HasRain))
                RenderSurfaceMaterial = new SpriteBatchMaterial(viewer, BlendState.Opaque);

            if (viewer.Settings.UseMSTSEnv)
            {
                SolarDirection = viewer.World.MSTSSky.mstsskysolarDirection;
                LunarDirection = viewer.World.MSTSSky.mstsskylunarDirection;
            }
            else
            {
                SolarDirection = viewer.World.Sky.SolarDirection;
                LunarDirection = viewer.World.Sky.LunarDirection;
            }

            ClockTime = viewer.Simulator.ClockTime;
            if (viewer.RouteLightPreview == null)
                Appearance = SceneAppearance.ForFrame(viewer.Settings, viewer.Simulator.WeatherType, SolarDirection.Y);
            fogLightRenderer = viewer.MaterialManager.FogLightRenderer;
            float visibility = viewer.Settings.UseMSTSEnv ? viewer.World.MSTSSky.mstsskyfogDistance :
                viewer.Simulator.Weather?.VisibilityM ?? 0f;
            var weather = viewer.Simulator.Weather;
            RainStrength = PrecipitationViewer.LiquidRainStrength(weather);
            float rainFogBlend = 0f;
            FogVisibilityM = viewer.RouteLightPreview != null
                ? FogWeather.WithSchedule(viewer.RouteLightPreview.HasPrecipitation ? visibility : 5000f, ClockTime)
                : viewer.World.WeatherControl.GetSceneFogVisibility(visibility, ClockTime, RainStrength, out rainFogBlend);
            RainAtmosphere = RainStrength * rainFogBlend;
            float daylight = MathHelper.Clamp((SolarDirection.Y + 0.05f) / 0.20f, 0f, 1f);
            fogLightDaylight = MathHelper.SmoothStep(0f, 1f, daylight);
            OvercastFactor = viewer.Settings.UseMSTSEnv ? viewer.World.MSTSSky.mstsskyovercastFactor : weather.CloudCoverFactor;
            OvercastFactor = MathHelper.Lerp(OvercastFactor, 1f, RainStrength);
            // Dense rain clouds cover the sky with an almost-black layer at night.
            // Blend out that visual overcast through twilight while keeping the rain and fog.
            float nightRain = (1f - fogLightDaylight) * MathHelper.SmoothStep(0f, 1f, RainStrength / 0.12f);
            OvercastFactor = MathHelper.Lerp(OvercastFactor, 0f, nightRain);
            materials = viewer.MaterialManager;
            Lightning = FpsInvestigation.Off("lightning") ? default :
                materials.Lightning.Update(viewer.Simulator.GameTime, RainStrength, viewer.Camera);
            FogMedium = FogWeather.Medium(FogVisibilityM, daylight);
            SunAtmosphere = new SolarAtmosphere(ClockTime, SolarDirection.Y, OvercastFactor, FogVisibilityM,
                weather.PrecipitationIntensityPPSPM2);
            if (viewer.RouteLightPreview == null && SunAtmosphere.SunStrength > 0.001f)
                XNASunShaftFoot = viewer.GetSunShaftFoot(SolarDirection);

            if (ShadowMapMaterial == null)
                ShadowMapMaterial = (ShadowMapMaterial)viewer.MaterialManager.Load("ShadowMap");
            if (SceneryShader == null)
                SceneryShader = viewer.MaterialManager.SceneryShader;
        }

        public void SetCamera(Camera camera)
        {
            Camera = camera;
            XNACameraLocation = CameraLocation = Camera.Location;
            XNACameraLocation.Z *= -1;
            XNACameraView = Camera.XnaView;
            XNACameraProjection = Camera.XnaProjection;
            shadowCameraTile = new Point(Camera.TileX, Camera.TileZ);
            waterVisibilityFrustum.Matrix = XNACameraView * XNACameraProjection;
            wetPlatformCaptureEnabled = RainStrength > 0.01f && Game.Settings.GetWetReflectionStrength() > 0 &&
                SceneryShader?.SupportsWetReflection == true;
            platformReflectionProjection = XNACameraProjection;
            if (wetPlatformCaptureEnabled)
            {
                // Re-aiming the camera must not slide the boundary of the captured scene across the wet floor.
                var right = Vector3.Normalize(new Vector3(XNACameraView.M11, 0, XNACameraView.M31));
                var forward = Vector3.Normalize(Vector3.Cross(Vector3.Up, right) - Vector3.Up * 0.54f);
                platformReferenceView = Matrix.CreateLookAt(XNACameraLocation, XNACameraLocation + forward, Vector3.Up);
                const float verticalScale = 0.72f;
                platformReflectionProjection.M11 *= verticalScale / XNACameraProjection.M22;
                platformReflectionProjection.M22 = verticalScale;
                // Use the reflection camera pitch for drawing, but collect objects with extra vertical room for mirrored geometry.
                var cullingProjection = platformReflectionProjection;
                cullingProjection.M22 *= 0.40f;
                platformReflectionFrustum.Matrix = platformReferenceView * cullingProjection;
            }
        }

        internal bool IsWaterVisible(Microsoft.Xna.Framework.BoundingBox bounds) => waterVisibilityFrustum.Intersects(bounds);

        internal void RegisterWater(float height, float distanceSquared)
        {
            if (distanceSquared < waterDistanceSquared ||
                (MathF.Abs(waterDistanceSquared - distanceSquared) < 0.1f && height > waterHeight))
            {
                waterHeight = height;
                waterDistanceSquared = distanceSquared;
            }
        }

        internal void ApplyRouteLights(RouteLightRenderer lights, SceneryShader shader, float sunHeight)
        {
            lights.Apply(shader, XNACameraView * XNACameraProjection, XNACameraLocation, shadowCameraTile, sunHeight,
                routeFogLights, HasFogLightScattering, fogLightDaylight);
        }

        internal void AddSignalFogGlow(Vector3 position, Vector3 direction, float lensRadius, Vector4 color)
        {
            const float range = 900f;
            float night = 1f - fogLightDaylight;
            var toCamera = XNACameraLocation - position;
            float distance = toCamera.Length();
            if (night <= 0f || distance <= 0.01f || distance >= range)
                return;

            // The lens is directional, but its scattered halo spreads beyond the beam.
            float facing = Vector3.Dot(direction, toCamera / distance);
            float front = MathHelper.SmoothStep(0f, 1f, (facing + 0.12f) / 0.82f);
            float distant = MathHelper.SmoothStep(0f, 1f, (distance - 35f) / 440f);
            float farFade = 1f - MathHelper.SmoothStep(0f, 1f, (distance - 650f) / (range - 650f));
            float radius = MathHelper.Lerp(MathF.Max(0.38f, lensRadius * 2.1f), 2.15f, distant) *
                MathHelper.Lerp(0.65f, 1.15f, MathHelper.Clamp(FogMedium.Y, 0f, 1f));
            float strength = night * front * farFade * MathHelper.Lerp(0.43f, 0.25f, distant);
            AddFogLight(FogLight.Halo(position, radius * 2f, color, strength), range);
        }

        internal void AddFogLight(FogLight light, float viewingDistance = 380f)
        {
            if (!HasFogLightScattering || light.Color.LengthSquared() <= 0.000001f)
                return;

            light = light.WithDaylight(fogLightDaylight);
            float halfLength = light.Length * 0.5f;
            var center = light.Position + light.Direction * halfLength;
            float radius = MathF.Max(halfLength + light.StartRadius,
                MathF.Sqrt(halfLength * halfLength + light.EndRadius * light.EndRadius));
            if (Camera.CanSee(new Vector3(center.X, center.Y, -center.Z), radius, viewingDistance))
                fogLights.Add(light);
        }

        static bool LockShadows;
        [CallOnThread("Updater")]
        public void PrepareFrame(ElapsedTime elapsedTime)
        {
            if (UserInput.IsPressed(UserCommand.DebugLockShadows))
                LockShadows = !LockShadows;

            if (Game.Settings.DynamicShadows && (RenderProcess.ShadowMapCount > 0) && !LockShadows)
            {
                var solarDirection = SolarDirection;
                solarDirection.Normalize();
                if (Vector3.Dot(SteppedSolarDirection, solarDirection) < 0.99999)
                    SteppedSolarDirection = solarDirection;

                var cameraDirection = new Vector3(-XNACameraView.M13, -XNACameraView.M23, -XNACameraView.M33);
                cameraDirection.Normalize();

                var shadowMapAlignAxisX = Vector3.Cross(SteppedSolarDirection, Vector3.UnitY);
                var shadowMapAlignAxisY = Vector3.Cross(shadowMapAlignAxisX, SteppedSolarDirection);
                shadowMapAlignAxisX.Normalize();
                shadowMapAlignAxisY.Normalize();
                ShadowMapX = shadowMapAlignAxisX;
                ShadowMapY = shadowMapAlignAxisY;

                var horizontal = new Vector3(XNACameraView.M11, XNACameraView.M21, XNACameraView.M31) / XNACameraProjection.M11;
                var vertical = new Vector3(XNACameraView.M12, XNACameraView.M22, XNACameraView.M32) / XNACameraProjection.M22;
                var horizontalSlope = Math.Abs(Vector3.Dot(horizontal, ShadowMapX)) + Math.Abs(Vector3.Dot(vertical, ShadowMapX));
                var verticalSlope = Math.Abs(Vector3.Dot(horizontal, ShadowMapY)) + Math.Abs(Vector3.Dot(vertical, ShadowMapY));
                var alongX = Vector3.Dot(cameraDirection, ShadowMapX);
                var alongY = Vector3.Dot(cameraDirection, ShadowMapY);
                var originX = Vector3.Dot(XNACameraLocation, ShadowMapX);
                var originY = Vector3.Dot(XNACameraLocation, ShadowMapY);

                for (var shadowMapIndex = 0; shadowMapIndex < RenderProcess.ShadowMapCount; shadowMapIndex++)
                {
                    var viewingDistance = Game.Settings.ViewingDistance;
                    var shadowMapDiameter = RenderProcess.ShadowMapDiameter[shadowMapIndex];
                    var shadowMapLocation = XNACameraLocation + RenderProcess.ShadowMapDistance[shadowMapIndex] * cameraDirection;

                    // Project the visible slice onto the light plane. Leave space for
                    // the filter and for snapping the projection to the shadow texels.
                    var near = shadowMapIndex == 0 ? 0 : 0.86f * RenderProcess.ShadowMapLimit[shadowMapIndex - 1];
                    var far = RenderProcess.ShadowMapLimit[shadowMapIndex];
                    var bounds = new Vector4(
                        originX + Math.Min(near * (alongX - horizontalSlope), far * (alongX - horizontalSlope)),
                        originX + Math.Max(near * (alongX + horizontalSlope), far * (alongX + horizontalSlope)),
                        originY + Math.Min(near * (alongY - verticalSlope), far * (alongY - verticalSlope)),
                        originY + Math.Max(near * (alongY + verticalSlope), far * (alongY + verticalSlope)));
                    ShadowReceiverBounds[shadowMapIndex] = bounds;

                    var width = (float)shadowMapDiameter;
                    var height = width;
                    if (shadowMapIndex == 0 && Game.RenderProcess.UseShadowOwners)
                    {
                        var fittedWidth = Math.Max(8, 2f * MathF.Ceiling((bounds.Y - bounds.X + 1f) / 2f));
                        var fittedHeight = Math.Max(8, 2f * MathF.Ceiling((bounds.W - bounds.Z + 1f) / 2f));
                        if (fittedWidth <= width && fittedHeight <= height)
                        {
                            width = fittedWidth;
                            height = fittedHeight;
                            shadowMapLocation += ShadowMapX * ((bounds.X + bounds.Y) * 0.5f - Vector3.Dot(ShadowMapX, shadowMapLocation));
                            shadowMapLocation += ShadowMapY * ((bounds.Z + bounds.W) * 0.5f - Vector3.Dot(ShadowMapY, shadowMapLocation));
                        }
                    }

                    var shadowMapSize = ShadowMapRenderTarget[shadowMapIndex].Width;
                    var adjustX = (float)Math.IEEERemainder(Vector3.Dot(shadowMapAlignAxisX, shadowMapLocation), width / shadowMapSize);
                    var adjustY = (float)Math.IEEERemainder(Vector3.Dot(shadowMapAlignAxisY, shadowMapLocation), height / shadowMapSize);
                    shadowMapLocation.X -= shadowMapAlignAxisX.X * adjustX;
                    shadowMapLocation.Y -= shadowMapAlignAxisX.Y * adjustX;
                    shadowMapLocation.Z -= shadowMapAlignAxisX.Z * adjustX;
                    shadowMapLocation.X -= shadowMapAlignAxisY.X * adjustY;
                    shadowMapLocation.Y -= shadowMapAlignAxisY.Y * adjustY;
                    shadowMapLocation.Z -= shadowMapAlignAxisY.Z * adjustY;

                    ShadowMapLightView[shadowMapIndex] = Matrix.CreateLookAt(shadowMapLocation + viewingDistance * SteppedSolarDirection, shadowMapLocation, Vector3.Up);
                    ShadowMapLightProj[shadowMapIndex] = Matrix.CreateOrthographic(width, height, 0, viewingDistance + shadowMapDiameter / 2);
                    var textureCenter = Game.RenderProcess.UseShadowOwners ? 0.5f : 0.5f + 0.5f / shadowMapSize;
                    ShadowMapLightViewProjShadowProj[shadowMapIndex] = ShadowMapLightView[shadowMapIndex] * ShadowMapLightProj[shadowMapIndex] * new Matrix(0.5f, 0, 0, 0, 0, -0.5f, 0, 0, 0, 0, 1, 0, textureCenter, textureCenter, 0, 1);
                    ShadowMapCenter[shadowMapIndex] = shadowMapLocation;
                }
            }
        }

        [CallOnThread("Updater")]
        public void AddAutoPrimitive(Vector3 mstsLocation, float objectRadius, float objectViewingDistance, Material material, RenderPrimitive primitive, RenderPrimitiveGroup group, ref Matrix xnaMatrix, ShapeFlags flags, object itemData = null, CabRain.DrawState rain = null, int shadowOwner = 0)
        {
            int untracked = 0;
            AddAutoPrimitive(mstsLocation, objectRadius, objectViewingDistance, material, primitive, group,
                ref xnaMatrix, flags, itemData, rain, shadowOwner, ref untracked, false);
        }

        [CallOnThread("Updater")]
        internal void AddAutoPrimitive(Vector3 mstsLocation, float objectRadius, float objectViewingDistance, Material material,
            RenderPrimitive primitive, RenderPrimitiveGroup group, ref Matrix xnaMatrix, ShapeFlags flags, object itemData,
            CabRain.DrawState rain, int shadowOwner, ref int riverCaster, bool trackRiverCaster = true)
        {
            if (float.IsPositiveInfinity(objectViewingDistance) || (Camera != null && Camera.InRange(mstsLocation, objectRadius, objectViewingDistance)))
            {
                bool inView = Camera != null && Camera.InFov(mstsLocation, objectRadius);
                if (inView)
                {
                    int itemCaster = 0;
                    if (RiverCasterCulling.Enabled && trackRiverCaster && wetPlatformCaptureEnabled &&
                        group == RenderPrimitiveGroup.World && (flags & ShapeFlags.Train) != 0 && itemData == null &&
                        material is SceneryMaterial && primitive.ZBias >= 0 && primitive.ZBias <= 1 &&
                        primitive.GetType() == typeof(ShapePrimitive))
                    {
                        riverCaster = RiverCasters.Add(riverCaster, (ShapePrimitive)primitive, xnaMatrix);
                        itemCaster = riverCaster;
                    }
                    AddPrimitive(material, primitive, group, ref xnaMatrix, flags, itemData, rain, shadowOwner, itemCaster);
                }

                bool platformSurface = (flags & ShapeFlags.PlatformSurface) != 0;
                bool trackSurface = (flags & ShapeFlags.Track) != 0;
                bool extraCaster = !inView &&
                    (flags & ShapeFlags.Interior) == 0 && (material is SceneryMaterial || material is ForestMaterial);
                if (group == RenderPrimitiveGroup.World && rain == null && wetPlatformCaptureEnabled &&
                    (platformSurface || trackSurface || extraCaster))
                {
                    var center = new Vector3(mstsLocation.X, mstsLocation.Y, -mstsLocation.Z);
                    float radius = objectRadius * 2f;
                    float range = PuddleRange + radius;
                    float distanceSquared = Vector3.DistanceSquared(center, XNACameraLocation);
                    // Receiver selection is in world space. Only reflected casters are culled by the capture view.
                    if (distanceSquared <= range * range && (platformSurface || trackSurface ||
                        platformReflectionFrustum.Intersects(new BoundingSphere(center, radius))))
                    {
                        if (platformSurface &&
                            material is SceneryMaterial scenerySurface && scenerySurface.WetSurfaceKind(flags) > 4.5f)
                        {
                            float localFloor = primitive is ShapePrimitive shape ? shape.PlatformFloorHeight : float.NaN;
                            bool hasFloor = float.IsFinite(localFloor);
                            float height = hasFloor ? Vector3.Transform(new Vector3(0, localFloor, 0), xnaMatrix).Y :
                                xnaMatrix.Translation.Y;
                            // Prefer the measured top surface to the origin of a nearby platform prop.
                            distanceSquared += hasFloor ? 0f : 36f;
                            if (height < XNACameraLocation.Y - 0.10f && distanceSquared < platformReflectionDistanceSquared)
                            {
                                platformReflectionDistanceSquared = distanceSquared;
                                platformReflectionHeight = height;
                            }
                        }
                        else if (trackSurface)
                        {
                            // Track origins follow the grade and provide a local plane between stations.
                            float height = xnaMatrix.Translation.Y;
                            if (height < XNACameraLocation.Y - 0.10f && distanceSquared < trackReflectionDistanceSquared)
                            {
                                trackReflectionDistanceSquared = distanceSquared;
                                trackReflectionHeight = height;
                            }
                        }
                        else if (!platformSurface && extraCaster)
                        {
                            if (!platformReflectionExtras.TryGetValue(material, out var items))
                                platformReflectionExtras.Add(material, items = new RenderItemCollection());
                            int itemCaster = 0;
                            if (RiverCasterCulling.Enabled && trackRiverCaster && (flags & ShapeFlags.Train) != 0 &&
                                itemData == null && material is SceneryMaterial && primitive.ZBias >= 0 &&
                                primitive.ZBias <= 1 && primitive.GetType() == typeof(ShapePrimitive))
                            {
                                riverCaster = RiverCasters.Add(riverCaster, (ShapePrimitive)primitive, xnaMatrix);
                                itemCaster = riverCaster;
                            }
                            items.Add(new RenderItem(material, primitive, ref xnaMatrix, flags, itemData)
                                { ShadowOwner = shadowOwner, RiverCaster = itemCaster });
                        }
                    }
                }
            }

            if (Game.Settings.DynamicShadows && group == RenderPrimitiveGroup.World &&
                (material is ForestMaterial || material is SceneryMaterial scenery && scenery.CastsShadow ||
                 material is TerrainMaterial && (flags & ShapeFlags.ShadowCaster) != 0))
            {
                var cascadeCount = ShadowCasterCascadeCount(flags);
                for (var shadowMapIndex = 0; shadowMapIndex < cascadeCount; shadowMapIndex++)
                    if (IsInShadowMap(shadowMapIndex, mstsLocation, objectRadius, objectViewingDistance))
                        AddShadowPrimitive(shadowMapIndex, material, primitive, ref xnaMatrix, flags, shadowOwner);
            }
        }

        internal bool CanReflectWetPlatform(Vector3 mstsLocation, float radius, ShapeFlags flags)
        {
            if (!wetPlatformCaptureEnabled || (flags & ShapeFlags.Interior) != 0)
                return false;
            radius *= 2f;
            var center = new Vector3(mstsLocation.X, mstsLocation.Y, -mstsLocation.Z);
            float range = PuddleRange + radius;
            return Vector3.DistanceSquared(center, XNACameraLocation) <= range * range &&
                ((flags & (ShapeFlags.PlatformSurface | ShapeFlags.Track)) != 0 ||
                    platformReflectionFrustum.Intersects(new BoundingSphere(center, radius)));
        }

        int ShadowCasterCascadeCount(ShapeFlags flags)
        {
            // Full scenery coverage is most visible in the two close cascades.
            // Route-authored casters and the all-shapes option also cover distant terrain.
            return (flags & ShapeFlags.ShadowCaster) != 0 || Game.Settings.ShadowAllShapes ?
                RenderProcess.ShadowMapCount : Math.Min(2, RenderProcess.ShadowMapCount);
        }

        internal bool CanCastShadow(Vector3 location, float radius, ShapeFlags flags = ShapeFlags.None)
        {
            if (!Game.Settings.DynamicShadows)
                return false;
            var cascadeCount = ShadowCasterCascadeCount(flags);
            for (var i = 0; i < cascadeCount; i++)
                if (IsInShadowMap(i, location, radius, float.MaxValue))
                    return true;
            return false;
        }

        [CallOnThread("Updater")]
        public void AddPrimitive(Material material, RenderPrimitive primitive, RenderPrimitiveGroup group, ref Matrix xnaMatrix)
        {
            AddPrimitive(material, primitive, group, ref xnaMatrix, ShapeFlags.None, null);
        }

        static readonly bool[] PrimitiveBlendedScenery = new bool[] { true, false };
        static readonly bool[] PrimitiveBlended = new bool[] { true };
        static readonly bool[] PrimitiveNotBlended = new bool[] { false };

        [CallOnThread("Updater")]
        public void AddPrimitive(Material material, RenderPrimitive primitive, RenderPrimitiveGroup group, ref Matrix xnaMatrix, ShapeFlags flags)
        {
            AddPrimitive(material, primitive, group, ref xnaMatrix, flags, null);
        }

        [CallOnThread("Updater")]
        public void AddPrimitive(Material material, RenderPrimitive primitive, RenderPrimitiveGroup group, ref Matrix xnaMatrix, ShapeFlags flags, object itemData, CabRain.DrawState rain = null, int shadowOwner = 0, int riverCaster = 0)
        {
            var getBlending = material.GetBlending();
            var blending = getBlending && material is SceneryMaterial ? PrimitiveBlendedScenery : getBlending ? PrimitiveBlended : PrimitiveNotBlended;

            RenderItemCollection items;
            foreach (var blended in blending)
            {
                var sortingMaterial = blended ? DummyBlendedMaterial : material;
                var sequence = RenderItems[(int)GetRenderSequence(group, blended)];

                if (!sequence.TryGetValue(sortingMaterial, out items))
                {
                    items = new RenderItemCollection();
                    sequence.Add(sortingMaterial, items);
                }
                items.Add(new RenderItem(material, primitive, ref xnaMatrix, flags, itemData) { RainDraw = rain, ShadowOwner = shadowOwner, RiverCaster = blended ? 0 : riverCaster });
            }
            if (((flags & ShapeFlags.AutoZBias) != 0) && (primitive.ZBias == 0))
                primitive.ZBias = 1;
        }

        [CallOnThread("Updater")]
        void AddShadowPrimitive(int shadowMapIndex, Material material, RenderPrimitive primitive, ref Matrix xnaMatrix, ShapeFlags flags, int shadowOwner)
        {
            var item = new RenderItem(material, primitive, ref xnaMatrix, flags) { ShadowOwner = shadowOwner };
            if (material is SceneryMaterial)
                RenderShadowSceneryItems[shadowMapIndex].Add(item);
            else if (material is ForestMaterial)
                RenderShadowForestItems[shadowMapIndex].Add(item);
            else if (material is TerrainMaterial)
                RenderShadowTerrainItems[shadowMapIndex].Add(item);
            else
                Debug.Fail("Only scenery, forest and terrain materials allowed in shadow map.");
        }

        [CallOnThread("Updater")]
        public void Sort()
        {
            var renderItemComparer = new RenderItem.Comparer(CameraLocation);
            foreach (var sequence in RenderItems)
            {
                foreach (var sequenceMaterial in sequence)
                {
                    if (sequenceMaterial.Value.Count == 0)
                        continue;
                    if (sequenceMaterial.Key != DummyBlendedMaterial)
                        continue;
                    sequenceMaterial.Value.Sort(renderItemComparer);
                }
            }
        }

        bool IsInShadowMap(int shadowMapIndex, Vector3 mstsLocation, float objectRadius, float objectViewingDistance)
        {
            if (ShadowMapRenderTarget == null)
                return false;

            mstsLocation.Z *= -1;
            var bounds = ShadowReceiverBounds[shadowMapIndex];
            var margin = objectRadius + 1f;
            var projectedX = Vector3.Dot(mstsLocation, ShadowMapX);
            if (projectedX < bounds.X - margin || projectedX > bounds.Y + margin)
                return false;
            var projectedY = Vector3.Dot(mstsLocation, ShadowMapY);
            if (projectedY < bounds.Z - margin || projectedY > bounds.W + margin)
                return false;

            mstsLocation.X -= ShadowMapCenter[shadowMapIndex].X;
            mstsLocation.Y -= ShadowMapCenter[shadowMapIndex].Y;
            mstsLocation.Z -= ShadowMapCenter[shadowMapIndex].Z;
            objectRadius += RenderProcess.ShadowMapDiameter[shadowMapIndex] / 2;

            var length = mstsLocation.LengthSquared();
            if (length <= objectRadius * objectRadius)
                return true;

            var dotZ = Vector3.Dot(mstsLocation, SteppedSolarDirection);
            if (dotZ < 0)
                return false;

            return true;
        }

        static RenderPrimitiveSequence GetRenderSequence(RenderPrimitiveGroup group, bool blended)
        {
            if (blended)
                return RenderPrimitive.SequenceForBlended[(int)group];
            return RenderPrimitive.SequenceForOpaque[(int)group];
        }

        [CallOnThread("Render")]
        public void Draw(GraphicsDevice graphicsDevice)
        {
            var gpu = Game.RenderProcess.GpuProfile;
            gpu?.Begin(ClockTime, Game.Settings.DynamicShadows);
            PerformanceTimes = default;
            PassMetrics = default;
            if (RenderSurface.Width != graphicsDevice.PresentationParameters.BackBufferWidth || RenderSurface.Height != graphicsDevice.PresentationParameters.BackBufferHeight)
                ScreenChanged();

#if DEBUG_RENDER_STATE
            DebugRenderState(graphicsDevice, "RenderFrame.Draw");
#endif
            var logging = UserInput.IsPressed(UserCommand.DebugLogRenderFrame);
            if (logging)
            {
                Console.WriteLine();
                Console.WriteLine();
                Console.WriteLine("Draw {");
            }

            if (Game.Settings.DynamicShadows && (RenderProcess.ShadowMapCount > 0) && ShadowMapMaterial != null)
            {
                var started = Stopwatch.GetTimestamp();
                var before = graphicsDevice.Metrics;
                gpu?.Mark(GpuPassRecorder.Pass.Shadow);
                DrawShadows(graphicsDevice, logging);
                gpu?.Mark(GpuPassRecorder.Pass.Shadow, true);
                PerformanceTimes.Shadows = Stopwatch.GetTimestamp() - started;
                PassMetrics.Shadows = FpsDrawMetrics.Between(before, graphicsDevice.Metrics);
            }

            DrawSimple(graphicsDevice, logging);
            gpu?.End();
            if (Camera != null && Program.Viewer?.RouteLightPreview is RouteLightPreview preview)
                preview.Draw(this, graphicsDevice, graphicsDevice.Viewport,
                    XNACameraView, XNACameraProjection, XNACameraLocation, shadowCameraTile);

            for (var i = 0; i < (int)RenderPrimitiveSequence.Sentinel; i++)
                Game.RenderProcess.PrimitiveCount[i] = RenderItems[i].Values.Sum(l => l.Count);

            if (logging)
            {
                Console.WriteLine("}");
                Console.WriteLine();
            }
        }

        void DrawShadows(GraphicsDevice graphicsDevice, bool logging)
        {
            if (logging) Console.WriteLine("  DrawShadows {");
            shadowFrameNumber++;
            var direction = new Vector3(-XNACameraView.M13, -XNACameraView.M23, -XNACameraView.M33);
            var projectionScale = new Vector2(XNACameraProjection.M11, XNACameraProjection.M22);
            for (var i = 0; i < RenderProcess.ShadowMapCount; i++)
            {
                ref var snapshot = ref renderedCascades[i];
                var limit = RenderProcess.ShadowMapLimit[i];
                var movementLimit = RenderProcess.ShadowMapDiameter[i] * 0.03f;
                var slot = shadowFrameNumber % 4;
                var scheduled = i switch
                {
                    1 => slot == 0,
                    2 => slot == 1,
                    3 => slot == 3,
                    _ => true,
                };
                // Nearby train and wire shadows update every frame. Reuse the more
                // distant maps briefly, paired with the exact matrices used to draw them.
                if (!Game.RenderProcess.UseShadowOwners || scheduled || snapshot.Frame == 0 ||
                    snapshot.Tile != shadowCameraTile || snapshot.Limit != limit ||
                    Vector3.DistanceSquared(snapshot.Camera, XNACameraLocation) > movementLimit * movementLimit ||
                    Vector3.Dot(snapshot.Direction, direction) < 0.9986f ||
                    Vector3.Dot(snapshot.Sun, SolarDirection) < 0.9999f ||
                    Vector2.DistanceSquared(snapshot.ProjectionScale, projectionScale) > 0.0001f)
                {
                    DrawShadows(graphicsDevice, logging, i);
                    snapshot = new ShadowCascadeSnapshot
                    {
                        Frame = shadowFrameNumber, Tile = shadowCameraTile, Camera = XNACameraLocation,
                        Direction = direction, Sun = SolarDirection, ProjectionScale = projectionScale,
                        Limit = limit, Projection = ShadowMapLightViewProjShadowProj[i],
                    };
                }
                sampledShadowProjections[i] = snapshot.Projection;
                Game.RenderProcess.ShadowPrimitiveCount[i] =
                    RenderShadowSceneryItems[i].Count + RenderShadowForestItems[i].Count + RenderShadowTerrainItems[i].Count;
            }
            if (logging) Console.WriteLine("  }");
        }

        void DrawShadows(GraphicsDevice graphicsDevice, bool logging, int shadowMapIndex)
        {
            if (logging) Console.WriteLine("    {0} {{", shadowMapIndex);

            graphicsDevice.SetRenderTarget(ShadowMapRenderTarget[shadowMapIndex]);
            graphicsDevice.DepthStencilState = DepthStencilState.Default;
            graphicsDevice.BlendState = BlendState.Opaque;
            graphicsDevice.Clear(ClearOptions.DepthBuffer | ClearOptions.Target, Color.White, 1, 0);
            var lightProjection = ShadowMapLightProj[shadowMapIndex];
            var mapExtent = 2f / Math.Min(lightProjection.M11, lightProjection.M22);
            ShadowMapMaterial.ConfigureCasters(Game.RenderProcess.UseShadowOwners, mapExtent,
                ShadowMapRenderTarget[shadowMapIndex].Width);

            ShadowMapMaterial.SetState(graphicsDevice, ShadowMapMaterial.Mode.Normal);
            if (logging) Console.WriteLine("      {0,-5} * SceneryMaterial (normal)", RenderShadowSceneryItems[shadowMapIndex].Count);
            ShadowMapMaterial.Render(graphicsDevice, RenderShadowSceneryItems[shadowMapIndex], ref ShadowMapLightView[shadowMapIndex], ref ShadowMapLightProj[shadowMapIndex]);

            ShadowMapMaterial.SetState(graphicsDevice, ShadowMapMaterial.Mode.Forest);
            if (logging) Console.WriteLine("      {0,-5} * ForestMaterial (forest)", RenderShadowForestItems[shadowMapIndex].Count);
            ShadowMapMaterial.Render(graphicsDevice, RenderShadowForestItems[shadowMapIndex], ref ShadowMapLightView[shadowMapIndex], ref ShadowMapLightProj[shadowMapIndex]);

            ShadowMapMaterial.SetState(graphicsDevice, ShadowMapMaterial.Mode.Normal);
            if (logging) Console.WriteLine("      {0,-5} * TerrainMaterial (normal)", RenderShadowTerrainItems[shadowMapIndex].Count);
            graphicsDevice.Indices = TerrainPrimitive.SharedPatchIndexBuffer;
            ShadowMapMaterial.Render(graphicsDevice, RenderShadowTerrainItems[shadowMapIndex], ref ShadowMapLightView[shadowMapIndex], ref ShadowMapLightProj[shadowMapIndex]);

            ShadowMapMaterial.SetState(graphicsDevice, ShadowMapMaterial.Mode.Blocker);
            if (logging) Console.WriteLine("      {0,-5} * TerrainMaterial (blocker)", RenderShadowTerrainItems[shadowMapIndex].Count);
            ShadowMapMaterial.Render(graphicsDevice, RenderShadowTerrainItems[shadowMapIndex], ref ShadowMapLightView[shadowMapIndex], ref ShadowMapLightProj[shadowMapIndex]);

            ShadowMapMaterial.ResetState(graphicsDevice);
#if DEBUG_RENDER_STATE
            DebugRenderState(graphicsDevice, ShadowMapMaterial.ToString());
#endif
            graphicsDevice.SetRenderTarget(null);

            if (Game.Settings.ShadowMapBlur && !Game.RenderProcess.UseShadowOwners)
            {
                ShadowMap[shadowMapIndex] = ShadowMapMaterial.ApplyBlur(graphicsDevice, ShadowMap[shadowMapIndex], ShadowMapRenderTarget[shadowMapIndex]);
#if DEBUG_RENDER_STATE
                DebugRenderState(graphicsDevice, ShadowMapMaterial.ToString() + " ApplyBlur()");
#endif
            }
            else
                ShadowMap[shadowMapIndex] = ShadowMapRenderTarget[shadowMapIndex];

            if (logging) Console.WriteLine("    }");
        }

        internal bool TryPickRouteSurface(GraphicsDevice device, Viewport viewport, Point mouse, out Vector3 hit)
        {
            hit = Vector3.Zero;
            if (ShadowMapMaterial == null || !viewport.Bounds.Contains(mouse)) return false;

            // Magnify the clicked pixel into a one-pixel target while preserving clip-space depth.
            float x = (mouse.X + 0.5f - viewport.X) * 2 / viewport.Width - 1;
            float y = 1 - (mouse.Y + 0.5f - viewport.Y) * 2 / viewport.Height;
            var crop = Matrix.CreateScale(viewport.Width, viewport.Height, 1);
            crop.M41 = -x * viewport.Width;
            crop.M42 = -y * viewport.Height;
            var projection = XNACameraProjection * crop;
            var view = XNACameraView;
            var previousTargets = device.GetRenderTargets();
            var previousBlend = device.BlendState;
            var previousDepth = device.DepthStencilState;
            var previousRasterizer = device.RasterizerState;
            using var target = new RenderTarget2D(device, 1, 1, false, SurfaceFormat.Single, DepthFormat.Depth24);
            try
            {
                device.SetRenderTarget(target);
                device.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Color.Black, 1, 0);
                device.BlendState = BlendState.Opaque;
                device.DepthStencilState = DepthStencilState.Default;
                ShadowMapMaterial.ConfigureCasters(false, 0, 1);
                ShadowMapMaterial.SetState(device, ShadowMapMaterial.Mode.RoutePick);
                foreach (var pair in RenderItems[(int)RenderPrimitiveSequence.WorldOpaque])
                {
                    if (pair.Key is TerrainMaterial && pair.Key is not TerrainSharedDistantMountain ||
                        pair.Key is SceneryMaterial)
                        ShadowMapMaterial.Render(device, pair.Value, ref view, ref projection);
                }
            }
            finally
            {
                device.SetRenderTargets(previousTargets);
                device.Viewport = viewport;
                device.BlendState = previousBlend;
                device.DepthStencilState = previousDepth;
                device.RasterizerState = previousRasterizer;
            }

            var pixel = new float[1];
            target.GetData(pixel);
            float clipZ = pixel[0];
            if (!(clipZ > 0)) return false;
            float viewZ = (clipZ - XNACameraProjection.M43) / XNACameraProjection.M33;
            float clipW = viewZ * XNACameraProjection.M34 + XNACameraProjection.M44;
            if (!(clipW > 0) || clipZ > clipW) return false;
            hit = viewport.Unproject(new Vector3(mouse.X + 0.5f, mouse.Y + 0.5f, clipZ / clipW),
                XNACameraProjection, XNACameraView, Matrix.Identity);
            return float.IsFinite(hit.X) && float.IsFinite(hit.Y) && float.IsFinite(hit.Z);
        }

        static Matrix CreateObliqueProjection(Matrix projection, Vector4 clipPlane)
        {
            Vector4 q;
            float sgnX = clipPlane.X >= 0 ? 1.0f : -1.0f;
            float sgnY = clipPlane.Y >= 0 ? 1.0f : -1.0f;
            q.X = (sgnX + projection.M31) / projection.M11;
            q.Y = (sgnY + projection.M32) / projection.M22;
            q.Z = -1.0f;
            q.W = (1.0f + projection.M33) / projection.M43;

            var dot = clipPlane.X * q.X + clipPlane.Y * q.Y + clipPlane.Z * q.Z + clipPlane.W * q.W;
            if (dot <= 0.0001f)
                return projection;

            var c = clipPlane * (1.0f / dot);

            var result = projection;
            result.M13 = c.X;
            result.M23 = c.Y;
            result.M33 = c.Z;
            result.M43 = c.W;

            return result;
        }

        Matrix ReflectedWaterView(float surfaceHeight, Matrix view)
        {
            var reflection = Matrix.Identity;
            reflection.M22 = -1f;
            reflection.M42 = 2f * surfaceHeight;
            return reflection * view;
        }

        void UpdateWaterReflection(GraphicsDevice graphicsDevice, float surfaceHeight, WaterReflectionCapture capture, bool groundOnly)
        {
            var now = Stopwatch.GetTimestamp();
            var forward = new Vector3(-XNACameraView.M13, -XNACameraView.M23, -XNACameraView.M33);
            var presentation = graphicsDevice.PresentationParameters;
            int width = Math.Max(256, presentation.BackBufferWidth / 2);
            int height = Math.Max(256, presentation.BackBufferHeight / 2);
            // Refresh wet platforms every frame so moving trains and the reflection use the same pose.
            // Limit pixel cost without changing the river target or its refresh policy.
            int wetTargetCap = FpsInvestigation.WetTargetCap;
            if (groundOnly && width > wetTargetCap)
            {
                height = Math.Max(128, height * wetTargetCap / width);
                width = wetTargetCap;
            }
            var target = capture.Target;
            bool sizeMatches = target != null && !target.IsDisposed && target.Width == width && target.Height == height;
            if (!groundOnly && sizeMatches && capture.Tile == shadowCameraTile && capture.CameraProjection == XNACameraProjection &&
                MathF.Abs(capture.Height - surfaceHeight) <= 0.5f &&
                Vector3.DistanceSquared(capture.Eye, XNACameraLocation) <= 36f &&
                Vector3.Dot(capture.Forward, forward) >= 0.9986f &&
                (now - capture.Time) < Stopwatch.Frequency * ReflectionRefreshSeconds)
                return;

            if (groundOnly && materials.WetProbe is WetReuseProbe probe)
            {
                long checkStart = Stopwatch.GetTimestamp();
                float predictedHeight = probe.ResolveHeight(surfaceHeight, shadowCameraTile, XNACameraLocation, probe.Eye, sizeMatches);
                probe.Start(graphicsDevice);
                foreach (var pair in RenderItems[(int)RenderPrimitiveSequence.WorldOpaque])
                {
                    if (pair.Key is SkyMaterial || pair.Key is MSTSSkyMaterial || pair.Key is WaterMaterial ||
                        Game.Settings.DistantMountains && pair.Key is TerrainSharedDistantMountain)
                        continue;
                    foreach (var item in pair.Value)
                    {
                        if ((item.Flags & ShapeFlags.PlatformSurface) != 0) continue;
                        float range = item.Material is TerrainMaterial || item.Material is ForestMaterial
                            ? PuddleRange + 256f : PuddleRange;
                        var offset = item.XNAMatrix.Translation - XNACameraLocation;
                        if (offset.X * offset.X + offset.Z * offset.Z <= range * range)
                            probe.Add(item);
                    }
                }
                foreach (var items in platformReflectionExtras.Values)
                    foreach (var item in items)
                        probe.Add(item);
                probe.Evaluate(checkStart, target, sizeMatches, shadowCameraTile,
                    ReflectedWaterView(predictedHeight, platformReferenceView), platformReflectionProjection,
                    XNACameraLocation, predictedHeight, width, height, SolarDirection, FogMedium, RainStrength,
                    OvercastFactor, materials.SceneFogColor, Lightning.Brightness, ClockTime);
            }

            var previousTargets = graphicsDevice.GetRenderTargets();
            var previousViewport = graphicsDevice.Viewport;
            var previousBlend = graphicsDevice.BlendState;
            var previousDepth = graphicsDevice.DepthStencilState;
            var previousRasterizer = graphicsDevice.RasterizerState;
            var previousIndices = graphicsDevice.Indices;
            // Each frame owns its reflection target, which can still be bound as a texture from its last draw.
            for (int slot = 0; slot < 16; slot++)
                if (target != null && ReferenceEquals(graphicsDevice.Textures[slot], target))
                    graphicsDevice.Textures[slot] = null;

            if (!sizeMatches)
            {
                target?.Dispose();
                capture.Target = target = new RenderTarget2D(graphicsDevice, width, height, false, SurfaceFormat.Color,
                    DepthFormat.Depth24, 0, RenderTargetUsage.PreserveContents);
            }

            // Small discrepancies between neighbouring meshes belong to the same platform plane.
            if (groundOnly && sizeMatches && capture.Tile == shadowCameraTile && capture.Height < XNACameraLocation.Y - 0.15f)
            {
                float difference = surfaceHeight - capture.Height;
                // Keep adjacent platform pieces on one plane and blend when moving to another elevation.
                if (MathF.Abs(difference) < 0.22f)
                    surfaceHeight = capture.Height;
                else if (Vector3.DistanceSquared(capture.Eye, XNACameraLocation) < 625f)
                    surfaceHeight = capture.Height + Math.Clamp(difference * 0.20f, -0.16f, 0.16f);
            }

            var reflectedView = ReflectedWaterView(surfaceHeight, groundOnly ? platformReferenceView : XNACameraView);
            // The platform's buried faces can cover the lower part of the capture.
            float clipHeight = groundOnly ? surfaceHeight + 0.025f : surfaceHeight - 0.5f;
            var clipPoint = Vector3.Transform(new Vector3(0, clipHeight, 0), reflectedView);
            var clipNormal = Vector3.Normalize(Vector3.TransformNormal(Vector3.Up, reflectedView));
            var captureProjection = groundOnly ? platformReflectionProjection : XNACameraProjection;
            var reflectedProjection = CreateObliqueProjection(captureProjection, new Vector4(clipNormal, -Vector3.Dot(clipNormal, clipPoint)));
            var skyProjection = Camera.XNASkyProjection;
            if (groundOnly)
            {
                if (RiverCasterCulling.Profile)
                {
                    RiverCasters.Classify(reflectedView * reflectedProjection, RiverCasters.Count);
                    WetRejectedDraws = WetRejectedPrimitives = WetTestedDraws = WetTestedPrimitives = WetExtraRejectedDraws = 0;
                }
                skyProjection.M11 = captureProjection.M11;
                skyProjection.M22 = captureProjection.M22;
            }

            try
            {
                graphicsDevice.SetRenderTarget(target);
                graphicsDevice.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, materials.SceneFogColor, 1f, 0);
                materials.RenderingWaterReflection = true;

                foreach (var pair in RenderItems[(int)RenderPrimitiveSequence.Sky])
                {
                    if (pair.Value.Count == 0) continue;
                    pair.Key.SetState(graphicsDevice, null);
                    graphicsDevice.RasterizerState = RasterizerState.CullClockwise;
                    pair.Key.Render(graphicsDevice, pair.Value, ref reflectedView, ref skyProjection);
                    pair.Key.ResetState(graphicsDevice);
                }

                foreach (var pair in RenderItems[(int)RenderPrimitiveSequence.WorldOpaque])
                {
                    if (pair.Value.Count == 0 || pair.Key is SkyMaterial || pair.Key is MSTSSkyMaterial ||
                        pair.Key is WaterMaterial || Game.Settings.DistantMountains && pair.Key is TerrainSharedDistantMountain)
                        continue;
                    var items = pair.Value;
                    if (groundOnly)
                    {
                        reflectionItems.Clear();
                        foreach (var item in pair.Value)
                        {
                            if ((item.Flags & ShapeFlags.PlatformSurface) != 0)
                                continue;
                            // Terrain and forest batches may extend past their origins.
                            float range = item.Material is TerrainMaterial || item.Material is ForestMaterial
                                ? PuddleRange + 256f : PuddleRange;
                            var offset = item.XNAMatrix.Translation - XNACameraLocation;
                            if (offset.X * offset.X + offset.Z * offset.Z <= range * range)
                            {
                                if (RiverCasterCulling.Profile) CountWetCaster(item, false);
                                reflectionItems.Add(item);
                            }
                        }
                        if (reflectionItems.Count == 0) continue;
                        items = reflectionItems;
                    }
                    pair.Key.SetState(graphicsDevice, null);
                    graphicsDevice.RasterizerState = pair.Key is ForestMaterial || pair.Key is TerrainSharedDistantMountain
                        ? RasterizerState.CullNone : RasterizerState.CullClockwise;
                    pair.Key.Render(graphicsDevice, items, ref reflectedView, ref reflectedProjection);
                    pair.Key.ResetState(graphicsDevice);
                }

                if (groundOnly)
                {
                    foreach (var pair in platformReflectionExtras)
                    {
                        if (pair.Value.Count == 0) continue;
                        if (RiverCasterCulling.Profile)
                            foreach (var item in pair.Value)
                                CountWetCaster(item, true);
                        pair.Key.SetState(graphicsDevice, null);
                        graphicsDevice.RasterizerState = pair.Key is ForestMaterial
                            ? RasterizerState.CullNone : RasterizerState.CullClockwise;
                        pair.Key.Render(graphicsDevice, pair.Value, ref reflectedView, ref reflectedProjection);
                        pair.Key.ResetState(graphicsDevice);
                    }
                }
            }
            finally
            {
                materials.RenderingWaterReflection = false;
                graphicsDevice.SetRenderTargets(previousTargets);
                graphicsDevice.Viewport = previousViewport;
                graphicsDevice.BlendState = previousBlend;
                graphicsDevice.DepthStencilState = previousDepth;
                graphicsDevice.RasterizerState = previousRasterizer;
                graphicsDevice.Indices = previousIndices;
            }
            if (!groundOnly) FpsInvestigation.RiverUpdates++;
            capture.Time = now;
            capture.Height = surfaceHeight;
            capture.Tile = shadowCameraTile;
            capture.Eye = XNACameraLocation;
            capture.Forward = forward;
            capture.CameraProjection = XNACameraProjection;
            capture.ViewProjection = XNACameraView * XNACameraProjection;
            capture.ReflectedViewProjection = reflectedView * captureProjection;
        }

        void DrawSimple(GraphicsDevice graphicsDevice, bool logging)
        {
            materials?.WetProbe?.BeginFrame();
            if (materials?.WaterShader is WaterShader waterShader)
            {
                SceneryShader.SetWetReflection(null, Matrix.Identity, 0f);
                SceneryShader.SetWetEffects(Game.Settings.PlatformPuddles, Game.Settings.GetWetReflectionStrength());
                SceneryShader.SetRouteWetSurfaces(materials.RouteAppearance);
                bool riverVisible = FpsPassTest.RiverEnabled && Camera != null && float.IsFinite(waterDistanceSquared) && CameraLocation.Y >= waterHeight;
                var river = materials.RiverReflection;
                if (riverVisible)
                {
                    var started = Stopwatch.GetTimestamp();
                    var before = graphicsDevice.Metrics;
                    Game.RenderProcess.GpuProfile?.Mark(GpuPassRecorder.Pass.River);
                    UpdateWaterReflection(graphicsDevice, waterHeight, river, groundOnly: false);
                    Game.RenderProcess.GpuProfile?.Mark(GpuPassRecorder.Pass.River, true);
                    PerformanceTimes.River = Stopwatch.GetTimestamp() - started;
                    PassMetrics.River = FpsDrawMetrics.Between(before, graphicsDevice.Metrics);
                }
                waterShader.SetReflection(riverVisible ? river.Target : null, river.ViewProjection);

                if (FpsPassTest.PuddlesEnabled && wetPlatformCaptureEnabled && (float.IsFinite(platformReflectionDistanceSquared) ||
                    float.IsFinite(trackReflectionDistanceSquared)))
                {
                    var wetScene = materials.PuddleReflection;
                    float height = float.IsFinite(platformReflectionDistanceSquared) ? platformReflectionHeight : trackReflectionHeight;
                    var started = Stopwatch.GetTimestamp();
                    var before = graphicsDevice.Metrics;
                    Game.RenderProcess.GpuProfile?.Mark(GpuPassRecorder.Pass.Puddle);
                    UpdateWaterReflection(graphicsDevice, height, wetScene, groundOnly: true);
                    Game.RenderProcess.GpuProfile?.Mark(GpuPassRecorder.Pass.Puddle, true);
                    PerformanceTimes.Puddles = Stopwatch.GetTimestamp() - started;
                    PassMetrics.Puddles = FpsDrawMetrics.Between(before, graphicsDevice.Metrics);
                    FpsInvestigation.RecordWetTarget(wetScene.Target.Width, wetScene.Target.Height);
                    SceneryShader.SetWetReflection(wetScene.Target, wetScene.ReflectedViewProjection, wetScene.Height);
                }
            }

            bool usePostProcessing = RenderSurfaceMaterial != null;
            if (usePostProcessing)
                PostProcessor ??= new PostProcessor(graphicsDevice);
            if (usePostProcessing)
            {
                PostProcessor.Prepare(RenderSurface, SolarDirection, XNACameraView, XNACameraProjection, SunAtmosphere,
                    FogMedium, Game.Settings.SceneEdgeAntialiasing);
                bool sunShadowsAvailable = Game.Settings.DynamicShadows && RenderProcess.ShadowMapCount > 0 && ShadowMapMaterial != null;
                PostProcessor.SetSunOcclusion(XNACameraLocation, XNASunShaftFoot, XNACameraView, sunShadowsAvailable ? ShadowMap : null,
                    sampledShadowProjections, RenderProcess.ShadowMapLimit);
            }
            if (usePostProcessing)
                graphicsDevice.SetRenderTarget(RenderSurface);

            Game.RenderProcess.GpuProfile?.Mark(GpuPassRecorder.Pass.Scene);
            var sceneStarted = Stopwatch.GetTimestamp();
            var sceneMetrics = graphicsDevice.Metrics;
            if (Game.Settings.DistantMountains)
            {
                if (logging) Console.WriteLine("  DrawSimple (Distant Mountains) {");
                graphicsDevice.Clear(ClearOptions.Target | ClearOptions.DepthBuffer | ClearOptions.Stencil, Color.Transparent, 1, 0);
                DrawSequencesDistantMountains(graphicsDevice, logging);
                if (usePostProcessing) PostProcessor.MarkDistantOccluders(RenderSurface);
                if (logging) Console.WriteLine("  }");
                if (logging) Console.WriteLine("  DrawSimple {");
                graphicsDevice.Clear(ClearOptions.DepthBuffer, Color.Transparent, 1, 0);
                DrawSequences(graphicsDevice, logging, usePostProcessing);
                if (logging) Console.WriteLine("  }");
            }
            else
            {
                if (logging) Console.WriteLine("  DrawSimple {");
                graphicsDevice.Clear(ClearOptions.Target | ClearOptions.DepthBuffer | ClearOptions.Stencil, Color.Transparent, 1, 0);
                DrawSequences(graphicsDevice, logging, usePostProcessing);
                if (logging) Console.WriteLine("  }");
            }

            PerformanceTimes.Scene = Stopwatch.GetTimestamp() - sceneStarted;
            Game.RenderProcess.GpuProfile?.Mark(GpuPassRecorder.Pass.Scene, true);
            PassMetrics.Scene = FpsDrawMetrics.Between(sceneMetrics, graphicsDevice.Metrics);
            if (usePostProcessing)
            {
                var started = Stopwatch.GetTimestamp();
                PostProcessor.WriteSceneMask(RenderSurface, XNACameraProjection);
                graphicsDevice.SetRenderTarget(null);
                graphicsDevice.Clear(ClearOptions.Target | ClearOptions.DepthBuffer | ClearOptions.Stencil, Color.Transparent, 1, 0);

                if (PostProcessor.IsReady)
                {
                    Game.RenderProcess.GpuProfile?.Mark(GpuPassRecorder.Pass.OtherPost);
                    PostProcessor.Draw(RenderSurface, Appearance.Grade);
                    Game.RenderProcess.GpuProfile?.Mark(GpuPassRecorder.Pass.OtherPost, true);
                }
                else
                {
                    RenderSurfaceMaterial.SetState(graphicsDevice, null);
                    RenderSurfaceMaterial.SpriteBatch.Draw(RenderSurface, Vector2.Zero, Color.White);
                    RenderSurfaceMaterial.ResetState(graphicsDevice);
                }
                PerformanceTimes.PostProcess = Stopwatch.GetTimestamp() - started;

                // Scene post-processing is complete. Draw screen-space labels and cab/HUD text at native resolution.
                DrawSequenceItems(graphicsDevice, logging, (int)RenderPrimitiveSequence.Labels);
                DrawSequenceItems(graphicsDevice, logging, (int)RenderPrimitiveSequence.CabOpaque);
                DrawSequenceItems(graphicsDevice, logging, (int)RenderPrimitiveSequence.CabBlended);
                DrawSequenceItems(graphicsDevice, logging, (int)RenderPrimitiveSequence.OverlayOpaque);
                DrawSequenceItems(graphicsDevice, logging, (int)RenderPrimitiveSequence.OverlayBlended);
            }
        }

        static bool IsInterfaceSequence(RenderPrimitiveSequence sequence) =>
            sequence == RenderPrimitiveSequence.Labels || sequence == RenderPrimitiveSequence.CabOpaque ||
            sequence == RenderPrimitiveSequence.CabBlended || sequence == RenderPrimitiveSequence.OverlayOpaque ||
            sequence == RenderPrimitiveSequence.OverlayBlended;

        // Copy before InteriorOpaque. RenderSurface already uses PreserveContents,
        // so switching away retains its color and depth for the subsequent cab draws.
        // The snapshot has no cab/UI in it and is never sampled while being written.
        void CaptureCabRainScene(GraphicsDevice graphicsDevice)
        {
            var rain = ActiveCabRain;
            if (FpsInvestigation.Off("cab") || rain == null || !rain.HasVisibleWater
                || SceneryShader?.Parameters["CabRainSceneAvailable"] == null)
                return;

            var targets = graphicsDevice.GetRenderTargets();
            if (targets.Length != 1 || !ReferenceEquals(targets[0].RenderTarget, RenderSurface)) return;
            if (CabRainSceneTarget == null || CabRainSceneTarget.IsDisposed
                || CabRainSceneTarget.Width != RenderSurface.Width || CabRainSceneTarget.Height != RenderSurface.Height)
            {
                SceneryShader.Parameters["CabRainSceneTexture"]?.SetValue((Texture2D)null);
                for (int slot = 0; slot < 16; slot++)
                    if (ReferenceEquals(graphicsDevice.Textures[slot], CabRainSceneTarget)) graphicsDevice.Textures[slot] = null;
                CabRainSceneTarget?.Dispose();
                CabRainSceneTarget = new RenderTarget2D(graphicsDevice, RenderSurface.Width, RenderSurface.Height,
                    false, RenderSurface.Format, DepthFormat.None, 0, RenderTargetUsage.DiscardContents);
            }
            if (CabRainSceneCopy == null) CabRainSceneCopy = new SpriteBatch(graphicsDevice);
            var viewport = graphicsDevice.Viewport;
            var blend = graphicsDevice.BlendState;
            var depth = graphicsDevice.DepthStencilState;
            var rasterizer = graphicsDevice.RasterizerState;
            var sampler = graphicsDevice.SamplerStates[0];
            var texture = graphicsDevice.Textures[0];
            SceneryShader.Parameters["CabRainSceneAvailable"].SetValue(0f);
            SceneryShader.Parameters["CabRainSceneTexture"]?.SetValue((Texture2D)null);
            for (int slot = 0; slot < 16; slot++)
                if (ReferenceEquals(graphicsDevice.Textures[slot], CabRainSceneTarget)) graphicsDevice.Textures[slot] = null;
            try
            {
                graphicsDevice.SetRenderTarget(CabRainSceneTarget);
                CabRainSceneCopy.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.LinearClamp,
                    DepthStencilState.None, RasterizerState.CullNone);
                CabRainSceneCopy.Draw(RenderSurface, new Rectangle(0, 0, CabRainSceneTarget.Width, CabRainSceneTarget.Height), Color.White);
                CabRainSceneCopy.End();
            }
            finally
            {
                // SpriteBatch sampled RenderSurface; unbind it before restoring it as output.
                for (int slot = 0; slot < 16; slot++)
                    if (ReferenceEquals(graphicsDevice.Textures[slot], RenderSurface)) graphicsDevice.Textures[slot] = null;
                graphicsDevice.SetRenderTargets(targets);
                graphicsDevice.Viewport = viewport;
                graphicsDevice.BlendState = blend;
                graphicsDevice.DepthStencilState = depth;
                graphicsDevice.RasterizerState = rasterizer;
                graphicsDevice.SamplerStates[0] = sampler;
                graphicsDevice.Textures[0] = texture;
            }
            SceneryShader.Parameters["CabRainSceneTexture"].SetValue(CabRainSceneTarget);
            SceneryShader.Parameters["CabRainSceneInvSize"].SetValue(new Vector2(1f / CabRainSceneTarget.Width, 1f / CabRainSceneTarget.Height));
            SceneryShader.Parameters["CabRainSceneAvailable"].SetValue(1f);
        }


        void DrawSequences(GraphicsDevice graphicsDevice, bool logging, bool usePostProcessing)
        {
            if (Game.Settings.DynamicShadows && (RenderProcess.ShadowMapCount > 0) && SceneryShader != null)
                SceneryShader.SetShadowMap(sampledShadowProjections, ShadowMap, RenderProcess.ShadowMapLimit,
                    Game.RenderProcess.UseShadowOwners);

            SceneryShader?.Parameters["CabRainSceneAvailable"]?.SetValue(0f);
            float reflectionStrength = Game.Settings.GetWetReflectionStrength();
            bool screenReflections = !FpsInvestigation.Off("ssr") && RenderSurfaceMaterial != null && graphicsDevice.GraphicsProfile == GraphicsProfile.HiDef &&
                RainStrength > 0.01f && reflectionStrength > 0 && SceneryShader?.SupportsSceneReflectionGeometry == true;

            for (var i = 0; i < (int)RenderPrimitiveSequence.Sentinel; i++)
            {
                if (usePostProcessing && IsInterfaceSequence((RenderPrimitiveSequence)i))
                    continue;
                if (i == (int)RenderPrimitiveSequence.WorldOpaque && Lightning.Brightness > 0f)
                    materials.GetLightningRenderer(graphicsDevice).Draw(Lightning,
                        XNACameraView, XNACameraProjection);
                if (i == (int)RenderPrimitiveSequence.InteriorOpaque && ActiveCabRain?.HasVisibleWater == true)
                {
                    Game.RenderProcess.GpuProfile?.Mark(GpuPassRecorder.Pass.CabCopy);
                    CaptureCabRainScene(graphicsDevice);
                    Game.RenderProcess.GpuProfile?.Mark(GpuPassRecorder.Pass.CabCopy, true);
                }
                if (i == (int)RenderPrimitiveSequence.Lights && HasFogLightScattering && !FpsInvestigation.Off("fog"))
                {
                    Game.RenderProcess.GpuProfile?.Mark(GpuPassRecorder.Pass.Fog);
                    var started = Stopwatch.GetTimestamp();
                    if (fogLights.Count > 0)
                        fogLightRenderer.Draw(fogLights, FogMedium, XNACameraView, XNACameraProjection,
                            XNACameraLocation, Camera.NearPlane, cabView: IsCabView);
                    if (routeFogLights.Count > 0)
                        fogLightRenderer.Draw(routeFogLights, FogMedium, XNACameraView, XNACameraProjection,
                            XNACameraLocation, Camera.NearPlane, batchRouteGlows: true);
                    PerformanceTimes.FogLights = Stopwatch.GetTimestamp() - started;
                    Game.RenderProcess.GpuProfile?.Mark(GpuPassRecorder.Pass.Fog, true);
                }
                var reflectionStarted = Stopwatch.GetTimestamp();
                bool reflectionPass = screenReflections && i == (int)RenderPrimitiveSequence.WorldOpaque &&
                    PostProcessor.BeginSceneReflections(RenderSurface);
                if (reflectionPass)
                {
                    PerformanceTimes.ScreenReflection = Stopwatch.GetTimestamp() - reflectionStarted;
                    SceneryShader.SetSceneReflectionGeometry(true);
                }
                DrawSequenceItems(graphicsDevice, logging, i);
                if (reflectionPass)
                {
                    reflectionStarted = Stopwatch.GetTimestamp();
                    SceneryShader.SetSceneReflectionGeometry(false);
                    Game.RenderProcess.GpuProfile?.Mark(GpuPassRecorder.Pass.Ssr);
                    PostProcessor.DrawSceneReflections(RenderSurface, XNACameraProjection, reflectionStrength, materials.RouteAppearance);
                    Game.RenderProcess.GpuProfile?.Mark(GpuPassRecorder.Pass.Ssr, true);
                    PerformanceTimes.ScreenReflection += Stopwatch.GetTimestamp() - reflectionStarted;
                }
            }

            if (Game.Settings.DynamicShadows && (RenderProcess.ShadowMapCount > 0) && SceneryShader != null)
                SceneryShader.ClearShadowMap();
        }

        void DrawSequenceItems(GraphicsDevice graphicsDevice, bool logging, int i)
        {
            var renderItems = RenderItemsSequence;
            renderItems.Clear();
            if (logging) Console.WriteLine("    {0} {{", (RenderPrimitiveSequence)i);
            var sequence = RenderItems[i];
            foreach (var sequenceMaterial in sequence)
            {
                if (sequenceMaterial.Value.Count == 0)
                    continue;
                if (sequenceMaterial.Key == DummyBlendedMaterial)
                {
                    Material lastMaterial = null;
                    foreach (var renderItem in sequenceMaterial.Value)
                    {
                        if (lastMaterial != renderItem.Material)
                        {
                            if (renderItems.Count > 0)
                            {
                                if (logging) Console.WriteLine("      {0,-5} * {1}", renderItems.Count, lastMaterial);
                                lastMaterial.Render(graphicsDevice, renderItems, ref XNACameraView, ref XNACameraProjection);
                                renderItems.Clear();
                            }
                            if (lastMaterial != null)
                                lastMaterial.ResetState(graphicsDevice);
#if DEBUG_RENDER_STATE
                            if (lastMaterial != null)
                                DebugRenderState(graphicsDevice, lastMaterial.ToString());
#endif
                            renderItem.Material.SetState(graphicsDevice, lastMaterial);
                            lastMaterial = renderItem.Material;
                        }
                        renderItems.Add(renderItem);
                    }
                    if (renderItems.Count > 0)
                    {
                        if (logging) Console.WriteLine("      {0,-5} * {1}", renderItems.Count, lastMaterial);
                        lastMaterial.Render(graphicsDevice, renderItems, ref XNACameraView, ref XNACameraProjection);
                        renderItems.Clear();
                    }
                    if (lastMaterial != null)
                        lastMaterial.ResetState(graphicsDevice);
#if DEBUG_RENDER_STATE
                    if (lastMaterial != null)
                        DebugRenderState(graphicsDevice, lastMaterial.ToString());
#endif
                }
                else
                {
                    if (Game.Settings.DistantMountains && (sequenceMaterial.Key is TerrainSharedDistantMountain || sequenceMaterial.Key is SkyMaterial
                        || sequenceMaterial.Key is MSTSSkyMaterial))
                        continue;
                    sequenceMaterial.Key.SetState(graphicsDevice, null);
                    if (logging) Console.WriteLine("      {0,-5} * {1}", sequenceMaterial.Value.Count, sequenceMaterial.Key);
                    sequenceMaterial.Key.Render(graphicsDevice, sequenceMaterial.Value, ref XNACameraView, ref XNACameraProjection);
                    sequenceMaterial.Key.ResetState(graphicsDevice);
#if DEBUG_RENDER_STATE
                    DebugRenderState(graphicsDevice, sequenceMaterial.Key.ToString());
#endif
                }
            }
            if (logging) Console.WriteLine("    }");
        }

        internal FpsRenderTimes PerformanceTimes;
        internal FpsPassMetrics PassMetrics;
        internal FpsUpdateTimes UpdateTimes;
        internal int FogLightCount => fogLights.Count + routeFogLights.Count;

        void DrawSequencesDistantMountains(GraphicsDevice graphicsDevice, bool logging)
        {
            for (var i = 0; i < (int)RenderPrimitiveSequence.Sentinel; i++)
            {
                if (logging) Console.WriteLine("    {0} {{", (RenderPrimitiveSequence)i);
                var sequence = RenderItems[i];
                foreach (var sequenceMaterial in sequence)
                {
                    if (sequenceMaterial.Value.Count == 0)
                        continue;
                    if (sequenceMaterial.Key is TerrainSharedDistantMountain || sequenceMaterial.Key is SkyMaterial || sequenceMaterial.Key is MSTSSkyMaterial)
                    {
                        sequenceMaterial.Key.SetState(graphicsDevice, null);
                        if (logging) Console.WriteLine("      {0,-5} * {1}", sequenceMaterial.Value.Count, sequenceMaterial.Key);
                        sequenceMaterial.Key.Render(graphicsDevice, sequenceMaterial.Value, ref XNACameraView, ref Camera.XnaDistantMountainProjection);
                        sequenceMaterial.Key.ResetState(graphicsDevice);
#if DEBUG_RENDER_STATE
                        DebugRenderState(graphicsDevice, sequenceMaterial.Key.ToString());
#endif
                    }
                }
                if (logging) Console.WriteLine("    }");
            }
        }

#if DEBUG_RENDER_STATE
        static void DebugRenderState(GraphicsDevice graphicsDevice, string location)
        {
            if (graphicsDevice.BlendState != BlendState.Opaque) throw new InvalidOperationException($"BlendState is {graphicsDevice.BlendState}; expected {BlendState.Opaque} at {location}.");
            if (graphicsDevice.DepthStencilState != DepthStencilState.Default) throw new InvalidOperationException($"DepthStencilState is {graphicsDevice.DepthStencilState}; expected {DepthStencilState.Default} at {location}.");
            if (graphicsDevice.RasterizerState != RasterizerState.CullCounterClockwise) throw new InvalidOperationException($"RasterizerState is {graphicsDevice.RasterizerState}; expected {RasterizerState.CullCounterClockwise} at {location}.");
        }
#endif
    }
}
