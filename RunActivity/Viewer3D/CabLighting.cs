using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using CabBounds = Microsoft.Xna.Framework.BoundingBox;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Orts.Simulation.RollingStocks;
using ORTS.Common;

namespace Orts.Viewer3D
{
    internal sealed class CabLighting
    {
        public sealed class Definition
        {
            public string Name { get; set; }
            public string[] Match { get; set; }
            public string Coordinates { get; set; } = "MSTS";
            public Cab Cab1 { get; set; }
            public Cab Cab2 { get; set; }
        }

        public sealed class Config
        {
            public Definition[] Locomotives { get; set; }
        }

        public sealed class Cab
        {
            public float[][] Bounds { get; set; }
            public Lamp CabLight { get; set; }
            public Lamp Left { get; set; }
            public Lamp Right { get; set; }
            public Lamp[] Instruments { get; set; }
        }

        public sealed class Lamp
        {
            public float[] Position { get; set; }
            public float[] AimAt { get; set; }
            public float[] Color { get; set; } = new float[] { 255, 255, 255 };
            public float Intensity { get; set; } = 1;
            public float Radius { get; set; } = 1;
            public float Angle { get; set; } = 46;
        }

        internal readonly struct Source
        {
            public readonly CabLamp Switch;
            public readonly CabBounds Compartment;
            public readonly Vector4 PositionRange, DirectionCone, Color;
            public Source(CabLamp control, CabBounds compartment, Vector3 position, float radius, Vector3 direction, float cone, Vector3 color)
            {
                Switch = control;
                Compartment = compartment;
                PositionRange = new Vector4(position, 1 / radius);
                DirectionCone = new Vector4(direction, cone);
                Color = new Vector4(color, 1);
            }
        }

        static readonly Lazy<Dictionary<string, Definition>> Profiles = new Lazy<Dictionary<string, Definition>>(Load);
        readonly List<Source> sources = new List<Source>();
        CabLamp activeMask;
        internal Source[] Active { get; private set; } = Array.Empty<Source>();

        static Dictionary<string, Definition> Load()
        {
            var profiles = new Dictionary<string, Definition>(StringComparer.OrdinalIgnoreCase);
            var path = Path.Combine(ApplicationInfo.ProcessDirectory, "Content", "CabReadingLights.json");
            try
            {
                var file = JsonSerializer.Deserialize<Config>(File.ReadAllText(path), new JsonSerializerOptions {
                    ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, PropertyNameCaseInsensitive = true
                });
                foreach (var profile in file?.Locomotives ?? Array.Empty<Definition>())
                {
                    if (profile == null) continue;
                    foreach (var folder in profile.Match ?? new[] { profile.Name })
                        if (!string.IsNullOrWhiteSpace(folder) && !profiles.TryAdd(folder.Trim(), profile))
                            Trace.TraceWarning("Duplicate cab light folder '{0}' in {1}", folder, path);
                }
            }
            catch (Exception e) when (e is IOException || e is JsonException || e is UnauthorizedAccessException)
            {
                Trace.TraceWarning("Cab light profiles: {0}. Using cab viewpoints.", e.Message);
            }
            return profiles;
        }

        internal CabLighting(MSTSLocomotive loco)
        {
            var directory = new FileInfo(loco.WagFilePath).Directory;
            if (string.Equals(directory?.Name, "OpenRails", StringComparison.OrdinalIgnoreCase)) directory = directory.Parent;
            Profiles.Value.TryGetValue(directory?.Name ?? "", out var profile);
            bool blender = string.Equals(profile?.Coordinates, "Blender", StringComparison.OrdinalIgnoreCase);
            for (int end = 0; end < 2; ++end)
            {
                var cab = end == 0 ? profile?.Cab1 : profile?.Cab2;
                bool authored = cab != null;
                cab ??= DefaultCab(loco, end);
                bool useBlender = authored && blender;
                var compartment = GetBounds(loco, end, cab, useBlender);
                Add(cab.CabLight, end == 0 ? CabLamp.Front : CabLamp.Rear, compartment, useBlender);
                Add(cab.Left, end == 0 ? CabLamp.FrontLeft : CabLamp.RearLeft, compartment, useBlender);
                Add(cab.Right, end == 0 ? CabLamp.FrontRight : CabLamp.RearRight, compartment, useBlender);
                foreach (var small in cab.Instruments ?? Array.Empty<Lamp>()) Add(small, CabLamp.Instruments, compartment, useBlender);
            }
        }

