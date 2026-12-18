using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using SnowDrift.Interop;
using SnowDrift.Models;
using SnowDrift.Rendering;
using SnowDrift.Services;
using SnowDrift.UI;

namespace SnowDrift;

public partial class App : Application, ISnowAppController
{
    private const string MutexName = @"Local\SnowDrift_SingleInstance_Mutex_v1";
    private const string ActivateEventName = @"Local\SnowDrift_ActivateSettings_Event_v1";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _activateEvent;
    private CancellationTokenSource? _ipcCts;

    private AppSettings _settings = null!;
    private GpuContext _gpu = null!;
    private BackgroundWindowTracker _windowTracker = null!;
    private CompanionDragHost? _catgirlDragHost;
    private SnowplowInputService? _snowplowInput;
    private TrayService? _trayService;

    private readonly object _renderLock = new();
    private readonly List<DirectCompOverlayHost> _overlays = new();
    private readonly HashSet<IntPtr> _overlayHandles = new();
    private List<MonitorDescriptor> _monitors = new();
    private volatile bool _snowplowVisible;

    private Thread? _renderThread;
    private CancellationTokenSource? _renderCts;

    private SettingsWindow? _settingsWindow;
    private DispatcherTimer? _saveDebounceTimer;

    public int ActiveMonitorCount
    {
        get
        {
            lock (_renderLock)
            {
                return _overlays.Count;
            }
        }
    }

    public double CurrentPrimaryWind
    {
        get
        {
            lock (_renderLock)
            {
                return _overlays.Count > 0 ? _overlays[0].World.CurrentWindPxPerSec : 0.0;
            }
        }
    }

    public bool IsSnowplowActive => _snowplowInput?.IsDrivingMode ?? false;
    public string SnowplowHotkeyStatus => _snowplowInput?.HotkeyStatusMessage ?? string.Empty;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            try
            {
                using var ev = EventWaitHandle.OpenExisting(ActivateEventName);
                ev.Set();
            }
            catch
            {
                // Ignore if existing instance is exiting.
            }

