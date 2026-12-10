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
        static readonly List<string> LightRows = new();
        static readonly List<string> WetBoundsRows = new();
        static readonly int[] Prepared = new int[3], Submitted = new int[3];
        static readonly long[] PreparationTicks = new long[3];
        internal static long BeginLightPreparation() => Active ? Stopwatch.GetTimestamp() : 0;
        internal static int RecordLights(int family, string name, int prepared, long started)
        {
            if (!Active) return prepared;
            Prepared[family] = prepared;
            Submitted[family] = Off(name) ? 0 : prepared;
            PreparationTicks[family] = Stopwatch.GetTimestamp() - started;
            return Submitted[family];
        }

        static readonly Stopwatch warmup = new();
        static readonly string Folder = Environment.GetEnvironmentVariable("ORTS_FPS_LOG_DIRECTORY");
        static readonly double Start = Number("ORTS_BENCH_START");
        static readonly double End = Number("ORTS_BENCH_END");
        internal static readonly int WetTargetCap = Environment.GetEnvironmentVariable("ORTS_BENCH_WET_TARGET") switch
        {
            "320" => 320,
            "480" => 480,
            _ => 640,
        };
        static int wetTargetWidth, wetTargetHeight;
        static bool wetTargetSizeChanged;
        internal static void RecordWetTarget(int width, int height)
        {
            if (!Active || !measuring) return;
            wetTargetSizeChanged |= wetTargetWidth != 0 && (wetTargetWidth != width || wetTargetHeight != height);
            wetTargetWidth = width;
            wetTargetHeight = height;
        }
        static readonly List<string> ReuseRows = new();

        internal static void RecordWetReuse(double clock, bool reuse, bool first, bool expired, bool cooldown,
            bool camera, bool plane, bool light, bool atmosphere, bool membership, int unknown, int moved,
            double age, double checkMs)
        {
            if (Active && clock >= Start && clock < End)
                ReuseRows.Add(FormattableString.Invariant($"{clock:F4},{reuse},{first},{expired},{cooldown},{camera},{plane},{light},{atmosphere},{membership},{unknown},{moved},{age:F5},{checkMs:F5}"));
        }
        static readonly float Yaw = (float)Number("ORTS_BENCH_YAW", 1.68);
        static readonly double Duration = Number("ORTS_BENCH_DURATION", 30);
        static double runStart, end;
        static bool started, measuring, exited, poseSet;
        static int captured;
        static readonly bool Exterior = Environment.GetEnvironmentVariable("ORTS_BENCH_EXTERIOR") == "1";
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
                if (Exterior && Scene == "Town")
                {
                    viewer.FrontCamera.Activate();
                    viewer.Camera.FieldOfView = 60;
                    viewer.Camera.ScreenChanged();
                }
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
            frames++;
            double ms = 1000d / Stopwatch.Frequency;
            LightRows.Add(FormattableString.Invariant($"{clock:F4},{Prepared[0]},{Submitted[0]},{PreparationTicks[0]*ms:F5},{Prepared[1]},{Submitted[1]},{PreparationTicks[1]*ms:F5},{Prepared[2]},{Submitted[2]},{PreparationTicks[2]*ms:F5}"));
            Array.Clear(Prepared, 0, Prepared.Length);
            Array.Clear(Submitted, 0, Submitted.Length);
            Array.Clear(PreparationTicks, 0, PreparationTicks.Length);
            if (frame.PerformanceTimes.River>0) activeRiver++;
            if (frame.PerformanceTimes.Puddles>0)
            {
                wet++;
                if (RiverCasterCulling.Profile)
                {
                    var c = frame.RiverCasters;
                    WetBoundsRows.Add(FormattableString.Invariant($"{clock:F4},{c.Tested},{c.Unknown},{c.Rejected},{c.NearRejected},{frame.WetTestedDraws},{frame.WetRejectedDraws},{frame.WetExtraRejectedDraws},{frame.WetTestedPrimitives},{frame.WetRejectedPrimitives},{c.BoundsTicks*ms:F5},{c.CheckTicks*ms:F5}"));
                }
            }
            if (frame.ActiveCabRain?.HasVisibleWater==true) rainGlass++;
            if (frame.PerformanceTimes.FogLights>0) fogSamples++;
            fogMax=Math.Max(fogMax,frame.FogLightCount);
            if (frame.Lightning.Brightness>0f) flashes++;
            if (Images && Scene == "Town" && !Exterior && captured == 4 && clock >= windowStart + 14 &&
                viewer.Camera != viewer.FrontCamera)
            {
                viewer.FrontCamera.Activate();
                viewer.Camera.FieldOfView = 60;
                viewer.Camera.ScreenChanged();
            }
            if (Images && captured < 8 && clock >= windowStart + 2 + captured * 3.5)
            {
                var device=game.GraphicsDevice;
                var p=device.PresentationParameters;
                var pixels=new uint[p.BackBufferWidth*p.BackBufferHeight];
                device.GetBackBufferData(pixels);
                for(int i=0;i<pixels.Length;i++) pixels[i]|=0xff000000;
                using var image=new Texture2D(device,p.BackBufferWidth,p.BackBufferHeight);
                image.SetData(pixels);
                using var file=File.Create(Path.Combine(Folder,$"View-{captured:D2}.png"));
                image.SaveAsPng(file,p.BackBufferWidth,p.BackBufferHeight);
                captured++;
            }
            if (clock < end) return;
            if (RiverCasterCulling.Profile)
            {
                WetBoundsRows.Insert(0, "Clock,ReliableGroups,UnknownGroups,RejectedGroups,NearRejected,TrackedDraws,RejectedDraws,RejectedExtraDraws,TrackedPrimitives,RejectedPrimitives,BoundsCpuMs,CheckCpuMs");
                File.WriteAllLines(Path.Combine(Folder, "WetBounds.csv"), WetBoundsRows);
            }
            if (WetReuseProbe.Active)
            {
                ReuseRows.Insert(0, "Clock,Reuse,TargetOrGap,Expired,Cooldown,CameraOrProjection,Plane,Lighting,Atmosphere,Membership,UnknownDraws,MovedDraws,AgeMs,CheckMs");
                File.WriteAllLines(Path.Combine(Folder, "WetReuseEligibility.csv"), ReuseRows);
            }
            LightRows.Insert(0, "Clock,ProjectedActive,ProjectedSubmitted,ProjectedPrepareMs,SignalActive,SignalSubmitted,SignalPrepareMs,RouteActive,RouteSubmitted,RoutePrepareMs");
            File.WriteAllLines(Path.Combine(Folder,"LightCounts.csv"), LightRows);
            File.WriteAllText(Path.Combine(Folder, "WetTarget.csv"), "Width,Height,SizeChanged\n" +
                FormattableString.Invariant($"{wetTargetWidth},{wetTargetHeight},{wetTargetSizeChanged}"));
            File.WriteAllText(Path.Combine(Folder,"Window.txt"),FormattableString.Invariant($"{windowStart:F3},{clock:F3}"));
            File.WriteAllText(Path.Combine(Folder,"Activity.csv"),
                "Frames,RiverActive,RiverUpdates,WetPlanar,VisibleCabRain,FogDraws,MaxFogLights,FlashFrames,CameraY,Yaw,Flags\n" +
                FormattableString.Invariant($"{frames},{activeRiver},{RiverUpdates-firstRiver},{wet},{rainGlass},{fogSamples},{fogMax},{flashes},{viewer.Camera.Location.Y:F2},{Yaw:F3},\"{Flags}\""));
            exited=true;
            game.Exit();
        }
    }
}
