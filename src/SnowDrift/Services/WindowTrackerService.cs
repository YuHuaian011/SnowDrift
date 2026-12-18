using SnowDrift.Interop;

namespace SnowDrift.Services;

public readonly record struct HorizontalSpan(double Start, double End)
{
    public double Length => End - Start;
}

public readonly record struct LocalRect(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;
    public double Height => Bottom - Top;

    public bool Contains(double x, double y) =>
        x >= Left && x <= Right && y >= Top && y <= Bottom;
}

public sealed record TrackedSurfaceSnapshot(
    long SurfaceId,
    bool IsTaskbar,
    bool IsActiveWindow,
    double Left,
    double Top,
    double Right,
    double Bottom,
    IReadOnlyList<HorizontalSpan> VisibleSpans)
{
    public double Width => Right - Left;
    public double Height => Bottom - Top;
}

public sealed record MonitorSceneSnapshot(
    IReadOnlyList<TrackedSurfaceSnapshot> Surfaces,
    bool HasFullscreenApp,
    LocalRect? ActiveWindowRect,
    double CursorX,
    double CursorY,
    bool CursorOnMonitor);

/// <summary>
/// Pure-geometry 1D horizontal interval subtraction for Z-order window occlusion clipping.
/// </summary>
public static class OcclusionSolver
{
    public static List<HorizontalSpan> SubtractIntervals(
        double start,
        double end,
        IReadOnlyList<HorizontalSpan> blockers,
        double minSegmentLength = 14.0)
    {
        var segments = new List<HorizontalSpan>(4);
        if (end - start < minSegmentLength)
        {
            return segments;
        }

        segments.Add(new HorizontalSpan(start, end));

        for (int b = 0; b < blockers.Count && segments.Count > 0; b++)
        {
            var block = blockers[b];
            if (block.End <= start || block.Start >= end)
            {
                continue;
            }

            var next = new List<HorizontalSpan>(segments.Count + 1);
            for (int i = 0; i < segments.Count; i++)
            {
                var seg = segments[i];
                if (block.End <= seg.Start || block.Start >= seg.End)
                {
                    next.Add(seg);
                    continue;
                }

                if (block.Start > seg.Start && block.Start - seg.Start >= minSegmentLength)
                {
                    next.Add(new HorizontalSpan(seg.Start, block.Start));
                }

                if (block.End < seg.End && seg.End - block.End >= minSegmentLength)
                {
                    next.Add(new HorizontalSpan(block.End, seg.End));
                }
            }

            segments = next;
        }

        return segments;
    }
}

