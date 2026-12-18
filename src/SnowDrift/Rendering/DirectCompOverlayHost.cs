using System.Runtime.InteropServices;
using SnowDrift.Engine;
using SnowDrift.Interop;
using SnowDrift.Models;
using SnowDrift.Services;
using Vortice.Direct2D1;
using Vortice.DirectComposition;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace SnowDrift.Rendering;

/// <summary>
/// Pure native Win32 WS_EX_NOREDIRECTIONBITMAP overlay window backed by Direct2D + DirectComposition.
/// Zero WPF layered-window overhead, zero GPU->CPU readback, and 100% click-through.
/// </summary>
public sealed class DirectCompOverlayHost : IDisposable
{
    private const string OverlayClassName = "SnowDrift_DirectComp_Overlay_v1";
    private static readonly Win32Native.WndProcDelegate SharedWndProc = OverlayWndProc;
    private static bool _classRegistered;

    private readonly GpuContext _gpu;
    private readonly AppSettings _settings;
    private IDXGISwapChain1? _swapChain;
    private IDCompositionTarget? _dcompTarget;
    private IDCompositionVisual? _dcompVisual;
    private ID2D1DeviceContext? _d2dContext;
    private ID2D1Bitmap1? _backBufferBitmap;
    private Direct2DSpriteAtlas? _sprites;
    private Direct2DSceneRenderer? _renderer;

    private bool _isHiddenForPause;
    private bool _disposed;

    public IntPtr WindowHandle { get; private set; }
    public MonitorDescriptor Monitor { get; }
    public SnowWorld World { get; }

    public DirectCompOverlayHost(MonitorDescriptor monitor, AppSettings settings, GpuContext gpu)
    {
        Monitor = monitor;
        _settings = settings;
        _gpu = gpu;
        World = new SnowWorld(monitor.LogicalWidth, monitor.LogicalHeight, monitor.IsPrimary);

        CreateNativeWindow();
        InitializeGpuResources();
    }

    private static void EnsureWindowClassRegistered()
    {
        if (_classRegistered)
        {
            return;
        }

        var wc = new Win32Native.WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<Win32Native.WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(SharedWndProc),
            hInstance = Win32Native.GetModuleHandle(null),
            lpszClassName = OverlayClassName
        };

