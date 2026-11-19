using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orts.Formats.Msts;
using Orts.Simulation.RollingStocks;
using ORTS.Common;
using ORTS.Scripting.Api;

namespace Orts.Viewer3D
{
    internal sealed class PantographSpark
    {
        const float MinimumSpeedKph = 5f;
        const float ViewingDistance = 220f;
        const float NightCastIntensity = 0.78f;
        const float ContactOffsetM = 0.10f;
        const float SpriteOffsetM = 0.13f;
        const float SpriteScale = 0.62f;
        static readonly float[] CommonIntervalSeconds = { 10f, 30f, 40f };

        readonly Viewer viewer;
        readonly MSTSElectricLocomotive locomotive;
        readonly PoseableShape shape;
        readonly AnimatedPart[] contacts;
        readonly int[][] collectorNodes;
        readonly bool[] wasRaised;
        readonly SparkPulse[] contactPulses;
        readonly float wireHeight;
        readonly bool hasManualSparkLight;

        int contactIndex = -1;
        double nextBurstAt = double.NaN;
        double burstEnd;
        double nextPulseAt;
        SparkPulse movingPulse;

        internal PantographSpark(Viewer viewer, MSTSElectricLocomotive locomotive, PoseableShape shape,
            params AnimatedPart[] contacts)
        {
            this.viewer = viewer;
            this.locomotive = locomotive;
            this.shape = shape;
            this.contacts = contacts;
            collectorNodes = contacts.Select(FindCollectorNodes).ToArray();
            wasRaised = new bool[contacts.Length];
            contactPulses = new SparkPulse[contacts.Length];
            for (int i = 0; i < contacts.Length; i++)
                wasRaised[i] = IsRaisedContact(i);
            wireHeight = (float)viewer.Simulator.TRK.Tr_RouteFile.OverheadWireHeight;
            hasManualSparkLight = locomotive.Lights?.Lights.Exists(light =>
                light.Conditions.Exists(condition => condition.PantoSpark == LightSwitchCondition.On)) == true;
        }

        internal void PrepareFrame(RenderFrame frame, ElapsedTime elapsedTime)
        {
            if (elapsedTime.ClockSeconds <= 0)
                return;

            float speedKph = Math.Abs(locomotive.SpeedMpS) * 3.6f;
            bool canSpark = speedKph > MinimumSpeedKph && locomotive.CanUsePantoSpark &&
                !(hasManualSparkLight && locomotive.PantoSpark);
            double now = viewer.Simulator.GameTime;
            UpdateBurst(now, canSpark);
            bool hasContactPulse = UpdateWireContacts(now);
            bool hasMovingPulse = now < burstEnd && movingPulse.EndTime > now;
            if (!hasContactPulse && !hasMovingPulse)
                return;

            var camera = viewer.Camera;
            var position = shape.Location;
            Vector3 carCenter = camera.XnaLocation(position.WorldLocation);
            carCenter.Z = -carCenter.Z;
            if (!camera.InRange(carCenter, locomotive.CarLengthM / 2, ViewingDistance))
                return;

            float speedFactor = MathHelper.Clamp((speedKph - MinimumSpeedKph) / 115f, 0f, 1f);
            bool castLight = IsLightCastTime(viewer.Simulator.ClockTime);
            if (hasMovingPulse && contactPulses[contactIndex].EndTime <= now)
                RenderPulse(frame, contactIndex, movingPulse, now, speedFactor, castLight);
            for (int i = 0; i < contactPulses.Length; i++)
                if (contactPulses[i].EndTime > now)
                    RenderPulse(frame, i, contactPulses[i], now, speedFactor, castLight);
        }

