using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Orts.Viewer3D
{
    internal enum FogBeamKind
    {
        Headlight,
        Signal,
        Marker,
        Flasher,
    }

    internal readonly struct FogLight
    {
        internal readonly Vector3 Position;
        internal readonly Vector3 Direction;
        internal readonly Vector3 Color;
        internal readonly float Length;
        internal readonly float StartRadius;
        internal readonly float RadiusGrowth;
        internal float EndRadius => StartRadius + RadiusGrowth;
        readonly bool hasMatchedLens;
        internal readonly bool IsHeadlight;
        internal readonly bool IsRouteLamp;
        internal readonly bool IsDistantRouteLamp;

        FogLight(Vector3 position, Vector3 direction, float length, float startRadius, float radiusGrowth, Vector3 color,
            bool hasMatchedLens = false, bool isRouteLamp = false, bool isDistantRouteLamp = false, bool isHeadlight = false)
        {
            Position = position;
            Direction = direction;
            Length = length;
            StartRadius = startRadius;
            RadiusGrowth = radiusGrowth;
            Color = color;
            this.hasMatchedLens = hasMatchedLens;
            IsRouteLamp = isRouteLamp;
            IsDistantRouteLamp = isDistantRouteLamp;
            IsHeadlight = isHeadlight;
        }

        internal static FogLight Halo(Vector3 position, float radius, Vector4 color, float strength) =>
            new FogLight(position, Vector3.Down, 0, radius * 0.5f, 0f, ScatteringColor(color, strength));

        internal static FogLight Beam(FogBeamKind kind, Vector3 position, Vector3 direction, float length, float halfAngle,
            float lensRadius, Vector4 color, float strength)
        {
            if (!(halfAngle > 0f && halfAngle < MathHelper.PiOver2))
                halfAngle = 0.17f;

            // Each lamp type illuminates a different width of fog within its authored aperture.
            float spread = kind switch
            {
                FogBeamKind.Headlight => 0.22f,
                FogBeamKind.Signal => 0.39f,
                FogBeamKind.Flasher => 0.28f,
                _ => 0.21f,
            };
            float slope = MathF.Tan(halfAngle);
            float growth = length * spread * slope / (1f + slope);
            bool isHeadlight = kind == FogBeamKind.Headlight;
            // Tone down the scattered light independently of surface illumination.
            return new FogLight(position, direction, length, ScatteringRadius(lensRadius), growth,
                ScatteringColor(color, isHeadlight ? strength * 0.62f : strength), isHeadlight: isHeadlight);
        }

        internal static FogLight RouteLamp(RouteLight light, Vector3 position, Vector3 direction, float length, float intensity, bool lowDetail = false)
        {
            Vector3 color = light.Color.ToVector3() * (intensity * light.FogScattering);
            float radius = light.FogRadius > 0 ? light.FogRadius : RouteLight.MaxFogRadius;
            if (!light.Spot)
            {
                return new FogLight(position, direction, 0f, radius, 0f, color * 0.20f, isRouteLamp: true, isDistantRouteLamp: lowDetail);
            }

            float startRadius = MathF.Min(0.28f, light.Radius * 0.12f);
            float angle = light.FogAngle > 0 ? light.FogAngle : RouteLight.MaxFogAngle;
            float slope = MathF.Tan(MathHelper.ToRadians(angle * 0.5f));
            float growth = MathF.Min(length * slope, radius - startRadius);
            return new FogLight(position, direction, length, startRadius, growth, color * 0.45f, isRouteLamp: true, isDistantRouteLamp: lowDetail);
        }

        internal FogLight WithDetail()
        {
            return new FogLight(Position, Direction, Length, StartRadius, RadiusGrowth, Color,
                hasMatchedLens, IsRouteLamp, isHeadlight: IsHeadlight);
        }

        internal FogLight WithLensRadius(float lensRadius)
        {
            float radius = ScatteringRadius(lensRadius);
            return new FogLight(Position, Direction, Length, hasMatchedLens ? MathF.Max(StartRadius, radius) : radius,
                RadiusGrowth, Color, true, IsRouteLamp, IsDistantRouteLamp, IsHeadlight);
        }

        internal FogLight WithDaylight(float daylight)
        {
            float reach = MathHelper.Lerp(1f, 0.42f, daylight);
            return new FogLight(Position, Direction, Length * reach, StartRadius * MathHelper.Lerp(1f, 0.93f, daylight),
                RadiusGrowth * reach, Color * MathHelper.Lerp(1f, 0.36f, daylight), hasMatchedLens, IsRouteLamp, IsDistantRouteLamp, IsHeadlight);
        }

        internal FogLight WithAxialSpread(float blend)
        {
            float luminance = Vector3.Dot(Color, new Vector3(0.2126f, 0.7152f, 0.0722f));
            var tint = Vector3.Lerp(Color, new Vector3(luminance), 0.84f * blend);
            return new FogLight(Position, Direction, Length, StartRadius * MathHelper.Lerp(1f, 1.28f, blend),
                RadiusGrowth * MathHelper.Lerp(1f, 2.05f, blend), tint * MathHelper.Lerp(1f, 0.72f, blend),
                hasMatchedLens, IsRouteLamp, IsDistantRouteLamp, IsHeadlight);
        }

        static float ScatteringRadius(float lensRadius) => float.IsFinite(lensRadius) ? MathF.Max(0.025f, lensRadius * 1.2f) : 0.025f;

        static Vector3 ScatteringColor(Vector4 color, float strength) =>
            new Vector3(color.X, color.Y, color.Z) * (MathHelper.Clamp(color.W, 0f, 1.5f) * strength);
    }

    // Samples view-aligned sections of each local light volume against the world's depth buffer.
    internal sealed class FogLightRenderer : Shader
    {
        const int MaxVisibleLights = 24;
        const int MaxSlices = 256;
        const float LongBeamLengthM = 6f;
        const int RouteBatchVertices = 4096;

        readonly EffectParameter projection;
        readonly EffectParameter lightPosition;
        readonly EffectParameter lightDirection;
        readonly EffectParameter lightShape;
        readonly EffectParameter lightColor;
        readonly EffectParameter medium;
        readonly EffectParameter axialBlend;
        readonly VertexPositionTexture[] vertices = new VertexPositionTexture[MaxSlices * 6];
        readonly RouteFogVertex[] routeVertices = new RouteFogVertex[RouteBatchVertices];
        readonly EffectPass headlightPass;
        readonly EffectPass cabHeadlightPass;
        readonly EffectPass routeBatchPass;
        readonly BlendState scatteringBlend = new BlendState
        {
            ColorSourceBlend = Blend.One,
            ColorDestinationBlend = Blend.One,
            AlphaSourceBlend = Blend.Zero,
            AlphaDestinationBlend = Blend.One,
        };

        internal FogLightRenderer(GraphicsDevice graphicsDevice) : base(graphicsDevice, "FogLightShader")
        {
            projection = Parameters["Projection"];
            lightPosition = Parameters["LightPosition"];
            lightDirection = Parameters["LightDirection"];
            lightShape = Parameters["LightShape"];
            lightColor = Parameters["LightColor"];
            medium = Parameters["Medium"];
            axialBlend = Parameters["AxialBlend"];
            headlightPass = Techniques["HeadlightFog"].Passes[0];
            cabHeadlightPass = Techniques[graphicsDevice.GraphicsProfile == GraphicsProfile.HiDef
                ? "CabHeadlightFog" : "CabHeadlightFogReach"].Passes[0];
            routeBatchPass = Techniques["RouteFogBatch"].Passes[0];
        }

        internal void Draw(List<FogLight> lights, Vector4 fogMedium, Matrix view, Matrix cameraProjection,
            Vector3 cameraPosition, float nearPlane, bool cabView = false, bool batchRouteGlows = false)
        {
            // Prefer nearby lights, giving long beams enough weight to remain visible among smaller emitters.
            if (!batchRouteGlows && lights.Count > MaxVisibleLights)
                lights.Sort((left, right) => Priority(left, cameraPosition).CompareTo(Priority(right, cameraPosition)));

            projection.SetValue(cameraProjection);
            var pass = CurrentTechnique.Passes[0];
            var device = GraphicsDevice;
            var previousBlend = device.BlendState;
            var previousDepth = device.DepthStencilState;
            var previousRasterizer = device.RasterizerState;
            device.BlendState = scatteringBlend;
            device.DepthStencilState = DepthStencilState.DepthRead;
            device.RasterizerState = RasterizerState.CullNone;

            try
            {
                medium.SetValue(new Vector3(MathHelper.Clamp(fogMedium.Y * 0.60f, 0f, 1f),
                    fogMedium.X * 1.44f + fogMedium.Z, 0.52f * fogMedium.Y));
                int count = batchRouteGlows ? lights.Count : Math.Min(lights.Count, MaxVisibleLights);
                for (int i = 0; i < count; i++)
                {
                    FogLight light = lights[i];
                    if (batchRouteGlows && light.IsDistantRouteLamp) break;
                    var position = Vector3.Transform(light.Position, view);
                    var direction = Vector3.Normalize(Vector3.TransformNormal(light.Direction, view));
                    // Looking along the beam can expose the rim in either cab or exterior view.
                    float blend = light.IsHeadlight ? HeadlightAxialBlend(direction.Z, cabView) : 0f;
                    if (blend > 0f)
                        light = light.WithAxialSpread(blend);
                    int vertexCount = BuildSlices(light, position, direction, nearPlane);
                    if (vertexCount == 0)
                        continue;

                    lightPosition.SetValue(position);
                    bool beam = light.Length > 0f;
                    // Head-on rays travel farther through the shaft than rays viewed from the side.
                    float viewAttenuation = ViewAttenuation(light, direction, position);
                    lightDirection.SetValue(beam ? direction : Vector3.Zero);
                    lightShape.SetValue(new Vector4(beam ? 1f / light.Length : 0f, light.StartRadius,
                        light.RadiusGrowth, viewAttenuation));
                    float brightness = light.IsRouteLamp ? RouteDistanceBrightness(position.Length()) : 1f;
                    lightColor.SetValue(light.Color * brightness);
                    if (blend > 0f)
                        axialBlend.SetValue(blend);
                    var lightPass = blend > 0f ? cabHeadlightPass : light.IsHeadlight ? headlightPass : pass;
                    lightPass.Apply();
                    device.DrawUserPrimitives(PrimitiveType.TriangleList, vertices, 0, vertexCount / 3);
                }
                if (batchRouteGlows)
                    DrawRouteGlows(lights, view, nearPlane);
            }
            finally
            {
                device.BlendState = previousBlend;
                device.DepthStencilState = previousDepth;
                device.RasterizerState = previousRasterizer;
            }
        }

        internal static float HeadlightAxialBlend(float viewDirectionZ, bool cabView) =>
            cabView ? 1f : MathHelper.SmoothStep(0f, 1f, (MathF.Abs(viewDirectionZ) - 0.62f) / 0.34f);

        readonly struct RouteFogVertex : IVertexType
        {
            static readonly VertexDeclaration Declaration = new VertexDeclaration(
                new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
                new VertexElement(12, VertexElementFormat.Single, VertexElementUsage.TextureCoordinate, 0),
                new VertexElement(16, VertexElementFormat.Vector3, VertexElementUsage.TextureCoordinate, 1),
                new VertexElement(28, VertexElementFormat.Vector3, VertexElementUsage.TextureCoordinate, 2),
                new VertexElement(40, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 3),
                new VertexElement(56, VertexElementFormat.Vector3, VertexElementUsage.TextureCoordinate, 4));

            public readonly Vector3 Position;
            public readonly float Thickness;
            public readonly Vector3 LightPosition;
            public readonly Vector3 LightDirection;
            public readonly Vector4 Shape;
            public readonly Vector3 Color;

            public RouteFogVertex(VertexPositionTexture slice, Vector3 position, Vector3 direction, Vector4 shape, Vector3 color)
            {
                Position = slice.Position;
                Thickness = slice.TextureCoordinate.X;
                LightPosition = position;
                LightDirection = direction;
                Shape = shape;
                Color = color;
            }

            VertexDeclaration IVertexType.VertexDeclaration => Declaration;
        }

        void DrawRouteGlows(List<FogLight> lights, Matrix view, float nearPlane)
        {
            int batchCount = 0;
            foreach (var light in lights)
            {
                if (!light.IsDistantRouteLamp) continue;
                var position = Vector3.Transform(light.Position, view);
                var direction = Vector3.Normalize(Vector3.TransformNormal(light.Direction, view));
                int sliceCount = BuildSlices(light, position, direction, nearPlane);
                if (sliceCount == 0) continue;
                if (batchCount + sliceCount > routeVertices.Length)
                {
                    DrawRouteBatch(batchCount);
                    batchCount = 0;
                }

                var shape = new Vector4(light.Length > 0 ? 1f / light.Length : 0f, light.StartRadius,
                    light.RadiusGrowth, ViewAttenuation(light, direction, position));
                var beamDirection = light.Length > 0 ? direction : Vector3.Zero;
                var color = light.Color * RouteDistanceBrightness(position.Length());
                for (int i = 0; i < sliceCount; i++)
                    routeVertices[batchCount++] = new RouteFogVertex(vertices[i], position, beamDirection, shape, color);
            }
            DrawRouteBatch(batchCount);
        }

        void DrawRouteBatch(int count)
        {
            if (count == 0) return;
            routeBatchPass.Apply();
            GraphicsDevice.DrawUserPrimitives(PrimitiveType.TriangleList, routeVertices, 0, count / 3);
        }

        static float ViewAttenuation(FogLight light, Vector3 direction, Vector3 position)
        {
            if (light.Length <= 0f) return 1f;
            float facing = Vector3.Dot(direction, position) / MathF.Max(position.Length(), 0.01f);
            if (light.IsHeadlight)
                return MathHelper.SmoothStep(1f, facing < 0f ? 0.55f : 0.28f, facing * facing);

            // Keep side-on beams legible and soften the longer optical path when viewed along the axis.
            float axial = MathHelper.SmoothStep(0f, 1f, (MathF.Abs(facing) - 0.32f) / 0.68f);
            return MathHelper.Lerp(1f, light.IsRouteLamp ? 0.72f : 0.53f, axial);
        }

        static float RouteDistanceBrightness(float distance) =>
            MathHelper.SmoothStep(1f, 0.40f, (distance - 250f) / 400f);

        static float Priority(FogLight light, Vector3 cameraPosition) =>
            Vector3.DistanceSquared(light.Position, cameraPosition) / (light.Length >= LongBeamLengthM ? 5f : 1f);

        readonly struct SliceEdge
        {
            public readonly Vector3 Start;
            public readonly Vector3 End;
            public readonly float InverseDepth;

            public SliceEdge(Vector3 start, Vector3 end)
            {
                Start = start;
                End = end;
                InverseDepth = 1f / (end.Z - start.Z);
            }
        }

        int BuildSlices(FogLight light, Vector3 position, Vector3 direction, float nearPlane)
        {
            bool beam = light.Length > 0;
            var reference = MathF.Abs(direction.Y) > 0.95f ? Vector3.UnitX : Vector3.UnitY;
            var side = beam ? Vector3.Normalize(Vector3.Cross(reference, direction)) : Vector3.UnitX;
            var up = beam ? Vector3.Cross(direction, side) : Vector3.UnitY;
            var axis = beam ? direction : Vector3.UnitZ;
            var first = position - axis * light.StartRadius;
            var last = beam ? position + axis * light.Length : position + axis * light.EndRadius;
            Span<Vector3> corners = stackalloc Vector3[8];
            float minZ = float.PositiveInfinity;
            float maxZ = float.NegativeInfinity;
            for (int i = 0; i < corners.Length; i++)
            {
                bool farEnd = (i & 4) != 0;
                float radius = farEnd ? light.EndRadius : light.StartRadius;
                var point = (farEnd ? last : first) + side * ((i & 1) == 0 ? -radius : radius) +
                    up * ((i & 2) == 0 ? -radius : radius);
                corners[i] = point;
                minZ = MathF.Min(minZ, point.Z);
                maxZ = MathF.Max(maxZ, point.Z);
            }

            maxZ = MathF.Min(maxZ, -nearPlane);
            if (maxZ <= minZ)
                return 0;

            // Each slice crosses the same set of edges. Calculate their depth slopes once.
            Span<SliceEdge> edges = stackalloc SliceEdge[12];
            int edgeCount = 0;
            for (int corner = 0; corner < corners.Length; corner++)
            {
                for (int axisBit = 1; axisBit <= 4; axisBit <<= 1)
                {
                    if ((corner & axisBit) != 0)
                        continue;

                    var a = corners[corner];
                    var b = corners[corner | axisBit];
                    if (a.Z == b.Z)
                        continue;

                    edges[edgeCount++] = a.Z < b.Z ? new SliceEdge(a, b) : new SliceEdge(b, a);
                }
            }
            var intersectableEdges = edges.Slice(0, edgeCount);
            int vertexCount = 0;
            if (beam)
            {
                // Grow the spacing as the beam widens. Very thin slices lose their faint
                // contribution when blended into the scene's color buffer.
                float lensZ = MathHelper.Clamp(position.Z, minZ, maxZ);
                float nearSpan = maxZ - lensZ;
                float farSpan = lensZ - minZ;
                float growthWidth = light.Length * 0.28f;
                float lensStep = MathF.Max(0.08f, light.StartRadius * 0.50f);
                float growthRate = MathHelper.Clamp(lensStep / growthWidth, 0.01f, 0.08f);
                int nearSlices = (int)MathF.Ceiling(MathF.Log(1f + nearSpan / growthWidth) / growthRate);
                int farSlices = (int)MathF.Ceiling(MathF.Log(1f + farSpan / growthWidth) / growthRate);
                // Platform lamps can appear in rows. Keep their sampling cost bounded.
                float detailLoss = MathHelper.SmoothStep(0f, 1f, (position.Length() - 80f) / 420f);
                int sliceBudget = light.IsDistantRouteLamp ? 8 : light.IsRouteLamp ? (int)MathHelper.Lerp(32f, 12f, detailLoss) : MaxSlices;
                if (nearSlices + farSlices > sliceBudget)
                {
                    bool hasNear = nearSlices > 0, hasFar = farSlices > 0;
                    nearSlices = Math.Clamp(sliceBudget * nearSlices / (nearSlices + farSlices),
                        hasNear ? 1 : 0, hasFar ? sliceBudget - 1 : sliceBudget);
                    farSlices = sliceBudget - nearSlices;
                }
                AppendSlices(intersectableEdges, lensZ, maxZ, nearSlices, growthWidth, ref vertexCount);
                AppendSlices(intersectableEdges, lensZ, minZ, farSlices, growthWidth, ref vertexCount);
            }
            else
                AppendSlices(intersectableEdges, maxZ, minZ, light.IsDistantRouteLamp ? 6 : 16, 0, ref vertexCount);

            return vertexCount;
        }

        void AppendSlices(ReadOnlySpan<SliceEdge> edges, float from, float to, int slices,
            float growthWidth, ref int vertexCount)
        {
            float span = MathF.Abs(to - from);
            if (slices == 0 || span <= 0)
                return;

            float growth = growthWidth > 0 ? MathF.Pow(1 + span / growthWidth, 1f / slices) : 1f;
            float step = growthWidth > 0 ? growthWidth * (growth - 1f) : span / slices;
            float sign = MathF.Sign(to - from);
            float start = 0;
            for (int i = 0; i < slices; i++)
            {
                float end = i == slices - 1 ? span : MathF.Min(span, start + step);
                float z = from + sign * (start + end) * 0.5f;
                var sampling = new Vector2(end - start, 0);
                start = end;
                step *= growth;
                Vector2 min = new Vector2(float.PositiveInfinity);
                Vector2 max = new Vector2(float.NegativeInfinity);
                foreach (ref readonly var edge in edges)
                {
                    if (z <= edge.Start.Z || z > edge.End.Z)
                        continue;

                    var point = Vector3.Lerp(edge.Start, edge.End, (z - edge.Start.Z) * edge.InverseDepth);
                    var xy = new Vector2(point.X, point.Y);
                    min = Vector2.Min(min, xy);
                    max = Vector2.Max(max, xy);
                }

                if (min.X >= max.X || min.Y >= max.Y)
                    continue;

                var bottomLeft = new VertexPositionTexture(new Vector3(min.X, min.Y, z), sampling);
                var bottomRight = new VertexPositionTexture(new Vector3(max.X, min.Y, z), sampling);
                var topLeft = new VertexPositionTexture(new Vector3(min.X, max.Y, z), sampling);
                var topRight = new VertexPositionTexture(new Vector3(max.X, max.Y, z), sampling);
                vertices[vertexCount++] = bottomLeft;
                vertices[vertexCount++] = bottomRight;
                vertices[vertexCount++] = topLeft;
                vertices[vertexCount++] = topLeft;
                vertices[vertexCount++] = bottomRight;
                vertices[vertexCount++] = topRight;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                scatteringBlend.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
