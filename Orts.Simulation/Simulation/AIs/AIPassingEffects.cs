using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Orts.Simulation.Physics;
using Orts.Simulation.RollingStocks;
using ORTS.Common;

namespace Orts.Simulation.AIs
{
    internal sealed class AIPassingEffects
    {
        const float ApproachDistance = 500f;
        const float ClearDistance = 200f;
        const float DipDistance = 100f;
        const float DipDuration = 0.85f;

        // Sound, pause, and sound durations in seconds. A consist can use the same horn sample for all rhythms.
        static readonly float[][] Patterns =
        {
            new[] { 0.42f, 0.34f, 0.55f },
            new[] { 1.85f, 0.46f, 0.52f },
            new[] { 2.30f },
            new[] { 0.40f, 0.35f, 1.40f, 0.42f, 0.45f },
        };

        enum Sound { Horn, Bell, Sander }

        sealed class Encounter
        {
            internal TrainCar PlayerLocomotive;
            internal MSTSLocomotive Locomotive;
            internal int TravelSign;
            internal bool DipGiven;
            internal float DipRemaining;
            internal float SoundRemaining;
            internal float[] Pattern;
            internal int PatternIndex;
            internal int Bursts;
            internal Sound Sound;
            internal bool Sounding;
            internal int LastUpdate;
        }

        readonly Dictionary<Train, Encounter> encounters = new Dictionary<Train, Encounter>();
        readonly List<Train> expired = new List<Train>();
        int updateNumber;

        internal void Update(IEnumerable<Train> trains, TrainCar player, float elapsed, bool night)
        {
            if (elapsed <= 0) return;
            updateNumber++;
            Train playerTrain = player?.Train;
            if (playerTrain?.FrontTDBTraveller != null && playerTrain.RearTDBTraveller != null)
            {
                var playerFront = playerTrain.FrontTDBTraveller.WorldLocation;
                var playerRear = playerTrain.RearTDBTraveller.WorldLocation;
                var playerPosition = player.WorldPosition.WorldLocation;
                float playerHeading = playerTrain.FrontTDBTraveller.RotY;
                var playerDirection = new Vector2(MathF.Sin(playerHeading), MathF.Cos(playerHeading));
                if (float.IsFinite(playerPosition.Location.Y))
                {
                    foreach (Train train in trains)
                    {
                        if (train == playerTrain || train.TrainType != Train.TRAINTYPE.AI || train.FrontTDBTraveller == null)
                            continue;
                        UpdateTrain(train, player, playerPosition, playerFront, playerRear, playerDirection, elapsed, night);
                    }
                }
            }

            expired.Clear();
            foreach (var (train, encounter) in encounters)
            {
                if (encounter.LastUpdate == updateNumber) continue;
                train.AIPassingHeadlightDim = false;
                SetSound(encounter, false);
                expired.Add(train);
            }
            foreach (Train train in expired)
                encounters.Remove(train);
        }

