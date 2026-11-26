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

        FogLight(Vector3 position, Vector3 direction, float length, float startRadius, float radiusGrowth, Vector3 color,
            bool hasMatchedLens = false)
        {
            Position = position;
            Direction = direction;
            Length = length;
            StartRadius = startRadius;
            RadiusGrowth = radiusGrowth;
            Color = color;
            this.hasMatchedLens = hasMatchedLens;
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
                FogBeamKind.Headlight => 0.19f,
                FogBeamKind.Signal => 0.39f,
                FogBeamKind.Flasher => 0.28f,
                _ => 0.21f,
            };
            float slope = MathF.Tan(halfAngle);
            float growth = length * spread * slope / (1f + slope);
            return new FogLight(position, direction, length, ScatteringRadius(lensRadius), growth,
                ScatteringColor(color, strength));
        }

        internal FogLight WithLensRadius(float lensRadius)
        {
            float radius = ScatteringRadius(lensRadius);
            return new FogLight(Position, Direction, Length, hasMatchedLens ? MathF.Max(StartRadius, radius) : radius,
                RadiusGrowth, Color, true);
        }

        internal FogLight WithDaylight(float daylight)
        {
            float reach = MathHelper.Lerp(1f, 0.42f, daylight);
            return new FogLight(Position, Direction, Length * reach, StartRadius * MathHelper.Lerp(1f, 0.93f, daylight),
                RadiusGrowth * reach, Color * MathHelper.Lerp(1f, 0.36f, daylight), hasMatchedLens);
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

        readonly EffectParameter projection;
        readonly EffectParameter lightPosition;
        readonly EffectParameter lightDirection;
        readonly EffectParameter lightShape;
        readonly EffectParameter lightColor;
        readonly EffectParameter medium;
        readonly VertexPositionTexture[] vertices = new VertexPositionTexture[MaxSlices * 6];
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
        }

        internal void Draw(List<FogLight> lights, Vector4 fogMedium, Matrix view, Matrix cameraProjection,
            Vector3 cameraPosition, float nearPlane)
        {
            // Prefer nearby lights, giving long beams enough weight to remain visible among smaller emitters.
            if (lights.Count > MaxVisibleLights)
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
                int count = Math.Min(lights.Count, MaxVisibleLights);
                for (int i = 0; i < count; i++)
                {
                    FogLight light = lights[i];
                    var position = Vector3.Transform(light.Position, view);
                    var direction = Vector3.Normalize(Vector3.TransformNormal(light.Direction, view));
                    int vertexCount = BuildSlices(light, position, direction, nearPlane);
                    if (vertexCount == 0)
                        continue;

                    lightPosition.SetValue(position);
                    bool beam = light.Length > 0f;
                    // Head-on rays travel farther through the shaft than rays viewed from the side.
                    float facing = Vector3.Dot(direction, position) / MathF.Max(position.Length(), 0.01f);
                    float facingSquared = facing * facing;
                    float axial = facingSquared * facingSquared;
                    lightDirection.SetValue(beam ? direction : Vector3.Zero);
                    lightShape.SetValue(new Vector4(beam ? 1f / light.Length : 0f, light.StartRadius,
                        light.RadiusGrowth, 1f - 0.68f * axial * axial));
                    lightColor.SetValue(light.Color);
                    pass.Apply();
                    device.DrawUserPrimitives(PrimitiveType.TriangleList, vertices, 0, vertexCount / 3);
                }
            }
            finally
            {
                device.BlendState = previousBlend;
                device.DepthStencilState = previousDepth;
                device.RasterizerState = previousRasterizer;
            }
        }

        static float Priority(FogLight light, Vector3 cameraPosition) =>
            Vector3.DistanceSquared(light.Position, cameraPosition) / (light.Length >= LongBeamLengthM ? 5f : 1f);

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
                if (nearSlices + farSlices > MaxSlices)
                {
                    nearSlices = MaxSlices * nearSlices / (nearSlices + farSlices);
                    farSlices = MaxSlices - nearSlices;
                }
                AppendSlices(corners, lensZ, maxZ, nearSlices, growthWidth, ref vertexCount);
                AppendSlices(corners, lensZ, minZ, farSlices, growthWidth, ref vertexCount);
            }
            else
                AppendSlices(corners, maxZ, minZ, 16, 0, ref vertexCount);

            return vertexCount;
        }

        void AppendSlices(ReadOnlySpan<Vector3> corners, float from, float to, int slices,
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
                // Intersect the view plane with the edges of the light's bounding frustum.
                for (int corner = 0; corner < corners.Length; corner++)
                {
                    for (int edge = 1; edge <= 4; edge <<= 1)
                    {
                        if ((corner & edge) != 0)
                            continue;
                        var a = corners[corner];
                        var b = corners[corner | edge];
                        if ((a.Z < z) == (b.Z < z))
                            continue;

                        var point = Vector3.Lerp(a, b, (z - a.Z) / (b.Z - a.Z));
                        var xy = new Vector2(point.X, point.Y);
                        min = Vector2.Min(min, xy);
                        max = Vector2.Max(max, xy);
                    }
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
                scatteringBlend.Dispose();
            base.Dispose(disposing);
        }
    }
}
