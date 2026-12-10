using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework.Graphics;
using SharpDX.Direct3D11;

namespace Orts.Viewer3D.Processes
{
    // Replay-only Direct3D timestamps. Poll completed queries without flushing the GPU.
    internal sealed class GpuPassRecorder : IDisposable
    {
        const int PassCount = 8;
        internal enum Pass { Shadow, River, Puddle, Scene, OtherPost, Ssr, Fog, CabCopy }
        sealed class Slot : IDisposable
        {
            internal readonly Query Disjoint;
            internal readonly Query ShadowStatistics, WetStatistics;
            internal readonly Query[] Points = new Query[PassCount * 2];
            internal readonly bool[] Measured = new bool[PassCount];
            internal bool Pending, Shadows;
            internal double Clock;
            internal Slot(Device device)
            {
                Disjoint = new Query(device, new QueryDescription { Type = QueryType.TimestampDisjoint });
                ShadowStatistics = new Query(device, new QueryDescription { Type = QueryType.PipelineStatistics });
                WetStatistics = new Query(device, new QueryDescription { Type = QueryType.PipelineStatistics });
                for (int i = 0; i < Points.Length; i++)
                    Points[i] = new Query(device, new QueryDescription { Type = QueryType.Timestamp });
            }
            public void Dispose()
            {
                Disjoint.Dispose();
                ShadowStatistics.Dispose();
                WetStatistics.Dispose();
                foreach (var point in Points)
                    point.Dispose();
            }
        }

        readonly DeviceContext context;
        readonly Slot[] slots = new Slot[12];
        readonly List<(double Clock, bool Shadows, double[] Milliseconds, long ShadowVertices, long ShadowPixels, QueryDataPipelineStatistics Wet)> rows = new();
        Slot active;

        internal GpuPassRecorder(GraphicsDevice graphics)
        {
            var field = typeof(GraphicsDevice).GetField("_d3dContext", BindingFlags.Instance | BindingFlags.NonPublic);
            context = field?.GetValue(graphics) as DeviceContext ?? throw new InvalidOperationException("MonoGame D3D11 context unavailable.");
            for (int i = 0; i < slots.Length; i++)
                slots[i] = new Slot(context.Device);
        }

        void Collect()
        {
            foreach (var slot in slots)
            {
                if (!slot.Pending ||
                    !context.GetData(slot.Disjoint, AsynchronousFlags.DoNotFlush, out QueryDataTimestampDisjoint disjoint))
                    continue;
                slot.Pending = false;
                if (disjoint.Disjoint || disjoint.Frequency <= 0)
                    continue;
                var elapsed = new double[PassCount];
                for (int i = 0; i < PassCount; i++)
                {
                    if (!slot.Measured[i])
                        continue;
                    if (context.GetData(slot.Points[i * 2], AsynchronousFlags.DoNotFlush, out long first) &&
                        context.GetData(slot.Points[i * 2 + 1], AsynchronousFlags.DoNotFlush, out long last))
                        elapsed[i] = 1000d * (last - first) / disjoint.Frequency;
                }
                QueryDataPipelineStatistics stats = default;
                if (slot.Measured[(int)Pass.Shadow])
                    context.GetData(slot.ShadowStatistics, AsynchronousFlags.DoNotFlush, out stats);
                QueryDataPipelineStatistics wet = default;
                if (slot.Measured[(int)Pass.Puddle])
                    context.GetData(slot.WetStatistics, AsynchronousFlags.DoNotFlush, out wet);
                rows.Add((slot.Clock, slot.Shadows, elapsed, stats.VSInvocationCount, stats.PSInvocationCount, wet));
            }
        }

        internal void Begin(double clock, bool shadows)
        {
            Collect();
            foreach (var slot in slots)
            {
                if (slot.Pending) continue;
                active = slot;
                active.Clock = clock;
                active.Shadows = shadows;
                Array.Clear(active.Measured, 0, active.Measured.Length);
                context.Begin(slot.Disjoint);
                return;
            }
        }

        internal void Mark(Pass pass, bool end = false)
        {
            if (active == null) return;
            int index = (int)pass;
            if (pass == Pass.Shadow)
            {
                if (end) context.End(active.ShadowStatistics);
                else context.Begin(active.ShadowStatistics);
            }
            if (pass == Pass.Puddle)
            {
                if (end) context.End(active.WetStatistics);
                else context.Begin(active.WetStatistics);
            }
            context.End(active.Points[index * 2 + (end ? 1 : 0)]);
            active.Measured[index] = end;
        }

        internal void End()
        {
            if (active == null) return;
            context.End(active.Disjoint);
            active.Pending = true;
            active = null;
        }

        public void Dispose()
        {
            Collect();
            var folder = Environment.GetEnvironmentVariable("ORTS_FPS_LOG_DIRECTORY");
            using (var writer = File.CreateText(Path.Combine(folder, "GpuPass-" + GetHashCode() + ".csv")))
            {
                writer.WriteLine("Clock,Shadows,ShadowGpuMs,RiverGpuMs,PuddleGpuMs,SceneGpuMs,PostGpuMs,SsrGpuMs,FogGpuMs,CabCopyGpuMs,ShadowVertices,ShadowPixels,WetIaPrimitives,WetVsInvocations,WetClipInput,WetClipOutput,WetPsInvocations");
                foreach (var row in rows)
                {
                    writer.Write(string.Create(CultureInfo.InvariantCulture, $"{row.Clock:F4},{row.Shadows}"));
                    foreach (double elapsed in row.Milliseconds)
                        writer.Write("," + elapsed.ToString("F4", CultureInfo.InvariantCulture));
                    writer.WriteLine(string.Create(CultureInfo.InvariantCulture, $",{row.ShadowVertices},{row.ShadowPixels},{row.Wet.IAPrimitiveCount},{row.Wet.VSInvocationCount},{row.Wet.CInvocationCount},{row.Wet.CPrimitiveCount},{row.Wet.PSInvocationCount}"));
                }
            }
            foreach (var slot in slots)
                slot.Dispose();
        }
    }
}
