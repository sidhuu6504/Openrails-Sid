// COPYRIGHT 2010, 2011, 2012, 2013, 2014 by the Open Rails project.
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

// Uncomment either or both of these for debugging information about lights.
//#define DEBUG_LIGHT_STATES
//#define DEBUG_LIGHT_TRANSITIONS
//#define DEBUG_LIGHT_CONE
//#define DEBUG_LIGHT_CONE_FULL

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orts.Formats.Msts;
using Orts.Simulation.Physics;
using Orts.Simulation.RollingStocks;
using Orts.Simulation.RollingStocks.SubSystems;
using Orts.Viewer3D.Processes;
using Orts.Viewer3D.RollingStock;
using ORTS.Common;
using ORTS.Scripting.Api;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Orts.Viewer3D
{
    public class LightViewer
    {
        // Scene-wide cap, applied by SharedMaterialManager after distance sorting.
        public const int MaxProjectedLights = 128;

        public struct ProjectedLight
        {
            public Vector3 Position;
            public Vector3 Direction;
            public float Distance;
            public float MinDotProduct;
            public Vector4 Color;
            public bool IsHeadlight;
            public bool IsCoupledSpill;
        }

        public sealed class ProjectedLightFrame
        {
            public readonly int TileX;
            public readonly int TileZ;
            public readonly ProjectedLight[] Lights;
            public ProjectedLightFrame(int tileX, int tileZ, ProjectedLight[] lights)
            {
                TileX = tileX;
                TileZ = tileZ;
                Lights = lights;
            }
        }

        // Publish immutable snapshots: the updater must not overwrite arrays read by rendering.
        public volatile ProjectedLightFrame ProjectedLights =
            new ProjectedLightFrame(0, 0, new ProjectedLight[0]);

        readonly Viewer Viewer;
        readonly TrainCar Car;
        readonly TrainCarViewer CarViewer;
        readonly Material LightGlowMaterial;
        readonly bool hasAuthoredDimBeam;
        readonly Material LightConeMaterial;
        readonly List<int> animatedLightShapes = new List<int>();
        readonly List<ProjectedLight> projectedLights = new List<ProjectedLight>();
        readonly List<FogLight> fogBeams = new List<FogLight>();

        public int TrainHeadlight;
        public bool CarIsReversed;
        public bool CarIsFirst;
        public bool CarIsLast;
        public bool Penalty;
        public bool CarIsPlayer;
        public bool CarInService;
        public bool IsDay;
        public WeatherType Weather;
        public bool CarCoupledFront;
        public bool CarCoupledRear;
        public bool CarBatteryOn;
        public bool BrakeOn;
        public int ReverserState;
        public bool LeftDoorOpen;
        public bool RightDoorOpen;
        public bool HornOn;
        public bool BellOn;
        public int MU;

        // Independent light switches, cached for condition change detection.
        public bool WhiteMarker;
        public bool RedMarker;
        internal bool IndependentCabLights;
        bool rearCabActive;
        bool inactiveWhiteMarker;
        bool inactiveRedMarker;
        int inactiveHeadlight;

        internal bool UsesCabLightState(Light light, LightCondition condition) =>
            IndependentCabLights && light.States.Count > 0 &&
            (condition.WhiteMarker != LightSwitchCondition.Ignore || condition.RedMarker != LightSwitchCondition.Ignore ||
             (condition.Headlight != LightHeadlightCondition.Ignore &&
              condition.FlasherLight == LightSwitchCondition.Ignore &&
              condition.PantoSpark == LightSwitchCondition.Ignore &&
              condition.TorchSignal == LightSwitchCondition.Ignore &&
              condition.DepartureSignal == LightSwitchCondition.Ignore));

        bool IsInactiveCabLight(Light light)
        {
            // INC Unit/Coupling describes the consist, not the switch's physical end.
            // In particular, red marker definitions can use the opposite Unit from white.
            float z = light.States[0].Position.Z;
            bool rear = z < 0f || (z == 0f && light.Conditions.Any(condition =>
                condition.Unit == LightUnitCondition.FirstRev || condition.Unit == LightUnitCondition.Last));
            return rear != rearCabActive;
        }

        internal int HeadlightFor(Light light, bool fromCab) =>
            fromCab && IsInactiveCabLight(light) ? inactiveHeadlight : TrainHeadlight;

        internal bool WhiteMarkerFor(Light light, bool fromCab) =>
            fromCab && IsInactiveCabLight(light) ? inactiveWhiteMarker : WhiteMarker;

        internal bool RedMarkerFor(Light light, bool fromCab) =>
            fromCab && IsInactiveCabLight(light) ? inactiveRedMarker : RedMarker;

        public bool FlasherLight;
        public bool PantoSpark;
        public bool TorchSignal;
        public bool DepartureSignal;


        // Caching for shape object world coordinate matricies
        public Dictionary<int, Matrix> ShapeXNATranslations = new Dictionary<int, Matrix>();

        public bool IsLightConeActive { get { return ActiveLightCone != null; } }
        List<LightPrimitive> LightPrimitives = new List<LightPrimitive>();

        LightConePrimitive ActiveLightCone;
        bool allowPantographCast;
        public bool HasLightCone;
        public float LightConeFadeIn;
        public float LightConeFadeOut;
        public Vector3 LightConePosition;
        public Vector3 LightConeDirection;
        internal const float HeadlightCastScale = 0.75f;
        internal const float HeadlightDipDegrees = 3f;
        static readonly float HeadlightDipSin = MathF.Sin(MathHelper.ToRadians(HeadlightDipDegrees));
        static readonly float HeadlightDipCos = MathF.Cos(MathHelper.ToRadians(HeadlightDipDegrees));
        public float LightConeDistance;
        public float LightConeMinDotProduct;
        public Vector4 LightConeColor;

        public LightViewer(Viewer viewer, TrainCar car, TrainCarViewer carViewer)
        {
            Viewer = viewer;
            Car = car;
            CarViewer = carViewer;

            LightGlowMaterial = viewer.MaterialManager.Load("LightGlow", DefineFullTexturePath(Car.Lights.GeneralLightGlowGraphic));
            hasAuthoredDimBeam = Car.Lights.Lights.Any(light => light.Type == LightType.Cone &&
                light.States.Count > 0 && light.States[0].Radius >= 20f &&
                light.Conditions.Any(condition => condition.Headlight == LightHeadlightCondition.Dim ||
                    condition.Headlight == LightHeadlightCondition.DimBright));
            LightConeMaterial = viewer.MaterialManager.Load("LightCone");

            UpdateState();
            if (Car.Lights != null)
            {
                foreach (var light in Car.Lights.Lights)
                {
                    switch (light.Type)
                    {
                        case LightType.Glow:
                            LightPrimitives.Add(new LightGlowPrimitive(this, Viewer.RenderProcess, light));
                            if (light.Graphic != null)
                                (LightPrimitives.Last() as LightGlowPrimitive).SpecificGlowMaterial = viewer.MaterialManager.Load("LightGlow", DefineFullTexturePath(light.Graphic, true));
                            else
                                (LightPrimitives.Last() as LightGlowPrimitive).SpecificGlowMaterial = LightGlowMaterial;
                            break;
                        case LightType.Cone:
                            LightPrimitives.Add(new LightConePrimitive(this, Viewer.RenderProcess, light));
                            break;
                    }

                    // Initialization step for light shape attachment, can't do this step in LightCollection
                    if (light.ShapeIndex != -1)
                    {
                        if (light.ShapeIndex < 0 || light.ShapeIndex >= (CarViewer as MSTSWagonViewer).TrainCarShape.XNAMatrices.Count())
                        {
                            Trace.TraceWarning("Light in car {0} has invalid shape index defined, shape index {1} does not exist",
                                (Car as MSTSWagon).WagFilePath, light.ShapeIndex);
                            light.ShapeIndex = 0;
                        }
                    }
                    else
                    {
                        if (light.ShapeHierarchy != null)
                        {
                            if ((CarViewer as MSTSWagonViewer).TrainCarShape.SharedShape.MatrixNames.Contains(light.ShapeHierarchy))
                            {
                                light.ShapeIndex = (CarViewer as MSTSWagonViewer).TrainCarShape.SharedShape.MatrixNames.IndexOf(light.ShapeHierarchy);
                            }
                            else
                            {
                                Trace.TraceWarning("Light in car {0} has invalid shape index defined, shape name {1} does not exist",
                                    (Car as MSTSWagon).WagFilePath, light.ShapeHierarchy);
                                light.ShapeIndex = 0;
                            }
                        }
                        else
                            light.ShapeIndex = 0;
                    }

                    if (!ShapeXNATranslations.ContainsKey(light.ShapeIndex))
                        ShapeXNATranslations.Add(light.ShapeIndex, Matrix.Identity);
                }
            }
            HasLightCone = LightPrimitives.Any(lm => lm is LightConePrimitive);
#if DEBUG_LIGHT_STATES
            Console.WriteLine();
#endif

            allowPantographCast = CanCastPantographLight();
            UpdateActiveLightCone();
        }

        string DefineFullTexturePath(string textureName, bool searchSpecificTexture = false)
        {
            if (File.Exists(Path.Combine(Path.GetDirectoryName(Car.WagFilePath), textureName)))
                return Path.Combine(Path.GetDirectoryName(Car.WagFilePath), textureName);
            if (searchSpecificTexture)
                Trace.TraceWarning("Could not find light graphic {0} at {1}", textureName, Path.Combine(Path.GetDirectoryName(Car.WagFilePath), textureName));
            if (File.Exists(Path.Combine(Viewer.ContentPath, textureName)))
                return Path.Combine(Viewer.ContentPath, textureName);
            return Path.Combine(Viewer.ContentPath, "LightGlow.png");
        }

        void UpdateActiveLightCone()
        {
            var newLightCone = LightPrimitives.OfType<LightConePrimitive>()
                .FirstOrDefault(cone => cone.Enabled && (allowPantographCast || !cone.IsPantographSpark));

            // Fade-in should be NEW headlight.
            if ((ActiveLightCone == null) && (newLightCone != null))
                LightConeFadeIn = newLightCone.Light.FadeIn;
            else
                LightConeFadeIn = 0;

            // Fade-out should be OLD headlight.
            if (ActiveLightCone != null && newLightCone == null && (allowPantographCast || !ActiveLightCone.IsPantographSpark))
                LightConeFadeOut = ActiveLightCone.Light.FadeOut;
            else
                LightConeFadeOut = 0;

#if DEBUG_LIGHT_STATES
            if (ActiveLightCone != null)
                Console.WriteLine("Old headlight: index = {0}, fade-in = {1:F1}, fade-out = {2:F1}, position = {3}, angle = {4:F1}, radius = {5:F1}", ActiveLightCone.Light.Index, ActiveLightCone.Light.FadeIn, ActiveLightCone.Light.FadeOut, ActiveLightCone.Light.States[0].Position, ActiveLightCone.Light.States[0].Angle, ActiveLightCone.Light.States[0].Radius);
            else
                Console.WriteLine("Old headlight: <none>");
            if (newLightCone != null)
                Console.WriteLine("New headlight: index = {0}, fade-in = {1:F1}, fade-out = {2:F1}, position = {3}, angle = {4:F1}, radius = {5:F1}", newLightCone.Light.Index, newLightCone.Light.FadeIn, newLightCone.Light.FadeOut, newLightCone.Light.States[0].Position, newLightCone.Light.States[0].Angle, newLightCone.Light.States[0].Radius);
            else
                Console.WriteLine("New headlight: <none>");
            if ((ActiveLightCone != null) || (newLightCone != null))
            {
                Console.WriteLine("Headlight changed from {0} to {1}, fade-in = {2:F1}, fade-out = {3:F1}", ActiveLightCone != null ? ActiveLightCone.Light.Index.ToString() : "<none>", newLightCone != null ? newLightCone.Light.Index.ToString() : "<none>", LightConeFadeIn, LightConeFadeOut);
                Console.WriteLine();
            }
#endif

            ActiveLightCone = newLightCone;
        }

        internal readonly struct CoupledFace
        {
            internal readonly Vector3 Center;
            internal readonly Vector3 Outward;
            internal readonly float Radius;

            internal CoupledFace(TrainCar car, Matrix location, Vector3 toward)
            {
                Outward = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, location));
                if (Vector3.Dot(Outward, toward - location.Translation) < 0f)
                    Outward = -Outward;

                float bodyLength = car.CarBodyLengthM > 0f ? car.CarBodyLengthM : car.CarLengthM;
                float bodyHeight = MathF.Max(1f, car.CarHeightM - TrainCar.BogieHeightM);
                Vector3 lift = Vector3.TransformNormal(Vector3.UnitY, location);
                Center = location.Translation + Outward * (0.5f * bodyLength)
                    + lift * (TrainCar.BogieHeightM + 0.36f * bodyHeight);
                Radius = 0.44f * MathF.Max(car.CarWidthM, bodyHeight);
            }

            internal float ClipBeam(Vector3 position, ref Vector3 direction, float length)
            {
                // In the coupler gap align the short shaft's end cap with the receiving wall.
                direction = -Outward;
                return MathHelper.Clamp(Vector3.Dot(Center - position, direction) - 0.03f, 0f, length);
            }
        }

        internal CoupledFace? GetCoupledFace(float localDirectionZ, out CoupledFace emittingFace)
        {
            emittingFace = default;
            var cars = Car.Train?.Cars;
            if (cars == null || cars.Count < 2 || MathF.Abs(localDirectionZ) <= 0.1f)
                return null;

            bool towardAhead = (localDirectionZ < 0f) != Car.Flipped;
            if ((towardAhead ? cars[0] : cars[cars.Count - 1]) == Car)
                return null;
            var neighbour = towardAhead ? Car.CarAhead : Car.CarBehind;
            if (neighbour?.Train != Car.Train)
            {
                int index = cars.IndexOf(Car);
                int adjacent = index + (towardAhead ? -1 : 1);
                if (index < 0 || adjacent < 0 || adjacent >= cars.Count)
                    return null;
                neighbour = cars[adjacent];
            }

            var ownPosition = Car.WorldPosition;
            var otherPosition = neighbour.WorldPosition;
            int tileX = Viewer.Camera.TileX;
            int tileZ = Viewer.Camera.TileZ;
            Matrix own = ownPosition.XNAMatrix * Matrix.CreateTranslation(
                (ownPosition.TileX - tileX) * 2048f, 0f, -(ownPosition.TileZ - tileZ) * 2048f);
            Matrix other = otherPosition.XNAMatrix * Matrix.CreateTranslation(
                (otherPosition.TileX - tileX) * 2048f, 0f, -(otherPosition.TileZ - tileZ) * 2048f);
            emittingFace = new CoupledFace(Car, own, other.Translation);
            return new CoupledFace(neighbour, other, own.Translation);
        }

        void AddCoupledLight(CoupledFace face, Vector4 color, float intensity)
        {
            color.W *= intensity;
            projectedLights.Add(new ProjectedLight
            {
                Position = face.Center,
                Direction = face.Outward,
                Distance = face.Radius,
                Color = color,
                IsCoupledSpill = true,
            });
        }

        public void PrepareFrame(RenderFrame frame, ElapsedTime elapsedTime)
        {
            bool lightStateChanged = UpdateState();
            if (lightStateChanged)
            {
                foreach (var lightPrimitive in LightPrimitives)
                    lightPrimitive.UpdateState(this);
#if DEBUG_LIGHT_STATES
                Console.WriteLine();
#endif
            }

            bool canCast = CanCastPantographLight();
            if (lightStateChanged || allowPantographCast != canCast)
            {
                allowPantographCast = canCast;
                UpdateActiveLightCone();
            }

            foreach (var lightPrimitive in LightPrimitives)
                lightPrimitive.PrepareFrame(frame, elapsedTime);

            var trainCarShape = (CarViewer as MSTSWagonViewer).TrainCarShape;

            int dTileX = trainCarShape.Location.TileX - Viewer.Camera.TileX;
            int dTileZ = trainCarShape.Location.TileZ - Viewer.Camera.TileZ;
            Matrix xnaDTileTranslation = Matrix.CreateTranslation(dTileX * 2048, 0, -dTileZ * 2048);  // object is offset from camera this many tiles
            xnaDTileTranslation = trainCarShape.Location.XNAMatrix * xnaDTileTranslation;

            Vector3 mstsLocation = new Vector3(xnaDTileTranslation.Translation.X, xnaDTileTranslation.Translation.Y, -xnaDTileTranslation.Translation.Z);

            // Snapshot the keys so the dictionary values can be updated during iteration.
            animatedLightShapes.Clear();
            animatedLightShapes.AddRange(ShapeXNATranslations.Keys);
            int maxDepth = trainCarShape.Hierarchy.Max();
            foreach (int index in animatedLightShapes)
            {
                Matrix res = trainCarShape.XNAMatrices[index];
                int hIndex = trainCarShape.Hierarchy[index];

                int i = 0;

                // Transform the matrix repeatedly for all of its parents
                while (hIndex > -1 && hIndex < trainCarShape.Hierarchy.Length && i < maxDepth)
                {
                    res = res * trainCarShape.XNAMatrices[hIndex];
                    // Prevent potential infinite loop due to faulty hierarchy definition
                    if (hIndex != trainCarShape.Hierarchy[hIndex])
                        hIndex = trainCarShape.Hierarchy[hIndex];
                    else
                        break;

                    i++;
                }

                ShapeXNATranslations[index] = res * xnaDTileTranslation;
            }

            float objectRadius = 20; // Even more arbitrary.
            float objectViewingDistance = Viewer.Settings.ViewingDistance; // Arbitrary.
            bool drawGlows = Viewer.Camera.CanSee(mstsLocation, objectRadius, objectViewingDistance);
            bool scatterGlows = frame.HasFogLightScattering && Viewer.Camera.InRange(mstsLocation, objectRadius, 450f);

#if DEBUG_LIGHT_CONE
            foreach (var lightPrimitive in LightPrimitives)
                if (lightPrimitive.Enabled || lightPrimitive.FadeOut)
                    if (lightPrimitive is LightConePrimitive debugCone && (allowPantographCast || !debugCone.IsPantographSpark))
                            frame.AddPrimitive(LightConeMaterial, lightPrimitive, RenderPrimitiveGroup.Lights, ref xnaDTileTranslation);
#endif

            // Every enabled cone contributes independently, including fade-out and animated states.
            projectedLights.Clear();
            fogBeams.Clear();
            foreach (var primitive in LightPrimitives)
            {
                var cone = primitive as LightConePrimitive;
                if (cone == null || (!cone.Enabled && !cone.FadeOut) || cone.Fade.X <= 0 ||
                    (cone.IsPantographSpark && !allowPantographCast))
                    continue;
                Matrix lightMatrix;
                if (!ShapeXNATranslations.TryGetValue(cone.Light.ShapeIndex, out lightMatrix))
                    lightMatrix = xnaDTileTranslation;
                var direction = Vector3.TransformNormal(
                    Vector3.Lerp(cone.Direction1, cone.Direction2, cone.Fade.Y), lightMatrix);
                float range = MathHelper.Lerp(cone.Distance1, cone.Distance2, cone.Fade.Y);
                float lengthSquared = direction.LengthSquared();
                if (float.IsNaN(range) || float.IsInfinity(range) || range <= 0 ||
                    float.IsNaN(lengthSquared) || float.IsInfinity(lengthSquared) || lengthSquared < 0.000001f)
                    continue;
                direction.Normalize();
                var color = Vector4.Lerp(cone.Color1, cone.Color2, cone.Fade.Y);
                color.W *= MathHelper.Clamp(cone.Fade.X, 0, 1);
                var fogColor = color;
                var position = Vector3.Transform(Vector3.Lerp(cone.Position1, cone.Position2, cone.Fade.Y), lightMatrix);
                float halfAngle = MathHelper.Lerp(cone.Angle1, cone.Angle2, cone.Fade.Y);
                // Reference build: classify by the authored first-state radius.
                bool isMarkerLight = cone.Light.States.Count > 0 && cone.Light.States[0].Radius < 20f;
                bool isFlasher = cone.Light.Conditions.Any(c => c.FlasherLight != LightSwitchCondition.Ignore);
                bool independentEndLight = cone.Light.Conditions.Any(c =>
                    c.WhiteMarker != LightSwitchCondition.Ignore || c.RedMarker != LightSwitchCondition.Ignore) || isFlasher;
                bool headlight = !cone.IsPantographSpark && !independentEndLight && !isMarkerLight;
                bool cabHeadlight = headlight && cone.Light.Conditions.Any(condition =>
                    condition.Headlight != LightHeadlightCondition.Ignore && UsesCabLightState(cone.Light, condition));
                int headlightLevel = HeadlightFor(cone.Light, cabHeadlight);
                bool passingDim = headlight && Car.Train?.AIPassingHeadlightDim == true;
                if (passingDim) headlightLevel = 1;
                if (headlight) direction = DipHeadlight(direction);
                bool physicallyCoupledFront = Car.Train != null && Car.Train.Cars.Count > 1 &&
                    (Car.Flipped ? Car.Train.LastCar : Car.Train.FirstCar) != Car;
                bool physicallyCoupledRear = Car.Train != null && Car.Train.Cars.Count > 1 &&
                    (Car.Flipped ? Car.Train.FirstCar : Car.Train.LastCar) != Car;
                float localDirZ = cone.Direction1.Z;
                bool pointingIntoCoupledCar = (localDirZ < -0.1f && physicallyCoupledFront) ||
                    (localDirZ > 0.1f && physicallyCoupledRear);
                // Preserve this project's both-end marker/flasher requirement.
                if (!isMarkerLight && !independentEndLight && !cabHeadlight)
                {
                    if (pointingIntoCoupledCar || (!CarIsReversed && localDirZ > 0.1f) ||
                        (CarIsReversed && localDirZ < -0.1f) || Car.Train?.TrainType == Train.TRAINTYPE.STATIC)
                        continue;
                }
                CoupledFace? receivingFace = null;
                CoupledFace emittingFace = default;
                if (pointingIntoCoupledCar && cabHeadlight)
                    receivingFace = GetCoupledFace(localDirZ, out emittingFace);

                if (receivingFace.HasValue)
                {
                    // Diffuse transfer between the facing panels. The weaker return light uses the same tint.
                    float strength = headlightLevel == 1 ? 1.25f : 2.40f;
                    AddCoupledLight(receivingFace.Value, color, strength);
                    AddCoupledLight(emittingFace, color, strength * 0.38f);
                }

                float maxAllowedDistance = range;
                if (!isMarkerLight)
                {
                    if (headlightLevel == 1) maxAllowedDistance = 80f;
                    else if (headlightLevel == 2) maxAllowedDistance = 150f;
                    if (Car.Train != null && Car.Train.TrainType == Train.TRAINTYPE.AI && Math.Abs(Car.SpeedMpS) < 0.1f)
                        maxAllowedDistance = 35f;
                }
                else if (pointingIntoCoupledCar)
                    maxAllowedDistance = 2f;
                range = Math.Min(range, maxAllowedDistance);
                // Apply reference alpha normalization BEFORE fade, as in the working file.
                color = Vector4.Lerp(cone.Color1, cone.Color2, cone.Fade.Y);
                if (!isMarkerLight) color.W = Math.Min(color.W, 0.45f);
                else if (!pointingIntoCoupledCar) color.W *= 0.10f;
                // Boost only explicitly switched red/white markers shining into a coupled vehicle.
                // Keep headlight, flasher and uncoupled-end intensity unchanged.
                bool redMarker = cone.Light.Conditions.Any(c => c.RedMarker == LightSwitchCondition.On);
                bool whiteMarker = cone.Light.Conditions.Any(c => c.WhiteMarker == LightSwitchCondition.On);
                if (isMarkerLight && pointingIntoCoupledCar)
                {
                    if (redMarker) color.W *= 4.0f;
                    else if (whiteMarker) color.W *= 2.5f;
                }
                if (passingDim && !hasAuthoredDimBeam) color.W *= 0.45f;
                color.W *= (cone.FadeIn || cone.FadeOut) ? MathHelper.Clamp(cone.Fade.X, 0f, 1f) : 1f;
                if (!receivingFace.HasValue)
                    projectedLights.Add(new ProjectedLight
                    {
                        Position = position,
                        Direction = direction,
                        Distance = range,
                        MinDotProduct = (float)Math.Cos(halfAngle),
                        Color = color,
                        IsHeadlight = headlight,
                    });

                if (frame.HasFogLightScattering && fogColor.W > 0f)
                {
                    if (cone.IsPantographSpark)
                        frame.AddFogLight(FogLight.Halo(position, 0.8f, color, 0.16f));
                    else
                    {
                        // Use the resolved light state for fog distance, independent of the surface cast limits.
                        float authoredRadius = 2f * MathHelper.Lerp(cone.Radius1, cone.Radius2, cone.Fade.Y);
                        FogBeamKind kind = headlight ? FogBeamKind.Headlight : isFlasher ? FogBeamKind.Flasher : FogBeamKind.Marker;
                        float fogLength = kind switch
                        {
                            FogBeamKind.Headlight when headlightLevel == 1 => MathF.Min(authoredRadius * 0.35f, 22f),
                            FogBeamKind.Headlight => MathF.Min(authoredRadius * 0.32f, 44f),
                            FogBeamKind.Flasher => MathF.Min(authoredRadius * 0.90f, 3f),
                            _ => MathF.Min(authoredRadius * 0.40f, pointingIntoCoupledCar ? 1f : 4f),
                        };
                        if (headlight)
                            fogColor.W = MathF.Min(fogColor.W, 0.45f * cone.Fade.X);
                        float fogStrength = headlight ? 3.65f : isFlasher ? 0.72f : 1.55f;
                        if (receivingFace.HasValue)
                            fogLength = receivingFace.Value.ClipBeam(position, ref direction, fogLength);
                        if (fogLength > 0.025f)
                            fogBeams.Add(FogLight.Beam(kind, position, direction, fogLength, halfAngle,
                                headlight ? 0.22f : 0.08f, fogColor, fogStrength));
                    }
                }
            }
            ProjectedLights = new ProjectedLightFrame(Viewer.Camera.TileX, Viewer.Camera.TileZ, projectedLights.ToArray());

            if (drawGlows || scatterGlows)
                foreach (var lightPrimitive in LightPrimitives)
                    if ((lightPrimitive.Enabled || lightPrimitive.FadeOut) && lightPrimitive is LightGlowPrimitive glow)
                    {
                        if (!ShapeXNATranslations.TryGetValue(glow.Light.ShapeIndex, out Matrix lightMatrix))
                            lightMatrix = xnaDTileTranslation;
                        if (drawGlows)
                            frame.AddPrimitive(glow.SpecificGlowMaterial, glow, RenderPrimitiveGroup.Lights, ref lightMatrix);
                        if (scatterGlows)
                            glow.AddFogLight(frame, lightMatrix, this, Car is MSTSLocomotive, fogBeams);
                    }

            foreach (var beam in fogBeams)
                frame.AddFogLight(beam);

            // Set the active light cone info for the material code.
            if (HasLightCone && ActiveLightCone != null)
            {
                int coneIndex = ActiveLightCone.Light.ShapeIndex;

                LightConePosition = Vector3.Transform(Vector3.Lerp(ActiveLightCone.Position1, ActiveLightCone.Position2, ActiveLightCone.Fade.Y), ShapeXNATranslations[coneIndex]);
                LightConeDirection = Vector3.Transform(Vector3.Lerp(ActiveLightCone.Direction1, ActiveLightCone.Direction2, ActiveLightCone.Fade.Y), ShapeXNATranslations[coneIndex]);
                LightConeDirection -= ShapeXNATranslations[coneIndex].Translation;
                LightConeDirection.Normalize();
                if (!ActiveLightCone.IsPantographSpark && ActiveLightCone.Light.States.Count > 0 &&
                    ActiveLightCone.Light.States[0].Radius >= 20f &&
                    !ActiveLightCone.Light.Conditions.Any(c => c.WhiteMarker != LightSwitchCondition.Ignore ||
                        c.RedMarker != LightSwitchCondition.Ignore || c.FlasherLight != LightSwitchCondition.Ignore))
                    LightConeDirection = DipHeadlight(LightConeDirection);
                LightConeDistance = MathHelper.Lerp(ActiveLightCone.Distance1, ActiveLightCone.Distance2, ActiveLightCone.Fade.Y);
                LightConeMinDotProduct = (float)Math.Cos(MathHelper.Lerp(ActiveLightCone.Angle1, ActiveLightCone.Angle2, ActiveLightCone.Fade.Y));
                bool clipAtCoupling = ActiveLightCone.Light.Conditions.Any(condition =>
                    condition.Headlight != LightHeadlightCondition.Ignore && UsesCabLightState(ActiveLightCone.Light, condition));
                if (clipAtCoupling && GetCoupledFace(ActiveLightCone.Direction1.Z, out _) is CoupledFace face)
                {
                    var direction = LightConeDirection;
                    LightConeDistance = MathF.Max(0.025f, face.ClipBeam(LightConePosition, ref direction, LightConeDistance));
                    LightConeDirection = direction;
                }
                LightConeColor = Vector4.Lerp(ActiveLightCone.Color1, ActiveLightCone.Color2, ActiveLightCone.Fade.Y);
            }
        }

        bool CanCastPantographLight() => Car.Lights.IgnoredConditions[18] || PantographSpark.IsLightCastTime(Viewer.Simulator.ClockTime);

        [CallOnThread("Loader")]
        public void Mark()
        {
            LightGlowMaterial.Mark();
            LightConeMaterial.Mark();
            foreach (var lightPrimitive in LightPrimitives)
                if (lightPrimitive is LightGlowPrimitive && lightPrimitive.Light.Graphic != null)
                {
                    (lightPrimitive as LightGlowPrimitive).SpecificGlowMaterial.Mark();
                }
        }

        public static void CalculateLightCone(LightState lightState, out Vector3 position, out Vector3 direction, out float angle, out float radius, out float distance, out Vector4 color)
        {
            position = lightState.Position;
            position.Z *= -1;
            direction = CalculateLightDirection(lightState);
            angle = MathHelper.ToRadians(lightState.Angle) / 2;
            radius = lightState.Radius / 2;
            distance = lightState.Radius * 6f;
            color = lightState.Color.ToVector4();
        }

        internal static Vector3 DipHeadlight(Vector3 direction)
        {
            // Pitch in the light's vertical plane so front and rear headlights both aim down.
            float horizontal = MathF.Sqrt(direction.X * direction.X + direction.Z * direction.Z);
            if (horizontal <= 0.0001f) return direction;

            float dippedHorizontal = horizontal * HeadlightDipCos + direction.Y * HeadlightDipSin;
            if (dippedHorizontal <= 0f) return Vector3.Down;

            float horizontalScale = dippedHorizontal / horizontal;
            return new Vector3(direction.X * horizontalScale,
                direction.Y * HeadlightDipCos - horizontal * HeadlightDipSin,
                direction.Z * horizontalScale);
        }

        internal static Vector3 CalculateLightDirection(LightState state) =>
            Vector3.Transform(Vector3.Transform(-Vector3.UnitZ, Matrix.CreateRotationX(MathHelper.ToRadians(-state.Elevation.Y))),
                Matrix.CreateRotationY(MathHelper.ToRadians(-state.Azimuth.Y)));