public sealed class WindowTrackerService
{
    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "DV2ControlHost",
        "MsgrIMEWindowClass",
        "SysShadow",
        "Button",
        "Shell_InputSwitchTopLevelWindow",
        "TaskListThumbnailWnd",
        "ForegroundStaging",
        "MultitaskingViewFrame",
        "EdgeUiInputTopWndClass",
        "EdgeUiInputWndClass",
        "Windows.UI.Input.InputSite.WindowClass",
        "PseudoConsoleWindow",
        "NotifyIconOverflowWindow",
        "Xaml_WindowedPopupClass",
        "TopLevelWindowForOverflowXamlIsland",
        "PopupHost"
    };

    private static readonly HashSet<string> TaskbarClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd"
    };

    internal sealed record RawWindowInfo(
        IntPtr Handle,
        string ClassName,
        Win32Native.RECT Bounds,
        bool IsTaskbar,
        bool IsZoomed,
        bool HasCaption,
        bool IsForeground,
        bool IsTopmost);

    private readonly record struct OccluderInfo(
        LocalRect Rect,
        bool IsMaximizedNormal,
        bool IsTopmost,
        bool CoversMonitor);

    public Dictionary<IntPtr, MonitorSceneSnapshot> CaptureAllMonitors(
        IReadOnlyList<MonitorDescriptor> monitors,
        IReadOnlySet<IntPtr> excludedOverlayHandles,
        bool trackWindows,
        bool trackTaskbar)
    {
        var results = new Dictionary<IntPtr, MonitorSceneSnapshot>(monitors.Count);
        if (monitors.Count == 0)
        {
            return results;
        }

        IntPtr foregroundHwnd = Win32Native.GetForegroundWindow();
        Win32Native.GetCursorPos(out var cursorPt);

        bool systemD3dFullscreen = false;
        try
        {
            if (Win32Native.SHQueryUserNotificationState(out var state) == 0)
            {
                systemD3dFullscreen = state is Win32Native.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN
                    or Win32Native.QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE;
            }
        }
        catch
        {
            // Ignore shell state errors.
        }

        var rawWindows = new List<RawWindowInfo>(64);

        Win32Native.EnumWindows((hwnd, _) =>
        {
            if (excludedOverlayHandles.Contains(hwnd))
            {
                return true;
            }

            if (!Win32Native.IsWindowVisible(hwnd) || Win32Native.IsIconic(hwnd))
            {
                return true;
            }

            string className = Win32Native.GetWindowClassName(hwnd);
            if (string.IsNullOrEmpty(className) || IgnoredClasses.Contains(className))
            {
                return true;
            }

            bool isTaskbar = TaskbarClasses.Contains(className);
            long exStyle = Win32Native.GetWindowLongEx(hwnd, Win32Native.GWL_EXSTYLE);
            bool isTopmost = (exStyle & Win32Native.WS_EX_TOPMOST) != 0;

            if (!isTaskbar)
            {
                bool isToolWindow = (exStyle & Win32Native.WS_EX_TOOLWINDOW) != 0;
                bool isClickThroughLayered =
                    (exStyle & Win32Native.WS_EX_TRANSPARENT) != 0 &&
                    ((exStyle & Win32Native.WS_EX_LAYERED) != 0 || (exStyle & Win32Native.WS_EX_NOREDIRECTIONBITMAP) != 0);

                if (isToolWindow || isClickThroughLayered)
                {
                    return true;
                }

                // Skip CoreWindow shell backdrops without normal title text (e.g., Search/Start hidden hosts)
                if (className.Equals("Windows.UI.Core.CoreWindow", StringComparison.OrdinalIgnoreCase) &&
                    Win32Native.GetWindowTextLength(hwnd) == 0)
                {
                    return true;
                }

                // Fast kernel GetWindowRect pre-check before issuing cross-process DWM RPCs!
                if (!Win32Native.GetWindowRect(hwnd, out var quickRect) || quickRect.Width < 90 || quickRect.Height < 40)
                {
                    return true;
                }

                if (Win32Native.IsWindowCloaked(hwnd))
                {
                    return true;
                }
            }

            Win32Native.RECT rect;
            if (isTaskbar)
            {
                if ((!Win32Native.GetWindowRect(hwnd, out rect) || rect.IsEmpty) &&
                    !Win32Native.TryGetExtendedWindowBounds(hwnd, out rect))
                {
                    return true;
                }
            }
            else if (!Win32Native.TryGetExtendedWindowBounds(hwnd, out rect))
            {
                return true;
            }

            if (!isTaskbar && (rect.Width < 90 || rect.Height < 40))
            {
                return true;
            }

            if (isTaskbar && (rect.Width < 120 || rect.Height < 16))
            {
                return true;
            }

            long style = Win32Native.GetWindowLongEx(hwnd, Win32Native.GWL_STYLE);
            bool hasCaption = (style & Win32Native.WS_CAPTION) == Win32Native.WS_CAPTION;
            bool isZoomed = Win32Native.IsZoomed(hwnd);

            rawWindows.Add(new RawWindowInfo(
                hwnd,
                className,
                rect,
                isTaskbar,
                isZoomed,
                hasCaption,
                hwnd == foregroundHwnd,
                isTopmost));

            return true;
        }, IntPtr.Zero);

        foreach (var mon in monitors)
        {
            results[mon.Handle] = BuildMonitorSnapshot(
                mon,
                rawWindows,
                cursorPt,
                systemD3dFullscreen,
                trackWindows,
                trackTaskbar);
        }

        return results;
    }

    internal static MonitorSceneSnapshot BuildMonitorSnapshot(
        MonitorDescriptor mon,
        IReadOnlyList<RawWindowInfo> rawWindows,
        Win32Native.POINT cursorPt,
        bool systemD3dFullscreen,
        bool trackWindows,
        bool trackTaskbar)
    {
        var surfaces = new List<TrackedSurfaceSnapshot>(16);
        var occluders = new List<OccluderInfo>(24);
        var blockersBuffer = new List<HorizontalSpan>(8);

        double monW = mon.LogicalWidth;
        double monH = mon.LogicalHeight;
        bool taskbarDockedOnMonitor = mon.PhysicalWorkArea.Bottom < mon.PhysicalBounds.Bottom - 8;
        double workBottomDip = mon.PhysicalToLocalDipY(mon.PhysicalWorkArea.Bottom);
        long stableTaskbarId = unchecked((long)0x7FFF_0000_0000_0000L ^ mon.Handle.ToInt64());

        bool hasFullscreen = false;
        LocalRect? activeWindowRect = null;
        bool addedTaskbarSurface = false;

        foreach (var win in rawWindows)
        {
            // Quick physical intersection rejection with monitor bounds.
            if (win.Bounds.Right <= mon.PhysicalBounds.Left + 2 ||
                win.Bounds.Left >= mon.PhysicalBounds.Right - 2 ||
                win.Bounds.Bottom <= mon.PhysicalBounds.Top + 2 ||
                win.Bounds.Top >= mon.PhysicalBounds.Bottom - 2)
            {
                continue;
            }

            double localLeft = mon.PhysicalToLocalDipX(win.Bounds.Left);
            double localTop = mon.PhysicalToLocalDipY(win.Bounds.Top);
            double localRight = mon.PhysicalToLocalDipX(win.Bounds.Right);
            double localBottom = mon.PhysicalToLocalDipY(win.Bounds.Bottom);

            double clampedLeft = Math.Clamp(localLeft, 0.0, monW);
            double clampedRight = Math.Clamp(localRight, 0.0, monW);
            double clampedTop = Math.Clamp(localTop, 0.0, monH);
            double clampedBottom = Math.Clamp(localBottom, 0.0, monH);

            if (clampedRight - clampedLeft < 24.0 || clampedBottom - clampedTop < 12.0)
            {
                continue;
            }

            if (win.IsTaskbar)
            {
                // Track bottom taskbar strip on this monitor.
                bool isBottomBar = localTop >= monH * 0.65 && localTop < monH - 8.0 && (clampedRight - clampedLeft) >= monW * 0.45;
                if (isBottomBar && trackTaskbar && !addedTaskbarSurface)
                {
                    double taskbarHeight = Math.Max(20.0, clampedBottom - localTop);
                    double coverThresholdY = localTop + Math.Max(18.0, taskbarHeight * 0.55);

                    blockersBuffer.Clear();
                    for (int i = 0; i < occluders.Count; i++)
                    {
                        var occ = occluders[i];
                        // A normal non-topmost / maximized window never visually covers the taskbar;
                        // only a topmost or true-fullscreen window spanning across the taskbar body can occlude it.
                        if (occ.IsMaximizedNormal || (!occ.IsTopmost && !occ.CoversMonitor))
                        {
                            continue;
                        }

                        if (occ.Rect.Top <= localTop + 4.0 && occ.Rect.Bottom >= coverThresholdY)
                        {
                            blockersBuffer.Add(new HorizontalSpan(occ.Rect.Left, occ.Rect.Right));
                        }
                    }

                    var visibleSpans = OcclusionSolver.SubtractIntervals(clampedLeft, clampedRight, blockersBuffer, 20.0);
                    if (visibleSpans.Count > 0)
                    {
                        surfaces.Add(new TrackedSurfaceSnapshot(
                            stableTaskbarId,
                            IsTaskbar: true,
                            IsActiveWindow: false,
                            Left: clampedLeft,
                            Top: localTop,
                            Right: clampedRight,
                            Bottom: clampedBottom,
                            VisibleSpans: visibleSpans));
                        addedTaskbarSurface = true;
                    }
                }

            // Taskbar occludes windows behind it.
                occluders.Add(new OccluderInfo(
                    new LocalRect(clampedLeft, clampedTop, clampedRight, clampedBottom),
                    IsMaximizedNormal: false,
                    IsTopmost: true,
                    CoversMonitor: false));
                continue;
            }

            // Detect fullscreen game / fullscreen video on this monitor (4px tolerance for fractional DPI).
            bool coversMonitor =
                localLeft <= 4.0 &&
                localTop <= 4.0 &&
                localRight >= monW - 4.0 &&
                localBottom >= monH - 4.0;

            bool isMaximizedNormal = win.IsZoomed && (!coversMonitor || !taskbarDockedOnMonitor) && !systemD3dFullscreen;

            if (coversMonitor)
            {
                bool likelyTrueFullscreen = taskbarDockedOnMonitor
                    ? true
                    : (!win.IsZoomed || (systemD3dFullscreen && win.IsForeground));

                if (likelyTrueFullscreen)
                {
                    hasFullscreen = true;
                    isMaximizedNormal = false;
                }
            }

            if (win.IsForeground && activeWindowRect is null)
            {
                activeWindowRect = new LocalRect(clampedLeft, clampedTop, clampedRight, clampedBottom);
            }

            // Add visible top edge if window top sits cleanly below screen top so snow can pile naturally.
            if (trackWindows && localTop >= 10.0 && localTop <= monH - 36.0)
            {
                blockersBuffer.Clear();
                for (int i = 0; i < occluders.Count; i++)
                {
                    var occ = occluders[i].Rect;
                    if (occ.Top <= localTop + 10.0 && occ.Bottom >= localTop - 4.0)
                    {
                        blockersBuffer.Add(new HorizontalSpan(occ.Left, occ.Right));
                    }
                }

                var visibleSpans = OcclusionSolver.SubtractIntervals(clampedLeft, clampedRight, blockersBuffer, 28.0);
                if (visibleSpans.Count > 0)
                {
                    surfaces.Add(new TrackedSurfaceSnapshot(
                        win.Handle.ToInt64(),
                        IsTaskbar: false,
                        IsActiveWindow: win.IsForeground,
                        Left: localLeft,
                        Top: localTop,
                        Right: localRight,
                        Bottom: localBottom,
                        VisibleSpans: visibleSpans));
                }
            }

            // Register this window as an occluder for windows behind it in Z-order.
            occluders.Add(new OccluderInfo(
                new LocalRect(clampedLeft, clampedTop, clampedRight, clampedBottom),
                IsMaximizedNormal: isMaximizedNormal,
                IsTopmost: win.IsTopmost,
                CoversMonitor: coversMonitor));
        }

        // Guaranteed taskbar / bottom-edge fallback:
        // 1. If Windows reserves a docked bottom taskbar and Shell_TrayWnd wasn't added (e.g. Z-order/custom shell), anchor at WorkArea.Bottom.
        // 2. Otherwise (auto-hide taskbar, or fullscreen app when user disabled fullscreen auto-pause), provide a bottom screen ledge.
        if (trackTaskbar && !addedTaskbarSurface)
        {
            double ledgeY = (taskbarDockedOnMonitor && !hasFullscreen)
                ? Math.Clamp(workBottomDip, monH * 0.65, monH - 8.0)
                : monH - 2.0;

            surfaces.Add(new TrackedSurfaceSnapshot(
                stableTaskbarId,
                IsTaskbar: true,
                IsActiveWindow: false,
                Left: 0.0,
                Top: ledgeY,
                Right: monW,
                Bottom: monH,
                VisibleSpans: [new HorizontalSpan(0.0, monW)]));
        }

        bool cursorOnMon = mon.ContainsPhysicalPoint(cursorPt.X, cursorPt.Y);
        double cursorDipX = mon.PhysicalToLocalDipX(cursorPt.X);
        double cursorDipY = mon.PhysicalToLocalDipY(cursorPt.Y);

        return new MonitorSceneSnapshot(
            surfaces,
            hasFullscreen,
            activeWindowRect,
            cursorDipX,
            cursorDipY,
            cursorOnMon);
    }
}