        Win32Native.RegisterClassEx(ref wc);
        _classRegistered = true;
    }

    private static IntPtr OverlayWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        return msg switch
        {
            Win32Native.WM_NCHITTEST => new IntPtr(Win32Native.HTTRANSPARENT),
            Win32Native.WM_MOUSEACTIVATE => new IntPtr(Win32Native.MA_NOACTIVATE),
            Win32Native.WM_ERASEBKGND => new IntPtr(1),
            _ => Win32Native.DefWindowProc(hWnd, msg, wParam, lParam)
        };
    }

    private void CreateNativeWindow()
    {
        EnsureWindowClassRegistered();

        // CRITICAL: WS_EX_TRANSPARENT only passes cross-process mouse input through in Win32
        // when paired with WS_EX_LAYERED! Keeping WS_EX_NOREDIRECTIONBITMAP prevents DWM from
        // allocating a legacy GDI surface so DirectComposition stays 100% GPU-accelerated.
        uint exStyle = (uint)(
            Win32Native.WS_EX_NOREDIRECTIONBITMAP |
            Win32Native.WS_EX_LAYERED |
            Win32Native.WS_EX_TRANSPARENT |
            Win32Native.WS_EX_TOPMOST |
            Win32Native.WS_EX_TOOLWINDOW |
            Win32Native.WS_EX_NOACTIVATE);

        var b = Monitor.PhysicalBounds;
        WindowHandle = Win32Native.CreateWindowEx(
            exStyle,
            OverlayClassName,
            "SnowDrift Overlay",
            (uint)Win32Native.WS_POPUP,
            b.Left,
            b.Top,
            b.Width,
            b.Height,
            IntPtr.Zero,
            IntPtr.Zero,
            Win32Native.GetModuleHandle(null),
            IntPtr.Zero);

        if (WindowHandle == IntPtr.Zero)
        {
            throw new InvalidOperationException($"Failed to create native overlay HWND (Win32 error {Marshal.GetLastWin32Error()}).");
        }

        // Initialize layered alpha multiplier to 255 (fully visible) so DWM composites our DirectComposition visual tree.
        Win32Native.SetLayeredWindowAttributes(WindowHandle, 0, 255, Win32Native.LWA_ALPHA);
        Win32Native.ApplyCaptureExclusion(WindowHandle, _settings.ExcludeFromCapture);
        Win32Native.ShowWindow(WindowHandle, Win32Native.SW_SHOWNOACTIVATE);
        AlignToMonitorBounds();
    }

    private void InitializeGpuResources()
    {
        var b = Monitor.PhysicalBounds;
        _swapChain = _gpu.CreateCompositionSwapChain(b.Width, b.Height);
        _d2dContext = _gpu.D2DDevice.CreateDeviceContext(DeviceContextOptions.None);
        _d2dContext.AntialiasMode = AntialiasMode.PerPrimitive;
        _d2dContext.UnitMode = UnitMode.Dips;
        _d2dContext.SetDpi((float)(96.0 * Monitor.DpiScaleX), (float)(96.0 * Monitor.DpiScaleY));

        _backBufferBitmap = _gpu.CreateRenderTargetBitmap(_d2dContext, _swapChain, Monitor.DpiScaleX, Monitor.DpiScaleY);
        _d2dContext.Target = _backBufferBitmap;

        _sprites = new Direct2DSpriteAtlas(_d2dContext, _gpu.D2DFactory);
        _renderer = new Direct2DSceneRenderer(_d2dContext, _gpu.D2DFactory, _gpu.EmoteTextFormat, _sprites, _gpu.HudTextFormat);

        if (_gpu.DCompDevice is not null)
        {
            _gpu.DCompDevice.CreateTargetForHwnd(WindowHandle, topmost: true, out _dcompTarget).CheckError();
            _dcompVisual = _gpu.DCompDevice.CreateVisual();
            _dcompVisual.SetContent(_swapChain);
            _dcompTarget.SetRoot(_dcompVisual);
            _gpu.DCompDevice.Commit();
        }
    }

    public void AlignToMonitorBounds()
    {
        if (WindowHandle == IntPtr.Zero)
        {
            return;
        }

        var b = Monitor.PhysicalBounds;
        Win32Native.SetWindowPos(
            WindowHandle,
            Win32Native.HWND_TOPMOST,
            b.Left,
            b.Top,
            b.Width,
            b.Height,
            Win32Native.SWP_NOACTIVATE | Win32Native.SWP_SHOWWINDOW);
    }

    public void ApplyCaptureExclusion(bool exclude)
    {
        if (WindowHandle != IntPtr.Zero)
        {
            Win32Native.ApplyCaptureExclusion(WindowHandle, exclude);
        }
    }

    public void ReassertTopmost()
    {
        if (WindowHandle == IntPtr.Zero || _isHiddenForPause)
        {
            return;
        }

        Win32Native.SetWindowPos(
            WindowHandle,
            Win32Native.HWND_TOPMOST,
            0,
            0,
            0,
            0,
            Win32Native.SWP_NOMOVE | Win32Native.SWP_NOSIZE | Win32Native.SWP_NOACTIVATE | Win32Native.SWP_NOOWNERZORDER | Win32Native.SWP_ASYNCWINDOWPOS);
    }

    public void UpdatePauseVisibility(bool paused)
    {
        if (paused == _isHiddenForPause || WindowHandle == IntPtr.Zero)
        {
            return;
        }

        _isHiddenForPause = paused;
        if (paused)
        {
            ClearTransparentFrame();
            Win32Native.ShowWindowAsync(WindowHandle, Win32Native.SW_HIDE);
        }
        else
        {
            Win32Native.ShowWindowAsync(WindowHandle, Win32Native.SW_SHOWNOACTIVATE);
            ReassertTopmost();
        }
    }

    public void RenderFrame()
    {
        if (_disposed || _isHiddenForPause || _d2dContext is null || _swapChain is null || _renderer is null)
        {
            return;
        }

        _d2dContext.BeginDraw();
        _d2dContext.Transform = System.Numerics.Matrix3x2.Identity;
        _d2dContext.Clear(new Color4(0, 0, 0, 0));

        _renderer.Render(_d2dContext, World, _settings);

        var hr = _d2dContext.EndDraw();
        if (hr.Success)
        {
            _swapChain.Present(0, PresentFlags.None);
        }
    }

    private void ClearTransparentFrame()
    {
        if (_disposed || _d2dContext is null || _swapChain is null)
        {
            return;
        }

        _d2dContext.BeginDraw();
        _d2dContext.Transform = System.Numerics.Matrix3x2.Identity;
        _d2dContext.Clear(new Color4(0, 0, 0, 0));
        if (_d2dContext.EndDraw().Success)
        {
            _swapChain.Present(0, PresentFlags.None);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _renderer?.Dispose();
        _sprites?.Dispose();
        if (_d2dContext is not null)
        {
            _d2dContext.Target = null;
        }

        _backBufferBitmap?.Dispose();
        _d2dContext?.Dispose();
        _dcompVisual?.Dispose();
        _dcompTarget?.Dispose();
        _swapChain?.Dispose();

        if (WindowHandle != IntPtr.Zero)
        {
            Win32Native.DestroyWindow(WindowHandle);
            WindowHandle = IntPtr.Zero;
        }
    }
}
