// Copyright 2026. GPL-3.0-or-later, as part of Open Rails.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Orts.Viewer3D
{
    /// <summary>
    /// Per-cab water state. Profiles use XNA cab coordinates in metres (MSTS Z negated).
    /// Simulation runs on the updater; immutable uploads and GPU access run on the renderer.
    /// No shared shape, animation or scenery material is modified.
    /// </summary>
    public sealed class CabRain : IDisposable
    {
        const int Size = 96;
        const int MaxPanes = 16;
        readonly Pane[] panes;
        readonly PoseableShape shape;
        readonly float[] water;
        readonly float[] residue;
        // Seconds since the physical blade last touched each patch of glass.
        // Encoded in mask B/A at 1/1024 s precision for landing/growth recovery.
        readonly float[] exposed;
        public bool HasVisibleWater => !disposed && pending != null && pending.HasWater;
        readonly Vector4[] origins = new Vector4[MaxPanes];
        readonly Vector4[] axesU = new Vector4[MaxPanes];
        readonly Vector4[] axesV = new Vector4[MaxPanes];
        readonly Vector4[] normals = new Vector4[MaxPanes];
        readonly Vector4[] enabled = new Vector4[MaxPanes];
        volatile Upload pending;
        Upload uploaded;
        Texture2D mask;
        double previousTime = double.NaN;
        float publishTime;
        float motionTime;
        float arrivalTime;
        float airflowDistance;
        float airflowSpeed;
        bool disposed;
        bool warnedAboutOldShader;

        // Immutable root transform captured with the geometry on the updater.
        // The renderer must not substitute the train's later live position.
        public sealed class DrawState
        {
            internal readonly CabRain Rain;
            public readonly Matrix CabWorld;
            internal DrawState(CabRain rain, Matrix cabWorld) { Rain = rain; CabWorld = cabWorld; }
        }

        public static float AirflowSpeed(float trainSpeedMpS)
        {
            if (float.IsNaN(trainSpeedMpS) || float.IsInfinity(trainSpeedMpS)) return 0;
            var speed = Math.Min(100, Math.Abs(trainSpeedMpS));
            // Visual airflow approximation, not a CFD model. Zero at standstill.
            return 0.24f * speed / (12f + speed);
        }

        sealed class Upload
        {
            public Color[] Pixels;
            public float Time;
            public float RainIntensity;
            public float ArrivalTime;
            public Vector2 Airflow;
            public bool HasWater;
        }

        sealed class Pane
        {
            public string Texture;
            public int Node;
            public Vector3 Origin, U, V, Normal;
            public Vector3 ProjectU, ProjectV;
            public float Width, Height, Tolerance;
            public Blade[] Blades;
            public Vector2 Project(Vector3 point)
            {
                var d = point - Origin;
                return new Vector2(Vector3.Dot(d, ProjectU), Vector3.Dot(d, ProjectV));
            }
        }

        sealed class Blade
        {
            public int Node;
            public Vector3 A, B;
            public Vector2 PreviousA, PreviousB;
            public bool HasPrevious;
            public float Width;
        }

        CabRain(PoseableShape shape, Pane[] panes)
        {
            this.shape = shape;
            this.panes = panes;
            water = new float[Size * Size * panes.Length];
            residue = new float[water.Length];
            exposed = new float[water.Length];
            for (var i = 0; i < panes.Length; i++)
            {
                var p = panes[i];
                origins[i] = new Vector4(p.Origin, p.Tolerance);
                axesU[i] = new Vector4(p.ProjectU, p.Width);
                axesV[i] = new Vector4(p.ProjectV, p.Height);
                normals[i] = new Vector4(p.Normal, 0);
            }
        }

        /// <summary>
        /// Convert the weather controller's configured precipitation range to the
        /// shader's 0..3 range. Never assume a fixed 0.010 PPSPM2 scale: custom
        /// versions may use ranges such as 3.5..14 instead of upstream units.
        /// Positive legacy activity values below the configured minimum retain
        /// a light-rain floor. Zero rain and snow still produce zero deposition.
        /// </summary>
        public static float NormalizePrecipitation(float intensity, float minimum, float maximum, float liquidity)
        {
            if (!(intensity > 0) || !(liquidity > 0) || !(maximum > minimum)) return 0;
            var fraction = MathHelper.Clamp((intensity - minimum) / (maximum - minimum), 0, 1);
            return (0.25f + 2.75f * fraction) * MathHelper.Clamp(liquidity, 0, 1);
        }

        public static CabRain Load(PoseableShape shape, string shapePath)
        {
            var path = shapePath + ".rain.xml";
            var packaged = Path.Combine(ORTS.Common.ApplicationInfo.ProcessDirectory, "Content", Path.GetFileName(path));
            bool hasSidecar = File.Exists(path);
            if (!hasSidecar) path = packaged;
            if (shape == null || !File.Exists(path)) return null;
            try
            {
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
                using (var reader = XmlReader.Create(path, settings))
                {
                    var root = XDocument.Load(reader).Root;
                    if (root == null || root.Name != "CabRain" || (string)root.Attribute("version") != "1")
                        throw new FormatException("Expected CabRain version 1.");
                    var nodes = root.Elements("Pane").ToArray();
                    // The original WAP-7 profile was also installed beside the model.
                    // Extend that stock copy when its four windshield definitions match.
                    if (hasSidecar && nodes.Length == 4 && File.Exists(packaged))
                    {
                        using var packagedReader = XmlReader.Create(packaged, settings);
                        var stock = XDocument.Load(packagedReader).Root?.Elements("Pane").ToArray();
                        if (stock != null && stock.Length > nodes.Length &&
                            nodes.Zip(stock, (local, bundled) => XNode.DeepEquals(local, bundled)).All(matches => matches))
                            nodes = stock;
                    }
                    if (nodes.Length < 1 || nodes.Length > MaxPanes)
                        throw new FormatException($"Profiles must contain one to {MaxPanes} panes.");
                    var panes = new List<Pane>();
                    foreach (var node in nodes)
                    {
                        var p = new Pane
                        {
                            Texture = Path.GetFileNameWithoutExtension(Required(node, "texture")),
                            Node = -1,
                            Origin = Vector(node, "origin"), U = Vector(node, "u"), V = Vector(node, "v"),
                            Tolerance = Number(node, "tolerance", 0.025f)
                        };
                        if (node.Attribute("node") != null)
                        {
                            var name = Required(node, "node");
                            p.Node = shape.SharedShape.MatrixNames.FindIndex(n =>
                                string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
                            if (p.Node < 0) throw new FormatException("Unknown pane node: " + name);
                        }
                        p.Width = p.U.Length(); p.Height = p.V.Length();
                        if (p.Width < 0.05f || p.Width > 10 || p.Height < 0.05f || p.Height > 10
                            || Math.Abs(Vector3.Dot(p.U / p.Width, p.V / p.Height)) > 0.01f
                            || p.Tolerance <= 0 || p.Tolerance > 0.15f)
                            throw new FormatException("Invalid pane size, orthogonality or tolerance.");
                        p.ProjectU = p.U / p.U.LengthSquared();
                        p.ProjectV = p.V / p.V.LengthSquared();
                        p.Normal = Vector3.Normalize(Vector3.Cross(p.U, p.V));
                        var blades = new List<Blade>();
                        foreach (var b in node.Elements("Blade"))
                        {
                            var name = Required(b, "node");
                            var index = shape.SharedShape.MatrixNames.FindIndex(n =>
                                string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
                            if (index < 0) throw new FormatException("Unknown blade node: " + name);
                            var blade = new Blade { Node = index, A = Vector(b, "a"), B = Vector(b, "b"),
                                Width = Number(b, "width", 0.02f) };
                            if (Vector3.Distance(blade.A, blade.B) < 0.01f || blade.Width < 0.002f || blade.Width > 0.15f)
                                throw new FormatException("Invalid blade length or width.");
                            blades.Add(blade);
                        }
                        if (blades.Count > 8) throw new FormatException("At most eight blades per pane.");
                        p.Blades = blades.ToArray();
                        panes.Add(p);
                    }
                    Trace.TraceInformation("Cab rain enabled for {0} ({1} panes).", Path.GetFileName(shapePath), panes.Count);
                    return new CabRain(shape, panes.ToArray());
                }
            }
            catch (Exception error) when (error is IOException || error is XmlException
                || error is FormatException || error is UnauthorizedAccessException || error is OverflowException)
            {
                Trace.TraceWarning("Cab rain disabled for {0}: {1}", path, error.Message);
                return null;
            }
        }

        static string Required(XElement node, string name)
        {
            var text = (string)node.Attribute(name);
            if (string.IsNullOrWhiteSpace(text)) throw new FormatException("Missing " + name);
            return text;
        }

        static float Parse(string text)
        {
            var n = float.Parse(text, CultureInfo.InvariantCulture);
            if (float.IsNaN(n) || float.IsInfinity(n)) throw new FormatException("Non-finite number.");
            return n;
        }

        static float Number(XElement node, string name, float fallback)
        {
            return node.Attribute(name) == null ? fallback : Parse(Required(node, name));
        }

        static Vector3 Vector(XElement node, string name)
        {
            var values = Required(node, name).Split(new[] { ' ', ',', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (values.Length != 3) throw new FormatException(name + " needs three coordinates.");
            return new Vector3(Parse(values[0]), Parse(values[1]), Parse(values[2]));
        }

        bool MatrixFor(int node, out Matrix matrix)
        {
            matrix = Matrix.Identity;
            var steps = 0;
            while (node >= 0 && node < shape.XNAMatrices.Length && node < shape.Hierarchy.Length
                && steps++ < shape.XNAMatrices.Length)
            {
                matrix *= shape.XNAMatrices[node];
                node = shape.Hierarchy[node];
            }
            return node == -1;
        }

        /// <summary>Call after the existing cab animation updates, using simulator time.</summary>
        public void Update(double time, float rainIntensity, float trainSpeedMpS = 0)
        {
            var elapsed = double.IsNaN(previousTime) ? 0 : time - previousTime;
            previousTime = time;
            if (elapsed < 0 || elapsed > 0.25)
                foreach (var p in panes) foreach (var b in p.Blades) b.HasPrevious = false;
            if (elapsed < 0) { Array.Clear(water, 0, water.Length); Array.Clear(residue, 0, residue.Length); Array.Clear(exposed, 0, exposed.Length); motionTime = 0; arrivalTime = 0; airflowDistance = 0; airflowSpeed = 0; publishTime = 1; }
            var dt = (float)Math.Max(0, Math.Min(60, elapsed));
            motionTime = (motionTime + dt) % 3600f;
            var targetAirflow = AirflowSpeed(trainSpeedMpS);
            airflowSpeed += (targetAirflow - airflowSpeed) * (1 - (float)Math.Exp(-dt * 3f));
            airflowDistance = (airflowDistance + dt * airflowSpeed) % 4096f;
            // Only contact with a moving blade clears a patch. Rain can refill
            // it immediately afterward, including before the return stroke.
            var rain = MathHelper.Clamp(rainIntensity, 0, 3);
            // A separate deposition clock freezes when liquid precipitation is zero.
            arrivalTime = (arrivalTime + dt * rain) % 3600f;
            var decay = (float)Math.Exp(-dt * (rain > 0 ? 0.006f : 0.12f));
            var fill = 1 - (float)Math.Exp(-dt * rain * 0.18f);
            var filmDecay = (float)Math.Exp(-dt * 1.4f);
            for (var k = 0; k < water.Length; k++)
            {
                water[k] = MathHelper.Clamp(water[k] * decay + (1 - water[k]) * fill, 0, 1);
                residue[k] *= filmDecay;
                exposed[k] = Math.Min(63.999f, exposed[k] + dt);
            }

            for (var i = 0; i < panes.Length; i++)
            {
                var p = panes[i];
                foreach (var b in p.Blades)
                {
                    Matrix transform;
                    if (!MatrixFor(b.Node, out transform)) { b.HasPrevious = false; continue; }
                    var a = p.Project(Vector3.Transform(b.A, transform));
                    var c = p.Project(Vector3.Transform(b.B, transform));
                    // A stationary or parked blade must not continuously erase newly arriving rain.
                    if (dt > 0 && b.HasPrevious &&
                        (Vector2.DistanceSquared(a, b.PreviousA) + Vector2.DistanceSquared(c, b.PreviousB)) > 0.00000001f)
                        ClearSweep(i, p, b.PreviousA, b.PreviousB, a, c, b.Width);
                    b.PreviousA = a; b.PreviousB = c; b.HasPrevious = true;
                }
            }
            publishTime += dt;
            if (pending == null || publishTime >= 1f / 30f || Math.Abs(pending.RainIntensity - rain) > 0.0001f)
            {
                var pixels = new Color[water.Length];
                var hasWater = false;
                for (var i = 0; i < pixels.Length; i++)
                {
                    var age = Math.Min(65535, (int)Math.Round(exposed[i] * 1024f));
                    pixels[i] = new Color((byte)Math.Round(water[i] * 255f),
                        (byte)Math.Round(residue[i] * 255f), (byte)(age >> 8), (byte)(age & 255));
                    hasWater |= water[i] > 0.004f || residue[i] > 0.004f;
                }
                pending = new Upload { Pixels = pixels, Time = motionTime, RainIntensity = rain, ArrivalTime = arrivalTime, Airflow = new Vector2(airflowDistance, airflowSpeed), HasWater = hasWater };
                publishTime = 0;
            }
        }

        void ClearSweep(int pane, Pane p, Vector2 oldA, Vector2 oldB, Vector2 a, Vector2 b, float width)
        {
            // Rasterize the ruled surface between the previous and current physical blade segments.
            // Endpoints are projected onto the glass plane, not onto a screen overlay.
            var travelA = new Vector2((a.X - oldA.X) * p.Width, (a.Y - oldA.Y) * p.Height);
            var travelB = new Vector2((b.X - oldB.X) * p.Width, (b.Y - oldB.Y) * p.Height);
            var travel = Math.Max(travelA.Length(), travelB.Length());
            var steps = Math.Min(128, Math.Max(1, (int)Math.Ceiling(travel / Math.Min(p.Width, p.Height) * Size * 2)));
            var radius = width * 0.5f + Math.Max(p.Width, p.Height) / Size * 0.7f;
            for (var step = 0; step <= steps; step++)
            {
                var t = (float)step / steps;
                var start = Vector2.Lerp(oldA, a, t);
                var end = Vector2.Lerp(oldB, b, t);
                var x0 = Math.Max(0, (int)Math.Floor((Math.Min(start.X, end.X) - radius / p.Width) * Size));
                var x1 = Math.Min(Size - 1, (int)Math.Ceiling((Math.Max(start.X, end.X) + radius / p.Width) * Size));
                var y0 = Math.Max(0, (int)Math.Floor((Math.Min(start.Y, end.Y) - radius / p.Height) * Size));
                var y1 = Math.Min(Size - 1, (int)Math.Ceiling((Math.Max(start.Y, end.Y) + radius / p.Height) * Size));
                var aa = new Vector2(start.X * p.Width, start.Y * p.Height);
                var bb = new Vector2(end.X * p.Width, end.Y * p.Height);
                var ab = bb - aa;
                var length = ab.LengthSquared();
                for (var y = y0; y <= y1; y++) for (var x = x0; x <= x1; x++)
                {
                    var point = new Vector2((x + 0.5f) / Size * p.Width, (y + 0.5f) / Size * p.Height);
                    var along = length > 0 ? MathHelper.Clamp(Vector2.Dot(point - aa, ab) / length, 0, 1) : 0;
                    if (Vector2.DistanceSquared(point, aa + ab * along) <= radius * radius)
                    {
                        var cell = (pane * Size + y) * Size + x;
                        // Only leave a faint film where the blade displaced actual water.
                        residue[cell] = Math.Max(residue[cell], water[cell] * 0.65f);
                        water[cell] = 0;
                        exposed[cell] = 0;
                    }
                }
            }
        }

        /// <summary>Render-thread only. Bind before pass.Apply for each matching glass primitive.</summary>
        public void Bind(Effect shader, GraphicsDevice device, string texturePath, Matrix cabWorld,
            int primitiveNode, Matrix primitiveWorld, Texture2D dropletAtlas)
        {
            shader.Parameters["CabRainPaneCount"]?.SetValue(0);
            if (disposed || shader.Parameters["CabRainPaneCount"] == null) return;
            if (shader.Parameters["CabRainIntensity"] == null || shader.Parameters["CabRainArrivalTime"] == null
                || shader.Parameters["CabRainSceneAvailable"] == null || shader.Parameters["CabRainVisibilityStrength"] == null || shader.Parameters["CabRainDropRecovery"] == null || shader.Parameters["CabRainAirflow"] == null)
            {
                if (!warnedAboutOldShader)
                {
                    Trace.TraceWarning("Cab rain: outdated SceneryShader.mgfx loaded. Rebuild SceneryShader.fx or install the matching compiled shader in the running program's Content folder.");
                    warnedAboutOldShader = true;
                }
                return;
            }
            var texture = Path.GetFileNameWithoutExtension(texturePath ?? "");
            bool nodeLocal = primitiveNode >= 0 && panes.Any(p => p.Node == primitiveNode &&
                string.Equals(texture, p.Texture, StringComparison.OrdinalIgnoreCase));
            var any = false;
            for (var i = 0; i < panes.Length; i++)
            {
                var pane = panes[i];
                var matches = pane.Node == (nodeLocal ? primitiveNode : -1) &&
                    string.Equals(texture, pane.Texture, StringComparison.OrdinalIgnoreCase);
                enabled[i] = new Vector4(matches ? 1 : 0, 0, 0, 0);
                any |= matches;
            }
            if (!any) return;
            var upload = pending;
            if (upload == null) return;
            if (mask == null || mask.IsDisposed)
            {
                mask = new Texture2D(device, Size, Size * panes.Length, false, SurfaceFormat.Color);
                uploaded = null;
            }
            if (!ReferenceEquals(upload, uploaded)) { mask.SetData(upload.Pixels); uploaded = upload; }
            // Use the same animated transform as the glass mesh so the drops stay on the door.
            shader.Parameters["CabRainWorldToCab"].SetValue(Matrix.Invert(nodeLocal ? primitiveWorld : cabWorld));
            shader.Parameters["CabRainOrigins"].SetValue(origins);
            shader.Parameters["CabRainAxesU"].SetValue(axesU);
            shader.Parameters["CabRainAxesV"].SetValue(axesV);
            shader.Parameters["CabRainNormals"].SetValue(normals);
            shader.Parameters["CabRainEnabled"].SetValue(enabled);
            shader.Parameters["CabRainMaskTexture"].SetValue(mask);
            shader.Parameters["CabRainDropAtlas"]?.SetValue(dropletAtlas);
            shader.Parameters["CabRainTime"].SetValue(upload.Time);
            shader.Parameters["CabRainIntensity"]?.SetValue(upload.RainIntensity);
            shader.Parameters["CabRainVisibilityStrength"].SetValue(1f);
            shader.Parameters["CabRainDropRecovery"].SetValue(1f);
            shader.Parameters["CabRainAirflow"].SetValue(upload.Airflow);
            shader.Parameters["CabRainArrivalTime"]?.SetValue(upload.ArrivalTime);
            shader.Parameters["CabRainPaneCount"].SetValue(panes.Length);
        }

        public void Dispose()
        {
            disposed = true;
            mask?.Dispose();
            mask = null;
        }
    }
}
