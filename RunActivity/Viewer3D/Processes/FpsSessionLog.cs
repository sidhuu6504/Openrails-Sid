using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orts.Formats.Msts;
using ORTS.Common;

namespace Orts.Viewer3D.Processes
{
    internal struct FpsRenderTimes
    {
        internal long Shadows, River, Puddles, Scene, FogLights, ScreenReflection, PostProcess;
    }

    internal struct FpsDrawMetrics
    {
        internal long Draws, Primitives;
        internal static FpsDrawMetrics Between(GraphicsMetrics before, GraphicsMetrics after) =>
            new FpsDrawMetrics { Draws = after.DrawCount - before.DrawCount, Primitives = after.PrimitiveCount - before.PrimitiveCount };

        internal void Add(FpsDrawMetrics value)
        {
            Draws += value.Draws;
            Primitives += value.Primitives;
        }
    }

    internal struct FpsPassMetrics
    {
        internal FpsDrawMetrics Scene, Shadows, River, Puddles;
    }

    internal struct FpsUpdateTimes
    {
        internal long Total, Dispatch, Clear, StateUpdate, Sort, AutoSave, Simulation, Prepare;
    }

    internal static class FpsPassTest
    {
        static readonly string Mode = Environment.GetEnvironmentVariable("ORTS_FPS_PASS_TEST");
        internal static readonly bool RiverEnabled = !FpsInvestigation.Off("river") && !string.Equals(Mode, "no-river", StringComparison.OrdinalIgnoreCase);
        internal static readonly bool PuddlesEnabled = !FpsInvestigation.Off("planar") && !string.Equals(Mode, "no-puddle", StringComparison.OrdinalIgnoreCase);
    }

    internal sealed class FpsSessionLog : IDisposable
    {
        const string Header = "WallTime,SessionSeconds,Route,Activity,GameClockSeconds,Focused,Paused,Camera,Fov,TileX,TileZ,LocalX,LocalZ,SpeedKmh,DistanceM,Width,Height,Rain,FogVisibilityM,LoadedCars,OtherCarsWithin250m,NearestOtherCarM,FogLights,Frames,FPS,SessionFPS,FrameP95Ms,FrameWorstMs,FramesOver33ms,FramesOver50ms,RenderThreadAvgMs,RenderThreadMaxMs,UpdaterAvgMs,UpdaterWaitAvgMs,UpdaterWaitMaxMs,SceneAvgMs,ShadowAvgMs,RiverReflectionAvgMs,PuddleReflectionAvgMs,ScreenReflectionAvgMs,FogLightsAvgMs,PostProcessAvgMs,DrawCallsAvg,TrianglesAndLinesAvg,LoaderBusyPercent,GC0,GC1,GC2,ManagedMiB,ModelInstancing,DynamicShadows,ViewingDistanceM,TrainTileX,TrainTileZ,TrainLocalX,TrainLocalZ,NearestTrainStation,StationDistanceM,NearestCameraStation,CameraStationDistanceM,MovementEvent,StopSeconds,StopContext,NextSignalAspect,NextSignalDistanceM,PerformanceEvent,PossibleContributor";
        static readonly double MsPerTick = 1000d / Stopwatch.Frequency;
        const string PassHeader = ",MainDrawCallsAvg,MainPrimitivesAvg,ShadowDrawCallsAvg,ShadowPrimitivesAvg,RiverDrawCallsAvg,RiverPrimitivesAvg,PuddleDrawCallsAvg,PuddlePrimitivesAvg,OtherDrawCallsAvg,OtherPrimitivesAvg,RiverPassEnabled,PuddlePassEnabled,UpdaterMaxMs,UpdaterWorstWaitAtSeconds,UpdaterAtWorstWaitMs,UpdaterDispatchAtWorstWaitMs,UpdaterClearAtWorstWaitMs,UpdaterStateAtWorstWaitMs,UpdaterSortAtWorstWaitMs,AutoSaveAtWorstWaitMs,SimulationAtWorstWaitMs,PrepareAtWorstWaitMs,FrameMsHistogram";
        readonly Viewer viewer;
        readonly string location;
        readonly string activityFields;
        readonly BlockingCollection<string> output = new BlockingCollection<string>(32);
        readonly Task writer;
        readonly List<long> frameIntervals = new List<long>(256);
        readonly int[] frameHistogram = new int[501];
        readonly StringBuilder histogramText = new StringBuilder(256);
        readonly List<(string Name, WorldLocation Start, Vector2 Span)> platforms = new List<(string, WorldLocation, Vector2)>();
        readonly int[] gc = new int[3];
        long sessionStart, previous, intervalStart, renderSum, renderMax, updateSum, waitSum, waitMax, drawCalls, primitives;
        int slow33, slow50, loaderFrames, sessionFrames;
        FpsRenderTimes passes;
        FpsRenderTimes passPeaks;
        FpsPassMetrics passCounts;
        FpsUpdateTimes updateAtWorstWait;
        long worstWaitAt, updateMax;
        bool motionObserved, stopped;
        double stopClock;
        string stopContext = "";