        void UpdateTrain(Train train, TrainCar player, WorldLocation playerPosition, WorldLocation playerFront,
            WorldLocation playerRear, Vector2 playerDirection, float elapsed, bool night)
        {
            encounters.TryGetValue(train, out var encounter);
            int travelSign = train.SpeedMpS < -0.5f ? -1 : train.SpeedMpS > 0.5f ? 1 : encounter?.TravelSign ?? 0;
            if (travelSign == 0 || encounter != null && (travelSign != encounter.TravelSign || encounter.PlayerLocomotive != player))
                return;

            var trainEnd = travelSign > 0 ? train.FrontTDBTraveller : train.RearTDBTraveller;
            if (trainEnd == null) return;
            var trainEndLocation = trainEnd.WorldLocation;
            float searchDistance = ApproachDistance + Math.Max(player.Train.Length, 0f) + 120f;
            if (encounter == null && WorldLocation.GetDistance2D(trainEndLocation, playerPosition).LengthSquared() >
                searchDistance * searchDistance)
                return;

            var locomotive = encounter?.Locomotive ?? FindLocomotive(train, travelSign);
            if (locomotive == null || locomotive.Train != train) return;
            var position = locomotive.WorldPosition.WorldLocation;
            if (MathF.Abs(position.Location.Y - playerPosition.Location.Y) > 12f) return;
            float heading = trainEnd.RotY;
            var axis = new Vector2(MathF.Sin(heading), MathF.Cos(heading)) * travelSign;
            var front = WorldLocation.GetDistance2D(position, playerFront);
            var rear = WorldLocation.GetDistance2D(position, playerRear);
            var playerOffset = WorldLocation.GetDistance2D(position, playerPosition);
            var span = rear - front;
            float closest = Math.Clamp(-Vector2.Dot(front, span) / Math.Max(0.01f, span.LengthSquared()), 0f, 1f);
            var adjacent = front + span * closest;
            var (near, far, lateral) = ProjectWindow(front, rear, adjacent, axis);
            if (!float.IsFinite(near) || !float.IsFinite(far) || !float.IsFinite(lateral)) return;

            float corridor = 24f + Math.Clamp(near, 0f, ApproachDistance) * 0.09f;
            if (near > ApproachDistance || far < -ClearDistance || lateral > corridor + (encounter == null ? 0f : 12f))
                return;

            float relativeSpeed = MathF.Abs(train.SpeedMpS) - Vector2.Dot(axis, playerDirection) * player.Train.SpeedMpS;
            if (encounter == null)
            {
                if (relativeSpeed < 0.7f || MathF.Abs(Vector2.Dot(playerDirection, axis)) < 0.62f || far < 0 ||
                    (lateral < 3f && (trainEnd.TrackNodeIndex == player.Train.FrontTDBTraveller.TrackNodeIndex ||
                        trainEnd.TrackNodeIndex == player.Train.RearTDBTraveller.TrackNodeIndex)))
                    return;

                encounter = new Encounter
                {
                    Locomotive = locomotive,
                    PlayerLocomotive = player,
                    TravelSign = travelSign,
                    SoundRemaining = 0.35f + 2.20f * (float)Simulator.Random.NextDouble(),
                };
                encounters.Add(train, encounter);
            }
            encounter.LastUpdate = updateNumber;

            float headDistance = playerOffset.LengthSquared();
            if (!night)
                encounter.DipRemaining = 0;
            else if (!encounter.DipGiven && headDistance <= DipDistance * DipDistance &&
                Vector2.Dot(playerOffset, axis) > -10f && relativeSpeed > 0.5f)
            {
                encounter.DipGiven = true;
                encounter.DipRemaining = DipDuration;
            }
            train.AIPassingHeadlightDim = encounter.DipRemaining > 0;
            encounter.DipRemaining = Math.Max(0, encounter.DipRemaining - elapsed);

            if (MathF.Abs(train.SpeedMpS) < 0.5f || relativeSpeed < 0.15f)
            {
                SetSound(encounter, false);
                encounter.Pattern = null;
                encounter.SoundRemaining = Math.Max(0.7f, encounter.SoundRemaining);
                return;
            }

            UpdateSound(encounter, elapsed);
        }

        internal static (float Near, float Far, float Lateral) ProjectWindow(Vector2 front, Vector2 rear, Vector2 closest, Vector2 direction)
        {
            float a = Vector2.Dot(front, direction);
            float b = Vector2.Dot(rear, direction);
            return (Math.Min(a, b), Math.Max(a, b), Math.Abs(closest.X * direction.Y - closest.Y * direction.X));
        }

        static MSTSLocomotive FindLocomotive(Train train, int sign)
        {
            for (int i = 0; i < train.Cars.Count; i++)
            {
                var car = train.Cars[sign > 0 ? i : train.Cars.Count - 1 - i];
                if (car is MSTSLocomotive locomotive) return locomotive;
            }
            return null;
        }

        static void UpdateSound(Encounter encounter, float elapsed)
        {
            encounter.SoundRemaining -= elapsed;
            // Consume transitions while keeping the original rhythm with time acceleration.
            while (encounter.SoundRemaining <= 0)
            {
                if (encounter.Pattern == null)
                {
                    if (encounter.Bursts >= 3) return;
                    int choice = Simulator.Random.Next(10);
                    encounter.Sound = choice < 7 ? Sound.Horn : choice < 9 ? Sound.Bell : Sound.Sander;
                    encounter.Pattern = Patterns[Simulator.Random.Next(Patterns.Length)];
                    encounter.PatternIndex = 0;
                    encounter.Bursts++;
                }
                else if (++encounter.PatternIndex >= encounter.Pattern.Length)
                {
                    SetSound(encounter, false);
                    encounter.Pattern = null;
                    encounter.SoundRemaining += 7f + 8f * (float)Simulator.Random.NextDouble();
                    continue;
                }

                SetSound(encounter, encounter.PatternIndex % 2 == 0);
                float scale = encounter.Sound == Sound.Sander ? 0.70f : 1f;
                encounter.SoundRemaining += encounter.Pattern[encounter.PatternIndex] * scale;
            }
        }

        static void SetSound(Encounter encounter, bool sounding)
        {
            if (encounter.Sounding == sounding) return;
            encounter.Sounding = sounding;
            switch (encounter.Sound)
            {
                case Sound.Horn: encounter.Locomotive.AIPassingHorn = sounding; break;
                case Sound.Bell: encounter.Locomotive.AIPassingBell = sounding; break;
                case Sound.Sander: encounter.Locomotive.SignalAIPassingSanderSound(sounding); break;
            }
        }
    }
}