        static Cab DefaultCab(MSTSLocomotive loco, int end)
        {
            int facing = end == 0 ? 1 : -1;
            var eyes = loco.CabViewpoints?.ElementAtOrDefault(end)?.Location ??
                loco.CabViewList.ElementAtOrDefault(end)?.ViewPointList?.FirstOrDefault()?.Location ?? Vector3.Zero;
            if (eyes == Vector3.Zero)
                eyes = new Vector3(0, loco.CarHeightM * 0.72f, facing * Math.Max(0, loco.CarLengthM / 2 - 1.45f));
            float ceiling = eyes.Y + 0.68f;
            float side = Math.Min(0.75f, loco.CarWidthM * 0.23f);
            Lamp Reading(float x) => new Lamp {
                Position = new[] { x, ceiling - 0.16f, eyes.Z + facing * 0.25f },
                AimAt = new[] { x, eyes.Y - 0.55f, eyes.Z + facing * 0.65f },
                Color = new float[] { 255, 218, 174 }, Radius = 1.7f, Intensity = 1.7f
            };
            return new Cab {
                CabLight = new Lamp { Position = new[] { 0, ceiling, eyes.Z }, Radius = 3, Intensity = 1.25f },
                Left = Reading(-side * facing), Right = Reading(side * facing)
            };
        }

        static bool Triple(float[] value) => value?.Length == 3 && value.All(float.IsFinite);
        static Vector3 Point(float[] v, bool blender) => blender ? new Vector3(v[0], v[2], -v[1]) : new Vector3(v[0], v[1], -v[2]);

        static CabBounds GetBounds(MSTSLocomotive loco, int end, Cab cab, bool blender)
        {
            if (cab.Bounds?.Length == 2 && Triple(cab.Bounds[0]) && Triple(cab.Bounds[1]))
            {
                var a = Point(cab.Bounds[0], blender);
                var b = Point(cab.Bounds[1], blender);
                return new CabBounds(Vector3.Min(a, b), Vector3.Max(a, b));
            }
            var ceiling = Triple(cab.CabLight?.Position) ? Point(cab.CabLight.Position, blender) :
                Point(DefaultCab(loco, end).CabLight.Position, false);
            float halfWidth = Math.Max(0.5f, loco.CarWidthM * 0.5f - 0.04f);
            return new CabBounds(new Vector3(-halfWidth, ceiling.Y - 2.55f, ceiling.Z - 1.65f),
                new Vector3(halfWidth, ceiling.Y + 0.12f, ceiling.Z + 1.65f));
        }

        void Add(Lamp lamp, CabLamp control, CabBounds compartment, bool blender)
        {
            if (lamp == null || lamp.Intensity == 0) return;
            if (!Triple(lamp.Position) || !Triple(lamp.Color) || lamp.Radius <= 0 || !float.IsFinite(lamp.Radius) ||
                lamp.Intensity < 0 || !float.IsFinite(lamp.Intensity) || lamp.AimAt != null && !Triple(lamp.AimAt))
            {
                Trace.TraceWarning("Invalid {0} cab lamp; check Position, AimAt, Color, Intensity and Radius.", control);
                return;
            }
            Vector3 p = Point(lamp.Position, blender);
            Vector3 direction = lamp.AimAt == null ? Vector3.Zero : Point(lamp.AimAt, blender) - p;
            bool spot = lamp.AimAt != null;
            if (spot && (direction.LengthSquared() < 0.000001f || !(lamp.Angle > 0 && lamp.Angle < 180))) return;
            if (spot) direction.Normalize();
            var rgb = Vector3.Clamp(new Vector3(lamp.Color[0], lamp.Color[1], lamp.Color[2]), Vector3.Zero, new Vector3(255));
            sources.Add(new Source(control, compartment, p, lamp.Radius, direction,
                spot ? (float)Math.Cos(MathHelper.ToRadians(lamp.Angle / 2)) : -2, rgb * (lamp.Intensity / 255)));
        }

        internal void Select(CabLamp mask)
        {
            if (mask == activeMask) return;
            activeMask = mask;
            Active = sources.Where(s => (mask & s.Switch) != 0).ToArray();
        }
    }

    // Immutable snapshot passed from the update frame to the render thread.
    internal sealed class CabLightDraw
    {
        internal readonly CabLighting.Source[] Sources;
        internal readonly Matrix WorldToCab;
        internal readonly float Fade;
        internal CabLightDraw(CabLighting.Source[] sources, Matrix world, float fade)
        {
            Sources = sources;
            WorldToCab = Matrix.Invert(world);
            Fade = fade;
        }
    }
}
