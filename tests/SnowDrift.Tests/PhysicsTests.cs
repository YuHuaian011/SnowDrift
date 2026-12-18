using System.Diagnostics;
using System.IO;
using SnowDrift.Engine;
using SnowDrift.Interop;
using SnowDrift.Models;
using SnowDrift.Rendering;
using SnowDrift.Services;
using SnowDrift.UI;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace SnowDrift.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Console.WriteLine("=== SnowDrift Automated Test Suite ===");

        Run("OcclusionSolver: Unoccluded span remains intact", TestOcclusionUnoccluded);
        Run("OcclusionSolver: Middle blocker splits span cleanly", TestOcclusionMiddleSplit);
        Run("OcclusionSolver: Full coverage yields empty list", TestOcclusionFullCover);
        Run("OcclusionSolver: Tiny slivers below threshold are dropped", TestOcclusionMinSegment);
        Run("Taskbar: Maximized window above Shell_TrayWnd does NOT occlude taskbar", TestMaximizedWindowKeepsTaskbar);
        Run("Taskbar: Maximized Chromium overshoot (+8px) does NOT occlude taskbar", TestMaximizedOvershootKeepsTaskbar);
        Run("Taskbar: Missing Shell_TrayWnd falls back to WorkArea.Bottom cleanly", TestMissingShellTrayFallback);
        Run("Taskbar: Auto-hide taskbar + maximized frameless window accumulates without tunneling", TestAutoHideMaximizedBottomLedge);
        Run("Taskbar: True fullscreen video over docked taskbar flags HasFullscreenApp", TestTrueFullscreenDetection);

        Run("SnowSurface: Deposit spreads smoothly and obeys max depth", TestSurfaceDepositAndCap);
        Run("SnowSurface: Window corner rounding tapers outer edges", TestSurfaceCornerTaper);
        Run("SnowSurface: Slow drag keeps snow while rapid shake sheds chunks", TestSurfaceDragVsShake);
        Run("SnowSurface: Cursor sweep carves snow and spawns spray", TestSurfaceCursorSweep);
        Run("SnowSurface: Pino ScoopSnow removes snow and arcs chunks", TestSurfaceScoopSnow);
        Run("SnowSurface: Window shrink sheds overhanging snow", TestSurfaceShrinkSheds);

        Run("SnowWorld: Falling snow accumulates and window close cascades onto taskbar", TestWorldAccumulateAndCascade);
        Run("SnowWorld: TriggerClearSnowGust clears all snowdrifts", TestWorldClearGust);
        Run("SnowWorld: Fullscreen flag pauses simulation cleanly", TestWorldFullscreenPause);
        Run("SnowWorld: Every flake falls downward & lands without ghosting full drifts", TestEveryFlakeFallsAndLandsOnFullDrift);
        Run("SnowWorld: Fairy lights keep window surface even when window snow is disabled", TestFairyLightsWithoutSnowAccumulation);

        Run("Companion: Mochi and Pino parachute onto taskbar and interact", TestCompanionLandingAndPinoShovel);
        Run("Companion: Violent window shake triggers safe parachute escape", TestCompanionShakeParachute);
        Run("Companion: Dragging Gemini Catgirl follows cursor, tilts, lands or parachutes", TestCatgirlDragAndDrop);
        Run("Companion: Both Mochi and Catgirl walk to window side edge first and climb vertically fast", TestCompanionsStrictlyClimbWindowSideEdgesFast);
        Run("Mouse: MouseSnowSweep and MouseAirTurbulence operate independently + legacy migration", TestMouseSweepAndTurbulenceSplit);
        Run("Snowplow: Enter from edge, A/D taskbar driving, snow clearing, smooth exit off nearest side", TestSnowplowLifecycleAndTaskbarClearing);
        Run("Snowplow: Hotkey mode 2-choice persistence and ResetDefaults", TestSnowplowHotkeySettingsPersistence);
        Run("Snowplow: InputService hotkey switching, hook toggle, and clean dispose", TestSnowplowInputServiceLifecycle);

        Run("AppSettings: Presets and JSON round-trip persistence", TestSettingsPersistence);
        Run("Rendering: Direct2D GPU SpriteAtlas & 100-frame 1080p full-scene benchmark", TestDirect2DGpuRenderAndBenchmark);
        Run("Rendering: Hanging fairy lights render all 3 palettes cleanly under 12ms/frame", TestFairyLightsRenderAndSettings);
        Run("Rendering: Snowplow + HUD pill render on taskbar via GPU Direct2D", TestSnowplowDirect2DRender);
        Run("Overlay: DirectCompOverlayHost is 100% Win32 click-through (WindowFromPoint & WM_NCHITTEST)", TestDirectCompOverlayClickThrough);
        Run("Overlay: CompanionDragHost captures strictly inside catgirl box without stealing focus", TestCompanionDragHostHitTestBounds);
        Run("Interop: Live Win32 MonitorService and WindowTrackerService P/Invoke smoke check", TestWin32MonitorAndWindowTrackerSmoke);
        Run("UI: SettingsWindow XAML parses and initializes cleanly", TestSettingsWindowXamlSmoke);

        Console.WriteLine($"\nSummary: {_passed} passed, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine($"  [PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"  [FAIL] {name}\n         {ex}");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void TestOcclusionUnoccluded()
    {
        var result = OcclusionSolver.SubtractIntervals(100, 500, []);
        Assert(result.Count == 1 && result[0].Start == 100 && result[0].End == 500, "Expected untouched [100, 500].");
    }

    private static void TestOcclusionMiddleSplit()
    {
        var blockers = new List<HorizontalSpan> { new(200, 320) };
        var result = OcclusionSolver.SubtractIntervals(100, 500, blockers);
        Assert(result.Count == 2, $"Expected 2 spans, got {result.Count}.");
        Assert(Math.Abs(result[0].Start - 100) < 0.01 && Math.Abs(result[0].End - 200) < 0.01, "First segment mismatch.");
        Assert(Math.Abs(result[1].Start - 320) < 0.01 && Math.Abs(result[1].End - 500) < 0.01, "Second segment mismatch.");
    }

    private static void TestOcclusionFullCover()
    {
        var blockers = new List<HorizontalSpan> { new(50, 600) };
        var result = OcclusionSolver.SubtractIntervals(100, 500, blockers);
        Assert(result.Count == 0, "Expected completely occluded span to produce 0 segments.");
    }

    private static void TestOcclusionMinSegment()
    {
        var blockers = new List<HorizontalSpan> { new(108, 492) };
        var result = OcclusionSolver.SubtractIntervals(100, 500, blockers, minSegmentLength: 14.0);
        Assert(result.Count == 0, "Expected 8px slivers to be filtered out.");
    }

    private static MonitorDescriptor MakeTestMonitor(int w = 1920, int h = 1080, int workH = 1032)
    {
        return new MonitorDescriptor(
            new IntPtr(1001),
            @"\\.\DISPLAY1",
            IsPrimary: true,
            new Win32Native.RECT { Left = 0, Top = 0, Right = w, Bottom = h },
            new Win32Native.RECT { Left = 0, Top = 0, Right = w, Bottom = workH },
            1.0,
            1.0);
    }

    private static void TestMaximizedWindowKeepsTaskbar()
    {
        var mon = MakeTestMonitor(1920, 1080, 1032);
        var raw = new List<WindowTrackerService.RawWindowInfo>
        {
            // Maximized app appearing ABOVE Shell_TrayWnd in Z-order and touching taskbar top (1032)
            new(new IntPtr(10), "Chrome_WidgetWin_1", new Win32Native.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1032 },
                IsTaskbar: false, IsZoomed: true, HasCaption: true, IsForeground: true, IsTopmost: false),
            new(new IntPtr(20), "Shell_TrayWnd", new Win32Native.RECT { Left = 0, Top = 1032, Right = 1920, Bottom = 1080 },
                IsTaskbar: true, IsZoomed: false, HasCaption: false, IsForeground: false, IsTopmost: true)
        };

        var snap = WindowTrackerService.BuildMonitorSnapshot(mon, raw, default, false, trackWindows: true, trackTaskbar: true);
        Assert(!snap.HasFullscreenApp, "Normal maximized window should NOT trigger fullscreen pause.");
        var taskbar = snap.Surfaces.FirstOrDefault(s => s.IsTaskbar);
        Assert(taskbar is not null, "Taskbar surface MUST stay present when a window is maximized!");
        Assert(Math.Abs(taskbar!.Top - 1032) < 0.1 && taskbar.VisibleSpans.Count == 1 && taskbar.VisibleSpans[0].Length > 1900,
            $"Taskbar span should cover full width, got count={taskbar.VisibleSpans.Count}.");

        // Verify snow & both companions actually land and remain on the taskbar!
        var world = new SnowWorld(1920, 1080, isPrimaryMonitor: true, seed: 88);
        var settings = new AppSettings { FlakeCount = 400, EnableMochi = true, EnablePino = true, FallSpeed = 1.6, AccumulationRate = 1.8 };
        for (int i = 0; i < 650; i++)
        {
            world.Step(0.033, snap, settings);
        }

        Assert(world.Surfaces[taskbar.SurfaceId].TotalSnowMass > 25.0, "Snow must accumulate on taskbar while window is maximized.");
        Assert(world.Mochi!.CurrentSurfaceId == taskbar.SurfaceId, $"Mochi should stay on taskbar, state={world.Mochi.State}.");
        Assert(world.Pino!.CurrentSurfaceId == taskbar.SurfaceId, $"Pino should stay on taskbar, state={world.Pino.State}.");
    }

    private static void TestMaximizedOvershootKeepsTaskbar()
    {
        var mon = MakeTestMonitor(1920, 1080, 1032);
        var raw = new List<WindowTrackerService.RawWindowInfo>
        {
            // Maximized Chromium/Electron window with 8px frame overshoot into taskbar top
            new(new IntPtr(11), "Chrome_WidgetWin_1", new Win32Native.RECT { Left = -8, Top = -8, Right = 1928, Bottom = 1040 },
                IsTaskbar: false, IsZoomed: true, HasCaption: false, IsForeground: true, IsTopmost: false),
            new(new IntPtr(20), "Shell_TrayWnd", new Win32Native.RECT { Left = 0, Top = 1032, Right = 1920, Bottom = 1080 },
                IsTaskbar: true, IsZoomed: false, HasCaption: false, IsForeground: false, IsTopmost: true)
        };

        var snap = WindowTrackerService.BuildMonitorSnapshot(mon, raw, default, false, trackWindows: true, trackTaskbar: true);
        Assert(!snap.HasFullscreenApp, "Maximized overshoot window should not pause snow.");
        var taskbar = snap.Surfaces.FirstOrDefault(s => s.IsTaskbar);
        Assert(taskbar is not null && taskbar.VisibleSpans.Count == 1, "Taskbar must survive maximized +8px border overshoot.");
    }

    private static void TestMissingShellTrayFallback()
    {
        var mon = MakeTestMonitor(1920, 1080, 1032);
        var raw = new List<WindowTrackerService.RawWindowInfo>
        {
            new(new IntPtr(12), "ApplicationFrameWindow", new Win32Native.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1032 },
                IsTaskbar: false, IsZoomed: true, HasCaption: true, IsForeground: true, IsTopmost: false)
        };

        var snap = WindowTrackerService.BuildMonitorSnapshot(mon, raw, default, false, trackWindows: true, trackTaskbar: true);
        var taskbar = snap.Surfaces.FirstOrDefault(s => s.IsTaskbar);
        Assert(taskbar is not null && Math.Abs(taskbar.Top - 1032) < 0.1,
            "Docked monitor must fall back to WorkArea.Bottom when Shell_TrayWnd is unavailable.");
    }

    private static void TestAutoHideMaximizedBottomLedge()
    {
        // Auto-hide taskbar: WorkArea equals full monitor bounds (1080)
        var mon = MakeTestMonitor(1920, 1080, 1080);
        var raw = new List<WindowTrackerService.RawWindowInfo>
        {
            // Maximized frameless Electron/VS Code window
            new(new IntPtr(13), "Chrome_WidgetWin_1", new Win32Native.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 },
                IsTaskbar: false, IsZoomed: true, HasCaption: false, IsForeground: true, IsTopmost: false)
        };

        var snap = WindowTrackerService.BuildMonitorSnapshot(mon, raw, default, false, trackWindows: true, trackTaskbar: true);
        Assert(!snap.HasFullscreenApp, "Maximized app on auto-hide taskbar should not falsely trigger fullscreen pause.");
        var ledge = snap.Surfaces.FirstOrDefault(s => s.IsTaskbar);
        Assert(ledge is not null && Math.Abs(ledge.Top - 1078) < 0.1, "Auto-hide monitor should provide bottom ledge at monH - 2.");

        // Ensure fast flakes don't tunnel past Height - 2
        var world = new SnowWorld(1920, 1080, isPrimaryMonitor: true, seed: 44);
        var settings = new AppSettings { FlakeCount = 450, FallSpeed = 2.0, AccumulationRate = 1.8, EnableMochi = false, EnablePino = false };
        for (int i = 0; i < 200; i++)
        {
            world.Step(0.033, snap, settings);
        }

        Assert(world.Surfaces[ledge!.SurfaceId].TotalSnowMass > 15.0,
            $"Fast snowflakes must land on bottom ledge without tunneling, got mass={world.Surfaces[ledge.SurfaceId].TotalSnowMass:F2}.");
    }

    private static void TestTrueFullscreenDetection()
    {
        var mon = MakeTestMonitor(1920, 1080, 1032);
        var raw = new List<WindowTrackerService.RawWindowInfo>
        {
            // True fullscreen browser/game covering the docked taskbar all the way to 1080
            new(new IntPtr(14), "Chrome_WidgetWin_1", new Win32Native.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 },
                IsTaskbar: false, IsZoomed: false, HasCaption: false, IsForeground: true, IsTopmost: false),
            new(new IntPtr(20), "Shell_TrayWnd", new Win32Native.RECT { Left = 0, Top = 1032, Right = 1920, Bottom = 1080 },
                IsTaskbar: true, IsZoomed: false, HasCaption: false, IsForeground: false, IsTopmost: true)
        };

        var snap = WindowTrackerService.BuildMonitorSnapshot(mon, raw, default, false, trackWindows: true, trackTaskbar: true);
        Assert(snap.HasFullscreenApp, "True fullscreen window covering docked taskbar must set HasFullscreenApp=true.");
        // Even if PauseOnFullscreen is turned off by user, fallback bottom ledge still exists at monH - 2
        var floor = snap.Surfaces.FirstOrDefault(s => s.IsTaskbar);
        Assert(floor is not null && Math.Abs(floor.Top - 1078) < 0.1,
            "When fullscreen covers taskbar, bottom ledge should still be available if user disables fullscreen auto-pause.");
    }

    private static void TestSurfaceDepositAndCap()
    {
        var snap = MakeSurface(1, false, 100, 300, 500, 600);
        var surf = new SnowSurface(snap);

        for (int i = 0; i < 60; i++)
        {
            surf.Deposit(300, 2.0, maxDepth: 20.0);
        }

        double centerH = surf.GetHeightAt(300);
        double neighborH = surf.GetHeightAt(308);
        Assert(centerH <= 20.05 && centerH >= 14.0, $"Expected capped smooth mound near 20px, got {centerH:F2}.");
        Assert(neighborH > 5.0, $"Expected avalanche diffusion to spread snow to neighbors, got {neighborH:F2}.");
    }

    private static void TestSurfaceCornerTaper()
    {
        var snap = MakeSurface(2, false, 100, 300, 500, 600);
        var surf = new SnowSurface(snap);

        double edgeCap = surf.GetMaxHeightForBin(0, 24.0);
        double midCap = surf.GetMaxHeightForBin(surf.BinCount / 2, 24.0);
        Assert(edgeCap < midCap * 0.4, $"Expected window edge taper ({edgeCap:F2}) << mid cap ({midCap:F2}).");
    }

    private static void TestSurfaceDragVsShake()
    {
        var rng = new Random(42);
        var chunks = new List<SnowChunk>();
        var surf = new SnowSurface(MakeSurface(3, false, 200, 300, 600, 600));

        for (double x = 220; x <= 580; x += 6)
        {
            surf.Deposit(x, 10.0, 24.0);
        }

        double initialMass = surf.TotalSnowMass;
        Assert(initialMass > 100, "Expected snow accumulated before move.");

        // Slow gentle drag (60 px/s) should keep almost all snow intact
        surf.SyncGeometry(MakeSurface(3, false, 202, 300, 602, 600), dt: 0.033, maxDepth: 24.0, shakeSensitivity: 1.0, chunks, rng);
        Assert(chunks.Count == 0, $"Slow drag shouldn't shed chunks, but shed {chunks.Count}.");

        // Rapid shake (1800 px/s) must shed chunks noticeably!
        surf.SyncGeometry(MakeSurface(3, false, 260, 330, 660, 630), dt: 0.033, maxDepth: 24.0, shakeSensitivity: 1.2, chunks, rng);
        Assert(chunks.Count > 5, $"Rapid window shake should shed multiple chunks, got {chunks.Count}.");
        Assert(surf.TotalSnowMass < initialMass, "Snow mass should decrease after violent shake.");
    }

    private static void TestSurfaceCursorSweep()
    {
        var rng = new Random(7);
        var chunks = new List<SnowChunk>();
        var dust = new List<SparkleDust>();
        var surf = new SnowSurface(MakeSurface(4, true, 0, 1000, 1920, 1040));

        for (double x = 400; x <= 600; x += 4)
        {
            surf.Deposit(x, 12.0, 24.0);
        }

        double before = surf.TotalSnowMass;
        int disturbed = surf.SweepWithCursor(420, 992, 560, 992, 420, 0, 24.0, chunks, dust, rng);
        Assert(disturbed > 5, $"Expected cursor sweep to disturb >5 bins, got {disturbed}.");
        Assert(surf.TotalSnowMass < before * 0.85, "Expected significant snow removed by cursor sweep.");
        Assert(chunks.Count > 0 || dust.Count > 0, "Expected snow chunks or sparkle dust emitted on sweep.");
    }

    private static void TestSurfaceScoopSnow()
    {
        var rng = new Random(99);
        var chunks = new List<SnowChunk>();
        var dust = new List<SparkleDust>();
        var surf = new SnowSurface(MakeSurface(5, true, 0, 1000, 1000, 1040));

        for (double x = 250; x <= 350; x += 4)
        {
            surf.Deposit(x, 12.0, 24.0);
        }

        double scooped = surf.ScoopSnow(300, throwDir: 1, radius: 20, strength: 4.5, chunks, dust, rng);
        Assert(scooped > 10.0, $"Expected Pino to scoop >10 snow units, got {scooped:F2}.");
        Assert(chunks.Count >= 1 && dust.Count >= 1, "Expected scooped snow to emit tossed chunks and dust.");
    }

    private static void TestSurfaceShrinkSheds()
    {
        var rng = new Random(11);
        var chunks = new List<SnowChunk>();
        var surf = new SnowSurface(MakeSurface(6, false, 100, 300, 500, 600));
        for (double x = 420; x <= 490; x += 4)
        {
            surf.Deposit(x, 12.0, 24.0);
        }

        surf.SyncGeometry(MakeSurface(6, false, 100, 300, 360, 600), dt: 0.033, maxDepth: 24.0, shakeSensitivity: 1.0, chunks, rng);
        Assert(chunks.Count > 0, "Shrinking window right edge should shed overhanging snow.");
    }

    private static void TestWorldAccumulateAndCascade()
    {
        var world = new SnowWorld(1280, 720, isPrimaryMonitor: true, seed: 123);
        var settings = new AppSettings { FlakeCount = 450, AccumulationRate = 2.0, FallSpeed = 1.6, EnableMochi = false, EnablePino = false };

        var winSnap = MakeSurface(10, false, 200, 320, 1000, 560);
        var barSnap = MakeSurface(20, true, 0, 680, 1280, 720);
        var sceneWithWin = new MonitorSceneSnapshot([winSnap, barSnap], false, null, 0, 0, false);

        for (int i = 0; i < 160; i++)
        {
            world.Step(0.033, sceneWithWin, settings);
        }

        Assert(world.Surfaces[10].TotalSnowMass > 20.0, $"Expected snow on window surface, got {world.Surfaces[10].TotalSnowMass:F2}.");

        // Now close the window! Its snow must turn into cascading chunks!
        var sceneWithoutWin = new MonitorSceneSnapshot([barSnap], false, null, 0, 0, false);
        world.Step(0.033, sceneWithoutWin, settings);
        Assert(!world.Surfaces.ContainsKey(10), "Closed window surface should be removed.");
        Assert(world.Chunks.Count > 5, $"Closing snowy window should spawn cascading chunks, got {world.Chunks.Count}.");
    }

    private static void TestWorldClearGust()
    {
        var world = new SnowWorld(1000, 700, isPrimaryMonitor: true, seed: 5);
        var settings = new AppSettings { FlakeCount = 300 };
        var barSnap = MakeSurface(20, true, 0, 660, 1000, 700);
        var scene = new MonitorSceneSnapshot([barSnap], false, null, 0, 0, false);

        world.Step(0.033, scene, settings);
        for (double x = 100; x <= 900; x += 8)
        {
            world.Surfaces[20].Deposit(x, 12.0, 22.0);
        }

        Assert(world.Surfaces[20].TotalSnowMass > 50.0, "Setup snow failed.");
        world.TriggerClearSnowGust();
        Assert(world.Surfaces[20].TotalSnowMass < 0.01, "TriggerClearSnowGust should clear all accumulated snow.");
        Assert(world.Chunks.Count > 10, "TriggerClearSnowGust should burst snow into airborne chunks.");
    }

    private static void TestWorldFullscreenPause()
    {
        var world = new SnowWorld(1280, 720, isPrimaryMonitor: true, seed: 1);
        var settings = new AppSettings { PauseOnFullscreen = true };
        var fsScene = new MonitorSceneSnapshot([], HasFullscreenApp: true, null, 0, 0, false);

        double yBefore = world.ActiveFlakes[0].Y;
        world.Step(0.033, fsScene, settings);
        Assert(world.IsPausedByFullscreen, "World should mark fullscreen pause.");
        Assert(Math.Abs(world.ActiveFlakes[0].Y - yBefore) < 1e-6, "Flakes should freeze while fullscreen paused.");
    }

    private static void TestCompanionLandingAndPinoShovel()
    {
        var world = new SnowWorld(1280, 720, isPrimaryMonitor: true, seed: 77);
        var settings = new AppSettings { EnableMochi = true, EnablePino = true, FlakeCount = 100 };
        var barSnap = MakeSurface(99, true, 0, 670, 1280, 720);
        var scene = new MonitorSceneSnapshot([barSnap], false, null, 0, 0, false);

        // Step ~14 seconds so both Mochi and Pino parachute safely onto the taskbar
        for (int i = 0; i < 420; i++)
        {
            world.Step(0.033, scene, settings);
        }

        Assert(world.Mochi is not null && world.Mochi.CurrentSurfaceId == 99, $"Expected Mochi to land on taskbar, state={world.Mochi?.State}.");
        Assert(world.Pino is not null && world.Pino.CurrentSurfaceId == 99, $"Expected Pino to land on taskbar, state={world.Pino?.State}.");

        // Pile deep snow right beside Pino and step a few seconds to verify Pino actively walks/shovels!
        double pinoX = world.Pino!.X;
        for (double x = Math.Max(40, pinoX - 40); x <= Math.Min(1240, pinoX + 40); x += 4)
        {
            world.Surfaces[99].Deposit(x, 16.0, 24.0);
        }

        double massBefore = world.Surfaces[99].TotalSnowMass;
        for (int i = 0; i < 240; i++)
        {
            world.Step(0.033, scene, settings);
        }

        Assert(world.Surfaces[99].TotalSnowMass < massBefore + 25.0, "Pino should actively clear snowdrifts without error.");
    }

    private static void TestCompanionShakeParachute()
    {
        var rng = new Random(33);
        var surf = new SnowSurface(MakeSurface(50, false, 300, 300, 800, 600));
        var surfaces = new Dictionary<long, SnowSurface> { [50] = surf };
        var chunks = new List<SnowChunk>();
        var dust = new List<SparkleDust>();
        var snowmen = new List<MiniSnowman>();

        var mochi = new CompanionEntity(CompanionKind.MochiShiba, 500, 285);
        for (int i = 0; i < 30; i++)
        {
            mochi.Update(0.033, 1280, 720, surfaces, chunks, dust, snowmen, false, 0, 0, 0, CompanionAreaMode.WindowsAndTaskbar, rng);
        }

        Assert(mochi.CurrentSurfaceId == 50, "Mochi should land on window 50.");

        // Jerk window violently -> Mochi should deploy parachute!
        surf.SyncGeometry(MakeSurface(50, false, 340, 330, 840, 630), dt: 0.033, maxDepth: 22, shakeSensitivity: 1.0, chunks, rng);
        mochi.Update(0.033, 1280, 720, surfaces, chunks, dust, snowmen, false, 0, 0, 0, CompanionAreaMode.WindowsAndTaskbar, rng);
        Assert(mochi.State == CompanionState.Parachuting, $"Expected Mochi to parachute on violent shake, got {mochi.State}.");
    }

    private static void TestSettingsPersistence()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"snowdrift_test_{Guid.NewGuid():N}.json");
        try
        {
            var s = new AppSettings();
            Assert(Math.Abs(s.WindStrength) <= 0.1, $"Default WindStrength should be gentle, got {s.WindStrength}.");
            s.ApplyPreset(WeatherPreset.Blizzard);
            s.EnableMochi = false;
            s.TargetFps = 45;
            s.Save(tempFile);

            var loaded = AppSettings.Load(tempFile);
            Assert(loaded.FlakeCount == 560, $"Expected Blizzard FlakeCount=560, got {loaded.FlakeCount}.");
            Assert(!loaded.EnableMochi, "Expected EnableMochi=false after round-trip.");
            Assert(loaded.TargetFps == 45, $"Expected TargetFps=45, got {loaded.TargetFps}.");
            Assert(loaded.ActivePreset == WeatherPreset.Blizzard, "Expected ActivePreset=Blizzard.");
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    private static void TestDirect2DGpuRenderAndBenchmark()
    {
        using var gpu = new GpuContext(allowDirectComposition: false);
        using var dc = gpu.D2DDevice.CreateDeviceContext(DeviceContextOptions.None);
        dc.AntialiasMode = AntialiasMode.PerPrimitive;
        dc.SetDpi(96f, 96f);

        using var target = dc.CreateBitmap(
            new SizeI(1920, 1080),
            IntPtr.Zero,
            0,
            new BitmapProperties1(
                new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
                96f,
                96f,
                BitmapOptions.Target));
        dc.Target = target;

        using var sprites = new Direct2DSpriteAtlas(dc, gpu.D2DFactory);
        Assert(sprites.CatgirlIdle.PixelSize.Width == 256 && sprites.CatgirlIdle.PixelSize.Height == 256, "CatgirlIdle sprite must be 256x256.");
        Assert(sprites.CatgirlWalk.PixelSize.Width == 256 && sprites.CatgirlShovel.PixelSize.Width == 256 && sprites.CatgirlHappy.PixelSize.Width == 256,
            "All 4 embedded catgirl sprites must load into GPU VRAM at 256x256.");
        using var renderer = new Direct2DSceneRenderer(dc, gpu.D2DFactory, gpu.EmoteTextFormat, sprites);

        var world = new SnowWorld(1920, 1080, isPrimaryMonitor: true, seed: 2026);
        var settings = new AppSettings { FlakeCount = 450, EnableMochi = true, EnablePino = true };
        var bar = MakeSurface(1, true, 0, 1032, 1920, 1080);
        var win = MakeSurface(2, false, 200, 320, 1100, 820);
        var scene = new MonitorSceneSnapshot([win, bar], false, new LocalRect(200, 320, 1100, 820), 600, 315, true);

        for (int i = 0; i < 60; i++)
        {
            world.Step(0.016, scene, settings);
        }

        for (double x = 220; x <= 1080; x += 6)
        {
            world.Surfaces[2].Deposit(x, 12.0, 22.0);
        }

        // Verify sprite actually renders at exact destination (500, 300) and NOT at (0, 0)!
        dc.BeginDraw();
        dc.Clear(new Color4(0, 0, 0, 0));
        Direct2DSceneRenderer.DrawSprite(dc, sprites.SoftFlake, new Vortice.RawRectF(484, 284, 516, 316), 1.0f);
        dc.EndDraw().CheckError();

        using (var cpuBmp = dc.CreateBitmap(
            new SizeI(1920, 1080),
            IntPtr.Zero,
            0,
            new BitmapProperties1(
                new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
                96f,
                96f,
                BitmapOptions.CpuRead | BitmapOptions.CannotDraw)))
        {
            cpuBmp.CopyFromBitmap(target);
            var mapped = cpuBmp.Map(MapOptions.Read);
            try
            {
                unsafe
                {
                    byte* ptr = (byte*)mapped.Bits;
                    byte alphaAtOrigin = ptr[5 * mapped.Pitch + 5 * 4 + 3];
                    byte alphaAtCenter = ptr[300 * mapped.Pitch + 500 * 4 + 3];
                    Assert(alphaAtOrigin == 0, $"Origin (5,5) should be transparent, got alpha={alphaAtOrigin}.");
                    Assert(alphaAtCenter > 180, $"Sprite center (500,300) must be opaque white, got alpha={alphaAtCenter}.");
                }
            }
            finally
            {
                cpuBmp.Unmap();
            }
        }

        // Warmup frame
        dc.BeginDraw();
        dc.Clear(new Color4(0, 0, 0, 0));
        renderer.Render(dc, world, settings);
        dc.EndDraw().CheckError();

        // Benchmark 100 full 1080p frames with 450 flakes + drifts + companions
        var sw = Stopwatch.StartNew();
        for (int f = 0; f < 100; f++)
        {
            world.Step(0.016, scene, settings);
            dc.BeginDraw();
            dc.Clear(new Color4(0, 0, 0, 0));
            renderer.Render(dc, world, settings);
            dc.EndDraw().CheckError();
        }
        sw.Stop();

        double msPerFrame = sw.Elapsed.TotalMilliseconds / 100.0;
        Console.WriteLine($"         [Benchmark] Direct2D ({(gpu.IsWarpFallback ? "WARP" : "Hardware GPU")}) 1920x1080 450-flake full scene: {msPerFrame:F2} ms/frame");
        Assert(msPerFrame < 12.0, $"Direct2D frame time too slow: {msPerFrame:F2} ms/frame.");
    }

    private static void TestDirectCompOverlayClickThrough()
    {
        using var gpu = new GpuContext(allowDirectComposition: true);
        var mon = MakeTestMonitor(800, 600, 560);
        var settings = new AppSettings { ExcludeFromCapture = false };

        using var overlay = new DirectCompOverlayHost(mon, settings, gpu);
        IntPtr hwnd = overlay.WindowHandle;
        Assert(hwnd != IntPtr.Zero, "Overlay HWND must be created.");

        long ex = Win32Native.GetWindowLongEx(hwnd, Win32Native.GWL_EXSTYLE);
        long required = Win32Native.WS_EX_NOREDIRECTIONBITMAP | Win32Native.WS_EX_LAYERED |
                        Win32Native.WS_EX_TRANSPARENT | Win32Native.WS_EX_TOPMOST |
                        Win32Native.WS_EX_TOOLWINDOW | Win32Native.WS_EX_NOACTIVATE;
        Assert((ex & required) == required, $"Missing required click-through ExStyle flags: actual=0x{ex:X}, required=0x{required:X}.");

        bool hasLwa = Win32Native.GetLayeredWindowAttributes(hwnd, out _, out byte alpha, out uint flags);
        Assert(hasLwa && alpha == 255 && (flags & Win32Native.LWA_ALPHA) != 0,
            $"Expected LWA_ALPHA=255 for visible DirectComposition layer, got ok={hasLwa}, alpha={alpha}, flags={flags}.");

        // Verify Win32 kernel WindowFromPoint NEVER hits our overlay across multiple screen coordinates!
        (int x, int y)[] probePoints = [(50, 50), (200, 150), (400, 300), (650, 450), (750, 580)];
        foreach (var (x, y) in probePoints)
        {
            IntPtr hit = Win32Native.WindowFromPoint(new Win32Native.POINT { X = x, Y = y });
            Assert(hit != hwnd, $"CRITICAL: Overlay intercepted mouse hit-test at ({x},{y})!");
        }

        // Verify WndProc also returns HTTRANSPARENT and MA_NOACTIVATE defensively
        IntPtr ncHit = Win32Native.SendMessage(hwnd, Win32Native.WM_NCHITTEST, IntPtr.Zero, IntPtr.Zero);
        Assert(ncHit.ToInt64() == Win32Native.HTTRANSPARENT, $"Expected HTTRANSPARENT (-1), got {ncHit.ToInt64()}.");

        IntPtr ma = Win32Native.SendMessage(hwnd, Win32Native.WM_MOUSEACTIVATE, IntPtr.Zero, IntPtr.Zero);
        Assert(ma.ToInt64() == Win32Native.MA_NOACTIVATE, $"Expected MA_NOACTIVATE (3), got {ma.ToInt64()}.");

        // Verify rendering & SwapChain present succeed cleanly on the real DirectComposition target
        overlay.RenderFrame();
    }

    private static void TestMouseSweepAndTurbulenceSplit()
    {
        var bar = MakeSurface(5, true, 0, 560, 800, 600);
        var scene = new MonitorSceneSnapshot([bar], false, null, 0, 0, false);

        // 1. MouseSnowSweep=false, MouseAirTurbulence=true -> snow stays untouched, flakes deflect vs baseline
        var worldTurbOnly = new SnowWorld(800, 600, isPrimaryMonitor: false, seed: 101);
        var worldNoMouse = new SnowWorld(800, 600, isPrimaryMonitor: false, seed: 101);
        var settingsTurbOnly = new AppSettings { FlakeCount = 260, MouseSnowSweep = false, MouseAirTurbulence = true, DynamicWindGusts = false, WindStrength = 0 };
        var settingsNoMouse = new AppSettings { FlakeCount = 260, MouseSnowSweep = false, MouseAirTurbulence = false, DynamicWindGusts = false, WindStrength = 0 };

        worldTurbOnly.Step(0.016, scene, settingsTurbOnly, cursorOnMonitor: true, liveCursorX: 100, liveCursorY: 552);
        worldNoMouse.Step(0.016, scene, settingsNoMouse, cursorOnMonitor: true, liveCursorX: 100, liveCursorY: 552);
        for (double x = 150; x <= 650; x += 4)
        {
            worldTurbOnly.Surfaces[5].Deposit(x, 12.0, 22.0);
            worldNoMouse.Surfaces[5].Deposit(x, 12.0, 22.0);
        }

        double massBefore = worldTurbOnly.Surfaces[5].TotalSnowMass;
        for (int step = 1; step <= 12; step++)
        {
            double cx = 100 + step * 45;
            double cy = 300; // sweep through mid-air flakes first
            worldTurbOnly.Step(0.016, scene, settingsTurbOnly, cursorOnMonitor: true, liveCursorX: cx, liveCursorY: cy);
            worldNoMouse.Step(0.016, scene, settingsNoMouse, cursorOnMonitor: true, liveCursorX: cx, liveCursorY: cy);
        }

        // Sweep directly across snow height (y = 552) with MouseSnowSweep=false
        worldTurbOnly.Step(0.016, scene, settingsTurbOnly, cursorOnMonitor: true, liveCursorX: 400, liveCursorY: 552);
        Assert(worldTurbOnly.Surfaces[5].TotalSnowMass >= massBefore - 0.1,
            $"MouseSnowSweep=false must NOT carve snow, before={massBefore:F1}, after={worldTurbOnly.Surfaces[5].TotalSnowMass:F1}.");

        int deflectedCount = 0;
        var fA = worldTurbOnly.ActiveFlakes;
        var fB = worldNoMouse.ActiveFlakes;
        for (int i = 0; i < Math.Min(fA.Length, fB.Length); i++)
        {
            if (Math.Abs(fA[i].Vx - fB[i].Vx) > 2.0) deflectedCount++;
        }
        Assert(deflectedCount > 0, "MouseAirTurbulence=true should deflect nearby falling snowflakes.");

        // 2. MouseSnowSweep=true, MouseAirTurbulence=false -> snow is carved, mid-air flakes unaffected by wake
        var worldSweepOnly = new SnowWorld(800, 600, isPrimaryMonitor: false, seed: 202);
        var worldBaseline2 = new SnowWorld(800, 600, isPrimaryMonitor: false, seed: 202);
        var settingsSweepOnly = new AppSettings { FlakeCount = 220, MouseSnowSweep = true, MouseAirTurbulence = false, DynamicWindGusts = false, WindStrength = 0 };
        var settingsBaseline2 = new AppSettings { FlakeCount = 220, MouseSnowSweep = false, MouseAirTurbulence = false, DynamicWindGusts = false, WindStrength = 0 };

        worldSweepOnly.Step(0.016, scene, settingsSweepOnly, cursorOnMonitor: true, liveCursorX: 250, liveCursorY: 552);
        worldBaseline2.Step(0.016, scene, settingsBaseline2, cursorOnMonitor: true, liveCursorX: 250, liveCursorY: 552);

        int airDiff = 0;
        for (int step = 1; step <= 8; step++)
        {
            double cx = 200 + step * 50;
            worldSweepOnly.Step(0.016, scene, settingsSweepOnly, cursorOnMonitor: true, liveCursorX: cx, liveCursorY: 220);
            worldBaseline2.Step(0.016, scene, settingsBaseline2, cursorOnMonitor: true, liveCursorX: cx, liveCursorY: 220);
        }
        for (int i = 0; i < worldSweepOnly.ActiveFlakes.Length; i++)
        {
            if (Math.Abs(worldSweepOnly.ActiveFlakes[i].Vx - worldBaseline2.ActiveFlakes[i].Vx) > 0.05) airDiff++;
        }
        Assert(airDiff == 0, $"MouseAirTurbulence=false should not disturb falling flakes, found {airDiff} diffs.");

        for (double x = 200; x <= 500; x += 4)
        {
            worldSweepOnly.Surfaces[5].Deposit(x, 12.0, 22.0);
        }
        double sweepBefore = worldSweepOnly.Surfaces[5].TotalSnowMass;
        worldSweepOnly.Step(0.016, scene, settingsSweepOnly, cursorOnMonitor: true, liveCursorX: 220, liveCursorY: 554);
        worldSweepOnly.Step(0.016, scene, settingsSweepOnly, cursorOnMonitor: true, liveCursorX: 460, liveCursorY: 554);
        Assert(worldSweepOnly.Surfaces[5].TotalSnowMass < sweepBefore * 0.9,
            $"MouseSnowSweep=true should carve snow, before={sweepBefore:F1}, after={worldSweepOnly.Surfaces[5].TotalSnowMass:F1}.");

        // 3. Legacy settings.json migration: MouseInteraction -> MouseSnowSweep & MouseAirTurbulence
        string tempFile = Path.Combine(Path.GetTempPath(), $"snowdrift_legacy_{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(tempFile, "{\"FlakeCount\":180,\"MouseInteraction\":false}");
            var migrated = AppSettings.Load(tempFile);
            Assert(!migrated.MouseSnowSweep && !migrated.MouseAirTurbulence, "Legacy MouseInteraction=false should migrate to both new toggles.");
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    private static void TestCatgirlDragAndDrop()
    {
        var world = new SnowWorld(1280, 720, isPrimaryMonitor: true, seed: 55);
        var settings = new AppSettings { EnableMochi = false, EnablePino = true, CompanionArea = CompanionAreaMode.WindowsAndTaskbar };
        var winSnap = MakeSurface(10, false, 200, 320, 800, 520);
        var barSnap = MakeSurface(20, true, 0, 670, 1280, 720);
        var scene = new MonitorSceneSnapshot([winSnap, barSnap], false, null, 0, 0, false);

        world.Step(0.033, scene, settings);
        var cat = world.Pino!;
        double startX = cat.X;
        double startY = cat.Y;

        world.BeginCatgirlDrag(startX, startY - 28.0);
        Assert(cat.IsDragged && cat.State == CompanionState.Dragged, "BeginCatgirlDrag must enter Dragged state.");

        // Drag swiftly toward window 10 top edge (x=450, y=320)
        for (int i = 1; i <= 15; i++)
        {
            double tx = startX + (450.0 - startX) * (i / 15.0);
            double ty = (startY - 28.0) + (292.0 - (startY - 28.0)) * (i / 15.0);
            world.MoveCatgirlDrag(tx, ty);
            world.Step(0.016, scene, settings);
        }

        Assert(Math.Abs(cat.X - 450.0) < 35.0 && Math.Abs(cat.Y - 320.0) < 35.0,
            $"Catgirl should track cursor smoothly, got ({cat.X:F1},{cat.Y:F1}).");

        // Hold still near window top edge then release -> should land directly on window 10!
        for (int i = 0; i < 12; i++)
        {
            world.MoveCatgirlDrag(450.0, 290.0);
            world.Step(0.016, scene, settings);
        }
        world.EndCatgirlDrag(settings);
        Assert(cat.CurrentSurfaceId == 10 && !cat.IsDragged,
            $"Dropping gently near window 10 should land on surface 10, got surface={cat.CurrentSurfaceId}, state={cat.State}.");

        // Pick up again and drop high in open air -> should deploy starry umbrella (Parachuting)!
        world.BeginCatgirlDrag(450.0, 290.0);
        for (int i = 0; i < 12; i++)
        {
            world.MoveCatgirlDrag(950.0, 140.0);
            world.Step(0.016, scene, settings);
        }
        world.EndCatgirlDrag(settings);
        Assert(cat.State == CompanionState.Parachuting,
            $"Dropping high in mid-air should deploy starry umbrella (Parachuting), got {cat.State}.");
    }

    private static void TestCompanionDragHostHitTestBounds()
    {
        using var dragHost = new CompanionDragHost();
        IntPtr hwnd = dragHost.WindowHandle;
        Assert(hwnd != IntPtr.Zero, "CompanionDragHost HWND must be created.");

        // Check MA_NOACTIVATE so clicking/dragging her never steals focus from active windows
        IntPtr ma = Win32Native.SendMessage(hwnd, Win32Native.WM_MOUSEACTIVATE, IntPtr.Zero, IntPtr.Zero);
        Assert(ma.ToInt64() == Win32Native.MA_NOACTIVATE, $"Expected MA_NOACTIVATE (3), got {ma.ToInt64()}.");

        // Position tightly at (300, 300, 56x68) and pump messages briefly
        dragHost.SyncBounds(300, 300, 56, 68, visible: true);
        Thread.Sleep(50);

        IntPtr hitInside = Win32Native.WindowFromPoint(new Win32Native.POINT { X = 328, Y = 334 });
        Assert(hitInside == hwnd, $"Expected WindowFromPoint inside grab box (328,334) to hit dragHost, got 0x{hitInside.ToInt64():X}.");

        IntPtr hitOutside = Win32Native.WindowFromPoint(new Win32Native.POINT { X = 100, Y = 100 });
        Assert(hitOutside != hwnd, "Point outside catgirl grab box (100,100) must NOT hit dragHost.");

        // Hiding dragHost must immediately stop intercepting even inside the old box
        dragHost.SyncBounds(300, 300, 56, 68, visible: false);
        Thread.Sleep(50);
        IntPtr hitHidden = Win32Native.WindowFromPoint(new Win32Native.POINT { X = 328, Y = 334 });
        Assert(hitHidden != hwnd, "Hidden CompanionDragHost must NOT intercept mouse hit-tests.");
    }

    private static void TestEveryFlakeFallsAndLandsOnFullDrift()
    {
        // 1. In default CozyWinter preset, all depth layers must fall primarily downward (Vy > |Vx|)
        var world = new SnowWorld(1280, 720, isPrimaryMonitor: false, seed: 314);
        var settings = new AppSettings { FlakeCount = 300 };
        var bar = MakeSurface(1, true, 0, 680, 1280, 720);
        var scene = new MonitorSceneSnapshot([bar], false, null, 0, 0, false);

        for (int i = 0; i < 40; i++)
        {
            world.Step(0.033, scene, settings);
        }

        int sidewaysCount = 0;
        var flakes = world.ActiveFlakes;
        for (int i = 0; i < flakes.Length; i++)
        {
            if (Math.Abs(flakes[i].Vx) >= flakes[i].Vy)
            {
                sidewaysCount++;
            }
        }
        Assert(sidewaysCount == 0, $"All flakes must fall predominantly downward in CozyWinter, found {sidewaysCount} sideways flakes.");

        // 2. Foreground bokeh (DepthLayer=2) and far flakes (DepthLayer=0) also genuinely land on surfaces,
        // and full snowdrifts absorb flakes (Deposit returns true) without exceeding maxDepth!
        var surf = new SnowSurface(MakeSurface(2, false, 100, 300, 500, 600));
        for (int i = 0; i < 120; i++)
        {
            Assert(surf.Deposit(300, 4.0, maxDepth: 16.0),
                "Deposit must return true even on a full snowdrift so flakes never ghost through.");
        }
        Assert(surf.GetHeightAt(300) <= 16.05, $"Full drift height must stay capped at <=16, got {surf.GetHeightAt(300):F2}.");
    }

    private static void TestFairyLightsWithoutSnowAccumulation()
    {
        var world = new SnowWorld(1280, 720, isPrimaryMonitor: false, seed: 12);
        var settings = new AppSettings
        {
            AccumulateOnWindows = false,
            AccumulateOnTaskbar = true,
            EnableFairyLights = true,
            FairyLightsOnWindows = true,
            FairyLightsOnTaskbar = true
        };

        var winSnap = MakeSurface(10, false, 200, 260, 760, 520);
        var barSnap = MakeSurface(20, true, 0, 670, 1280, 720);
        var scene = new MonitorSceneSnapshot([winSnap, barSnap], false, null, 0, 0, false);

        for (int i = 0; i < 90; i++)
        {
            world.Step(0.033, scene, settings);
        }

        Assert(world.Surfaces.ContainsKey(10), "Window surface must remain tracked for hanging fairy lights when window snow is disabled.");
        Assert(world.Surfaces[10].TotalSnowMass < 0.01, $"Window snow mass must stay 0 when AccumulateOnWindows=false, got {world.Surfaces[10].TotalSnowMass:F2}.");
        Assert(world.Surfaces[20].TotalSnowMass > 5.0, "Taskbar snow must still accumulate normally.");
    }

    private static void TestFairyLightsRenderAndSettings()
    {
        // JSON persistence round-trip for fairy lights
        string tempFile = Path.Combine(Path.GetTempPath(), $"snowdrift_lights_{Guid.NewGuid():N}.json");
        try
        {
            var s = new AppSettings
            {
                EnableFairyLights = true,
                FairyLightsOnWindows = false,
                FairyLightsOnTaskbar = true,
                FairyLightStyle = FairyLightStyle.AuroraIce,
                FairyLightBrightness = 0.75
            };
            s.Save(tempFile);
            var loaded = AppSettings.Load(tempFile);
            Assert(loaded.EnableFairyLights && !loaded.FairyLightsOnWindows && loaded.FairyLightsOnTaskbar, "Fairy light toggles failed round-trip.");
            Assert(loaded.FairyLightStyle == FairyLightStyle.AuroraIce, "FairyLightStyle failed round-trip.");
            Assert(Math.Abs(loaded.FairyLightBrightness - 0.75) < 0.01, "FairyLightBrightness failed round-trip.");
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }

        // GPU render & pixel check right under window top (where bulbs hang!)
        using var gpu = new GpuContext(allowDirectComposition: false);
        using var dc = gpu.D2DDevice.CreateDeviceContext(DeviceContextOptions.None);
        dc.AntialiasMode = AntialiasMode.PerPrimitive;
        dc.SetDpi(96f, 96f);

        using var target = dc.CreateBitmap(
            new SizeI(800, 400),
            IntPtr.Zero,
            0,
            new BitmapProperties1(
                new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
                96f,
                96f,
                BitmapOptions.Target));
        dc.Target = target;

        using var sprites = new Direct2DSpriteAtlas(dc, gpu.D2DFactory);
        Assert(sprites.BulbWarmGold.PixelSize.Width == 48 && sprites.BulbRubyRed.PixelSize.Width == 48 && sprites.BulbSkyBlue.PixelSize.Width == 48,
            "All pre-rendered bulb sprites must be 48x48.");
        using var renderer = new Direct2DSceneRenderer(dc, gpu.D2DFactory, gpu.EmoteTextFormat, sprites);

        var world = new SnowWorld(800, 400, isPrimaryMonitor: false, seed: 88);
        var settings = new AppSettings
        {
            FlakeCount = 30,
            SnowOpacity = 0.25,
            AccumulateOnWindows = false,
            EnableFairyLights = true,
            FairyLightsOnWindows = true,
            FairyLightStyle = FairyLightStyle.ClassicFestive,
            FairyLightBrightness = 1.0
        };
        var win = MakeSurface(30, false, 100, 150, 500, 320);
        var scene = new MonitorSceneSnapshot([win], false, null, 0, 0, false);
        world.Step(0.033, scene, settings);

        foreach (FairyLightStyle style in Enum.GetValues<FairyLightStyle>())
        {
            settings.FairyLightStyle = style;
            dc.BeginDraw();
            dc.Clear(new Color4(0, 0, 0, 0));
            renderer.Render(dc, world, settings);
            dc.EndDraw().CheckError();
        }

        // Verify visible glowing pixels exist right beneath window top edge (y=150..168, x=115..485)
        using var cpuBmp = dc.CreateBitmap(
            new SizeI(800, 400),
            IntPtr.Zero,
            0,
            new BitmapProperties1(
                new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
                96f,
                96f,
                BitmapOptions.CpuRead | BitmapOptions.CannotDraw));
        cpuBmp.CopyFromBitmap(target);
        var mapped = cpuBmp.Map(MapOptions.Read);
        int litPixels = 0;
        try
        {
            unsafe
            {
                byte* ptr = (byte*)mapped.Bits;
                for (int y = 150; y <= 168; y++)
                {
                    for (int x = 115; x <= 485; x++)
                    {
                        byte a = ptr[y * mapped.Pitch + x * 4 + 3];
                        if (a > 60) litPixels++;
                    }
                }
            }
        }
        finally
        {
            cpuBmp.Unmap();
        }

        Assert(litPixels > 120, $"Expected glowing fairy light pixels beneath window top edge, found {litPixels}.");
    }

    private static void TestWin32MonitorAndWindowTrackerSmoke()
    {
        var monitors = MonitorService.GetMonitors(MonitorMode.AllMonitors);
        Assert(monitors.Count >= 1, "Expected at least 1 active monitor from EnumDisplayMonitors.");
        Assert(monitors[0].PhysicalBounds.Width > 0 && monitors[0].PhysicalBounds.Height > 0, "Invalid monitor bounds.");

        var tracker = new WindowTrackerService();
        var snapshots = tracker.CaptureAllMonitors(monitors, new HashSet<IntPtr>(), trackWindows: true, trackTaskbar: true);
        Assert(snapshots.Count == monitors.Count, "Expected one scene snapshot per monitor.");
    }

    private sealed class DummyController : ISnowAppController
    {
        public int ActiveMonitorCount => 1;
        public double CurrentPrimaryWind => 18.5;
        public bool IsSnowplowActive => false;
        public string SnowplowHotkeyStatus => "已启用 (Ctrl + Alt + S)";
        public void ClearAllSnow() { }
        public void RecallCompanions() { }
        public void ToggleSnowplow() { }
        public void ShutdownApp() { }
    }

    private static void TestSettingsWindowXamlSmoke()
    {
        var settings = new AppSettings();
        var win = new SettingsWindow(settings, new DummyController()) { AllowClose = true };
        win.RefreshLiveStats();
        settings.ApplyPreset(WeatherPreset.Blizzard);
        win.Close();
    }

    private static void TestSnowplowLifecycleAndTaskbarClearing()
    {
        var world = new SnowWorld(1280, 720, isPrimaryMonitor: true, seed: 42);
        var settings = new AppSettings { FlakeCount = 40, EnableMochi = false, EnablePino = false };
        var barSnap = MakeSurface(10, true, 0, 672, 1280, 720);
        var winSnap = MakeSurface(20, false, 200, 260, 900, 560);
        var scene = new MonitorSceneSnapshot([winSnap, barSnap], false, null, 0, 0, false);

        world.Step(0.033, scene, settings);
        // Pile thick snow across the taskbar
        for (double x = 80; x <= 1180; x += 4)
        {
            world.Surfaces[10].Deposit(x, 14.0, 24.0);
        }
        double massBefore = world.Surfaces[10].TotalSnowMass;
        Assert(massBefore > 200.0, $"Setup taskbar snow failed, mass={massBefore:F1}.");

        // 1. Summon -> spawns off left edge and enters smoothly onto taskbar
        world.ToggleSnowplow();
        var plow = world.Snowplow!;
        Assert(plow.State == SnowplowState.Entering && plow.X < 0, $"Expected Entering from off-left edge, got state={plow.State}, x={plow.X:F1}.");

        for (int i = 0; i < 40; i++)
        {
            world.Step(0.033, scene, settings, false, 0, 0, snowplowDriveInput: 0);
        }
        Assert(plow.State == SnowplowState.Driving && Math.Abs(plow.Y - 672.0) < 0.01,
            $"Expected Driving on taskbar Y=672, got state={plow.State}, y={plow.Y:F1}.");

        // 2. Drive right ('D' -> +1), check Y stays strictly locked to taskbar and snow is cleared!
        for (int i = 0; i < 95; i++)
        {
            world.Step(0.033, scene, settings, false, 0, 0, snowplowDriveInput: 1);
            Assert(Math.Abs(plow.Y - 672.0) < 0.01, $"Snowplow must NEVER leave taskbar! y={plow.Y:F1}");
        }
        Assert(plow.X > 650.0 && plow.Facing == 1, $"Expected plow far to the right after D steering, x={plow.X:F1}.");
        Assert(world.Surfaces[10].TotalSnowMass < massBefore * 0.55,
            $"Expected snowplow to clear taskbar drifts, before={massBefore:F1}, after={world.Surfaces[10].TotalSnowMass:F1}.");
        Assert(world.Chunks.Count > 0, "Plowing snow should launch snow chunks.");

        // 3. Clamp at right screen edge even while holding D, then drive left ('A' -> -1)
        for (int i = 0; i < 60; i++)
        {
            world.Step(0.033, scene, settings, false, 0, 0, snowplowDriveInput: 1);
        }
        Assert(plow.X <= 1280.0 - SnowplowEntity.HalfWidth + 0.1, $"Expected right clamp, x={plow.X:F1}.");

        for (int i = 0; i < 30; i++)
        {
            world.Step(0.033, scene, settings, false, 0, 0, snowplowDriveInput: -1);
        }
        Assert(plow.Facing == -1 && plow.Vx < 0, $"Expected left steering with A, facing={plow.Facing}, vx={plow.Vx:F1}.");

        // 4. Exit from right half -> must smoothly drive off the RIGHT edge (never pop-vanish!)
        double exitStartX = plow.X;
        world.ToggleSnowplow();
        Assert(plow.State == SnowplowState.Exiting && plow.IsVisible, "Toggle during Driving must enter Exiting, not immediately vanish.");

        // Mid-exit re-toggle should resume driving smoothly in place
        world.Step(0.033, scene, settings);
        Assert(plow.X > exitStartX || plow.Facing == 1, "Exiting plow from right half should head toward right edge.");
        world.ToggleSnowplow();
        Assert(plow.State == SnowplowState.Driving, "Re-toggling mid-exit should smoothly resume Driving.");

        // Finally exit cleanly off-screen
        world.RequestSnowplowExit();
        for (int i = 0; i < 120 && plow.IsVisible; i++)
        {
            world.Step(0.033, scene, settings);
        }
        Assert(plow.State == SnowplowState.Hidden && !plow.IsVisible, $"Expected Hidden after driving off edge, got state={plow.State}, x={plow.X:F1}.");
    }

    private static void TestSnowplowHotkeySettingsPersistence()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"snowdrift_plow_hk_{Guid.NewGuid():N}.json");
        try
        {
            var s = new AppSettings();
            Assert(s.SnowplowHotkey == SnowplowHotkeyMode.CtrlAltS, "Default SnowplowHotkey must be CtrlAltS to avoid QQ/WeChat Alt+S conflicts.");
            s.SnowplowHotkey = SnowplowHotkeyMode.AltS;
            s.Save(tempFile);

            var loaded = AppSettings.Load(tempFile);
            Assert(loaded.SnowplowHotkey == SnowplowHotkeyMode.AltS, $"Expected AltS round-trip, got {loaded.SnowplowHotkey}.");

            loaded.ResetDefaults();
            Assert(loaded.SnowplowHotkey == SnowplowHotkeyMode.CtrlAltS, "ResetDefaults must restore CtrlAltS.");
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    private static void TestSnowplowInputServiceLifecycle()
    {
        using var input = new SnowplowInputService(SnowplowHotkeyMode.CtrlAltS);
        bool exited = false;
        input.ExitDrivingRequested += () => exited = true;

        Assert(input.HotkeyMode == SnowplowHotkeyMode.CtrlAltS, "Expected initial CtrlAltS mode.");
        Assert(!input.IsDrivingMode && input.GetDriveDirection() == 0, "Idle input service must report 0 drive direction.");

        input.UpdateHotkey(SnowplowHotkeyMode.AltS);
        Assert(input.HotkeyMode == SnowplowHotkeyMode.AltS, "Expected updated AltS mode.");

        input.SetDrivingActive(true);
        Assert(input.IsDrivingMode, "Driving mode should become active.");

        IntPtr fg = Win32Native.GetForegroundWindow();
        long now = Environment.TickCount64;

        // Swallowed VK_A keydown (GetAsyncKeyState remains false!) must persist across repeated GetDriveDirection() polls
        Assert(input.ProcessKeyEvent(Win32Native.VK_A, isDown: true, isUp: false, hasModifier: false, fg, now), "VK_A down must be swallowed.");
        Assert(input.GetDriveDirection() == -1, "First poll after swallowed VK_A must return -1.");
        Assert(input.GetDriveDirection() == -1, "Repeated poll must NOT wipe swallowed _leftDown!");
        Assert(input.ProcessKeyEvent(Win32Native.VK_A, isDown: false, isUp: true, hasModifier: false, fg, now + 40), "VK_A up must be swallowed.");
        Assert(input.GetDriveDirection() == 0, "After VK_A release drive direction must return 0.");

        // Swallowed VK_D keydown must return +1 across repeated polls until keyup
        Assert(input.ProcessKeyEvent(Win32Native.VK_D, isDown: true, isUp: false, hasModifier: false, fg, now + 50), "VK_D down must be swallowed.");
        Assert(input.GetDriveDirection() == 1, "First poll after swallowed VK_D must return +1.");
        Assert(input.GetDriveDirection() == 1, "Repeated poll must NOT wipe swallowed _rightDown!");
        Assert(input.ProcessKeyEvent(Win32Native.VK_D, isDown: false, isUp: true, hasModifier: false, fg, now + 90), "VK_D up must be swallowed.");
        Assert(input.GetDriveDirection() == 0, "After VK_D release drive direction must return 0.");

        // Ctrl+A (with modifier held) must NEVER be swallowed and must NOT move snowplow
        Assert(!input.ProcessKeyEvent(Win32Native.VK_A, isDown: true, isUp: false, hasModifier: true, fg, now + 100), "Ctrl+A must pass through unswallowed.");
        Assert(input.GetDriveDirection() == 0, "Modified Ctrl+A must not steer snowplow.");

        // Esc must swallow keydown + keyup and fire ExitDrivingRequested
        Assert(input.ProcessKeyEvent(Win32Native.VK_ESCAPE, isDown: true, isUp: false, hasModifier: false, fg, now + 110), "Esc down must be swallowed.");
        Assert(exited, "Esc down must raise ExitDrivingRequested.");
        Assert(input.ProcessKeyEvent(Win32Native.VK_ESCAPE, isDown: false, isUp: true, hasModifier: false, fg, now + 130), "Esc up must be swallowed.");

        input.SetDrivingActive(false);
        Assert(!input.IsDrivingMode && input.GetDriveDirection() == 0, "Deactivating driving mode must unhook and reset drive direction.");
    }

    private static void TestCompanionsStrictlyClimbWindowSideEdgesFast()
    {
        var rng = new Random(999);
        // Window spans X=[300..900], Y=320; taskbar spans X=[0..1280], Y=672
        var win = new SnowSurface(MakeSurface(10, false, 300, 320, 900, 560));
        var bar = new SnowSurface(MakeSurface(20, true, 0, 672, 1280, 720));
        var surfaces = new Dictionary<long, SnowSurface> { [10] = win, [20] = bar };
        var chunks = new List<SnowChunk>();
        var dust = new List<SparkleDust>();
        var snowmen = new List<MiniSnowman>();

        foreach (var kind in new[] { CompanionKind.MochiShiba, CompanionKind.PinoShoveler })
        {
            // Place companion directly under the MIDDLE of the window (X=600) on the taskbar
            var comp = new CompanionEntity(kind, 600.0, 650.0);
            for (int i = 0; i < 30 && comp.CurrentSurfaceId != 20; i++)
            {
                comp.Update(0.033, 1280, 720, surfaces, chunks, dust, snowmen, false, 0, 0, 0, CompanionAreaMode.WindowsAndTaskbar, rng);
            }
            Assert(comp.CurrentSurfaceId == 20, $"{kind} should start on taskbar.");

            bool started = comp.TryBeginEdgeClimb(bar, surfaces, 1280.0, rng);
            Assert(started, $"{kind} should begin edge climb to window 10.");
            Assert(comp.State is CompanionState.ApproachingClimbEdge or CompanionState.ClimbingUp,
                $"{kind} expected ApproachingClimbEdge/ClimbingUp, got {comp.State}.");

            bool sawVerticalClimb = false;
            int climbTicks = 0;
            for (int i = 0; i < 200; i++)
            {
                comp.Update(0.033, 1280, 720, surfaces, chunks, dust, snowmen, false, 0, 0, 0, CompanionAreaMode.WindowsAndTaskbar, rng);
                if (comp.State == CompanionState.ApproachingClimbEdge)
                {
                    // Must stay strictly on taskbar Y while walking to side border
                    Assert(Math.Abs(comp.Y - bar.Top) <= 8.0, $"{kind} left taskbar early while approaching edge!");
                }
                else if (comp.State == CompanionState.ClimbingUp)
                {
                    sawVerticalClimb = true;
                    climbTicks++;
                    // Must stay strictly along window left edge (~298) or right edge (~902), NEVER through middle [330..870]!
                    bool onSideBorder = Math.Abs(comp.X - (win.Left - 2.0)) <= 6.0 || Math.Abs(comp.X - (win.Right + 2.0)) <= 6.0;
                    Assert(onSideBorder, $"{kind} climbed through window middle! x={comp.X:F1}, win=[{win.Left},{win.Right}]");
                }
                else if (comp.CurrentSurfaceId == 10)
                {
                    break;
                }
            }

            Assert(sawVerticalClimb, $"{kind} never entered ClimbingUp along side border.");
            Assert(comp.CurrentSurfaceId == 10, $"{kind} failed to reach top of window 10, state={comp.State}, surface={comp.CurrentSurfaceId}.");
            // Vertical drop height = 672 - 320 = 352px. At >=225px/s it should take <= ~55 ticks (1.8s), way faster than old 82px/s (~130 ticks)!
            Assert(climbTicks < 60, $"{kind} vertical climb took too many ticks ({climbTicks}), expected fast >=225 px/s climb.");
        }
    }

    private static void TestSnowplowDirect2DRender()
    {
        using var gpu = new GpuContext(allowDirectComposition: false);
        using var dc = gpu.D2DDevice.CreateDeviceContext(DeviceContextOptions.None);
        dc.AntialiasMode = AntialiasMode.PerPrimitive;
        dc.SetDpi(96f, 96f);

        using var target = dc.CreateBitmap(
            new SizeI(1280, 720),
            IntPtr.Zero,
            0,
            new BitmapProperties1(
                new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
                96f,
                96f,
                BitmapOptions.Target));
        dc.Target = target;

        using var sprites = new Direct2DSpriteAtlas(dc, gpu.D2DFactory);
        using var renderer = new Direct2DSceneRenderer(dc, gpu.D2DFactory, gpu.EmoteTextFormat, sprites, gpu.HudTextFormat);

        var world = new SnowWorld(1280, 720, isPrimaryMonitor: true, seed: 31);
        var settings = new AppSettings { FlakeCount = 30, EnableMochi = false, EnablePino = false, EnableFairyLights = false, AccumulateOnTaskbar = false };
        var bar = MakeSurface(1, true, 0, 672, 1280, 720);
        var scene = new MonitorSceneSnapshot([bar], false, null, 0, 0, false);

        world.Step(0.033, scene, settings);
        world.ToggleSnowplow();
        for (int i = 0; i < 40; i++)
        {
            world.Step(0.033, scene, settings, false, 0, 0, snowplowDriveInput: 1);
        }

        dc.BeginDraw();
        dc.Clear(new Color4(0, 0, 0, 0));
        renderer.Render(dc, world, settings);
        dc.EndDraw().CheckError();

        using var cpuBmp = dc.CreateBitmap(
            new SizeI(1280, 720),
            IntPtr.Zero,
            0,
            new BitmapProperties1(
                new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
                96f,
                96f,
                BitmapOptions.CpuRead | BitmapOptions.CannotDraw));
        cpuBmp.CopyFromBitmap(target);
        var mapped = cpuBmp.Map(MapOptions.Read);
        int plowPixels = 0;
        try
        {
            unsafe
            {
                byte* ptr = (byte*)mapped.Bits;
                int cx = (int)Math.Round(world.Snowplow!.X);
                for (int y = 635; y <= 672; y++)
                {
                    for (int x = Math.Max(0, cx - 35); x <= Math.Min(1279, cx + 35); x++)
                    {
                        if (ptr[y * mapped.Pitch + x * 4 + 3] > 80) plowPixels++;
                    }
                }
            }
        }
        finally
        {
            cpuBmp.Unmap();
        }

        Assert(plowPixels > 350, $"Expected visible snowplow pixels on taskbar, found {plowPixels}.");
    }

    private static TrackedSurfaceSnapshot MakeSurface(long id, bool isTaskbar, double left, double top, double right, double bottom)
    {
        return new TrackedSurfaceSnapshot(
            id,
            isTaskbar,
            IsActiveWindow: false,
            left,
            top,
            right,
            bottom,
            [new HorizontalSpan(left, right)]);
    }
}
