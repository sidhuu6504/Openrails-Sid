using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Orts.Viewer3D
{
    // Combines main-view draws after each model has passed visibility and LOD selection.
    internal sealed class SceneryBatcher : IDisposable
    {
        const int MinimumGroupSize = 4;
        readonly VertexDeclaration instanceDeclaration = new VertexDeclaration(
            ShapeInstanceData.SizeInBytes, ShapeInstanceData.VertexElements);
        readonly Dictionary<(ShapePrimitive, ShapeFlags), Batch> groups = new();
        readonly List<Batch> pool = new();
        readonly RenderItemCollection batchItems = new();
        Matrix[] matrices = new Matrix[0];
        DynamicVertexBuffer buffer;
        internal int SavedDraws { get; private set; }
        internal int GroupCount { get; private set; }

        sealed class Batch : RenderPrimitive
        {
            internal ShapePrimitive Primitive;
            internal int Count, Start, Next;
            internal bool Emitted;
            internal DynamicVertexBuffer Buffer;
            readonly VertexBufferBinding[] bindings = new VertexBufferBinding[2];

            public override void Draw(GraphicsDevice graphicsDevice)
            {
                bindings[0] = new VertexBufferBinding(Primitive.VertexBuffer);
                bindings[1] = new VertexBufferBinding(Buffer, Start, 1);
                graphicsDevice.Indices = Primitive.IndexBuffer;
                graphicsDevice.SetVertexBuffers(bindings);
                graphicsDevice.DrawInstancedPrimitives(PrimitiveType.TriangleList, 0, 0, Primitive.PrimitiveCount, Count);
            }
        }

        static ShapePrimitive EligibleGeometry(RenderItem item)
        {
            const ShapeFlags excluded = ShapeFlags.Interior | ShapeFlags.Track | ShapeFlags.WetGround |
                ShapeFlags.SignalHousing;
            return (item.Flags & excluded) == 0 && item.RainDraw == null && item.ItemData == null &&
                item.RenderPrimitive is ShapePrimitive primitive && primitive.GetType() == typeof(ShapePrimitive) &&
                primitive.PrimitiveCount > 0 && item.Material is SceneryMaterial scenery &&
                scenery.WetSurfaceKind(item.Flags) <= 1f ? primitive : null;
        }

        internal bool Prepare(GraphicsDevice device, Dictionary<Material, RenderItemCollection> main)
        {
            SavedDraws = 0;
            GroupCount = 0;
            foreach (var batch in groups.Values)
            {
                batch.Primitive = null;
                batch.Buffer = null;
            }
            groups.Clear();

            int drawCount = 0;
            foreach (var pair in main)
                drawCount += pair.Value.Count;
            // Sparse views saved fewer draws than the CPU grouping and upload cost.
            if (drawCount < 5000)
                return false;
            foreach (var pair in main)
            {
                if (pair.Value.Count < MinimumGroupSize || pair.Key is not SceneryMaterial || pair.Key.GetBlending())
                    continue;
                foreach (var item in pair.Value)
                {
                    var geometry = EligibleGeometry(item);
                    if (geometry == null)
                        continue;
                    var key = (geometry, item.Flags);
                    if (!groups.TryGetValue(key, out var batch))
                    {
                        int index = groups.Count;
                        if (index == pool.Count)
                            pool.Add(new Batch());
                        batch = pool[index];
                        batch.Primitive = geometry;
                        batch.Count = 0;
                        batch.Emitted = false;
                        batch.ZBias = geometry.ZBias;
                        groups.Add(key, batch);
                    }
                    batch.Count++;
                }
            }

            int instances = 0;
            foreach (var batch in groups.Values)
            {
                if (batch.Count < MinimumGroupSize)
                    continue;
                batch.Start = batch.Next = instances;
                instances += batch.Count;
                SavedDraws += batch.Count - 1;
                GroupCount++;
            }

            if (SavedDraws < 650)
                return false;
            if (matrices.Length < instances)
            {
                int capacity = Math.Max(instances, Math.Max(512, matrices.Length * 2));
                matrices = new Matrix[capacity];
                device.SetVertexBuffer(null);
                buffer?.Dispose();
                buffer = new DynamicVertexBuffer(device, instanceDeclaration, capacity, BufferUsage.WriteOnly);
            }

            foreach (var pair in main)
            {
                if (pair.Value.Count < MinimumGroupSize || pair.Key is not SceneryMaterial || pair.Key.GetBlending())
                    continue;
                foreach (var item in pair.Value)
                {
                    var geometry = EligibleGeometry(item);
                    if (geometry == null || !groups.TryGetValue((geometry, item.Flags), out var batch) ||
                        batch.Count < MinimumGroupSize)
                        continue;
                    // Match the existing instancing vertex layout, including the per-object shadow owner.
                    var matrix = item.XNAMatrix;
                    matrix.M44 = item.ShadowOwner + 1;
                    matrices[batch.Next++] = matrix;
                    batch.Buffer = buffer;
                }
            }

            device.SetVertexBuffer(null);
            buffer.SetData(matrices, 0, instances, SetDataOptions.Discard);
            return true;
        }

        internal RenderItemCollection BatchItems(RenderItemCollection source)
        {
            batchItems.Clear();
            foreach (var item in source)
            {
                var geometry = EligibleGeometry(item);
                if (geometry == null || !groups.TryGetValue((geometry, item.Flags), out var batch) ||
                    batch.Count < MinimumGroupSize)
                {
                    batchItems.Add(item);
                    continue;
                }

                if (!batch.Emitted)
                {
                    var world = Matrix.Identity;
                    batchItems.Add(new RenderItem(item.Material, batch, ref world, item.Flags));
                    batch.Emitted = true;
                }
            }
            return batchItems;
        }

        public void Dispose()
        {
            buffer?.Dispose();
            instanceDeclaration.Dispose();
        }
    }
}
