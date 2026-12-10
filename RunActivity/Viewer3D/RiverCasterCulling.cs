using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using XnaBoundingBox = Microsoft.Xna.Framework.BoundingBox;

namespace Orts.Viewer3D
{
    internal sealed class RiverCasterCulling
    {
        internal static readonly bool Enabled = Environment.GetEnvironmentVariable("ORTS_RIVER_CULL") != "off";
        internal static readonly bool Profile = Environment.GetEnvironmentVariable("ORTS_RIVER_CULL_PROFILE") == "1";

        struct Caster
        {
            internal XnaBoundingBox Bounds;
            internal bool Reliable, Rejected;
            internal int Draws, Primitives;
        }

        readonly List<Caster> casters = new();
        internal int Tested, Rejected, NearRejected, DrawsRejected, PrimitivesRejected;
        internal int DrawsTested, PrimitivesTested, Unknown;
        internal long CheckTicks, FilterTicks, BoundsTicks;

        internal void Clear()
        {
            casters.Clear();
            Tested = Rejected = NearRejected = DrawsRejected = PrimitivesRejected = 0;
            DrawsTested = PrimitivesTested = Unknown = 0;
            CheckTicks = FilterTicks = BoundsTicks = 0;
        }

        internal int Add(int id, ShapePrimitive primitive, Matrix world)
        {
            var start = Profile ? Stopwatch.GetTimestamp() : 0;
            Caster caster = id == 0 ? new Caster { Reliable = true } : casters[id - 1];
            if (caster.Reliable)
            {
                if (primitive.LocalRiverBounds is XnaBoundingBox local && world.M14 == 0 && world.M24 == 0 &&
                    world.M34 == 0 && world.M44 == 1)
                {
                    var middle = Vector3.Transform((local.Min + local.Max) * 0.5f, world);
                    var half = (local.Max - local.Min) * 0.5f;
                    var radius = new Vector3(
                        half.X * MathF.Abs(world.M11) + half.Y * MathF.Abs(world.M21) + half.Z * MathF.Abs(world.M31),
                        half.X * MathF.Abs(world.M12) + half.Y * MathF.Abs(world.M22) + half.Z * MathF.Abs(world.M32),
                        half.X * MathF.Abs(world.M13) + half.Y * MathF.Abs(world.M23) + half.Z * MathF.Abs(world.M33));
                    var box = new XnaBoundingBox(middle - radius, middle + radius);
                    caster.Reliable = Finite(box.Min) && Finite(box.Max);
                    caster.Bounds = id == 0 ? box : XnaBoundingBox.CreateMerged(caster.Bounds, box);
                }
                else
                    caster.Reliable = false;
            }
            if (Profile)
            {
                caster.Draws++;
                caster.Primitives += primitive.PrimitiveCount;
            }
            if (id == 0)
            {
                casters.Add(caster);
                id = casters.Count;
            }
            else
                casters[id - 1] = caster;
            if (Profile) BoundsTicks += Stopwatch.GetTimestamp() - start;
            return id;
        }

        static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

        static bool Outside(XnaBoundingBox box, Vector4 plane, float clipBias = 0)
        {
            var n = new Vector3(plane.X, plane.Y, plane.Z);
            var corner = new Vector3(n.X < 0 ? box.Min.X : box.Max.X,
                n.Y < 0 ? box.Min.Y : box.Max.Y, n.Z < 0 ? box.Min.Z : box.Max.Z);
            // Float roundoff from CPU bounds and the shader's sequential transforms.
            var magnitude = MathF.Abs(n.X * corner.X) + MathF.Abs(n.Y * corner.Y) +
                MathF.Abs(n.Z * corner.Z) + MathF.Abs(plane.W) + 1f;
            return Vector3.Dot(n, corner) + plane.W + clipBias < -0.0001f * magnitude;
        }

        internal void Classify(Matrix m, int instanceCount)
        {
            var start = Profile ? Stopwatch.GetTimestamp() : 0;
            Tested = Rejected = NearRejected = DrawsRejected = PrimitivesRejected = 0;
            DrawsTested = PrimitivesTested = Unknown = 0;
            FilterTicks = 0;
            var x = new Vector4(m.M11, m.M21, m.M31, m.M41);
            var y = new Vector4(m.M12, m.M22, m.M32, m.M42);
            var z = new Vector4(m.M13, m.M23, m.M33, m.M43);
            var w = new Vector4(m.M14, m.M24, m.M34, m.M44);
            var depthClip = RasterizerState.CullClockwise.DepthClipEnable;
            for (int i = 0; i < instanceCount; i++)
            {
                var caster = casters[i];
                if (!caster.Reliable)
                {
                    Unknown++;
                    continue;
                }
                Tested++;
                DrawsTested += caster.Draws;
                PrimitivesTested += caster.Primitives;
                var box = caster.Bounds;
                bool near = depthClip && Outside(box, z);
                // The scenery vertex shader may pull clip Z toward the camera by 0.001.
                caster.Rejected = near || Outside(box, w + x) || Outside(box, w - x) ||
                    Outside(box, w + y) || Outside(box, w - y) || (depthClip && Outside(box, w - z, 0.001f));
                casters[i] = caster;
                if (!caster.Rejected) continue;
                Rejected++;
                if (near) NearRejected++;
                DrawsRejected += caster.Draws;
                PrimitivesRejected += caster.Primitives;
            }
            if (Profile) CheckTicks = Stopwatch.GetTimestamp() - start;
        }

        internal int Count => casters.Count;
        internal bool IsRejected(int id) => id != 0 && casters[id - 1].Rejected;
    }
}