        void RenderPulse(RenderFrame frame, int contact, SparkPulse pulse, double now, float speedFactor, bool castLight)
        {
            var camera = viewer.Camera;
            var position = shape.Location;
            Vector3 sparkPosition = Vector3.Transform(FindContactPoint(contact), position.XNAMatrix);
            sparkPosition.X += (position.TileX - camera.TileX) * 2048f;
            sparkPosition.Z -= (position.TileZ - camera.TileZ) * 2048f;

            float fade = MathHelper.Clamp((float)(pulse.EndTime - now) / 0.045f, 0f, 1f);
            float speedGain = MathHelper.Lerp(0.62f, 1f, speedFactor);
            var mstsPosition = new Vector3(sparkPosition.X, sparkPosition.Y, -sparkPosition.Z);
            if (frame.HasFogLightScattering)
                frame.AddFogLight(FogLight.Halo(sparkPosition, 0.72f,
                    new Vector4(0.64f, 0.87f, 1f, pulse.LightIntensity * fade * speedGain), 0.14f));
            // Nearby geometry can be lit even when the collector itself is outside the view.
            if (castLight)
            {
                float castRange = pulse.LightRange * MathHelper.Lerp(1f, 1.05f, speedFactor);
                if (camera.CanSee(mstsPosition, castRange, ViewingDistance))
                    frame.PantographSparkLights.Add(new LightViewer.ProjectedLight
                    {
                        Position = sparkPosition,
                        Direction = pulse.LightDirection,
                        Distance = castRange,
                        MinDotProduct = pulse.LightMinDotProduct,
                        Color = new Vector4(0.64f, 0.87f, 1f, pulse.LightIntensity * fade * speedGain * NightCastIntensity),
                    });
            }

            float sparkSize = pulse.SpriteSize * SpriteScale * MathHelper.Lerp(0.80f, 1.35f, speedFactor);
            Vector3 spritePosition = sparkPosition + Vector3.TransformNormal(Vector3.Down * SpriteOffsetM, position.XNAMatrix);
            var mstsSpritePosition = new Vector3(spritePosition.X, spritePosition.Y, -spritePosition.Z);
            if (camera.CanSee(mstsSpritePosition, sparkSize, ViewingDistance))
            {
                Matrix transform = Matrix.CreateScale(sparkSize) * Matrix.CreateRotationZ(pulse.SpriteAngle);
                transform.Translation = spritePosition;
                var material = viewer.MaterialManager.PantographSparkMaterial;
                frame.AddPrimitive(material, material.Quad, RenderPrimitiveGroup.Lights,
                    ref transform, ShapeFlags.None, pulse.SpriteIntensity * fade * speedGain);
            }
        }

        bool UpdateWireContacts(double now)
        {
            bool hasPulse = false;
            for (int i = 0; i < contacts.Length; i++)
            {
                bool raised = IsRaisedContact(i);
                if (raised && !wasRaised[i])
                    contactPulses[i] = new SparkPulse(now + RandomBetween(0.13f, 0.27f), firstContact: true);
                if (!raised)
                    contactPulses[i] = default;

                wasRaised[i] = raised;
                hasPulse |= contactPulses[i].EndTime > now;
            }
            return hasPulse;
        }

        void UpdateBurst(double now, bool canSpark)
        {
            if (!canSpark)
            {
                StopBurst(now);
                return;
            }

            if (double.IsNaN(nextBurstAt))
                nextBurstAt = now + RandomBetween(0.5f, 3f);

            if (now >= burstEnd)
            {
                if (now < nextBurstAt)
                    return;

                contactIndex = PickRaisedContact();
                if (contactIndex < 0)
                    return;

                burstEnd = now + PickIntervalSeconds();
                nextBurstAt = burstEnd + PickIntervalSeconds();
                nextPulseAt = now;
            }
            else if (!IsRaisedContact(contactIndex))
            {
                contactIndex = PickRaisedContact();
                if (contactIndex < 0)
                {
                    StopBurst(now);
                    return;
                }
                nextPulseAt = now;
            }

            if (now >= nextPulseAt)
            {
                movingPulse = new SparkPulse(Math.Min(burstEnd, now + RandomBetween(0.05f, 0.24f)));
                nextPulseAt = movingPulse.EndTime + RandomBetween(0.025f, 0.24f);
            }
        }

