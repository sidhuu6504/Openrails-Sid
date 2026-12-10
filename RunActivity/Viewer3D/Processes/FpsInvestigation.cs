using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ORTS.Common;

namespace Orts.Viewer3D.Processes
{
    internal static class FpsInvestigation
    {
        internal static readonly string Scene = Environment.GetEnvironmentVariable("ORTS_BENCH_SCENE");
        internal static readonly bool Active = !string.IsNullOrEmpty(Scene);
        internal static readonly bool Gpu = Environment.GetEnvironmentVariable("ORTS_BENCH_GPU") == "1";
        static readonly bool Images = Environment.GetEnvironmentVariable("ORTS_BENCH_IMAGES") == "1";
        static readonly string Flags = "," + Environment.GetEnvironmentVariable("ORTS_BENCH_OFF") + ",";
        static readonly HashSet<string> Disabled = new(Flags.Split(','), StringComparer.Ordinal);
        internal static bool Off(string flag) => Disabled.Contains(flag);
        internal static long RiverUpdates;
        internal static readonly bool WaterProbe = Environment.GetEnvironmentVariable("ORTS_BENCH_WATER_PROBE") == "1";
        static readonly List<string> WaterReceiverFrames = new();
        internal static int Section, SignalLights, ProjectedLights, RouteLights;
        static int maxSignal, maxProjected, maxRoute;
        static readonly bool Categories = Environment.GetEnvironmentVariable("ORTS_BENCH_CATEGORIES") == "1";
        static readonly long[,] Draws = new long[4, 3], Primitives = new long[4, 3];
        internal static GraphicsMetrics BeginDraw(GraphicsDevice device) => Categories && measuring && !exited ? device.Metrics : default;
        internal static void EndDraw(GraphicsDevice device, GraphicsMetrics before, RenderItem item, int section)
        {
            if (!Categories || !measuring || exited) return;
            var after = device.Metrics;
            var category = (item.Flags & ShapeFlags.Train) != 0 ? 0 : (item.Flags & ShapeFlags.Track) != 0 ? 1 : 2;
            Draws[section, category] += after.DrawCount - before.DrawCount;
            Primitives[section, category] += after.PrimitiveCount - before.PrimitiveCount;
        }

