using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orts.Viewer3D.Processes;
using XnaBoundingBox = Microsoft.Xna.Framework.BoundingBox;

namespace Orts.Viewer3D
{
    internal sealed class WetReuseProbe
    {
        internal static readonly bool Active = Environment.GetEnvironmentVariable("ORTS_WET_REUSE_PROBE") == "1";
        internal static long LightTicks;
        static readonly int[] LightHashes = new int[3];

        internal static void Lights(int family, int count, Vector4[] positions, Vector4[] directions, Vector4[] colors)
        {
            if (!Active) return;
            long start = Stopwatch.GetTimestamp();
            var hash = new HashCode();
            hash.Add(count);
            for (int i = 0; i < count; i++)
            {
                hash.Add(positions[i]);
                hash.Add(directions[i]);
                hash.Add(colors[i]);
            }
            LightHashes[family] = hash.ToHashCode();
            LightTicks += Stopwatch.GetTimestamp() - start;
        }

        readonly record struct Draw(Material Material, RenderPrimitive Primitive, Matrix World, ShapeFlags Flags, bool HasDrawData);
        List<Draw> current = new(8192);
        List<Draw> saved = new(8192);
        long frame, lastEligible, capturedAt;
        bool skippedPrevious;
        GraphicsDevice observedDevice;
        RenderTarget2D savedTarget;
        Point savedTile;
        Matrix savedView, savedProjection;
        float savedHeight;
        (int Projected, int Signal, int Route) savedLights;
        (Vector3 Sun, Vector4 Fog, float Rain, float Overcast, Color Clear) savedEnvironment;
        float savedFlash;

        internal void BeginFrame() => frame++;
        internal void Start(GraphicsDevice device)
        {
            if (observedDevice != device)
            {
                if (observedDevice != null) observedDevice.DeviceResetting -= OnDeviceResetting;
                observedDevice = device;
                observedDevice.DeviceResetting += OnDeviceResetting;
                capturedAt = 0;
            }
            current.Clear();
        }

        void OnDeviceResetting(object sender, EventArgs args) => capturedAt = 0;
        internal void Add(RenderItem item) => current.Add(new Draw(item.Material, item.RenderPrimitive, item.XNAMatrix,
            item.Flags, item.ItemData != null));

        internal float ResolveHeight(float rawHeight, Point tile, Vector3 eye, Vector3 savedEye, bool targetValid)
        {
            if (capturedAt == 0 || !targetValid || tile != savedTile || savedHeight >= eye.Y - 0.15f)
                return rawHeight;
            float delta = rawHeight - savedHeight;
            if (MathF.Abs(delta) < 0.22f) return savedHeight;
            return Vector3.DistanceSquared(eye, savedEye) < 625f
                ? savedHeight + Math.Clamp(delta * 0.20f, -0.16f, 0.16f) : rawHeight;
        }

        Vector3 savedEye;
        internal Vector3 Eye => savedEye;

        internal void Evaluate(long start, RenderTarget2D target, bool targetValid, Point tile,
            Matrix view, Matrix projection, Vector3 eye, float height, int width, int pixelHeight,
            Vector3 sun, Vector4 fog, float rain, float overcast, Color clear, float flash, double clock)
        {
            var lights = (LightHashes[0], LightHashes[1], LightHashes[2]);
            var environment = (sun, fog, rain, overcast, clear);
            bool gap = lastEligible + 1 != frame;
            bool first = capturedAt == 0 || gap || !targetValid || !ReferenceEquals(target, savedTarget);
            double age = capturedAt == 0 ? 0 : 1000d * (start - capturedAt) / Stopwatch.Frequency;
            bool expired = age >= 50;
            bool camera = !first && (savedTile != tile || savedView != view || savedProjection != projection);
            bool plane = !first && savedHeight != height;
            bool light = !first && (savedLights != lights || flash > 0f || savedFlash != flash);
            bool atmosphere = !first && savedEnvironment != environment;
            bool membership = !first && current.Count != saved.Count;
            int unknown = 0, moved = 0;
            var viewProjection = view * projection;
            for (int i = 0; i < current.Count; i++)
            {
                var draw = current[i];
                Type type = draw.Primitive.GetType();
                bool stationaryMesh = type == typeof(TerrainPrimitive) || type == typeof(ForestPrimitive);
                XnaBoundingBox? bounds = type == typeof(ShapePrimitive) ? ((ShapePrimitive)draw.Primitive).LocalRiverBounds : null;
                if (draw.HasDrawData || !stationaryMesh && bounds == null) unknown++;
                if (first || i >= saved.Count) continue;
                var previous = saved[i];
                if (draw.Material != previous.Material || draw.Primitive != previous.Primitive || draw.Flags != previous.Flags)
                {
                    membership = true;
                    continue;
                }
                if (draw.World == previous.World) continue;
                if (bounds == null || camera || plane ||
                    !SubpixelTranslation(bounds.Value, previous.World, draw.World, viewProjection, width, pixelHeight))
                    moved++;
            }
            bool cooldown = skippedPrevious;
            bool reuse = !(first || expired || cooldown || camera || plane || light || atmosphere || membership || unknown > 0 || moved > 0);
            if (!reuse)
            {
                (saved, current) = (current, saved);
                capturedAt = start;
                savedTarget = target;
                savedTile = tile;
                savedView = view;
                savedProjection = projection;
                savedHeight = height;
                savedEye = eye;
                savedLights = lights;
                savedFlash = flash;
                savedEnvironment = environment;
            }
            lastEligible = frame;
            skippedPrevious = reuse;
            double checkMs = 1000d * (Stopwatch.GetTimestamp() - start + LightTicks) / Stopwatch.Frequency;
            LightTicks = 0;
            FpsInvestigation.RecordWetReuse(clock, reuse, first, expired, cooldown, camera, plane, light,
                atmosphere, membership, unknown, moved, age, checkMs);
        }

        static bool SubpixelTranslation(XnaBoundingBox box, Matrix previous, Matrix next, Matrix projection, int width, int height)
        {
            var translation = next.Translation - previous.Translation;
            next.Translation = previous.Translation;
            if (next != previous) return false; // Animated rotations and other changes are dirty.
            var delta = Vector4.Transform(new Vector4(translation, 0), projection);
            var transform = previous * projection;
            float minW = float.PositiveInfinity, maxX = 0f, maxY = 0f;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector4((i & 1) == 0 ? box.Min.X : box.Max.X,
                    (i & 2) == 0 ? box.Min.Y : box.Max.Y, (i & 4) == 0 ? box.Min.Z : box.Max.Z, 1);
                var clip = Vector4.Transform(corner, transform);
                if (!(clip.W > 0.001f && clip.W + delta.W > 0.001f)) return false;
                minW = MathF.Min(minW, clip.W + delta.W);
                maxX = MathF.Max(maxX, MathF.Abs(clip.X / clip.W));
                maxY = MathF.Max(maxY, MathF.Abs(clip.Y / clip.W));
            }
            // Bound displacement over the entire box. NDC spans two units for each target dimension.
            return (MathF.Abs(delta.X) + MathF.Abs(delta.W) * maxX) * width < minW &&
                (MathF.Abs(delta.Y) + MathF.Abs(delta.W) * maxY) * height < minW;
        }
    }
}