        static float PickIntervalSeconds()
        {
            if (Random.Shared.Next(12) == 0)
                return 60f;

            return CommonIntervalSeconds[Random.Shared.Next(CommonIntervalSeconds.Length)];
        }

        void StopBurst(double now)
        {
            if (now < burstEnd)
            {
                burstEnd = now;
                nextBurstAt = now + PickIntervalSeconds();
            }
            contactIndex = -1;
            movingPulse = default;
        }

        internal static bool IsLightCastTime(double clockTime)
        {
            double secondsOfDay = clockTime % 86400;
            if (secondsOfDay < 0)
                secondsOfDay += 86400;
            return secondsOfDay >= 18 * 3600 || secondsOfDay < 6 * 3600;
        }

        bool IsRaisedContact(int index) => index >= 0 && index < locomotive.Pantographs.List.Count &&
            collectorNodes[index].Length > 0 && locomotive.Pantographs.List[index].State == PantographState.Up &&
            (contacts[index].MaxFrame == 0 || contacts[index].AnimationKeyFraction() >= 1f);

        int PickRaisedContact()
        {
            int count = Math.Min(contacts.Length, locomotive.Pantographs.List.Count);
            Span<int> raised = stackalloc int[contacts.Length];
            int raisedCount = 0;
            for (int i = 0; i < count; i++)
                if (IsRaisedContact(i))
                    raised[raisedCount++] = i;
            return raisedCount == 0 ? -1 : raised[Random.Shared.Next(raisedCount)];
        }

        int[] FindCollectorNodes(AnimatedPart contact)
        {
            var namedCollectors = new List<int>();
            for (int index = 0; index < shape.Hierarchy.Length; index++)
            {
                string name = shape.SharedShape.MatrixNames[index];
                if (!name.Contains("TOP", StringComparison.Ordinal) && !name.Contains("HEAD", StringComparison.Ordinal) &&
                    !name.Contains("SHOE", StringComparison.Ordinal) && !name.Contains("STRIP", StringComparison.Ordinal) &&
                    !name.Contains("COLLECTOR", StringComparison.Ordinal))
                    continue;

                for (int node = index, depth = 0; node >= 0 && node < shape.Hierarchy.Length && depth < 32;
                    node = shape.Hierarchy[node], depth++)
                {
                    if (!contact.MatrixIndexes.Contains(node))
                        continue;

                    namedCollectors.Add(index);
                    break;
                }
            }
            return namedCollectors.Count > 0 ? namedCollectors.ToArray() : contact.MatrixIndexes.ToArray();
        }

        Vector3 FindContactPoint(int contact)
        {
            Vector3 highest = new Vector3(0, float.NegativeInfinity, 0);
            foreach (int index in collectorNodes[contact])
            {
                Matrix transform = Matrix.Identity;
                for (int node = index, depth = 0; node >= 0 && node < shape.Hierarchy.Length && depth < 32;
                    node = shape.Hierarchy[node], depth++)
                    transform *= shape.XNAMatrices[node];
                if (transform.Translation.Y > highest.Y)
                    highest = transform.Translation;
            }

            // Some shapes place the collector pivot below the strip at the wire.
            if (highest.Y < wireHeight - 0.35f)
                highest.Y = wireHeight;
            highest.Y -= ContactOffsetM;
            return highest;
        }

        static float RandomBetween(float min, float max) => MathHelper.Lerp(min, max, Random.Shared.NextSingle());