        static readonly Stopwatch warmup = new();
        static readonly string Folder = Environment.GetEnvironmentVariable("ORTS_FPS_LOG_DIRECTORY");
        static readonly double Start = Number("ORTS_BENCH_START");
        internal static readonly double FlashAt = Number("ORTS_BENCH_FLASH_AT");
        static readonly List<string> FlashFrames = new();
        static long previousDraw;
        static long previousRiverCullRefresh;
        static readonly List<string> RiverCullRows = new();
        static readonly double End = Number("ORTS_BENCH_END");
        static readonly float Yaw = (float)Number("ORTS_BENCH_YAW", 1.68);
        static readonly double Duration = Number("ORTS_BENCH_DURATION", 30);
        static double runStart, end;
        static bool started, measuring, exited, captured, poseSet;
        static long firstRiver, activeRiver, wet, rainGlass, fogSamples, flashes, frames;
        static int fogMax;
        static double Number(string key, double fallback=0) =>
            double.TryParse(Environment.GetEnvironmentVariable(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : fallback;

        internal static void Tick(GameStateViewer3D state, Viewer viewer, Game game, RenderFrame frame)
        {
            if (!Active || exited || viewer.Camera == null) return;
            if (!warmup.IsRunning) warmup.Start();
            if (!started)
            {
                if (!game.IsActive || warmup.Elapsed.TotalSeconds < 7) return;
                if (Scene == "Palakkad")
                {
                    var spot = new WorldLocation(-2495, 12735, -936.5f, 0f, -38.7f);
                    spot.Location.Y = viewer.Tiles.GetElevation(spot) + 7.0f;
                    var free = new FreeRoamCamera(viewer, viewer.Camera);
                    free.InvestigationPose(spot, 0.04f, Yaw);
                    free.FieldOfView = 60f;
                    free.ScreenChanged();
                    poseSet = true;
                }
                if (viewer.QuitWindow != null) viewer.QuitWindow.Visible = false;
                if (viewer.Simulator.ActivityRun != null && viewer.ActivityWindow?.Visible == true) viewer.ActivityWindow.CloseBox();
                if (viewer.ActivityWindow != null) viewer.ActivityWindow.Visible = false;
                viewer.Simulator.Paused = false;
                runStart = viewer.Simulator.ClockTime;
                end = End > 0 ? End : runStart + Duration + 2;
                started = true;
                return;
            }
            var clock = frame.ClockTime;
            double windowStart = Start > 0 ? Start : runStart + 2;
            if (clock < windowStart - 0.5 && poseSet)
            {
                viewer.Simulator.GameSpeed = clock < windowStart - 16 ? 8f : 1f;
                if (viewer.Simulator.Paused)
                {
                    if (viewer.Simulator.ActivityRun != null && viewer.ActivityWindow?.Visible == true) viewer.ActivityWindow.CloseBox();
                    if (viewer.ActivityWindow != null) viewer.ActivityWindow.Visible = false;
                    viewer.Simulator.Paused = false;
                }
            }
            if (clock < windowStart) return;
            if (!game.IsActive || viewer.Simulator.Paused)
            {
                File.WriteAllText(Path.Combine(Folder,"Invalid.txt"),FormattableString.Invariant($"Focus={game.IsActive}, paused={viewer.Simulator.Paused}, game clock {clock:F3}"));
                exited=true;
                game.Exit();
                return;
            }
            if (!measuring) { firstRiver=RiverUpdates; measuring=true; }
            maxSignal = Math.Max(maxSignal, SignalLights);
            maxProjected = Math.Max(maxProjected, ProjectedLights);
            maxRoute = Math.Max(maxRoute, RouteLights);
            frames++;
            if (frame.PerformanceTimes.River>0) activeRiver++;
            if (RiverCasterCulling.Profile && previousRiverCullRefresh != RiverUpdates)
            {
                previousRiverCullRefresh = RiverUpdates;
                var c = frame.RiverCasters;
                double ms = 1000d / Stopwatch.Frequency;
                RiverCullRows.Add(FormattableString.Invariant($"{clock:F4},{c.Tested},{c.Unknown},{c.Rejected},{c.NearRejected},{c.DrawsTested},{c.DrawsRejected},{c.PrimitivesTested},{c.PrimitivesRejected},{c.BoundsTicks*ms:F5},{c.CheckTicks*ms:F5},{c.FilterTicks*ms:F5}"));
            }
            if (WaterProbe)
                WaterReceiverFrames.Add(FormattableString.Invariant($"{clock:F4},{frame.ProbeWaterBounds},{frame.ProbeWaterPatches},{frame.PerformanceTimes.River>0}"));
            if (frame.PerformanceTimes.Puddles>0) wet++;
            if (frame.ActiveCabRain?.HasVisibleWater==true) rainGlass++;
            if (frame.PerformanceTimes.FogLights>0) fogSamples++;
            fogMax=Math.Max(fogMax,frame.FogLightCount);
            if (frame.Lightning.Brightness>0f) flashes++;
            if (FlashAt > 0)
            {
                long now = Stopwatch.GetTimestamp();
                if (previousDraw != 0)
                    FlashFrames.Add(FormattableString.Invariant($"{clock:F4},{1000d * (now-previousDraw) / Stopwatch.Frequency:F3},{frame.Lightning.Brightness:F4}"));
                previousDraw = now;
            }
            if (Images && !captured && clock >= windowStart+4)
            {
                var device=game.GraphicsDevice;
                var p=device.PresentationParameters;
                var pixels=new uint[p.BackBufferWidth*p.BackBufferHeight];
                device.GetBackBufferData(pixels);
                for(int i=0;i<pixels.Length;i++) pixels[i]|=0xff000000;
                using var image=new Texture2D(device,p.BackBufferWidth,p.BackBufferHeight);
                image.SetData(pixels);
                using var file=File.Create(Path.Combine(Folder,"View.png"));
                image.SaveAsPng(file,p.BackBufferWidth,p.BackBufferHeight);
                captured=true;
            }
            if (clock < end) return;
            File.WriteAllText(Path.Combine(Folder,"Window.txt"),FormattableString.Invariant($"{windowStart:F3},{clock:F3}"));
            File.WriteAllText(Path.Combine(Folder,"Activity.csv"),
                "Frames,RiverActive,RiverUpdates,WetPlanar,VisibleCabRain,FogDraws,MaxFogLights,FlashFrames,CameraY,Yaw,Flags,MaxSignalLights,MaxProjectedLights,MaxRouteLights\n" +
                FormattableString.Invariant($"{frames},{activeRiver},{RiverUpdates-firstRiver},{wet},{rainGlass},{fogSamples},{fogMax},{flashes},{viewer.Camera.Location.Y:F2},{Yaw:F3},\"{Flags}\",{maxSignal},{maxProjected},{maxRoute}"));
            if (RiverCasterCulling.Profile)
            {
                RiverCullRows.Insert(0, "Clock,TestedInstances,UnknownInstances,RejectedInstances,NearRejected,TestedDraws,RejectedDraws,TestedPrimitives,RejectedPrimitives,BoundsCpuMs,CheckCpuMs,FilterCpuMs");
                File.WriteAllLines(Path.Combine(Folder, "RiverCull.csv"), RiverCullRows);
            }
            if (WaterProbe)
            {
                WaterReceiverFrames.Insert(0, "Clock,AggregateBounds,PatchBounds,RiverActive");
                File.WriteAllLines(Path.Combine(Folder, "WaterReceivers.csv"), WaterReceiverFrames);
            }
            if (FlashAt > 0)
            {
                FlashFrames.Insert(0, "Clock,FrameIntervalMs,FlashBrightness");
                File.WriteAllLines(Path.Combine(Folder, "FlashFrames.csv"), FlashFrames);
            }
            if (Categories)
            {
                using var profile = File.CreateText(Path.Combine(Folder, "Categories.csv"));
                profile.WriteLine("Pass,Category,DrawCalls,Primitives");
                string[] passes = { "Scene", "River", "WetPlanar", "Shadow" };
                string[] categories = { "RollingStock", "Track", "Other" };
                for (int pass = 0; pass < passes.Length; pass++)
                    for (int category = 0; category < categories.Length; category++)
                        profile.WriteLine($"{passes[pass]},{categories[category]},{Draws[pass, category]},{Primitives[pass, category]}");
            }
            exited=true;
            game.Exit();
        }
    }
}