/// <summary>
/// Adaptive off-thread window tracker that keeps UI &amp; GPU render threads 100% free of DWM RPC stalls.
/// Coasts at ~10 Hz when desktop windows are still, automatically boosting to ~40 Hz while dragging windows.
/// </summary>
public sealed class BackgroundWindowTracker : IDisposable
{
    private readonly WindowTrackerService _service = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _worker;

    private volatile IReadOnlyList<MonitorDescriptor> _monitors = [];
    private volatile IReadOnlySet<IntPtr> _excludedHandles = new HashSet<IntPtr>();
    private volatile Dictionary<IntPtr, MonitorSceneSnapshot> _latestSnapshots = new();
    private volatile bool _trackWindows = true;
    private volatile bool _trackTaskbar = true;
    private volatile bool _isPaused;

    private long _lastGeometryHash;
    private double _highRateUntilMs;

    public Dictionary<IntPtr, MonitorSceneSnapshot> LatestSnapshots => _latestSnapshots;

    public BackgroundWindowTracker()
    {
        _worker = new Thread(WorkerLoop)
        {
            Name = "SnowDrift.WindowTracker",
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal
        };
        _worker.Start();
    }

    public void Configure(
        IReadOnlyList<MonitorDescriptor> monitors,
        IReadOnlySet<IntPtr> excludedHandles,
        bool trackWindows,
        bool trackTaskbar,
        bool isPaused)
    {
        _monitors = monitors.ToArray();
        _excludedHandles = new HashSet<IntPtr>(excludedHandles);
        _trackWindows = trackWindows;
        _trackTaskbar = trackTaskbar;
        _isPaused = isPaused;
    }