        internal FpsSessionLog(Viewer viewer)
        {
            this.viewer = viewer;
            var directory = Environment.GetEnvironmentVariable("ORTS_FPS_LOG_DIRECTORY");
            if (string.IsNullOrWhiteSpace(directory))
                directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "OpenRails FPS");
            location = Path.Combine(directory, $"OpenRails-FPS-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Environment.ProcessId}.csv");
            var simulator = viewer.Simulator;
            activityFields = Csv(simulator.RouteName) + "," + Csv(simulator.ActivityFileName);
            if (simulator.TDB?.TrackDB?.TrItemTable is TrItem[] items)
            {
                for (int i = 0; i < items.Length; i++)
                {
                    if (items[i] is not PlatformItem platform || string.IsNullOrWhiteSpace(platform.Station))
                        continue;
                    var start = PlatformLocation(platform);
                    var span = Vector2.Zero;
                    if (platform.LinkedPlatformItemId < (uint)items.Length &&
                        items[platform.LinkedPlatformItemId] is PlatformItem end &&
                        string.Equals(platform.Station, end.Station, StringComparison.OrdinalIgnoreCase))
                    {
                        if (platform.LinkedPlatformItemId < (uint)i && end.LinkedPlatformItemId == (uint)i)
                            continue;
                        span = WorldLocation.GetDistance2D(start, PlatformLocation(end));
                        if (span.LengthSquared() > 1500 * 1500)
                            span = Vector2.Zero;
                    }
                    platforms.Add((platform.Station, start, span));
                }
            }
            for (int i = 0; i < gc.Length; i++)
                gc[i] = GC.CollectionCount(i);
            writer = Task.Run(WriteRows);
        }

        static string Csv(string value) => "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";
        static WorldLocation PlatformLocation(PlatformItem item) => new WorldLocation(item.TileX, item.TileZ, item.X, item.Y, item.Z);

        (string Name, string Distance) NearestStation(WorldLocation location)
        {
            float closest = 1800 * 1800;
            string name = "";
            foreach (var platform in platforms)
            {
                Vector2 toPoint = WorldLocation.GetDistance2D(platform.Start, location);
                float length = platform.Span.LengthSquared();
                if (length > 0)
                    toPoint -= Math.Clamp(Vector2.Dot(toPoint, platform.Span) / length, 0, 1) * platform.Span;
                float distance = toPoint.LengthSquared();
                if (distance < closest)
                {
                    closest = distance;
                    name = platform.Name;
                }
            }
            return (name, name.Length == 0 ? "" : MathF.Sqrt(closest).ToString("F1", CultureInfo.InvariantCulture));
        }

