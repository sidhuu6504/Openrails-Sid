using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Orts.Viewer3D
{
    internal sealed class CabInteriorLightShader : Shader
    {
        readonly EffectParameter world, view, projection, meshToCab, zBias, surface, alpha, positions, directions, colors;
        readonly Vector4[] pos = new Vector4[4], dir = new Vector4[4], rgb = new Vector4[4];
        readonly int batchSize;
        readonly EffectParameter cabMin, cabMax;
        static readonly BlendState AddLight = new BlendState {
            ColorSourceBlend = Blend.One, ColorDestinationBlend = Blend.One,
            AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One
        };

        internal CabInteriorLightShader(GraphicsDevice device) : base(device, "CabInteriorLight")
        {
            batchSize = device.GraphicsProfile == GraphicsProfile.HiDef ? 4 : 1;
            CurrentTechnique = Techniques[batchSize == 4 ? "FourLamps" : "SingleLamp"];
            world = Parameters["World"]; view = Parameters["View"]; projection = Parameters["Projection"];
            meshToCab = Parameters["MeshToCab"]; zBias = Parameters["ZBias"];
            surface = Parameters["Surface"]; alpha = Parameters["AlphaCutoff"];
            positions = Parameters["PositionRange"]; directions = Parameters["DirectionCone"]; colors = Parameters["LampColor"];
            cabMin = Parameters["CabMin"]; cabMax = Parameters["CabMax"];
        }

        internal void Draw(CabLightDraw draw, RenderItem item, ref Matrix cameraView, ref Matrix cameraProjection,
            Texture2D albedo, float alphaCutoff, SamplerState sampler)
        {
            var device = GraphicsDevice;
            var oldDepth = device.DepthStencilState;
            var oldBlend = device.BlendState;
            if (!oldDepth.DepthBufferWriteEnable) return; // Translucent window glass is not a light receiver.
            world.SetValue(item.XNAMatrix);
            view.SetValue(cameraView);
            projection.SetValue(cameraProjection);
            meshToCab.SetValue(item.XNAMatrix * draw.WorldToCab);
            zBias.SetValue(item.RenderPrimitive.ZBias);
            surface.SetValue(albedo);
            alpha.SetValue(alphaCutoff);
            device.BlendState = AddLight;
            device.DepthStencilState = DepthStencilState.DepthRead;
            for (int start = 0; start < draw.Sources.Length;)
            {
                var box = draw.Sources[start].Compartment;
                cabMin.SetValue(box.Min); cabMax.SetValue(box.Max);
                int j = 0;
                while (j < batchSize && start < draw.Sources.Length && draw.Sources[start].Compartment.Equals(box))
                {
                    var s = draw.Sources[start++];
                    pos[j] = s.PositionRange;
                    dir[j] = s.DirectionCone;
                    rgb[j] = s.Color * draw.Fade;
                    j++;
                }
                for (; j < batchSize; ++j) rgb[j] = Vector4.Zero;
                positions.SetValue(pos); directions.SetValue(dir); colors.SetValue(rgb);
                CurrentTechnique.Passes[0].Apply();
                device.SamplerStates[0] = sampler;
                item.RenderPrimitive.Draw(device);
            }
            device.DepthStencilState = oldDepth;
            device.BlendState = oldBlend;
        }
    }
}