        readonly struct SparkPulse
        {
            public readonly double EndTime;
            public readonly float SpriteSize;
            public readonly float SpriteIntensity;
            public readonly float SpriteAngle;
            public readonly float LightRange;
            public readonly float LightIntensity;
            public readonly float LightMinDotProduct;
            public readonly Vector3 LightDirection;

            public SparkPulse(double endTime, bool firstContact = false)
            {
                EndTime = endTime;
                SpriteSize = RandomBetween(firstContact ? 0.55f : 0.26f, 1.25f);
                SpriteIntensity = RandomBetween(firstContact ? 0.72f : 0.32f, 1f);
                SpriteAngle = RandomBetween(0f, MathHelper.TwoPi);
                LightRange = RandomBetween(5.8f, 7.25f);
                LightIntensity = RandomBetween(firstContact ? 0.74f : 0.28f, 1.15f);
                LightMinDotProduct = MathF.Cos(RandomBetween(0.95f, 1.50f));
                float tilt = RandomBetween(0f, 0.30f);
                float azimuth = RandomBetween(0f, MathHelper.TwoPi);
                float horizontal = MathF.Sin(tilt);
                LightDirection = new Vector3(horizontal * MathF.Cos(azimuth), -MathF.Cos(tilt), horizontal * MathF.Sin(azimuth));
            }
        }
    }

    internal sealed class PantographSparkMaterial : Material, IDisposable
    {
        internal readonly RenderPrimitive Quad;
        readonly BasicEffect effect;

        internal PantographSparkMaterial(Viewer viewer, GraphicsDevice graphicsDevice) : base(viewer, null)
        {
            var texture = SharedTextureManager.LoadInternal(graphicsDevice, Path.Combine(viewer.ContentPath, "Pantospark.png"));
            effect = new BasicEffect(graphicsDevice)
            {
                TextureEnabled = true,
                Texture = texture,
            };
            Quad = new SparkQuad((float)texture.Height / texture.Width);
        }

        public override bool GetBlending() => true;

        public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
        {
            graphicsDevice.BlendState = BlendState.Additive;
            graphicsDevice.DepthStencilState = DepthStencilState.DepthRead;
            graphicsDevice.RasterizerState = RasterizerState.CullNone;
            graphicsDevice.SamplerStates[0] = SamplerState.LinearClamp;
        }

        public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems,
            ref Matrix view, ref Matrix projection)
        {
            Matrix billboard = Matrix.Transpose(view);
            billboard.M14 = billboard.M24 = billboard.M34 = 0;
            effect.View = view;
            effect.Projection = projection;
            foreach (var item in renderItems)
            {
                Matrix transform = item.XNAMatrix;
                Vector3 position = transform.Translation;
                transform.Translation = Vector3.Zero;
                transform *= billboard;
                transform.Translation = position;
                effect.World = transform;
                effect.Alpha = MathF.Sqrt((float)item.ItemData);
                effect.CurrentTechnique.Passes[0].Apply();
                item.RenderPrimitive.Draw(graphicsDevice);
            }
        }

        public override void ResetState(GraphicsDevice graphicsDevice)
        {
            graphicsDevice.BlendState = BlendState.Opaque;
            graphicsDevice.DepthStencilState = DepthStencilState.Default;
            graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
        }

        public void Dispose()
        {
            effect.Texture.Dispose();
            effect.Dispose();
        }

        sealed class SparkQuad : RenderPrimitive
        {
            // Align the bright core of Pantospark.png with the collector contact.
            const float CoreU = 326.5f / 633f;
            const float CoreV = 284.5f / 543f;
            readonly VertexPositionTexture[] vertices;

            internal SparkQuad(float aspectHeight)
            {
                float top = aspectHeight * CoreV;
                float bottom = top - aspectHeight;
                vertices = new[]
                {
                    new VertexPositionTexture(new Vector3(-CoreU, top, 0), Vector2.Zero),
                    new VertexPositionTexture(new Vector3(1f - CoreU, top, 0), Vector2.UnitX),
                    new VertexPositionTexture(new Vector3(-CoreU, bottom, 0), Vector2.UnitY),
                    new VertexPositionTexture(new Vector3(1f - CoreU, bottom, 0), Vector2.One),
                };
            }

            public override void Draw(GraphicsDevice graphicsDevice) =>
                graphicsDevice.DrawUserPrimitives(PrimitiveType.TriangleStrip, vertices, 0, 2);
        }
    }
}
