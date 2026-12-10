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

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orts.Common;
using ORTS.Common;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Orts.Viewer3D
{
    [DebuggerDisplay("TileX = {TileX}, TileZ = {TileZ}, Size = {Size}")]
    public class WaterPrimitive : RenderPrimitive
    {
        static KeyValuePair<float, Material>[] WaterLayers;

        readonly Viewer Viewer;
        readonly int TileX, TileZ, Size;
        readonly float BaseWaterHeight;
        readonly Microsoft.Xna.Framework.BoundingBox WaterBounds;
        Microsoft.Xna.Framework.BoundingBox[] probePatches;
        readonly VertexBuffer VertexBuffer;
        readonly IndexBuffer IndexBuffer;
        readonly int PrimitiveCount;
        readonly VertexBufferBinding[] VertexBufferBindings;

        Matrix xnaMatrix = Matrix.Identity;

        public WaterPrimitive(Viewer viewer, Tile tile)
        {
            Viewer = viewer;
            TileX = tile.TileX;
            TileZ = tile.TileZ;
            Size = tile.Size;
            BaseWaterHeight = (tile.WaterNW + tile.WaterNE + tile.WaterSW + tile.WaterSE) / 4.0f;

            if (Viewer.ENVFile.WaterLayers != null)
            WaterLayers = Viewer.ENVFile.WaterLayers.Select(layer => new KeyValuePair<float, Material>(layer.Height, Viewer.MaterialManager.Load("Water", Viewer.Simulator.RoutePath + @"\envfiles\textures\" + layer.TextureName))).ToArray();
  
            LoadGeometry(Viewer.GraphicsDevice, tile, out PrimitiveCount, out IndexBuffer, out VertexBuffer, out WaterBounds);

            VertexBufferBindings = new[] { new VertexBufferBinding(VertexBuffer), new VertexBufferBinding(GetDummyVertexBuffer(viewer.GraphicsDevice)) };
        }

        [CallOnThread("Updater")]
        public void PrepareFrame(RenderFrame frame)
        {
            var dTileX = TileX - Viewer.Camera.TileX;
            var dTileZ = TileZ - Viewer.Camera.TileZ;
            var mstsLocation = new Vector3(dTileX * 2048 - 1024 + 1024 * Size, 0, dTileZ * 2048 - 1024 + 1024 * Size);

            if (PrimitiveCount > 0 && WaterLayers != null && Viewer.Camera.InFov(mstsLocation, Size * 1448f))
            {
                xnaMatrix.M41 = mstsLocation.X;
                xnaMatrix.M43 = -mstsLocation.Z;
                foreach (var waterLayer in WaterLayers)
                {
                    xnaMatrix.M42 = mstsLocation.Y + waterLayer.Key;
                    var offset = xnaMatrix.Translation;
                    var visibleBounds = new Microsoft.Xna.Framework.BoundingBox(WaterBounds.Min + offset, WaterBounds.Max + offset);
                    if (!frame.IsWaterVisible(visibleBounds))
                        continue;

                    if (probePatches != null)
                    {
                        frame.ProbeWaterBounds++;
                        foreach (var patch in probePatches)
                        {
                            if (!frame.IsWaterVisible(new Microsoft.Xna.Framework.BoundingBox(patch.Min + offset, patch.Max + offset)))
                                continue;
                            frame.ProbeWaterPatches++;
                        }
                    }
                    frame.AddPrimitive(waterLayer.Value, this, RenderPrimitiveGroup.World, ref xnaMatrix);
                    var camera = Viewer.Camera.Location;
                    camera.Z = -camera.Z;
                    var closest = Vector3.Clamp(camera, visibleBounds.Min, visibleBounds.Max);
                    float dx = camera.X - closest.X;
                    float dz = camera.Z - closest.Z;
                    frame.RegisterWater(xnaMatrix.M42 + BaseWaterHeight, dx * dx + dz * dz);
                }
            }
        }

        public override void Draw(GraphicsDevice graphicsDevice)
        {
            graphicsDevice.Indices = IndexBuffer;
            graphicsDevice.SetVertexBuffers(VertexBufferBindings);
            graphicsDevice.DrawIndexedPrimitives(PrimitiveType.TriangleList, baseVertex: 0, startIndex: 0, PrimitiveCount);
        }

        void LoadGeometry(GraphicsDevice graphicsDevice, Tile tile, out int primitiveCount, out IndexBuffer indexBuffer, out VertexBuffer vertexBuffer, out Microsoft.Xna.Framework.BoundingBox bounds)
        {
            primitiveCount = 0;
            var waterLevels = new ORTSMath.Matrix2x2(tile.WaterNW, tile.WaterNE, tile.WaterSW, tile.WaterSE);

            var indexData = new List<short>(16 * 16 * 2 * 3);
            for (var z = 0; z < tile.PatchCount; ++z)
            {
                for (var x = 0; x < tile.PatchCount; ++x)
                {
                    
                    var patch = tile.GetPatch(x, z);

                    if (!patch.WaterEnabled)
                        continue;

                    var nw = (short)(z * 17 + x);  // Vertex index in the north west corner
                    var ne = (short)(nw + 1);
                    var sw = (short)(nw + 17);
                    var se = (short)(sw + 1);

                    primitiveCount += 2;

                    if ((z & 1) == (x & 1))  // Triangles alternate
                    {
                        indexData.Add(nw);
                        indexData.Add(se);
                        indexData.Add(sw);
                        indexData.Add(nw);
                        indexData.Add(ne);
                        indexData.Add(se);
                    }
                    else
                    {
                        indexData.Add(ne);
                        indexData.Add(se);
                        indexData.Add(sw);
                        indexData.Add(nw);
                        indexData.Add(ne);
                        indexData.Add(sw);
                    }
                }
            }
            indexBuffer = new IndexBuffer(graphicsDevice, typeof(short), indexData.Count, BufferUsage.WriteOnly);
            indexBuffer.SetData(indexData.ToArray());
            var vertexData = new List<VertexPositionNormalTexture>(17 * 17);
            for (var z = 0; z < 17; ++z)
            {
                for (var x = 0; x < 17; ++x)
                {
                    var U = (float)x * 4;
                    var V = (float)z * 4;

                    var a = (float)x / 16;
                    var b = (float)z / 16;

                    var e = (a - 0.5f) * 2048 * Size;
                    var n = (b - 0.5f) * 2048 * Size;

                    var y = ORTSMath.Interpolate2D(a, b, waterLevels);

                    vertexData.Add(new VertexPositionNormalTexture(new Vector3(e, y, n), Vector3.UnitY, new Vector2(U, V)));
                }
            }
            var min = new Vector3(float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity);
            foreach (var index in indexData)
            {
                var position = vertexData[index].Position;
                min = Vector3.Min(min, position);
                max = Vector3.Max(max, position);
            }
            bounds = indexData.Count > 0 ? new Microsoft.Xna.Framework.BoundingBox(min, max) : default;
            if (Processes.FpsInvestigation.WaterProbe)
            {
                probePatches = new Microsoft.Xna.Framework.BoundingBox[indexData.Count / 6];
                for (int patch = 0; patch < probePatches.Length; patch++)
                {
                    Vector3 lo = new(float.PositiveInfinity), hi = new(float.NegativeInfinity);
                    for (int vertex = 0; vertex < 6; vertex++)
                    {
                        var point = vertexData[indexData[patch * 6 + vertex]].Position;
                        lo = Vector3.Min(lo, point);
                        hi = Vector3.Max(hi, point);
                    }
                    probePatches[patch] = new Microsoft.Xna.Framework.BoundingBox(lo, hi);
                }
            }

            vertexBuffer = new VertexBuffer(graphicsDevice, typeof(VertexPositionNormalTexture), vertexData.Count, BufferUsage.WriteOnly);
            vertexBuffer.SetData(vertexData.ToArray());
        }

        [CallOnThread("Loader")]
        internal static void Mark()
        {
            if (WaterLayers == null) return;
            foreach (var material in WaterLayers.Select(kvp => kvp.Value))
                material.Mark();
        }
    }

    public class WaterMaterial : Material
    {
        readonly Texture2D WaterTexture;
        IEnumerator<EffectPass> ShaderPasses;

        public WaterMaterial(Viewer viewer, string waterTexturePath)
            : base(viewer, waterTexturePath)
        {
            WaterTexture = Viewer.TextureManager.Get(waterTexturePath, true);
        }

        public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
        {
            if (Viewer.MaterialManager.WaterShader == null)
            {
                SetLegacyState(graphicsDevice);
                return;
            }
            var shader = Viewer.MaterialManager.WaterShader;
            var level9_3 = Viewer.Settings.IsDirectXFeatureLevelIncluded(ORTS.Settings.UserSettings.DirectXFeature.Level9_3);
            var techniqueName = level9_3 ? "WaterLevel9_3" : "WaterLevel9_1";
            shader.CurrentTechnique = shader.Techniques[techniqueName];
            if (ShaderPasses == null) ShaderPasses = shader.Techniques[techniqueName].Passes.GetEnumerator();

            shader.BaseTexture = WaterTexture;
            shader.NormalMapTexture = Viewer.MaterialManager.WaterNormalTexture;

            // Environmental lighting & fog parameters
            var fogColor = Viewer.MaterialManager.SceneFogColor.ToVector3();
            var fogRecip = 1.0f / System.Math.Max(1.0f, Viewer.MaterialManager.SceneFogDepth);
            var fogVector = new Vector4(fogColor, fogRecip);

            var lightDir = Viewer.MaterialManager.sunDirection;
            var sunColor = Vector3.One * MathHelper.Clamp(System.Math.Max(0.2f, lightDir.Y * 1.4f), 0.2f, 1.0f);

            var camPos = Viewer.Camera.Location;
            camPos.Z *= -1; // XNA coordinate convention

            float shaderTime = (float)(Viewer.RealTime % 3600.0);

            // Compute rain intensity for dynamic water ripples when raining
            float rainIntensity = 0.0f;
            var weather = Viewer.Simulator?.Weather;
            if (weather != null)
            {
                if (weather.PrecipitationLiquidity > 0.2f && weather.PrecipitationIntensityPPSPM2 > 0.0001f)
                {
                    rainIntensity = MathHelper.Clamp((weather.PrecipitationIntensityPPSPM2 / 0.012f) * weather.PrecipitationLiquidity, 0.0f, 1.5f);
                }
                else if (Viewer.Simulator.WeatherType == Orts.Formats.Msts.WeatherType.Rain)
                {
                    rainIntensity = 0.85f;
                }
            }

            shader.SetEnvironment(lightDir, sunColor, fogVector, camPos, shaderTime, rainIntensity);

            graphicsDevice.BlendState = BlendState.NonPremultiplied;
            graphicsDevice.DepthStencilState = DepthStencilState.Default;
            graphicsDevice.RasterizerState = RasterizerState.CullNone;
        }

        public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {
            if (Viewer.MaterialManager.WaterShader == null)
            {
                RenderLegacy(graphicsDevice, renderItems, ref XNAViewMatrix, ref XNAProjectionMatrix);
                return;
            }
            var shader = Viewer.MaterialManager.WaterShader;

            ShaderPasses.Reset();
            while (ShaderPasses.MoveNext())
            {
                foreach (var item in renderItems)
                {
                    shader.SetMatrix(item.XNAMatrix, ref XNAViewMatrix, ref XNAProjectionMatrix);
                    ShaderPasses.Current.Apply();

                    // SamplerStates can only be set after ShaderPasses.Current.Apply().
                    graphicsDevice.SamplerStates[0] = SamplerState.LinearWrap;
                    graphicsDevice.SamplerStates[1] = SamplerState.LinearWrap;
                    graphicsDevice.SamplerStates[2] = SamplerState.LinearClamp;

                    item.RenderPrimitive.Draw(graphicsDevice);
                }
            }
        }

        void SetLegacyState(GraphicsDevice graphicsDevice)
        {
            var shader = Viewer.MaterialManager.SceneryShader;
            var level9_3 = Viewer.Settings.IsDirectXFeatureLevelIncluded(ORTS.Settings.UserSettings.DirectXFeature.Level9_3);
            shader.CurrentTechnique = shader.Techniques[level9_3 ? "ImageLevel9_3" : "ImageLevel9_1"];
            if (ShaderPasses == null) ShaderPasses = shader.Techniques[level9_3 ? "ImageLevel9_3" : "ImageLevel9_1"].Passes.GetEnumerator();
            shader.ImageTexture = WaterTexture;
            shader.ReferenceAlpha = 10;

            graphicsDevice.BlendState = BlendState.NonPremultiplied;
        }

        void RenderLegacy(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {
            var shader = Viewer.MaterialManager.SceneryShader;

            ShaderPasses.Reset();
            while (ShaderPasses.MoveNext())
            {
                foreach (var item in renderItems)
                {
                    shader.SetMatrix(item.XNAMatrix, ref XNAViewMatrix, ref XNAProjectionMatrix);
                    shader.ZBias = item.RenderPrimitive.ZBias;
                    ShaderPasses.Current.Apply();
                    // SamplerStates can only be set after the ShaderPasses.Current.Apply().
                    graphicsDevice.SamplerStates[0] = SamplerState.LinearWrap;
                    item.RenderPrimitive.Draw(graphicsDevice);
                }
            }
        }

        public override void ResetState(GraphicsDevice graphicsDevice)
        {
            if (Viewer.MaterialManager.WaterShader == null)
                Viewer.MaterialManager.SceneryShader.ReferenceAlpha = 0;
            graphicsDevice.BlendState = BlendState.Opaque;
            graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
        }

        public override bool GetBlending()
        {
            return true;
        }

        public override void Mark()
        {
            Viewer.TextureManager.Mark(WaterTexture);
            base.Mark();
        }
    }
}
