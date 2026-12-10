using Orts.Viewer3D.Processes;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Xml.Serialization;
using Microsoft.Xna.Framework;
using ORTS.Common;

namespace Orts.Viewer3D
{
    // Tile and position use MSTS coordinates. Heading zero points along +Z.
    public sealed class RouteLight
    {
        internal const int MaxFogReach = 80;
        internal const int MaxFogRadius = 20;
        internal const int MaxFogAngle = 160;

        [XmlAttribute] public int TileX { get; set; }
        [XmlAttribute] public int TileZ { get; set; }
        [XmlAttribute] public float X { get; set; }
        [XmlAttribute] public float Y { get; set; }
        [XmlAttribute] public float Z { get; set; }
        [XmlAttribute] public int Rgb { get; set; } = 0xFFDAA0;
        [XmlAttribute] public float Radius { get; set; } = 25;
        [XmlAttribute] public float Intensity { get; set; } = 3;
        [XmlAttribute, DefaultValue(1f)] public float FogScattering { get; set; } = 1f;
        [XmlAttribute, DefaultValue(0)] public int FogReach { get; set; }
        [XmlAttribute, DefaultValue(0)] public int FogRadius { get; set; }
        [XmlAttribute, DefaultValue(0)] public int FogAngle { get; set; }
        [XmlAttribute] public bool Spot { get; set; } = true;
        [XmlAttribute] public float Heading { get; set; }
        [XmlAttribute] public float Tilt { get; set; } = 90;
        [XmlAttribute, DefaultValue(0f)] public float Roll { get; set; }
        [XmlAttribute] public float BeamAngle { get; set; } = 88;
        [XmlAttribute] public bool NightOnly { get; set; } = true;
        [XmlAttribute] public string Platform { get; set; }

        [XmlIgnore] public WorldLocation Location => new WorldLocation(TileX, TileZ, X, Y, Z);
        [XmlIgnore] public Color Color => new Color((Rgb >> 16) & 255, (Rgb >> 8) & 255, Rgb & 255);

        internal Matrix Orientation => Matrix.CreateFromYawPitchRoll(
            -MathHelper.ToRadians(Heading), -MathHelper.ToRadians(Tilt), MathHelper.ToRadians(Roll));

        internal void SetOrientation(Matrix orientation)
        {
            var direction = Vector3.Normalize(orientation.Forward);
            Tilt = MathHelper.ToDegrees(MathF.Asin(Math.Clamp(-direction.Y, -1f, 1f)));
            if (Math.Abs(direction.Y) < 0.99999f)
                Heading = (MathHelper.ToDegrees(MathF.Atan2(direction.X, -direction.Z)) + 360f) % 360f;
            var basis = Matrix.CreateFromYawPitchRoll(-MathHelper.ToRadians(Heading), -MathHelper.ToRadians(Tilt), 0);
            Roll = MathHelper.ToDegrees(MathF.Atan2(Vector3.Dot(orientation.Right, basis.Up),
                Vector3.Dot(orientation.Right, basis.Right)));
        }

        internal RouteLight Duplicate() => (RouteLight)MemberwiseClone();

        internal float FogBeamReach(TileManager terrain, float down)
        {
            if (FogReach > 0) return FogReach;
            if (!Spot || down <= 0.01f || terrain == null) return MathF.Min(Radius, 40f);
            var location = Location;
            location.Normalize();
            if (terrain.GetTile(location.TileX, location.TileZ) == null) return MathF.Min(Radius, 40f);

            float height = Y - terrain.GetElevation(location);
            return MathHelper.Clamp(height / down, 0f, MaxFogReach);
        }