    public void UpdateFlags(bool trackWindows, bool trackTaskbar, bool isPaused)
    {
        _trackWindows = trackWindows;
        _trackTaskbar = trackTaskbar;
        _isPaused = isPaused;
    }

    private void WorkerLoop()
    {
        var token = _cts.Token;
        while (!token.IsCancellationRequested)
        {
            if (_isPaused || _monitors.Count == 0)
            {
                Thread.Sleep(180);
                continue;
            }

            try
            {
                var snapshots = _service.CaptureAllMonitors(
                    _monitors,
                    _excludedHandles,
                    _trackWindows,
                    _trackTaskbar);

                _latestSnapshots = snapshots;

                long geomHash = ComputeGeometryHash(snapshots);
                double nowMs = Environment.TickCount64;
                if (geomHash != _lastGeometryHash || Win32Native.IsLeftMouseDown())
                {
                    _lastGeometryHash = geomHash;
                    _highRateUntilMs = nowMs + 1100.0;
                }

                int sleepMs = nowMs < _highRateUntilMs ? 24 : 95;
                Thread.Sleep(sleepMs);
            }
            catch
            {
                Thread.Sleep(120);
            }
        }
    }

    private static long ComputeGeometryHash(Dictionary<IntPtr, MonitorSceneSnapshot> snapshots)
    {
        unchecked
        {
            long hash = 17;
            foreach (var kv in snapshots)
            {
                hash = hash * 31 + kv.Value.HasFullscreenApp.GetHashCode();
                var list = kv.Value.Surfaces;
                hash = hash * 31 + list.Count;
                for (int i = 0; i < list.Count; i++)
                {
                    var s = list[i];
                    hash = hash * 31 + s.SurfaceId;
                    hash = hash * 31 + (int)Math.Round(s.Left);
                    hash = hash * 31 + (int)Math.Round(s.Top);
                    hash = hash * 31 + (int)Math.Round(s.Right);
                    hash = hash * 31 + s.VisibleSpans.Count;
                }
            }

            return hash;
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _worker.Join(300); } catch { }
        _cts.Dispose();
    }
}