#if DEBUG_LIGHT_STATES
        public const string PrimitiveStateLabel = "Index       Enabled     Type        Headlight   Unit        Penalty     Control     Service     Time        Weather     Coupling  ";
        public const string PrimitiveStateFormat = "{0,-10  }  {1,-10   }  {2,-10   }  {3,-10   }  {4,-10   }  {5,-10   }  {6,-10   }  {7,-10   }  {8,-10   }  {9,-10   }  {10,-10  }";
#endif

        bool UpdateState()
        {
            // No need to update lights if there are none
            if (Car.Lights == null)
                return false;

            Debug.Assert(Viewer.PlayerTrain.LeadLocomotive == Viewer.PlayerLocomotive || Viewer.PlayerTrain.TrainType == Train.TRAINTYPE.AI_PLAYERHOSTING || Viewer.PlayerTrain.Autopilot ||
                Viewer.PlayerTrain.TrainType == Train.TRAINTYPE.REMOTE || Viewer.PlayerTrain.TrainType == Train.TRAINTYPE.STATIC, "PlayerTrain.LeadLocomotive must be PlayerLocomotive.");
            var leadLocomotiveCar = Car.Train?.LeadLocomotive; // Note: Will return null for AI trains, this is intended behavior
            var leadLocomotive = leadLocomotiveCar as MSTSLocomotive;
            bool automaticAILights = Car.Train?.TrainType == Train.TRAINTYPE.AI &&
                !Car.Train.Autopilot && !Car.Train.IsActualPlayerTrain;

            // There are a lot of conditions now! IgnoredConditions[] stores which conditions are ignored, allowing shortcutting of many of these calculations
            // Should prevent some unneeded computation, but is a little messy. May revise in the future

            var cabLocomotive = Car as MSTSLocomotive;
            bool newIndependentCabLights = cabLocomotive != null && Car.Train != null &&
                Car.Train == Viewer.PlayerTrain && !Car.Train.Autopilot;
            bool newRearCabActive = newIndependentCabLights && cabLocomotive.UsingRearCab;
            bool newInactiveWhiteMarker = newIndependentCabLights && cabLocomotive.InactiveWhiteMarker;
            bool newInactiveRedMarker = newIndependentCabLights && cabLocomotive.InactiveRedMarker;
            int newInactiveHeadlight = newIndependentCabLights ? cabLocomotive.InactiveHeadlight : 0;

            // Headlight
            int newTrainHeadlight = !Car.Lights.IgnoredConditions[0] ? (Car.Train?.TrainType != Train.TRAINTYPE.STATIC ? (leadLocomotiveCar != null ? leadLocomotiveCar.Headlight : 2) : 0) : 0;
            if (newIndependentCabLights)
                newTrainHeadlight = cabLocomotive.Headlight;
            // Unit
            bool locomotiveFlipped = leadLocomotiveCar != null && leadLocomotiveCar.Flipped;
            bool locomotiveReverseCab = leadLocomotive != null && leadLocomotive.UsingRearCab;
            bool newCarIsReversed = Car.Flipped ^ locomotiveFlipped ^ locomotiveReverseCab;
            bool newCarIsFirst = !Car.Lights.IgnoredConditions[1] && (locomotiveFlipped ^ locomotiveReverseCab ? Car.Train?.LastCar : Car.Train?.FirstCar) == Car;
            bool newCarIsLast = !Car.Lights.IgnoredConditions[1] && (locomotiveFlipped ^ locomotiveReverseCab ? Car.Train?.FirstCar : Car.Train?.LastCar) == Car;
            // Penalty
            bool newPenalty = !Car.Lights.IgnoredConditions[2] && Car.Train != null && Car.Train.TrainType != Train.TRAINTYPE.AI
                && leadLocomotive != null && leadLocomotive.TrainBrakeController.EmergencyBraking;
            // Control
            bool newCarIsPlayer = !Car.Lights.IgnoredConditions[3] && Car.Train != null && (Car.Train == Viewer.PlayerTrain || Car.Train.TrainType == Train.TRAINTYPE.REMOTE);
            // Service - if a player or AI train, then will considered to be in service, loose consists will not be considered to be in service.
            bool newCarInService = !Car.Lights.IgnoredConditions[4] && Car.Train != null
                && (Car.Train == Viewer.PlayerTrain || Car.Train.TrainType == Train.TRAINTYPE.REMOTE || Car.Train.TrainType == Train.TRAINTYPE.AI);
            // Time of day
            bool newIsDay = false;
            if (!Car.Lights.IgnoredConditions[5] || automaticAILights)
            {
                if (Viewer.Settings.UseMSTSEnv == false)
                    newIsDay = Viewer.World.Sky.SolarDirection.Y > 0;
                else
                    newIsDay = Viewer.World.MSTSSky.mstsskysolarDirection.Y > 0;

            }
            // Weather
            WeatherType newWeather = !Car.Lights.IgnoredConditions[6] ? Viewer.Simulator.WeatherType : WeatherType.Clear;
            if (automaticAILights && !Car.Lights.IgnoredConditions[0])
                newTrainHeadlight = !newIsDay || Viewer.Simulator.WeatherType == WeatherType.Rain ? 2 : 0;
            if (newTrainHeadlight == 2 && !newIsDay && hasAuthoredDimBeam && Car.Train?.AIPassingHeadlightDim == true)
                newTrainHeadlight = 1;
            // Coupling
            bool newCarCoupledFront = !Car.Lights.IgnoredConditions[7] && Car.Train != null && (Car.Train.Cars.Count > 1) && ((Car.Flipped ? Car.Train.LastCar : Car.Train.FirstCar) != Car);
            bool newCarCoupledRear = !Car.Lights.IgnoredConditions[7] && Car.Train != null && (Car.Train.Cars.Count > 1) && ((Car.Flipped ? Car.Train.FirstCar : Car.Train.LastCar) != Car);
            // Battery
            bool newCarBatteryOn = !Car.Lights.IgnoredConditions[8] && Car is MSTSWagon wagon ? wagon.PowerSupply?.BatteryState == PowerSupplyState.PowerOn : true;
            // Friction brakes, activation force is arbitrary
            bool newBrakeOn = !Car.Lights.IgnoredConditions[9] && Car.BrakeForceN > 250.0f;
            // Reverser: -1: reverse, 0: within 10% of neutral, 1: forwards. Automatically swaps if this car is reversed
            int newReverserState = (!Car.Lights.IgnoredConditions[10] && Car.Train != null) ? ((Car.Train.MUDirection == Direction.N || Math.Abs(Car.Train.MUReverserPercent) < 10.0f) ? 0 :
                Car.Train.MUDirection == Direction.Forward ? 1 : -1) * (Car.Flipped ? -1 : 1) : 0;
            // Passenger doors
            bool newLeftDoorOpen = !Car.Lights.IgnoredConditions[11] && Car.Train?.DoorState(DoorSide.Left) != DoorState.Closed;
            bool newRightDoorOpen = !Car.Lights.IgnoredConditions[11] && Car.Train?.DoorState(DoorSide.Right) != DoorState.Closed;
            // AI trains don't have a lead locomotive, but the upcoming lighting calculations want a lead locomotive, try to determine a lead locomotive to use
            if (leadLocomotive == null && Car.Train != null)
            {
                // If first car is flipped, the 'lead' vehicle is actually at the rear
                if (Car.Train.FirstCar.Flipped && Car.Train.LastCar is MSTSLocomotive)
                    leadLocomotive = Car.Train.LastCar as MSTSLocomotive;
                else if (Car.Train.FirstCar is MSTSLocomotive)
                    leadLocomotive = Car.Train.FirstCar as MSTSLocomotive;
            }
            // Horn and bell (for flashing ditch lights)
            bool newHornOn = !Car.Lights.IgnoredConditions[12] && leadLocomotive != null && leadLocomotive.HornRecent;
            bool newBellOn = !Car.Lights.IgnoredConditions[13] && leadLocomotive != null && leadLocomotive.BellRecent;
            // Multiple unit configuration, -1: this loco is the lead loco, 0: this loco is not directly connected to the lead loco (distributed power), 1: this loco is directly connected to the lead loco
            int newMU = !Car.Lights.IgnoredConditions[14] ? (Car is MSTSLocomotive loco && leadLocomotive != null && loco.DPUnitID == leadLocomotive.DPUnitID ? loco == leadLocomotive ? -1 : 1 : 0) : 0;

            // Default local state for spark, torch and departure; shared markers/flasher below.
            var lightLocomotive = Car as MSTSLocomotive ?? leadLocomotive;
            // These three controls follow the driving locomotive within this train only.
            // Spark/torch/departure still use their existing per-locomotive state below.
            var sharedLightController = leadLocomotive ?? lightLocomotive;
            if (Car.Train != null && Viewer.PlayerLocomotive != null &&
                Car.Train == Viewer.PlayerLocomotive.Train)
                sharedLightController = Viewer.PlayerLocomotive as MSTSLocomotive;
            bool newWhiteMarker = !Car.Lights.IgnoredConditions[15] &&
                (automaticAILights || sharedLightController?.WhiteMarker == true);
            bool newRedMarker = !Car.Lights.IgnoredConditions[16] && sharedLightController != null
                && sharedLightController.RedMarker;
            if (newIndependentCabLights)
            {
                newWhiteMarker = cabLocomotive.WhiteMarker;
                newRedMarker = cabLocomotive.RedMarker;
            }
            bool newFlasherLight = !Car.Lights.IgnoredConditions[17] && sharedLightController != null
                && sharedLightController.FlasherLight;
            bool newPantoSpark = !Car.Lights.IgnoredConditions[18] && lightLocomotive != null
                && lightLocomotive.PantoSpark && lightLocomotive.CanUsePantoSpark;
            bool newTorchSignal = !Car.Lights.IgnoredConditions[19] && lightLocomotive != null
                && lightLocomotive.TorchSignal;
            bool newDepartureSignal = !Car.Lights.IgnoredConditions[20] && lightLocomotive != null
                && lightLocomotive.DepartureSignal;

            if (
                (TrainHeadlight != newTrainHeadlight) ||
                (IndependentCabLights != newIndependentCabLights) ||
                (rearCabActive != newRearCabActive) ||
                (inactiveWhiteMarker != newInactiveWhiteMarker) ||
                (inactiveRedMarker != newInactiveRedMarker) ||
                (inactiveHeadlight != newInactiveHeadlight) ||
                (CarIsReversed != newCarIsReversed) ||
                (CarIsFirst != newCarIsFirst) ||
                (CarIsLast != newCarIsLast) ||
                (Penalty != newPenalty) ||
                (CarIsPlayer != newCarIsPlayer) ||
                (CarInService != newCarInService) ||
                (IsDay != newIsDay) ||
                (Weather != newWeather) ||
                (CarCoupledFront != newCarCoupledFront) ||
                (CarCoupledRear != newCarCoupledRear) ||
                (CarBatteryOn != newCarBatteryOn) ||
                (BrakeOn != newBrakeOn) ||
                (ReverserState != newReverserState) ||
                (LeftDoorOpen != newLeftDoorOpen) ||
                (RightDoorOpen != newRightDoorOpen) ||
                (HornOn != newHornOn) ||
                (BellOn != newBellOn) ||
                (MU != newMU) ||
                (WhiteMarker != newWhiteMarker) ||
                (RedMarker != newRedMarker) ||
                (FlasherLight != newFlasherLight) ||
                (PantoSpark != newPantoSpark) ||
                (TorchSignal != newTorchSignal) ||
                (DepartureSignal != newDepartureSignal)
                )
            {
                TrainHeadlight = newTrainHeadlight;
                IndependentCabLights = newIndependentCabLights;
                rearCabActive = newRearCabActive;
                inactiveWhiteMarker = newInactiveWhiteMarker;
                inactiveRedMarker = newInactiveRedMarker;
                inactiveHeadlight = newInactiveHeadlight;
                CarIsReversed = newCarIsReversed;
                CarIsFirst = newCarIsFirst;
                CarIsLast = newCarIsLast;
                Penalty = newPenalty;
                CarIsPlayer = newCarIsPlayer;
                CarInService = newCarInService;
                IsDay = newIsDay;
                Weather = newWeather;
                CarCoupledFront = newCarCoupledFront;
                CarCoupledRear = newCarCoupledRear;
                CarBatteryOn = newCarBatteryOn;
                BrakeOn = newBrakeOn;
                ReverserState = newReverserState;
                LeftDoorOpen = newLeftDoorOpen;
                RightDoorOpen = newRightDoorOpen;
                HornOn = newHornOn;
                BellOn = newBellOn;
                MU = newMU;
                WhiteMarker = newWhiteMarker;
                RedMarker = newRedMarker;
                FlasherLight = newFlasherLight;
                PantoSpark = newPantoSpark;
                TorchSignal = newTorchSignal;
                DepartureSignal = newDepartureSignal;


#if DEBUG_LIGHT_STATES
                Console.WriteLine();
                Console.WriteLine();
                Console.WriteLine("LightViewer: {0} {1} {2:D}{3}:{4}{5}{6}{7}{8}{9}{10}{11}{12}{13}{14}",
                    Car.Train != null ? Car.Train.FrontTDBTraveller.WorldLocation : Car.WorldPosition.WorldLocation, Car.Train != null ? "train car" : "car", Car.Train != null ? Car.Train.Cars.IndexOf(Car) : 0, Car.Flipped ? " (flipped)" : "",
                    TrainHeadlight == 2 ? " HL=Bright" : TrainHeadlight == 1 ? " HL=Dim" : "",
                    CarIsReversed ? " Reversed" : "",
                    CarIsFirst ? " First" : "",
                    CarIsLast ? " Last" : "",
                    Penalty ? " Penalty" : "",
                    CarIsPlayer ? " Player" : " AI",
                    CarInService ? " Service" : "",
                    IsDay ? "" : " Night",
                    Weather == WeatherType.Snow ? " Snow" : Weather == WeatherType.Rain ? " Rain" : "",
                    CarCoupledFront ? " CoupledFront" : "",
                    CarCoupledRear ? " CoupledRear" : "",
                    CarLowVoltagePowerSupplyOn ? " LowVoltageOn" : "");
                if (Car.Lights != null)
                {
                    Console.WriteLine();
                    Console.WriteLine(PrimitiveStateLabel);
                    Console.WriteLine(new String('=', PrimitiveStateLabel.Length));
                }
#endif

                return true;
            }
            return false;
        }
    }

    public abstract class LightPrimitive : RenderPrimitive
    {
        public Light Light;
        public bool Enabled;
        public Vector2 Fade;
        public bool FadeIn;
        public bool FadeOut;
        protected float FadeTime;
        protected int State;
        protected int StateCount;
        protected float StateTime;

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Microsoft.Usage", "CA2214:DoNotCallOverridableMethodsInConstructors")]
        public LightPrimitive(Light light)
        {
            Light = light;
            StateCount = Math.Max(Light.Cycle ? 2 * Light.States.Count - 2 : Light.States.Count, 1);
            UpdateStates(State, (State + 1) % StateCount);
        }

        protected void SetUpTransitions(Action<int, int, int> transitionHandler)
        {
#if DEBUG_LIGHT_TRANSITIONS
            Console.WriteLine();
            Console.WriteLine("LightPrimitive transitions:");
#endif
            if (Light.Cycle)
            {
                for (var i = 0; i < Light.States.Count - 1; i++)
                    transitionHandler(i, i, i + 1);
                for (var i = Light.States.Count - 1; i > 0; i--)
                    transitionHandler((Light.States.Count * 2 - 2) - i, i, i - 1);
            }
            else
            {
                for (var i = 0; i < Light.States.Count; i++)
                    transitionHandler(i, i, (i + 1) % Light.States.Count);
            }
#if DEBUG_LIGHT_TRANSITIONS
            Console.WriteLine();
#endif
        }

        internal void UpdateState(LightViewer lightViewer)
        {
            var oldEnabled = Enabled;
            Enabled = false;

            // Assume light is unconditionally turned on if there are no conditions
            if (Light.Conditions.Count == 0)
                Enabled = true;

            foreach (var condition in Light.Conditions)
            {
                bool thisEnabled = true;
                // Manually controlled cab lights and flashers can illuminate either locomotive end,
                // irrespective of consist position, cab orientation or coupling state.
                // Scope this to the current condition group; retain normal rules for other lights.
                bool fromCab = lightViewer.UsesCabLightState(Light, condition);
                bool ignoreUnitAndCoupling = fromCab ||
                    condition.WhiteMarker != LightSwitchCondition.Ignore ||
                    condition.RedMarker != LightSwitchCondition.Ignore ||
                    condition.FlasherLight != LightSwitchCondition.Ignore;

                if (thisEnabled && condition.Headlight != LightHeadlightCondition.Ignore)
                {
                    int headlightLevel = lightViewer.HeadlightFor(Light, fromCab);
                    switch (condition.Headlight)
                    {
                        case LightHeadlightCondition.Off: thisEnabled &= headlightLevel == 0; break;
                        case LightHeadlightCondition.Dim: thisEnabled &= headlightLevel == 1; break;
                        case LightHeadlightCondition.Bright: thisEnabled &= headlightLevel == 2; break;
                        case LightHeadlightCondition.DimBright: thisEnabled &= headlightLevel >= 1; break;
                        case LightHeadlightCondition.OffDim: thisEnabled &= headlightLevel <= 1; break;
                        case LightHeadlightCondition.OffBright: thisEnabled &= headlightLevel != 1; break;
                        default: thisEnabled = false; break;
                    }
                }
                if (thisEnabled && !ignoreUnitAndCoupling && condition.Unit != LightUnitCondition.Ignore)
                {
                    switch (condition.Unit)
                    {
                        case LightUnitCondition.Middle: thisEnabled &= !lightViewer.CarIsFirst && !lightViewer.CarIsLast; break;
                        case LightUnitCondition.First: thisEnabled &= lightViewer.CarIsFirst && !lightViewer.CarIsReversed; break;
                        case LightUnitCondition.Last: thisEnabled &= lightViewer.CarIsLast && !lightViewer.CarIsReversed; break;
                        case LightUnitCondition.LastRev: thisEnabled &= lightViewer.CarIsLast && lightViewer.CarIsReversed; break;
                        case LightUnitCondition.FirstRev: thisEnabled &= lightViewer.CarIsFirst && lightViewer.CarIsReversed; break;
                        default: thisEnabled = false; break;
                    }
                }
                if (thisEnabled && condition.Penalty != LightPenaltyCondition.Ignore)
                {
                    switch (condition.Penalty)
                    {
                        case LightPenaltyCondition.No: thisEnabled &= !lightViewer.Penalty; break;
                        case LightPenaltyCondition.Yes: thisEnabled &= lightViewer.Penalty; break;
                        default: thisEnabled = false; break;
                    }
                }
                if (thisEnabled && condition.Control != LightControlCondition.Ignore)
                {
                    switch (condition.Control)
                    {
                        case LightControlCondition.AI: thisEnabled &= !lightViewer.CarIsPlayer; break;
                        case LightControlCondition.Player: thisEnabled &= lightViewer.CarIsPlayer; break;
                        default: thisEnabled = false; break;
                    }
                }
                if (thisEnabled && condition.Service != LightServiceCondition.Ignore)
                {
                    switch (condition.Service)
                    {
                        case LightServiceCondition.No: thisEnabled &= !lightViewer.CarInService; break;
                        case LightServiceCondition.Yes: thisEnabled &= lightViewer.CarInService; break;
                        default: thisEnabled = false; break;
                    }
                }
                if (thisEnabled && condition.TimeOfDay != LightTimeOfDayCondition.Ignore)
                {
                    switch (condition.TimeOfDay)
                    {
                        case LightTimeOfDayCondition.Day: thisEnabled &= lightViewer.IsDay; break;
                        case LightTimeOfDayCondition.Night: thisEnabled &= !lightViewer.IsDay; break;
                        default: thisEnabled = false; break;
                    }
                }
                if (thisEnabled && condition.Weather != LightWeatherCondition.Ignore)
                {
                    switch (condition.Weather)
                    {
                        case LightWeatherCondition.Clear: thisEnabled &= lightViewer.Weather == WeatherType.Clear; break;
                        case LightWeatherCondition.Rain: thisEnabled &= lightViewer.Weather == WeatherType.Rain; break;
                        case LightWeatherCondition.Snow: thisEnabled &= lightViewer.Weather == WeatherType.Snow; break;
                        default: thisEnabled = false; break;
                    }
                }
                if (thisEnabled && !ignoreUnitAndCoupling && condition.Coupling != LightCouplingCondition.Ignore)
                {
                    switch (condition.Coupling)
                    {
                        case LightCouplingCondition.Front: thisEnabled &= lightViewer.CarCoupledFront && !lightViewer.CarCoupledRear; break;
                        case LightCouplingCondition.Rear: thisEnabled &= !lightViewer.CarCoupledFront && lightViewer.CarCoupledRear; break;
                        case LightCouplingCondition.Both: thisEnabled &= lightViewer.CarCoupledFront && lightViewer.CarCoupledRear; break;
                        default: thisEnabled = false; break;
                    }
                }
                if (thisEnabled && condition.Battery != LightBatteryCondition.Ignore)
                {
                    switch (condition.Battery)
                    {
                        case LightBatteryCondition.On: thisEnabled &= lightViewer.CarBatteryOn; break;
                        case LightBatteryCondition.Off: thisEnabled &= !lightViewer.CarBatteryOn; break;
                        default: thisEnabled = false; break;
                    }
                }
                if (thisEnabled && condition.Brake != LightBrakeCondition.Ignore)
                {
                    switch (condition.Brake)
                    {
                        case LightBrakeCondition.Released: thisEnabled &= !lightViewer.BrakeOn; break;
                        case LightBrakeCondition.Applied: thisEnabled &= lightViewer.BrakeOn; break;
                        default: thisEnabled = false; break;
                    }
                }
                if (thisEnabled && condition.Reverser != LightReverserCondition.Ignore)
                {
                    switch (condition.Reverser)
                    {
                        case LightReverserCondition.Forward: thisEnabled &= lightViewer.ReverserState == 1; break;
                        case LightReverserCondition.Reverse: thisEnabled &= lightViewer.ReverserState == -1; break;
                        case LightReverserCondition.Neutral: thisEnabled &= lightViewer.ReverserState == 0; break;
                        case LightReverserCondition.ForwardReverse: thisEnabled &= lightViewer.ReverserState != 0; break;
                        case LightReverserCondition.ForwardNeutral: thisEnabled &= lightViewer.ReverserState >= 0; break;
                        case LightReverserCondition.ReverseNeutral: thisEnabled &= lightViewer.ReverserState <= 0; break;
                        default: thisEnabled = false; break;
                    }
                }
                if (thisEnabled && condition.Doors != LightDoorsCondition.Ignore)
                {
                    switch (condition.Doors)
                    {
                        case LightDoorsCondition.Closed: thisEnabled &= !lightViewer.RightDoorOpen && !lightViewer.LeftDoorOpen; break;
                        case LightDoorsCondition.Left: thisEnabled &= lightViewer.LeftDoorOpen; break;
                        case LightDoorsCondition.Right: thisEnabled &= lightViewer.RightDoorOpen; break;
                        case LightDoorsCondition.Both: thisEnabled &= lightViewer.RightDoorOpen && lightViewer.LeftDoorOpen; break;
                        case LightDoorsCondition.LeftRight: thisEnabled &= lightViewer.RightDoorOpen || lightViewer.LeftDoorOpen; break;
                        default: thisEnabled = false; break;
                    }
                }
                if (thisEnabled && condition.Horn != LightHornCondition.Ignore)
                {
                    switch (condition.Horn)
                    {
                        case LightHornCondition.Off: thisEnabled &= !lightViewer.HornOn; break;
                        case LightHornCondition.Sounding: thisEnabled &= lightViewer.HornOn; break;
                        default: thisEnabled = false; break;
                    }
                }
                if (thisEnabled && condition.Bell != LightBellCondition.Ignore)
                {
                    switch (condition.Bell)
                    {
                        case LightBellCondition.Off: thisEnabled &= !lightViewer.BellOn; break;
                        case LightBellCondition.Ringing: thisEnabled &= lightViewer.BellOn; break;
                        default: thisEnabled = false; break;
                    }
                }
                if (thisEnabled && condition.MU != LightMUCondition.Ignore)
                {
                    switch (condition.MU)
                    {
                        case LightMUCondition.Lead: thisEnabled &= lightViewer.MU == -1; break;
                        case LightMUCondition.Local: thisEnabled &= lightViewer.MU != 0; break;
                        case LightMUCondition.Remote: thisEnabled &= lightViewer.MU == 0; break;
                        default: thisEnabled = false; break;
                    }
                }

                if (thisEnabled && condition.WhiteMarker != LightSwitchCondition.Ignore)
                {
                    switch (condition.WhiteMarker)
                    {
                        case LightSwitchCondition.Off: thisEnabled &= !lightViewer.WhiteMarkerFor(Light, fromCab); break;
                        case LightSwitchCondition.On: thisEnabled &= lightViewer.WhiteMarkerFor(Light, fromCab); break;
                        default: thisEnabled = false; break;
                    }
                }
                if (thisEnabled && condition.RedMarker != LightSwitchCondition.Ignore)
                {
                    switch (condition.RedMarker)
                    {
                        case LightSwitchCondition.Off: thisEnabled &= !lightViewer.RedMarkerFor(Light, fromCab); break;
                        case LightSwitchCondition.On: thisEnabled &= lightViewer.RedMarkerFor(Light, fromCab); break;
                        default: thisEnabled = false; break;
                    }
                }
                if (thisEnabled && condition.FlasherLight != LightSwitchCondition.Ignore)
                {
                    switch (condition.FlasherLight)
                    {
                        case LightSwitchCondition.Off: thisEnabled &= !lightViewer.FlasherLight; break;
                        case LightSwitchCondition.On: thisEnabled &= lightViewer.FlasherLight; break;
                        default: thisEnabled = false; break;
                    }
                }
                if (thisEnabled && condition.PantoSpark != LightSwitchCondition.Ignore)
                {
                    switch (condition.PantoSpark)
                    {
                        case LightSwitchCondition.Off: thisEnabled &= !lightViewer.PantoSpark; break;
                        case LightSwitchCondition.On: thisEnabled &= lightViewer.PantoSpark; break;
                        default: thisEnabled = false; break;
                    }
                }
                if (thisEnabled && condition.TorchSignal != LightSwitchCondition.Ignore)
                {
                    switch (condition.TorchSignal)
                    {
                        case LightSwitchCondition.Off: thisEnabled &= !lightViewer.TorchSignal; break;
                        case LightSwitchCondition.On: thisEnabled &= lightViewer.TorchSignal; break;
                        default: thisEnabled = false; break;
                    }
                }
                if (thisEnabled && condition.DepartureSignal != LightSwitchCondition.Ignore)
                {
                    switch (condition.DepartureSignal)
                    {
                        case LightSwitchCondition.Off: thisEnabled &= !lightViewer.DepartureSignal; break;
                        case LightSwitchCondition.On: thisEnabled &= lightViewer.DepartureSignal; break;
                        default: thisEnabled = false; break;
                    }
                }

                // If ANY set of conditions are enabled, the entire thing is enabled
                Enabled |= thisEnabled;

                // No need to waste time checking other conditions once one is enabled
                if (Enabled)
                    break;
            }

            if (oldEnabled != Enabled)
            {
                FadeIn = Enabled;
                FadeOut = !Enabled;
                FadeTime = 0;
            }

#if DEBUG_LIGHT_STATES
            Console.WriteLine(LightViewer.PrimitiveStateFormat, Light.Index, Enabled, Light.Type, Light.Headlight, Light.Unit, Light.Penalty, Light.Control, Light.Service, Light.TimeOfDay, Light.Weather, Light.Coupling);
#endif
        }

        public void PrepareFrame(RenderFrame frame, ElapsedTime elapsedTime)
        {
            if (StateCount > 1)
            {
                StateTime += elapsedTime.ClockSeconds;
                if (StateTime >= Light.States[State % Light.States.Count].Duration)
                {
                    StateTime -= Light.States[State % Light.States.Count].Duration;
                    State = (State + 1) % StateCount;
                    UpdateStates(State, (State + 1) % StateCount);
                    Fade.Y = 0;
                }
                if (Light.States[State % Light.States.Count].Transition)
                    Fade.Y = StateTime / Light.States[State % Light.States.Count].Duration;
            }
            if (FadeIn)
            {
                FadeTime += elapsedTime.ClockSeconds;
                Fade.X = Light.FadeIn > 0 ? FadeTime / Light.FadeIn : 1;
                if (Fade.X >= 1)
                {
                    FadeIn = false;
                    Fade.X = 1;
                }
            }
            else if (FadeOut)
            {
                FadeTime += elapsedTime.ClockSeconds;
                Fade.X = Light.FadeOut > 0 ? 1 - FadeTime / Light.FadeOut : 0;
                if (Fade.X <= 0)
                {
                    FadeOut = false;
                    Fade.X = 0;
                }
            }
        }

        protected virtual void UpdateStates(int stateIndex1, int stateIndex2)
        {
        }
    }

    public class LightGlowPrimitive : LightPrimitive
    {
        static VertexDeclaration VertexDeclaration;
        VertexBuffer VertexBuffer;
        static IndexBuffer IndexBuffer;
        public Material SpecificGlowMaterial;

        public LightGlowPrimitive(LightViewer lightViewer, RenderProcess renderProcess, Light light)
            : base(light)
        {
            Debug.Assert(light.Type == LightType.Glow, "LightGlowPrimitive is only for LightType.Glow lights.");

            if (VertexDeclaration == null)
                VertexDeclaration = new VertexDeclaration(LightGlowVertex.SizeInBytes, LightGlowVertex.VertexElements);
            if (VertexBuffer == null)
            {
                var vertexData = new LightGlowVertex[6 * StateCount];
                SetUpTransitions((state, stateIndex1, stateIndex2) =>
                {
                    var state1 = Light.States[stateIndex1];
                    var state2 = Light.States[stateIndex2];

#if DEBUG_LIGHT_TRANSITIONS
                    Console.WriteLine("    Transition {0} is from state {1} to state {2} over {3:F1}s", state, stateIndex1, stateIndex2, state1.Duration);
#endif

                    // FIXME: Is conversion of "azimuth" to a normal right?

                    var position1 = state1.Position; position1.Z *= -1;
                    var normal1 = LightViewer.CalculateLightDirection(state1);
                    var color1 = state1.Color.ToVector4();

                    var position2 = state2.Position; position2.Z *= -1;
                    var normal2 = LightViewer.CalculateLightDirection(state2);
                    var color2 = state2.Color.ToVector4();

                    vertexData[6 * state + 0] = new LightGlowVertex(new Vector2(1, 1), position1, position2, normal1, normal2, color1, color2, state1.Radius, state2.Radius);
                    vertexData[6 * state + 1] = new LightGlowVertex(new Vector2(0, 0), position1, position2, normal1, normal2, color1, color2, state1.Radius, state2.Radius);
                    vertexData[6 * state + 2] = new LightGlowVertex(new Vector2(1, 0), position1, position2, normal1, normal2, color1, color2, state1.Radius, state2.Radius);
                    vertexData[6 * state + 3] = new LightGlowVertex(new Vector2(1, 1), position1, position2, normal1, normal2, color1, color2, state1.Radius, state2.Radius);
                    vertexData[6 * state + 4] = new LightGlowVertex(new Vector2(0, 1), position1, position2, normal1, normal2, color1, color2, state1.Radius, state2.Radius);
                    vertexData[6 * state + 5] = new LightGlowVertex(new Vector2(0, 0), position1, position2, normal1, normal2, color1, color2, state1.Radius, state2.Radius);
                });
                VertexBuffer = new VertexBuffer(renderProcess.GraphicsDevice, VertexDeclaration, vertexData.Length, BufferUsage.WriteOnly);
                VertexBuffer.SetData(vertexData);
            }
            if (IndexBuffer == null)
            {
                var indexData = new short[] {
                    0, 1, 2, 3, 4, 5
                };
                IndexBuffer = new IndexBuffer(renderProcess.GraphicsDevice, typeof(short), indexData.Length, BufferUsage.WriteOnly);
                IndexBuffer.SetData(indexData);
            }

            UpdateState(lightViewer);
        }

        internal void AddFogLight(RenderFrame frame, Matrix lightMatrix, LightViewer lightViewer, bool isLocomotive,
            List<FogLight> cones)
        {
            if (Fade.X <= 0f || Light.States.Count == 0)
                return;

            int stateCount = Light.States.Count;
            int source = State;
            int target = (State + 1) % StateCount;
            if (source >= stateCount) source = StateCount - source;
            if (target >= stateCount) target = StateCount - target;
            var first = Light.States[source];
            var second = Light.States[target];
            var position = Vector3.Lerp(first.Position, second.Position, Fade.Y);
            position.Z = -position.Z;
            position = Vector3.Transform(position, lightMatrix);
            var localDirection = Vector3.Lerp(LightViewer.CalculateLightDirection(first),
                LightViewer.CalculateLightDirection(second), Fade.Y);
            var direction = Vector3.TransformNormal(localDirection, lightMatrix);
            if (direction.LengthSquared() < 0.000001f)
                return;
            direction.Normalize();

            var color = Vector4.Lerp(first.Color.ToVector4(), second.Color.ToVector4(), Fade.Y);
            color.W *= Fade.X;
            if (color.W <= 0f)
                return;
            float radius = MathHelper.Lerp(first.Radius, second.Radius, Fade.Y);
            // Glow sprites use the authored size across their whole quad.
            float lensRadius = radius * 0.5f;
            var rgb = new Vector3(color.X, color.Y, color.Z);
            int matchingCone = -1;
            float nearestDistanceSquared = 0.45f * 0.45f;
            for (int i = 0; i < cones.Count; i++)
            {
                var cone = cones[i];
                float distanceSquared = Vector3.DistanceSquared(cone.Position, position);
                if (distanceSquared > nearestDistanceSquared || Vector3.Dot(cone.Direction, direction) < 0.96f)
                    continue;

                float similarity = Vector3.Dot(rgb, cone.Color);
                if (similarity > 0f && similarity * similarity >= 0.81f * rgb.LengthSquared() * cone.Color.LengthSquared())
                {
                    matchingCone = i;
                    nearestDistanceSquared = distanceSquared;
                }
            }
            if (matchingCone >= 0)
            {
                // Include the offset when a pair of lens sprites shares one projected beam.
                var cone = cones[matchingCone];
                var offset = position - cone.Position;
                float lateralOffset = (offset - cone.Direction * Vector3.Dot(offset, cone.Direction)).Length();
                cones[matchingCone] = cone.WithLensRadius(lensRadius + lateralOffset);
                return;
            }

            bool headlight = isLocomotive && radius >= 0.35f &&
                MathF.Min(color.X, MathF.Min(color.Y, color.Z)) > 0.55f &&
                Light.Conditions.Any(condition =>
                    (condition.Headlight == LightHeadlightCondition.Dim || condition.Headlight == LightHeadlightCondition.Bright ||
                    condition.Headlight == LightHeadlightCondition.DimBright) &&
                    condition.WhiteMarker == LightSwitchCondition.Ignore && condition.RedMarker == LightSwitchCondition.Ignore &&
                    condition.FlasherLight == LightSwitchCondition.Ignore);
            bool flasher = Light.Conditions.Any(condition => condition.FlasherLight != LightSwitchCondition.Ignore);
            FogBeamKind kind = headlight ? FogBeamKind.Headlight : flasher ? FogBeamKind.Flasher : FogBeamKind.Marker;
            float length = headlight ? 22f : MathHelper.Clamp(radius * 8.5f, 0.8f, flasher ? 3f : 4f);
            float halfAngle = MathHelper.ToRadians(MathHelper.Lerp(first.Angle, second.Angle, Fade.Y)) * 0.5f;
            if (!(halfAngle > 0f && halfAngle < MathHelper.PiOver2))
                halfAngle = headlight ? 0.10f : 0.32f;
            if (headlight) direction = LightViewer.DipHeadlight(direction);
            if (headlight && lightViewer.GetCoupledFace(localDirection.Z, out _) is LightViewer.CoupledFace face)
                length = face.ClipBeam(position, ref direction, length);
            if (length <= 0.025f)
                return;
            frame.AddFogLight(FogLight.Beam(kind, position, direction, length, halfAngle, lensRadius,
                color, headlight ? 2.2f : 0.40f));
        }

        public override void Draw(GraphicsDevice graphicsDevice)
        {
            graphicsDevice.SetVertexBuffer(VertexBuffer);
            graphicsDevice.Indices = IndexBuffer;
            graphicsDevice.DrawIndexedPrimitives(PrimitiveType.TriangleList, baseVertex: 6 * State, startIndex: 0, primitiveCount: 2);
        }
    }

    struct LightGlowVertex
    {
        public Vector3 PositionO;
        public Vector3 PositionT;
        public Vector3 NormalO;
        public Vector3 NormalT;
        public Vector4 ColorO;
        public Vector4 ColorT;
        public Vector2 TexCoords;
        public float RadiusO;
        public float RadiusT;

        public LightGlowVertex(Vector2 texCoords, Vector3 position1, Vector3 position2, Vector3 normal1, Vector3 normal2, Vector4 color1, Vector4 color2, float radius1, float radius2)
        {
            PositionO = position1;
            PositionT = position2;
            NormalO = normal1;
            NormalT = normal2;
            ColorO = color1;
            ColorT = color2;
            TexCoords = texCoords;
            RadiusO = radius1;
            RadiusT = radius2;
        }

        public static readonly VertexElement[] VertexElements = {
            new VertexElement(sizeof(float) * 0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
            new VertexElement(sizeof(float) * (3), VertexElementFormat.Vector3, VertexElementUsage.Position, 1),
            new VertexElement(sizeof(float) * (3 + 3), VertexElementFormat.Vector3, VertexElementUsage.Normal, 0),
            new VertexElement(sizeof(float) * (3 + 3 + 3), VertexElementFormat.Vector3, VertexElementUsage.Normal, 1),
            new VertexElement(sizeof(float) * (3 + 3 + 3 + 3), VertexElementFormat.Vector4, VertexElementUsage.Color, 0),
            new VertexElement(sizeof(float) * (3 + 3 + 3 + 3 + 4), VertexElementFormat.Vector4, VertexElementUsage.Color, 1),
            new VertexElement(sizeof(float) * (3 + 3 + 3 + 3 + 4 + 4), VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 0),
        };

        public static int SizeInBytes = sizeof(float) * (3 + 3 + 3 + 3 + 4 + 4 + 4);
    }

    public class LightConePrimitive : LightPrimitive
    {
        const int CircleSegments = 16;
        internal readonly bool IsPantographSpark;

        static VertexDeclaration VertexDeclaration;
        VertexBuffer VertexBuffer;
        static IndexBuffer IndexBuffer;
        static BlendState BlendState_SourceZeroDestOne;

        public LightConePrimitive(LightViewer lightViewer, RenderProcess renderProcess, Light light)
            : base(light)
        {
            IsPantographSpark = light.Conditions.Count > 0 &&
                light.Conditions.All(condition => condition.PantoSpark == LightSwitchCondition.On);
            Debug.Assert(light.Type == LightType.Cone, "LightConePrimitive is only for LightType.Cone lights.");

            if (VertexDeclaration == null)
                VertexDeclaration = new VertexDeclaration(LightConeVertex.SizeInBytes, LightConeVertex.VertexElements);
            if (VertexBuffer == null)
            {
                var vertexData = new LightConeVertex[(CircleSegments + 2) * StateCount];
                SetUpTransitions((state, stateIndex1, stateIndex2) =>
                {
                    var state1 = Light.States[stateIndex1];
                    var state2 = Light.States[stateIndex2];

#if DEBUG_LIGHT_TRANSITIONS
                    Console.WriteLine("    Transition {0} is from state {1} to state {2} over {3:F1}s", state, stateIndex1, stateIndex2, state1.Duration);
#endif

                    Vector3 position1, position2, direction1, direction2;
                    float angle1, angle2, radius1, radius2, distance1, distance2;
                    Vector4 color1, color2;
                    LightViewer.CalculateLightCone(state1, out position1, out direction1, out angle1, out radius1, out distance1, out color1);
                    LightViewer.CalculateLightCone(state2, out position2, out direction2, out angle2, out radius2, out distance2, out color2);
                    var direction1Right = Vector3.Cross(direction1, Vector3.UnitY);
                    var direction1Up = Vector3.Cross(direction1Right, direction1);
                    var direction2Right = Vector3.Cross(direction2, Vector3.UnitY);
                    var direction2Up = Vector3.Cross(direction2Right, direction2);

                    for (var i = 0; i < CircleSegments; i++)
                    {
                        var a1 = MathHelper.TwoPi * i / CircleSegments;
                        var a2 = MathHelper.TwoPi * (i + 1) / CircleSegments;
                        var v1 = position1 + direction1 * distance1 + direction1Right * (float)(radius1 * Math.Cos(a1)) + direction1Up * (float)(radius1 * Math.Sin(a1));
                        var v2 = position2 + direction2 * distance2 + direction2Right * (float)(radius2 * Math.Cos(a2)) + direction2Up * (float)(radius2 * Math.Sin(a2));
                        vertexData[(CircleSegments + 2) * state + i] = new LightConeVertex(v1, v2, color1, color2);
                    }
                    vertexData[(CircleSegments + 2) * state + CircleSegments + 0] = new LightConeVertex(position1, position2, color1, color2);
                    vertexData[(CircleSegments + 2) * state + CircleSegments + 1] = new LightConeVertex(new Vector3(position1.X, position1.Y, position1.Z - distance1), new Vector3(position2.X, position2.Y, position2.Z - distance2), color1, color2);
                });
                VertexBuffer = new VertexBuffer(renderProcess.GraphicsDevice, VertexDeclaration, vertexData.Length, BufferUsage.WriteOnly);
                VertexBuffer.SetData(vertexData);
            }
            if (IndexBuffer == null)
            {
                var indexData = new short[6 * CircleSegments];
                for (var i = 0; i < CircleSegments; i++)
                {
                    var i2 = (i + 1) % CircleSegments;
                    indexData[6 * i + 0] = (short)(CircleSegments + 0);
                    indexData[6 * i + 1] = (short)i2;
                    indexData[6 * i + 2] = (short)i;
                    indexData[6 * i + 3] = (short)i;
                    indexData[6 * i + 4] = (short)i2;
                    indexData[6 * i + 5] = (short)(CircleSegments + 1);
                }
                IndexBuffer = new IndexBuffer(renderProcess.GraphicsDevice, typeof(short), indexData.Length, BufferUsage.WriteOnly);
                IndexBuffer.SetData(indexData);
            }
            if (BlendState_SourceZeroDestOne == null)
                BlendState_SourceZeroDestOne = new BlendState
                {
                    ColorSourceBlend = Blend.Zero,
                    ColorDestinationBlend = Blend.One,
                    AlphaSourceBlend = Blend.Zero,
                    AlphaDestinationBlend = Blend.One
                };

            UpdateState(lightViewer);
        }

        public override void Draw(GraphicsDevice graphicsDevice)
        {
            graphicsDevice.SetVertexBuffer(VertexBuffer);
            graphicsDevice.Indices = IndexBuffer;

#if DEBUG_LIGHT_CONE_FULL
            graphicsDevice.BlendState = Blendstate.AlphaBlend;
            graphicsDevice.DrawIndexedPrimitives(PrimitiveType.TriangleList, (CircleSegments + 2) * State, 0, CircleSegments + 2, 0, 2 * CircleSegments);
#else
            graphicsDevice.RasterizerState = RasterizerState.CullClockwise;
            graphicsDevice.DepthStencilState.StencilFunction = CompareFunction.Always;
            graphicsDevice.DepthStencilState.StencilPass = StencilOperation.Increment;
            graphicsDevice.DepthStencilState.DepthBufferFunction = CompareFunction.Greater;
            graphicsDevice.BlendState = BlendState_SourceZeroDestOne;
            graphicsDevice.DrawIndexedPrimitives(PrimitiveType.TriangleList, baseVertex: (CircleSegments + 2) * State, startIndex: 0, primitiveCount: 2 * CircleSegments);

            graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
            graphicsDevice.DepthStencilState.StencilFunction = CompareFunction.Less;
            graphicsDevice.DepthStencilState.StencilPass = StencilOperation.Zero;
            graphicsDevice.DepthStencilState.DepthBufferFunction = CompareFunction.LessEqual;
            graphicsDevice.BlendState = BlendState.AlphaBlend;
            graphicsDevice.DrawIndexedPrimitives(PrimitiveType.TriangleList, baseVertex: (CircleSegments + 2) * State, startIndex: 0, primitiveCount: 2 * CircleSegments);
#endif
        }

        public Vector3 Position1, Position2, Direction1, Direction2;
        public float Angle1, Angle2, Radius1, Radius2, Distance1, Distance2;
        public Vector4 Color1, Color2;

        protected override void UpdateStates(int stateIndex1, int stateIndex2)
        {
            // Cycling light: state index will be set above actual number of states
            if (stateIndex1 >= Light.States.Count)
                stateIndex1 = StateCount - stateIndex1;
            if (stateIndex2 >= Light.States.Count)
                stateIndex2 = StateCount - stateIndex2;

            var state1 = Light.States[stateIndex1];
            var state2 = Light.States[stateIndex2];

            LightViewer.CalculateLightCone(state1, out Position1, out Direction1, out Angle1, out Radius1, out Distance1, out Color1);
            LightViewer.CalculateLightCone(state2, out Position2, out Direction2, out Angle2, out Radius2, out Distance2, out Color2);
        }
    }

    struct LightConeVertex
    {
        public Vector3 PositionO;
        public Vector3 PositionT;
        public Vector4 ColorO;
        public Vector4 ColorT;

        public LightConeVertex(Vector3 position1, Vector3 position2, Vector4 color1, Vector4 color2)
        {
            PositionO = position1;
            PositionT = position2;
            ColorO = color1;
            ColorT = color2;
        }

        public static readonly VertexElement[] VertexElements = {
            new VertexElement(sizeof(float) * 0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
            new VertexElement(sizeof(float) * (3), VertexElementFormat.Vector3, VertexElementUsage.Position, 1),
            new VertexElement(sizeof(float) * (3 + 3), VertexElementFormat.Vector4, VertexElementUsage.Color, 0),
            new VertexElement(sizeof(float) * (3 + 3 + 4), VertexElementFormat.Vector4, VertexElementUsage.Color, 1),
        };

        public static int SizeInBytes = sizeof(float) * (3 + 3 + 4 + 4);
    }

    public class LightGlowMaterial : Material
    {
        readonly Texture2D LightGlowTexture;

        public LightGlowMaterial(Viewer viewer, string textureName)
            : base(viewer, textureName)
        {
            // TODO: This should happen on the loader thread.
            LightGlowTexture = textureName.StartsWith(Viewer.ContentPath, StringComparison.OrdinalIgnoreCase) ? SharedTextureManager.LoadInternal(Viewer.RenderProcess.GraphicsDevice, textureName) : Viewer.TextureManager.Get(textureName);
        }

        public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
        {
            var shader = Viewer.MaterialManager.LightGlowShader;
            shader.CurrentTechnique = shader.Techniques["LightGlow"];
            shader.LightGlowTexture = LightGlowTexture;

            graphicsDevice.BlendState = BlendState.NonPremultiplied;
            graphicsDevice.DepthStencilState = DepthStencilState.DepthRead;
        }

        public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {
            if (Processes.FpsInvestigation.Off("emissive")) return;
            var shader = Viewer.MaterialManager.LightGlowShader;

            foreach (var pass in shader.CurrentTechnique.Passes)
            {
                foreach (var item in renderItems)
                {
                    // Glow lights were not working properly because farPlaneDistance used by XNASkyProjection is hardcoded at 6100.  So when view distance was greater than 6100, the 
                    // glow lights were unable to render properly.
                    Matrix wvp = item.XNAMatrix * XNAViewMatrix * Viewer.Camera.XnaProjection;
                    shader.SetMatrix(ref wvp);
                    shader.SetFade(((LightPrimitive)item.RenderPrimitive).Fade);
                    pass.Apply();
                    item.RenderPrimitive.Draw(graphicsDevice);
                }
            }
        }

        public override void ResetState(GraphicsDevice graphicsDevice)
        {
            graphicsDevice.BlendState = BlendState.Opaque;
            graphicsDevice.DepthStencilState = DepthStencilState.Default;
        }

        public override bool GetBlending()
        {
            return true;
        }

        public override void Mark()
        {
            Viewer.TextureManager.Mark(LightGlowTexture);
            base.Mark();
        }
    }

    public class LightConeMaterial : Material
    {
        public LightConeMaterial(Viewer viewer)
            : base(viewer, null)
        {
        }

        public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
        {
            var shader = Viewer.MaterialManager.LightConeShader;
            shader.CurrentTechnique = shader.Techniques["LightCone"];

            graphicsDevice.BlendState = BlendState.NonPremultiplied;
            graphicsDevice.DepthStencilState = DepthStencilState.DepthRead;
            graphicsDevice.DepthStencilState.StencilEnable = true;
        }

        public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {
            var shader = Viewer.MaterialManager.LightConeShader;

            foreach (var pass in shader.CurrentTechnique.Passes)
            {
                foreach (var item in renderItems)
                {
                    // Light cone was originally using XNASkyProjection, but with no problems.
                    // Switched to Viewer.Camera.XnaProjection to keep the standard since farPlaneDistance used by XNASkyProjection is limited to 6100.
                    Matrix wvp = item.XNAMatrix * XNAViewMatrix * Viewer.Camera.XnaProjection;
                    shader.SetMatrix(ref wvp);
                    shader.SetFade(((LightPrimitive)item.RenderPrimitive).Fade);
                    pass.Apply();
                    item.RenderPrimitive.Draw(graphicsDevice);
                }
            }
        }

        public override void ResetState(GraphicsDevice graphicsDevice)
        {
            graphicsDevice.BlendState = BlendState.Opaque;
            graphicsDevice.DepthStencilState = DepthStencilState.Default;
            graphicsDevice.DepthStencilState.StencilEnable = false;
        }
    }
}
