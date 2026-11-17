using System;
using System.IO;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SharpGLTF.Schema2;

namespace Orts.Viewer3D
{
    public class CustomGLBTrackMesh
    {
        public VertexBuffer VertexBuffer;
        public IndexBuffer IndexBuffer;
        public int PrimitiveCount;

        public VertexPositionNormalTexture[] Vertices;
        public int[] Indices;
    }

    public static class TrackGLBLoader
    {
        public static string GetGlobalTrackPath(string fileName = "ITS-Track-BG.glb")
        {
            string globalPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Content", "Tracks", fileName);
            return File.Exists(globalPath) ? globalPath : null;
        }

        public static CustomGLBTrackMesh LoadGLB(GraphicsDevice graphicsDevice, string glbFilePath)
        {
            if (string.IsNullOrEmpty(glbFilePath) || !File.Exists(glbFilePath))
                return null;

            try
            {
                var model = ModelRoot.Load(glbFilePath);
                var vertexList = new List<VertexPositionNormalTexture>();
                var indexList = new List<int>();

                foreach (var mesh in model.LogicalMeshes)
                {
                    foreach (var primitive in mesh.Primitives)
                    {
                        var posAccessor = primitive.GetVertexAccessor("POSITION");
                        if (posAccessor == null) continue;

                        var positions = posAccessor.AsVector3Array();
                        var normAccessor = primitive.GetVertexAccessor("NORMAL");
                        var normals = normAccessor != null ? normAccessor.AsVector3Array() : null;

                        var uvAccessor = primitive.GetVertexAccessor("TEXCOORD_0");
                        var texCoords = uvAccessor != null ? uvAccessor.AsVector2Array() : null;

                        int baseVertexIndex = vertexList.Count;

                        for (int i = 0; i < positions.Count; i++)
                        {
                            var p = positions[i];
                            // glTF +Z ദിശയെ Open Rails / XNA -Z ദിശയിലേക്ക് മാറ്റുന്നു (0 മുതൽ -5.0m വരെ)
                            var pos = new Vector3(p.X, p.Y, -p.Z);

                            var norm = Vector3.Up;
                            if (normals != null && normals.Count > i)
                            {
                                var n = normals[i];
                                norm = new Vector3(n.X, n.Y, -n.Z);
                            }

                            var uv = Vector2.Zero;
                            if (texCoords != null && texCoords.Count > i)
                            {
                                var t = texCoords[i];
                                uv = new Vector2(t.X, t.Y);
                            }

                            vertexList.Add(new VertexPositionNormalTexture(pos, norm, uv));
                        }

                        var indices = primitive.GetIndices();
                        if (indices != null)
                        {
                            foreach (var idx in indices)
                            {
                                indexList.Add(baseVertexIndex + (int)idx);
                            }
                        }
                    }
                }

                if (vertexList.Count == 0 || indexList.Count == 0)
                    return null;

                var vBuffer = new VertexBuffer(graphicsDevice, typeof(VertexPositionNormalTexture), vertexList.Count, BufferUsage.WriteOnly);
                vBuffer.SetData(vertexList.ToArray());

                // Stable version MonoGame compatibility: IndexElementSize-ന് പകരം typeof(int) ഉപയോഗിക്കുന്നു
                var iBuffer = new IndexBuffer(graphicsDevice, typeof(int), indexList.Count, BufferUsage.WriteOnly);
                iBuffer.SetData(indexList.ToArray());

                return new CustomGLBTrackMesh
                {
                    VertexBuffer = vBuffer,
                    IndexBuffer = iBuffer,
                    PrimitiveCount = indexList.Count / 3,
                    Vertices = vertexList.ToArray(),
                    Indices = indexList.ToArray()
                };
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning("Failed to load GLB track {0}: {1}", glbFilePath, ex.Message);
                return null;
            }
        }
    }
}