        internal bool IsValid =>
            Math.Abs((long)TileX) <= 100000 && Math.Abs((long)TileZ) <= 100000 &&
            Math.Abs(X) <= 1024 && Math.Abs(Z) <= 1024 && Math.Abs(Y) <= 10000 &&
            Rgb >= 0 && Rgb <= 0xFFFFFF && Radius >= 1 && Radius <= 120 &&
            Intensity >= 0 && Intensity <= 12 && FogScattering >= 0 && FogScattering <= 2 && Heading >= 0 && Heading <= 360 &&
            FogReach >= 0 && FogReach <= MaxFogReach && FogRadius >= 0 && FogRadius <= MaxFogRadius &&
            (FogAngle == 0 || FogAngle >= 10 && FogAngle <= MaxFogAngle) &&
            Tilt >= -90 && Tilt <= 90 && Roll >= -180 && Roll <= 180 && BeamAngle >= 10 && BeamAngle <= 160;
    }

    public sealed class RouteWetSurface
    {
        [XmlAttribute] public float Blur { get; set; } = 1f;
        [XmlAttribute] public float Reflection { get; set; } = 1f;
        [XmlAttribute] public float Water { get; set; } = 1f;

        internal Vector3 Values => new Vector3(
            float.IsFinite(Blur) ? Math.Clamp(Blur, 0f, 3f) : 1f,
            float.IsFinite(Reflection) ? Math.Clamp(Reflection, 0f, 3f) : 1f,
            float.IsFinite(Water) ? Math.Clamp(Water, 0f, 2f) : 1f);
    }

    public sealed class RouteSignalAppearance
    {
        [XmlAttribute] public float Intensity { get; set; } = 1f;
        [XmlAttribute] public float Fog { get; set; } = 1f;
    }

    [XmlRoot("RouteLights")]
    public sealed class RouteLightFile
    {
        static readonly XmlSerializer Serializer = new XmlSerializer(typeof(RouteLightFile));

        [XmlAttribute] public bool PlatformDefaultsInitialized { get; set; }

        public RouteWetSurface PlatformWet { get; set; } = new RouteWetSurface();
        public RouteWetSurface TrainWet { get; set; } = new RouteWetSurface();
        public RouteWetSurface TerrainWet { get; set; } = new RouteWetSurface();
        public RouteSignalAppearance MainSignals { get; set; } = new RouteSignalAppearance();
        public RouteSignalAppearance WhiteSignals { get; set; } = new RouteSignalAppearance();

        [XmlElement("Light")]
        public List<RouteLight> Lights { get; set; } = new List<RouteLight>();

        static string FilePath(string route) => Path.Combine(route, "OpenRails", "RouteLights.xml");

        public static RouteLightFile Load(string route)
        {
            try
            {
                using var input = File.OpenRead(FilePath(route));
                var file = (RouteLightFile)Serializer.Deserialize(input);
                if (file.Lights.Exists(light => light == null || !light.IsValid))
                    throw new InvalidDataException("RouteLights.xml contains a light with invalid values.");
                return file;
            }
            catch (FileNotFoundException) { return new RouteLightFile(); }
            catch (DirectoryNotFoundException) { return new RouteLightFile(); }
        }

