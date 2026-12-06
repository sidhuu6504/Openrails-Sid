using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Microsoft.Xna.Framework;
using Orts.Formats.Msts;
using Orts.Simulation;
using ORTS.Common;

namespace Orts.Viewer3D
{
    internal static class PlatformRouteLights
    {
        const float Spacing = 30;
        const float Offset = 5;
        const float Height = 6;
        const float MaxPlatformLength = 2000;

        internal static RouteLightFile Load(Simulator simulator)
        {
            var file = RouteLightFile.Load(simulator.RoutePath);
            if (file.PlatformDefaultsInitialized) return file;

            AddDefaults(file, simulator);
            // Save writes the full set, including edits and deletions. Later opens use that snapshot.
            file.PlatformDefaultsInitialized = true;
            return file;
        }

        static void AddDefaults(RouteLightFile file, Simulator simulator)
        {
            var track = simulator.TDB.TrackDB;
            var nodes = track.TrackNodes;
            var items = track.TrItemTable;
            if (nodes == null || items == null) return;

            var platformNodes = new Dictionary<int, TrackNode>();
            foreach (var node in nodes)
            {
                var references = node?.TrVectorNode?.TrItemRefs;
                if (references == null) continue;
                foreach (int id in references)
                    if ((uint)id < (uint)items.Length && items[id] is PlatformItem)
                        platformNodes.TryAdd(id, node);
            }

            var platformSides = new Dictionary<int, int>();
            if (simulator.Signals != null)
            {
                foreach (var details in simulator.Signals.PlatformDetailsList)
                {
                    int sides = (details.PlatformSide[0] ? 1 : 0) | (details.PlatformSide[1] ? 2 : 0);
                    if (sides == 0) continue;
                    foreach (int id in details.PlatformReference)
                        platformSides[id] = platformSides.GetValueOrDefault(id) | sides;
                }
            }

            // Keep existing hand-placed lights and avoid stacking a generated light on top of one.
            var placed = new Dictionary<Point, List<WorldLocation>>();
            foreach (var light in file.Lights) AddLocation(placed, light.Location);
            int before = file.Lights.Count;
            int platforms = 0;
            int failed = 0;
            int unmarkedSides = 0;
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i] is not PlatformItem start || start.LinkedPlatformItemId <= (uint)i ||
                    start.LinkedPlatformItemId >= (uint)items.Length) continue;
                int endId = (int)start.LinkedPlatformItemId;
                if (items[endId] is not PlatformItem end || end.LinkedPlatformItemId != (uint)i) continue;
                if (!platformNodes.TryGetValue(i, out var startNode) || !platformNodes.TryGetValue(endId, out var endNode))
                {
                    failed++;
                    continue;
                }

                int sides = platformSides.GetValueOrDefault(i) | platformSides.GetValueOrDefault(endId);
                if (sides == 0)
                {
                    // Match the platform-camera fallback when the route does not label a side.
                    sides = 1;
                    unmarkedSides++;
                }
                try
                {
                    if (!AddPlatform(file, simulator, nodes, start, end, startNode, endNode, sides, placed))
                        failed++;
                    else
                        platforms++;
                }
                catch (Exception error) when (error is InvalidDataException || error is TravellerInvalidDataException ||
                    error is TravellerInitializationException || error is Traveller.MissingTrackNodeException)
                {
                    failed++;
                    Trace.TraceInformation("Skipped platform lights for marker {0}: {1}", i, error.Message);
                }
            }

            Trace.TraceInformation("Created {0} default lights along {1} platforms ({2} without side flags, {3} unmatched).",
                file.Lights.Count - before, platforms, unmarkedSides, failed);
        }

        static bool AddPlatform(RouteLightFile file, Simulator simulator, TrackNode[] nodes, PlatformItem start, PlatformItem end,
            TrackNode startNode, TrackNode endNode, int sides, Dictionary<Point, List<WorldLocation>> placed)
        {
            if (!float.IsFinite(start.X) || !float.IsFinite(start.Z) || !float.IsFinite(end.X) || !float.IsFinite(end.Z)) return false;
            var traveller = new Traveller(simulator.TSectionDat, nodes, startNode, start.TileX, start.TileZ,
                start.X, start.Z, Traveller.TravellerDirection.Forward);
            var marker = new WorldLocation(start.TileX, start.TileZ, start.X, start.Y, start.Z);
            if (WorldLocation.GetDistance2D(traveller.WorldLocation, marker).LengthSquared() > 4) return false;

            float length = traveller.DistanceTo(endNode, end.TileX, end.TileZ, end.X, end.Y, end.Z, MaxPlatformLength);
            if (length < 0)
            {
                traveller.ReverseDirection();
                length = traveller.DistanceTo(endNode, end.TileX, end.TileZ, end.X, end.Y, end.Z, MaxPlatformLength);
            }
            if (!(length >= 1 && length <= MaxPlatformLength)) return false;

            // Centre the row within the marker pair, keeping equal margins at both ends.
            int gaps = (int)MathF.Floor((length - 1) / Spacing);
            float first = (length - gaps * Spacing) / 2;
            if (traveller.Move(first) > 0.01f) return false;
            string station = string.IsNullOrWhiteSpace(start.Station) ? "Platform" : start.Station;
            string label = string.IsNullOrWhiteSpace(start.ItemName) || start.ItemName == station
                ? station : $"{station} — {start.ItemName}";

            for (int n = 0; n <= gaps; n++)
            {
                if (n > 0 && traveller.Move(Spacing) > 0.01f) break;
                var position = traveller.WorldLocation;
                float heading = traveller.RotY;
                if (traveller.Direction == Traveller.TravellerDirection.Backward) heading -= MathHelper.Pi;
                if ((sides & 1) != 0) Place(file, position, heading, -Offset, label, placed);
                if ((sides & 2) != 0) Place(file, position, heading, Offset, label, placed);
            }
            return true;
        }

        static void Place(RouteLightFile file, WorldLocation position, float direction, float offset,
            string platform, Dictionary<Point, List<WorldLocation>> placed)
        {
            position.Location.X += offset * MathF.Cos(direction);
            position.Location.Z -= offset * MathF.Sin(direction);
            position.Location.Y += Height;
            position.Normalize();
            for (int z = -1; z <= 1; z++)
            for (int x = -1; x <= 1; x++)
                if (placed.TryGetValue(new Point(position.TileX + x, position.TileZ + z), out var locations) &&
                    locations.Exists(other => WorldLocation.GetDistanceSquared(other, position) < 4)) return;

            var light = new RouteLight
            {
                Platform = platform, TileX = position.TileX, TileZ = position.TileZ,
                X = position.Location.X, Y = position.Location.Y, Z = position.Location.Z,
                Rgb = 0xEEF1FF, Radius = 24, Intensity = 2.5f, BeamAngle = 115,
            };
            if (!light.IsValid) return;
            file.Lights.Add(light);
            AddLocation(placed, position);
        }

        static void AddLocation(Dictionary<Point, List<WorldLocation>> placed, WorldLocation position)
        {
            var tile = new Point(position.TileX, position.TileZ);
            if (!placed.TryGetValue(tile, out var locations))
                placed.Add(tile, locations = new List<WorldLocation>());
            locations.Add(position);
        }
    }
}