        void WriteRows()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(location));
                using var file = new StreamWriter(new FileStream(location, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite))
                {
                    AutoFlush = true,
                };
                file.WriteLine(Header + PassHeader);
                foreach (string row in output.GetConsumingEnumerable())
                    file.WriteLine(row);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Trace.TraceWarning($"Could not write Open Rails FPS log at {location}: {error.Message}");
            }
        }

        internal void Record(long now, long render, long wait, FpsUpdateTimes update, RenderFrame frame,
            GraphicsMetrics metrics, bool focused, bool loaderBusy, Point display)
        {
            if (previous == 0)
            {
                sessionStart = intervalStart = previous = now;
                return;
            }
            long interval = now - previous;
            previous = now;
            frameIntervals.Add(interval);
            sessionFrames++;
            renderSum += render;
            renderMax = Math.Max(renderMax, render);
            updateSum += update.Total;
            updateMax = Math.Max(updateMax, update.Total);
            waitSum += wait;
            if (wait > waitMax)
            {
                waitMax = wait;
                worstWaitAt = now;
                updateAtWorstWait = update;
            }
            drawCalls += metrics.DrawCount;
            primitives += metrics.PrimitiveCount;
            passCounts.Scene.Add(frame.PassMetrics.Scene);
            passCounts.Shadows.Add(frame.PassMetrics.Shadows);
            passCounts.River.Add(frame.PassMetrics.River);
            passCounts.Puddles.Add(frame.PassMetrics.Puddles);
            slow33 += interval * MsPerTick > 1000d / 30 ? 1 : 0;
            slow50 += interval * MsPerTick > 50 ? 1 : 0;
            loaderFrames += loaderBusy ? 1 : 0;
            var timing = frame.PerformanceTimes;
            passes.Scene += timing.Scene;
            passes.Shadows += timing.Shadows;
            passes.River += timing.River;
            passes.Puddles += timing.Puddles;
            passes.ScreenReflection += timing.ScreenReflection;
            passes.FogLights += timing.FogLights;
            passes.PostProcess += timing.PostProcess;
            passPeaks.Shadows = Math.Max(passPeaks.Shadows, timing.Shadows);
            passPeaks.River = Math.Max(passPeaks.River, timing.River);
            passPeaks.Puddles = Math.Max(passPeaks.Puddles, timing.Puddles);
            passPeaks.ScreenReflection = Math.Max(passPeaks.ScreenReflection, timing.ScreenReflection);
            passPeaks.FogLights = Math.Max(passPeaks.FogLights, timing.FogLights);
            passPeaks.PostProcess = Math.Max(passPeaks.PostProcess, timing.PostProcess);
            if (now - intervalStart < Stopwatch.Frequency)
                return;

            output.TryAdd(FormatRow(now, frame, focused, display));
            frameIntervals.Clear();
            intervalStart = now;
            renderSum = renderMax = updateSum = waitSum = waitMax = drawCalls = primitives = 0;
            slow33 = slow50 = loaderFrames = 0;
            passes = default;
            passPeaks = default;
            passCounts = default;
            updateAtWorstWait = default;
            worstWaitAt = updateMax = 0;
        }

        string FormatPasses(int samples)
        {
            var main = passCounts.Scene;
            var shadow = passCounts.Shadows;
            var river = passCounts.River;
            var puddle = passCounts.Puddles;
            double scale = 1d / samples;
            var otherDraws = drawCalls - main.Draws - shadow.Draws - river.Draws - puddle.Draws;
            var otherPrimitives = primitives - main.Primitives - shadow.Primitives - river.Primitives - puddle.Primitives;
            var update = updateAtWorstWait;
            var waitTime = worstWaitAt == 0 ? "" : ((worstWaitAt - sessionStart) / (double)Stopwatch.Frequency).ToString("F3", CultureInfo.InvariantCulture);
            // Bins record the upper millisecond edge. Index 500 also holds overflow.
            foreach (var interval in frameIntervals)
                frameHistogram[Math.Min(500, (int)Math.Ceiling(interval * MsPerTick))]++;
            histogramText.Clear();
            for (int i = 0; i < frameHistogram.Length; i++)
            {
                int count = frameHistogram[i];
                if (count == 0)
                    continue;
                if (histogramText.Length > 0)
                    histogramText.Append(';');
                histogramText.Append(i).Append(':').Append(count);
                frameHistogram[i] = 0;
            }
            return string.Create(CultureInfo.InvariantCulture, $",{main.Draws * scale:F1},{main.Primitives * scale:F1},{shadow.Draws * scale:F1},{shadow.Primitives * scale:F1},{river.Draws * scale:F1},{river.Primitives * scale:F1},{puddle.Draws * scale:F1},{puddle.Primitives * scale:F1},{otherDraws * scale:F1},{otherPrimitives * scale:F1},{FpsPassTest.RiverEnabled},{FpsPassTest.PuddlesEnabled},{updateMax * MsPerTick:F2},{waitTime},{update.Total * MsPerTick:F2},{update.Dispatch * MsPerTick:F2},{update.Clear * MsPerTick:F2},{update.StateUpdate * MsPerTick:F2},{update.Sort * MsPerTick:F2},{update.AutoSave * MsPerTick:F2},{update.Simulation * MsPerTick:F2},{update.Prepare * MsPerTick:F2},{histogramText}");
        }

        string FormatRow(long now, RenderFrame frame, bool focused, Point display)
        {
            int count = frameIntervals.Count;
            double elapsed = (double)(now - intervalStart) / Stopwatch.Frequency;
            double sessionElapsed = (double)(now - sessionStart) / Stopwatch.Frequency;
            frameIntervals.Sort();
            double p95 = frameIntervals[(int)Math.Ceiling(.95 * count) - 1] * MsPerTick;
            double worst = frameIntervals[count - 1] * MsPerTick;
            double meanMs = MsPerTick / count;
            var camera = viewer.Camera;
            var position = camera.CameraWorldLocation;
            var train = viewer.PlayerTrain;
            var cars = viewer.World.Trains.Cars;
            float nearestSquared = float.PositiveInfinity;
            int nearby = 0;
            foreach (var car in cars.Keys)
            {
                if (car.Train == null || car.Train == train)
                    continue;
                float distanceSquared = WorldLocation.GetDistanceSquared(position, car.WorldPosition.WorldLocation);
                nearestSquared = Math.Min(nearestSquared, distanceSquared);
                if (distanceSquared <= 250 * 250)
                    nearby++;
            }
            string nearest = float.IsFinite(nearestSquared) ? MathF.Sqrt(nearestSquared).ToString("F1", CultureInfo.InvariantCulture) : "";
            var loco = viewer.PlayerLocomotive;
            int gc0 = CollectionDelta(0), gc1 = CollectionDelta(1), gc2 = CollectionDelta(2);
            var settings = viewer.Settings;
            var trainPosition = loco?.WorldPosition.WorldLocation ?? position;
            var trainStation = NearestStation(trainPosition);
            var cameraStation = NearestStation(position);
            double speed = Math.Abs(loco?.SpeedMpS ?? 0) * 3.6;
            double clock = viewer.Simulator.ClockTime;
            bool paused = viewer.Simulator.Paused;
            string signal = train?.DistanceToSignal.HasValue == true ? train.GetNextSignalAspect(0).ToString() : "";
            string signalDistance = train?.DistanceToSignal?.ToString("F1", CultureInfo.InvariantCulture) ?? "";
            var movement = Movement(speed, clock, paused, train?.AtStation == true, signal,
                train?.DistanceToSignal, trainStation.Name, trainStation.Distance);
            var performance = Performance(count / elapsed, worst, focused, loaderFrames > 0, gc0 + gc1 + gc2, meanMs);
            return string.Create(CultureInfo.InvariantCulture, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff},{sessionElapsed:F2},{activityFields},{clock:F2},{focused},{paused},{camera.GetType().Name},{camera.FieldOfView:F1},{position.TileX},{position.TileZ},{position.Location.X:F1},{position.Location.Z:F1},{speed:F1},{loco?.DistanceM ?? 0:F1},{display.X},{display.Y},{frame.RainStrength:F3},{frame.FogVisibilityM:F1},{cars.Count},{nearby},{nearest},{frame.FogLightCount},{count},{count / elapsed:F2},{sessionFrames / sessionElapsed:F2},{p95:F2},{worst:F2},{slow33},{slow50},{renderSum * meanMs:F2},{renderMax * MsPerTick:F2},{updateSum * meanMs:F2},{waitSum * meanMs:F2},{waitMax * MsPerTick:F2},{passes.Scene * meanMs:F2},{passes.Shadows * meanMs:F2},{passes.River * meanMs:F2},{passes.Puddles * meanMs:F2},{passes.ScreenReflection * meanMs:F2},{passes.FogLights * meanMs:F2},{passes.PostProcess * meanMs:F2},{(double)drawCalls / count:F1},{(double)primitives / count:F1},{100d * loaderFrames / count:F1},{gc0},{gc1},{gc2},{GC.GetTotalMemory(false) / 1048576d:F1},{settings.ModelInstancing},{settings.DynamicShadows},{settings.ViewingDistance},{trainPosition.TileX},{trainPosition.TileZ},{trainPosition.Location.X:F1},{trainPosition.Location.Z:F1},{Csv(trainStation.Name)},{trainStation.Distance},{Csv(cameraStation.Name)},{cameraStation.Distance},{movement.Event},{movement.Duration},{Csv(movement.Context)},{signal},{signalDistance},{performance.Event},{Csv(performance.Hint)}") + FormatPasses(count);
        }

        (string Event, string Duration, string Context) Movement(double speed, double clock, bool paused,
            bool atStation, string signal, float? signalDistance, string nearestStation, string stationDistance)
        {
            if (paused)
                return ("Paused", "", "");
            if (stopped && speed <= 1.2)
                return ("Stopped", StopDuration(clock), stopContext);
            if (stopped)
            {
                stopped = false;
                return ("Departed", StopDuration(clock), stopContext);
            }
            if (speed <= 0.35)
            {
                stopped = true;
                stopClock = clock;
                if (atStation)
                    stopContext = "At station";
                else if (signal == nameof(MstsSignalAspect.STOP) && signalDistance is >= 0 and <= 250)
                    stopContext = "Stop signal nearby";
                else if (!string.IsNullOrEmpty(nearestStation) &&
                    double.TryParse(stationDistance, NumberStyles.Float, CultureInfo.InvariantCulture, out double metres) && metres <= 150)
                    stopContext = "Near platform";
                else
                    stopContext = "Other stop";
                bool first = !motionObserved;
                motionObserved = true;
                return (first ? "Started stopped" : "Stopped here", "0.0", stopContext);
            }
            motionObserved = true;
            return ("", "", "");
        }

        string StopDuration(double clock)
        {
            double elapsed = clock - stopClock;
            if (elapsed < -43200) elapsed += 86400;
            return Math.Max(0, elapsed).ToString("F1", CultureInfo.InvariantCulture);
        }

        (string Event, string Hint) Performance(double fps, double worst, bool focused, bool loader, int collections, double meanMs)
        {
            if (fps >= 30 && worst < 50)
                return ("", "");
            string flag = fps < 30 ? "Below 30 FPS" : "Stutter";
            if (!focused)
                return (flag, "Game window out of focus");

            var candidates = new (long Ticks, string Label)[]
            {
                (passPeaks.Puddles, "Puddle reflection"),
                (passPeaks.River, "River reflection"),
                (passPeaks.Shadows, "Shadows"),
                (passPeaks.ScreenReflection, "Screen reflections"),
                (passPeaks.FogLights, "Fog and lights"),
                (passPeaks.PostProcess, "Scene post-processing"),
            };
            string stage = "";
            long longest = 0;
            foreach (var candidate in candidates)
                if (candidate.Ticks > longest)
                    (longest, stage) = candidate;

            var hints = new List<string>(4);
            if (waitSum * meanMs >= 4 || waitMax * MsPerTick >= 14)
                hints.Add("Render waiting for simulation update");
            if (longest * MsPerTick >= Math.Max(5, renderMax * MsPerTick * .24))
                hints.Add(stage + " render time");
            else if (renderSum * meanMs >= 18 || renderMax * MsPerTick >= 30)
                hints.Add("Scene rendering");
            if (loader)
                hints.Add("Scenery or train loading active");
            if (collections > 0)
                hints.Add("Memory collection in this window");
            return (flag, hints.Count == 0 ? "Delay outside measured stages" : string.Join(" | ", hints));
        }

        int CollectionDelta(int generation)
        {
            int current = GC.CollectionCount(generation);
            int delta = current - gc[generation];
            gc[generation] = current;
            return delta;
        }

        public void Dispose()
        {
            output.CompleteAdding();
            if (writer.Wait(1000))
                output.Dispose();
        }
    }
}