        public void Save(string route)
        {
            if (Lights.Exists(light => light == null || !light.IsValid))
                throw new InvalidDataException("The light values are outside the supported range.");

            string path = FilePath(route);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew))
                    Serializer.Serialize(stream, this);
                if (File.Exists(path))
                    File.Replace(temporary, path, null);
                else
                    File.Move(temporary, path);
            }
            finally
            {
                File.Delete(temporary);
            }
        }
    }

    internal sealed class RouteLightRenderer
    {
        public const int MaxLights = 24;
        public const float ViewingRange = 550;
        const int DetailedFogLights = 6;
        const float FadeDetailStart = 275f;
        const float FadeDetailEnd = 550f;
        const float FogViewingRange = 1000f;
        readonly TileManager terrain;
        readonly Dictionary<Point, List<Source>> tiles = new Dictionary<Point, List<Source>>();
        readonly BoundingFrustum frustum = new BoundingFrustum(Matrix.Identity);
        readonly float[] priorities = new float[MaxLights];
        readonly Vector4[] positions = new Vector4[MaxLights];
        readonly Vector4[] directions = new Vector4[MaxLights];
        readonly Vector4[] colors = new Vector4[MaxLights];
        readonly int[] detailedFogIndices = new int[DetailedFogLights];
        readonly float[] detailedFogPriorities = new float[DetailedFogLights];
        readonly List<FogLight> glows = new();
        int detailedCount;

        readonly struct Source
        {
            public readonly RouteLight Light;
            public readonly Vector3 Direction;
            public readonly float Cosine;
            public readonly float BoundsRadius;
            public readonly float BoundsOffset;

            public Source(RouteLight light)
            {
                Light = light;
                float heading = MathHelper.ToRadians(light.Heading);
                float tilt = MathHelper.ToRadians(light.Tilt);
                float horizontal = MathF.Cos(tilt);
                Direction = new Vector3(MathF.Sin(heading) * horizontal, -MathF.Sin(tilt), -MathF.Cos(heading) * horizontal);
                float halfAngle = MathHelper.ToRadians(light.BeamAngle / 2);
                Cosine = MathF.Cos(halfAngle);
                // Bounding sphere of the spherical sector used by the shader.
                BoundsOffset = !light.Spot ? 0 : halfAngle <= MathHelper.PiOver4
                    ? light.Radius / (2 * Cosine) : light.Radius * Cosine;
                BoundsRadius = !light.Spot ? light.Radius : halfAngle <= MathHelper.PiOver4
                    ? BoundsOffset : light.Radius * MathF.Sin(halfAngle);
            }
        }

        public RouteLightRenderer(RouteLightFile file, TileManager terrain, bool logLoad = true)
        {
            this.terrain = terrain;
            foreach (var draft in file.Lights)
            {
                var light = draft.Duplicate();
                var tile = new Point(light.TileX, light.TileZ);
                if (!tiles.TryGetValue(tile, out var list))
                    tiles.Add(tile, list = new List<Source>());
                list.Add(new Source(light));
            }
            if (logLoad && file.Lights.Count > 0)
                Trace.TraceInformation("Loaded {0} route lights.", file.Lights.Count);
        }

        public void Apply(SceneryShader shader, Matrix viewProjection, Vector3 camera, Point cameraTile, float sunHeight,
            List<FogLight> fogLights, bool fogScatteringEnabled, float daylight)
        {
            fogLights.Clear();
            if (!shader.SupportsRouteLights && !fogScatteringEnabled) return;
            long preparationStarted = FpsInvestigation.BeginLightPreparation();
            int count = Collect(viewProjection, camera, cameraTile, sunHeight, fogScatteringEnabled, daylight, shader.RouteLightCapacity);
            if (shader.SupportsRouteLights)
            {
                int submitted = FpsInvestigation.RecordLights(2, "route", count, preparationStarted);
                shader.SetRouteLights(submitted, positions, directions, colors);
            }
            for (int i = 0; i < detailedCount; i++)
                fogLights.Add(glows[detailedFogIndices[i]].WithDetail());
            for (int i = 0; i < glows.Count; i++)
            {
                if (Array.IndexOf(detailedFogIndices, i, 0, detailedCount) < 0)
                    fogLights.Add(glows[i]);
            }
        }

        internal int Collect(Matrix viewProjection, Vector3 camera, Point cameraTile, float sunHeight,
            bool collectFog = false, float daylight = 0f, int surfaceLimit = MaxLights)
        {
            int count = 0;
            detailedCount = 0;
            glows.Clear();
            if (tiles.Count > 0)
            {
                frustum.Matrix = viewProjection;
                float night = MathHelper.Clamp((0.02f - sunHeight) / 0.10f, 0, 1);
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!tiles.TryGetValue(new Point(cameraTile.X + dx, cameraTile.Y + dz), out var sources)) continue;
                    foreach (var source in sources)
                    {
                        var light = source.Light;
                        float intensity = light.Intensity * (light.NightOnly ? night : 1);
                        if (intensity <= 0) continue;

                        var origin = new Vector3(light.X + dx * 2048, light.Y, -light.Z - dz * 2048);
                        if (collectFog && light.FogScattering > 0f)
                            CollectFog(light, origin, source.Direction, intensity, daylight, camera);

                        if (surfaceLimit == 0) continue;
                        var bounds = new BoundingSphere(origin + source.Direction * source.BoundsOffset, source.BoundsRadius);
                        float distanceSquared = Vector3.DistanceSquared(camera, bounds.Center);
                        float reach = ViewingRange + bounds.Radius;
                        if (distanceSquared >= reach * reach || !frustum.Intersects(bounds)) continue;
                        float priority = Math.Max(0, MathF.Sqrt(distanceSquared) - bounds.Radius);

                        int slot = count;
                        while (slot > 0 && priorities[slot - 1] > priority) slot--;
                        if (slot >= surfaceLimit) continue;
                        int tail = Math.Min(count, surfaceLimit - 1);
                        for (int i = tail; i > slot; i--)
                        {
                            priorities[i] = priorities[i - 1];
                            positions[i] = positions[i - 1];
                            directions[i] = directions[i - 1];
                            colors[i] = colors[i - 1];
                        }
                        priorities[slot] = priority;
                        positions[slot] = new Vector4(origin, 1 / light.Radius);
                        directions[slot] = new Vector4(source.Direction, light.Spot ? source.Cosine : -1);
                        float surfaceFade = 1f - MathHelper.SmoothStep(0f, 1f, (priority - 350f) / 200f);
                        colors[slot] = new Vector4(light.Color.ToVector3(), intensity * surfaceFade);
                        count = Math.Min(count + 1, surfaceLimit);
                    }
                }
            }
            return count;
        }

        void CollectFog(RouteLight light, Vector3 origin, Vector3 direction, float intensity, float daylight, Vector3 camera)
        {
            float distanceSquared = Vector3.DistanceSquared(camera, origin);
            if (distanceSquared >= FogViewingRange * FogViewingRange) return;

            float distance = MathF.Sqrt(distanceSquared);
            float glowBlend = MathHelper.SmoothStep(0f, 1f, (distance - FadeDetailStart) / (FadeDetailEnd - FadeDetailStart));
            float reach = light.FogBeamReach(terrain, -direction.Y);
            if (reach <= 0f) return;

            // Detailed and batched lights use the same volume and brightness. Draw each lamp once.
            float falloff = MathHelper.SmoothStep(0f, 1f, (FogViewingRange - distance) / 100f);
            float strength = MathHelper.Lerp(0.92f, 0.71f, glowBlend) * falloff;
            FogLight glow = FogLight.RouteLamp(light, origin, direction, reach, intensity * strength, lowDetail: true).WithDaylight(daylight);
            var bounds = FogBounds(glow);
            if (!frustum.Intersects(bounds)) return;

            if (glowBlend < 1f)
                QueueDetailedFog(glows.Count, MathF.Max(0f, Vector3.Distance(camera, bounds.Center) - bounds.Radius));
            glows.Add(glow);
        }

        static BoundingSphere FogBounds(FogLight fog)
        {
            float halfLength = fog.Length * 0.5f;
            float boundsRadius = MathF.Max(halfLength + fog.StartRadius,
                MathF.Sqrt(halfLength * halfLength + fog.EndRadius * fog.EndRadius));
            return new BoundingSphere(fog.Position + fog.Direction * halfLength, boundsRadius);
        }

        void QueueDetailedFog(int index, float priority)
        {
            int slot = detailedCount;
            while (slot > 0 && detailedFogPriorities[slot - 1] > priority) slot--;
            if (slot >= DetailedFogLights) return;
            for (int i = Math.Min(detailedCount, DetailedFogLights - 1); i > slot; i--)
            {
                detailedFogPriorities[i] = detailedFogPriorities[i - 1];
                detailedFogIndices[i] = detailedFogIndices[i - 1];
            }
            detailedFogPriorities[slot] = priority;
            detailedFogIndices[slot] = index;
            detailedCount = Math.Min(detailedCount + 1, DetailedFogLights);
        }
    }
}