            Shutdown(0);
            return;
        }

        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        StartActivationListener();

        _settings = AppSettings.Load();
        _settings.LaunchAtStartup = Win32Native.IsStartupEnabled();
        _settings.PropertyChanged += OnSettingsChanged;

        _gpu = new GpuContext(allowDirectComposition: true);
        _windowTracker = new BackgroundWindowTracker();
        _catgirlDragHost = new CompanionDragHost();
        _catgirlDragHost.DragStarted += OnCatgirlDragStarted;
        _catgirlDragHost.DragMoved += OnCatgirlDragMoved;
        _catgirlDragHost.DragEnded += OnCatgirlDragEnded;

        _snowplowInput = new SnowplowInputService(_settings.SnowplowHotkey);
        _snowplowInput.ToggleSnowplowRequested += () => Dispatcher.BeginInvoke(ToggleSnowplow);
        _snowplowInput.ExitDrivingRequested += () => Dispatcher.BeginInvoke(ExitSnowplowDriving);

        _saveDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _saveDebounceTimer.Tick += (_, _) =>
        {
            _saveDebounceTimer.Stop();
            _settings.Save();
        };

        _trayService = new TrayService(_settings);
        _trayService.OpenSettingsRequested += ShowSettingsWindow;
        _trayService.ClearSnowRequested += ClearAllSnow;
        _trayService.RecallCompanionsRequested += RecallCompanions;
        _trayService.ToggleSnowplowRequested += ToggleSnowplow;
        _trayService.ExitRequested += ShutdownApp;

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        RebuildOverlays();
        StartRenderThread();

        bool silentStartup = e.Args.Any(a =>
            a.Equals("--startup", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));

        if (!silentStartup)
        {
            ShowSettingsWindow();
            _trayService.ShowTip("SnowDrift 雪窗", "GPU 硬件加速降雪已开启！关闭设置窗口后将在系统托盘静静运行。");
        }
    }

    private void StartActivationListener()
    {
        _ipcCts = new CancellationTokenSource();
        var token = _ipcCts.Token;
        Task.Run(() =>
        {
            while (!token.IsCancellationRequested && _activateEvent is not null)
            {
                if (_activateEvent.WaitOne(500))
                {
                    Dispatcher.BeginInvoke(ShowSettingsWindow);
                }
            }
        }, token);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(RebuildOverlays);
    }

    private void RebuildOverlays()
    {
        lock (_renderLock)
        {
            foreach (var host in _overlays)
            {
                try { host.Dispose(); } catch { }
            }

            _overlays.Clear();
            _overlayHandles.Clear();

            _monitors = MonitorService.GetMonitors(_settings.MonitorMode);
            foreach (var mon in _monitors)
            {
                var host = new DirectCompOverlayHost(mon, _settings, _gpu);
                _overlays.Add(host);
                if (host.WindowHandle != IntPtr.Zero)
                {
                    _overlayHandles.Add(host.WindowHandle);
                }
            }

            if (_catgirlDragHost is { WindowHandle: var dragHwnd } && dragHwnd != IntPtr.Zero)
            {
                _overlayHandles.Add(dragHwnd);
            }

            var (trackWindows, trackTaskbar) = GetTrackFlags();
            _windowTracker.Configure(
                _monitors,
                _overlayHandles,
                trackWindows,
                trackTaskbar,
                _settings.IsPaused);
        }

        _settingsWindow?.RefreshLiveStats();
    }

    private void StartRenderThread()
    {
        _renderCts = new CancellationTokenSource();
        _renderThread = new Thread(RenderLoop)
        {
            Name = "SnowDrift.GpuRenderLoop",
            IsBackground = true,
            Priority = ThreadPriority.Normal
        };
        _renderThread.Start();
    }

    private void RenderLoop()
    {
        var token = _renderCts!.Token;
        var clock = Stopwatch.StartNew();
        double lastTime = clock.Elapsed.TotalSeconds;
        double lastTopmostRefresh = 0.0;

        while (!token.IsCancellationRequested)
        {
            double frameStart = clock.Elapsed.TotalSeconds;
            int targetFps = Math.Clamp(_settings.TargetFps, 20, 60);
            double frameBudgetSec = 1.0 / targetFps;

            if (_settings.IsPaused)
            {
                _catgirlDragHost?.SyncBounds(0, 0, 56, 68, visible: false);
                lock (_renderLock)
                {
                    for (int i = 0; i < _overlays.Count; i++)
                    {
                        _overlays[i].UpdatePauseVisibility(true);
                    }
                }

                lastTime = clock.Elapsed.TotalSeconds;
                Thread.Sleep(150);
                continue;
            }

            if (_catgirlDragHost is { IsDragging: true } && !Win32Native.IsLeftMouseDown())
            {
                _catgirlDragHost.ForceEndDrag();
            }

            double dt = frameStart - lastTime;
            lastTime = frameStart;

            Win32Native.GetCursorPos(out var cursorPt);
            var scenes = _windowTracker.LatestSnapshots;
            bool refreshTopmost = frameStart - lastTopmostRefresh >= 1.5;
            if (refreshTopmost)
            {
                lastTopmostRefresh = frameStart;
            }

            bool showDragHost = false;
            int dragLeft = 0, dragTop = 0, dragWidth = 56, dragHeight = 68;

            lock (_renderLock)
            {
                for (int i = 0; i < _overlays.Count; i++)
                {
                    var host = _overlays[i];
                    var mon = host.Monitor;
                    scenes.TryGetValue(mon.Handle, out var scene);

                    bool cursorOnMon = mon.ContainsPhysicalPoint(cursorPt.X, cursorPt.Y);
                    double cursorDipX = mon.PhysicalToLocalDipX(cursorPt.X);
                    double cursorDipY = mon.PhysicalToLocalDipY(cursorPt.Y);

                    if (mon.IsPrimary && _catgirlDragHost is { IsDragging: true })
                    {
                        host.World.MoveCatgirlDrag(cursorDipX, cursorDipY);
                    }

                    int driveDir = mon.IsPrimary ? (_snowplowInput?.GetDriveDirection() ?? 0) : 0;
                    host.World.Step(dt, scene, _settings, cursorOnMon, cursorDipX, cursorDipY, driveDir);
                    host.UpdatePauseVisibility(host.World.IsPausedByFullscreen);

                    if (mon.IsPrimary)
                    {
                        if (host.World.IsPausedByFullscreen && _snowplowInput is { IsDrivingMode: true })
                        {
                            Dispatcher.BeginInvoke(ExitSnowplowDriving);
                        }

                        bool plowVis = host.World.Snowplow is { IsVisible: true };
                        if (plowVis != _snowplowVisible)
                        {
                            _snowplowVisible = plowVis;
                            var (tw, tb) = GetTrackFlags();
                            _windowTracker.UpdateFlags(tw, tb, _settings.IsPaused);
                        }
                    }

                    if (mon.IsPrimary && _settings.EnablePino && !host.World.IsPausedByFullscreen && host.World.Pino is { } catgirl)
                    {
                        double scale = _settings.CompanionScale;
                        dragWidth = Math.Clamp((int)Math.Round(54.0 * scale * mon.DpiScaleX), 40, 130);
                        dragHeight = Math.Clamp((int)Math.Round(68.0 * scale * mon.DpiScaleY), 44, 140);
                        dragLeft = mon.PhysicalBounds.Left + (int)Math.Round(catgirl.X * mon.DpiScaleX) - dragWidth / 2;
                        dragTop = mon.PhysicalBounds.Top + (int)Math.Round((catgirl.Y + catgirl.HopOffsetY) * mon.DpiScaleY) - dragHeight + 2;
                        showDragHost = true;
                    }

                    if (!host.World.IsPausedByFullscreen)
                    {
                        if (refreshTopmost)
                        {
                            host.ReassertTopmost();
                        }

                        host.RenderFrame();
                    }
                }
            }

            _catgirlDragHost?.SyncBounds(dragLeft, dragTop, dragWidth, dragHeight, showDragHost);

            double elapsedSec = clock.Elapsed.TotalSeconds - frameStart;
            double remainingMs = (frameBudgetSec - elapsedSec) * 1000.0;
            if (remainingMs >= 2.0)
            {
                Thread.Sleep((int)remainingMs);
            }
            else
            {
                Thread.Sleep(1);
            }
        }
    }

    private (bool trackWindows, bool trackTaskbar) GetTrackFlags() =>
        (
            _settings.AccumulateOnWindows || (_settings.EnableFairyLights && _settings.FairyLightsOnWindows),
            _settings.AccumulateOnTaskbar || (_settings.EnableFairyLights && _settings.FairyLightsOnTaskbar) || _snowplowVisible
        );

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        _trayService?.SyncMenuStates();
        var (trackWindows, trackTaskbar) = GetTrackFlags();
        _windowTracker.UpdateFlags(trackWindows, trackTaskbar, _settings.IsPaused);

        switch (e.PropertyName)
        {
            case nameof(AppSettings.MonitorMode):
                RebuildOverlays();
                break;

            case nameof(AppSettings.ExcludeFromCapture):
                lock (_renderLock)
                {
                    foreach (var host in _overlays)
                    {
                        host.ApplyCaptureExclusion(_settings.ExcludeFromCapture);
                    }
                }
                break;

            case nameof(AppSettings.IsPaused):
                if (_settings.IsPaused)
                {
                    ExitSnowplowDriving();
                }
                else
                {
                    lock (_renderLock)
                    {
                        foreach (var host in _overlays)
                        {
                            host.UpdatePauseVisibility(false);
                        }
                    }
                }
                break;

            case nameof(AppSettings.SnowplowHotkey):
                _snowplowInput?.UpdateHotkey(_settings.SnowplowHotkey);
                _trayService?.SyncMenuStates();
                _settingsWindow?.RefreshLiveStats();
                break;

            case nameof(AppSettings.LaunchAtStartup):
                Win32Native.SetStartupEnabled(_settings.LaunchAtStartup);
                break;
        }

        _saveDebounceTimer?.Stop();
        _saveDebounceTimer?.Start();
    }

    public void ShowSettingsWindow()
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(_settings, this);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        }

        if (!_settingsWindow.IsVisible)
        {
            _settingsWindow.Show();
        }

        if (_settingsWindow.WindowState == WindowState.Minimized)
        {
            _settingsWindow.WindowState = WindowState.Normal;
        }

        _settingsWindow.Activate();
        _settingsWindow.Focus();
    }

    public void ClearAllSnow()
    {
        lock (_renderLock)
        {
            foreach (var host in _overlays)
            {
                host.World.TriggerClearSnowGust();
            }
        }
    }

    public void RecallCompanions()
    {
        lock (_renderLock)
        {
            foreach (var host in _overlays)
            {
                host.World.RecallCompanionsToTaskbar();
            }
        }
    }

    public void ToggleSnowplow()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(ToggleSnowplow);
            return;
        }

        if (_settings.IsPaused)
        {
            _settings.IsPaused = false;
        }

        bool isDriving = false;
        lock (_renderLock)
        {
            var primary = _overlays.FirstOrDefault(o => o.Monitor.IsPrimary);
            if (primary is not null)
            {
                primary.World.ToggleSnowplow();
                isDriving = primary.World.Snowplow is { IsAcceptingInput: true };
                _snowplowVisible = primary.World.Snowplow is { IsVisible: true };
            }
        }

        _snowplowInput?.SetDrivingActive(isDriving);
        var (trackWindows, trackTaskbar) = GetTrackFlags();
        _windowTracker.UpdateFlags(trackWindows, trackTaskbar, _settings.IsPaused);
        _trayService?.SyncMenuStates(isDriving);
        _settingsWindow?.RefreshLiveStats();
    }

    public void ExitSnowplowDriving()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(ExitSnowplowDriving);
            return;
        }

        lock (_renderLock)
        {
            var primary = _overlays.FirstOrDefault(o => o.Monitor.IsPrimary);
            primary?.World.RequestSnowplowExit();
        }

        _snowplowInput?.SetDrivingActive(false);
        _trayService?.SyncMenuStates(false);
        _settingsWindow?.RefreshLiveStats();
    }

    private void OnCatgirlDragStarted(int physicalX, int physicalY)
    {
        lock (_renderLock)
        {
            var primary = _overlays.FirstOrDefault(o => o.Monitor.IsPrimary);
            if (primary is null) return;
            primary.World.BeginCatgirlDrag(
                primary.Monitor.PhysicalToLocalDipX(physicalX),
                primary.Monitor.PhysicalToLocalDipY(physicalY));
        }
    }

    private void OnCatgirlDragMoved(int physicalX, int physicalY)
    {
        lock (_renderLock)
        {
            var primary = _overlays.FirstOrDefault(o => o.Monitor.IsPrimary);
            if (primary is null) return;
            primary.World.MoveCatgirlDrag(
                primary.Monitor.PhysicalToLocalDipX(physicalX),
                primary.Monitor.PhysicalToLocalDipY(physicalY));
        }
    }

    private void OnCatgirlDragEnded()
    {
        lock (_renderLock)
        {
            var primary = _overlays.FirstOrDefault(o => o.Monitor.IsPrimary);
            primary?.World.EndCatgirlDrag(_settings);
        }
    }

    public void ShutdownApp()
    {
        _saveDebounceTimer?.Stop();
        _settings.Save();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;

        _renderCts?.Cancel();
        try { _renderThread?.Join(500); } catch { }
        _renderCts?.Dispose();

        _snowplowInput?.Dispose();
        _windowTracker.Dispose();
        _catgirlDragHost?.Dispose();

        _ipcCts?.Cancel();
        _activateEvent?.Dispose();

        lock (_renderLock)
        {
            foreach (var host in _overlays)
            {
                try { host.Dispose(); } catch { }
            }
            _overlays.Clear();
        }

        _gpu.Dispose();

        if (_settingsWindow is not null)
        {
            _settingsWindow.AllowClose = true;
            try { _settingsWindow.Close(); } catch { }
        }

        _trayService?.Dispose();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        Shutdown(0);
    }
}
