using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using SnowDrift.Interop;

namespace SnowDrift.Rendering;

/// <summary>
/// Tiny, non-activating, invisible (LWA_ALPHA=1) Win32 grab window tightly fitted to Gemini Catgirl's silhouette.
/// Allows dragging her anywhere with the left mouse button without blocking desktop clicks elsewhere or stealing focus.
/// </summary>
public sealed class CompanionDragHost : IDisposable
{
    private const string DragClassName = "SnowDrift_Companion_DragHost_v1";
    private static readonly Win32Native.WndProcDelegate SharedWndProc = StaticWndProc;
    private static readonly ConcurrentDictionary<IntPtr, CompanionDragHost> Instances = new();
    private static bool _classRegistered;

    private static readonly IntPtr HandCursor = Win32Native.LoadCursor(IntPtr.Zero, new IntPtr(Win32Native.IDC_HAND));
    private static readonly IntPtr GrabCursor = Win32Native.LoadCursor(IntPtr.Zero, new IntPtr(Win32Native.IDC_SIZEALL));

    private readonly int _ownerThreadId;
    private volatile bool _isDragging;
    private volatile bool _isVisible;
    private bool _disposed;

    private int _lastX = int.MinValue;
    private int _lastY = int.MinValue;
    private int _lastW;
    private int _lastH;

    public IntPtr WindowHandle { get; private set; }
    public bool IsDragging => _isDragging;

    public event Action<int, int>? DragStarted;
    public event Action<int, int>? DragMoved;
    public event Action? DragEnded;

    public CompanionDragHost()
    {
        _ownerThreadId = Environment.CurrentManagedThreadId;
        EnsureClassRegistered();

        uint exStyle = (uint)(
            Win32Native.WS_EX_LAYERED |
            Win32Native.WS_EX_TOPMOST |
            Win32Native.WS_EX_TOOLWINDOW |
            Win32Native.WS_EX_NOACTIVATE);

        WindowHandle = Win32Native.CreateWindowEx(
            exStyle,
            DragClassName,
            "SnowDrift Catgirl Grab",
            (uint)Win32Native.WS_POPUP,
            -200,
            -200,
            56,
            68,
            IntPtr.Zero,
            IntPtr.Zero,
            Win32Native.GetModuleHandle(null),
            IntPtr.Zero);

        if (WindowHandle == IntPtr.Zero)
        {
            throw new InvalidOperationException($"Failed to create CompanionDragHost HWND (Win32 error {Marshal.GetLastWin32Error()}).");
        }

        Instances[WindowHandle] = this;
        Win32Native.SetLayeredWindowAttributes(WindowHandle, 0, 1, Win32Native.LWA_ALPHA);
        Win32Native.ApplyCaptureExclusion(WindowHandle, exclude: true);
        _isVisible = false;
    }

    private static void EnsureClassRegistered()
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
            hbrBackground = Win32Native.GetStockObject(Win32Native.WHITE_BRUSH),
            lpszClassName = DragClassName
        };

        Win32Native.RegisterClassEx(ref wc);
        _classRegistered = true;
    }

    private static IntPtr StaticWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (Instances.TryGetValue(hWnd, out var host))
        {
            return host.HandleMessage(hWnd, msg, wParam, lParam);
        }

        return Win32Native.DefWindowProc(hWnd, msg, wParam, lParam);
    }

    private IntPtr HandleMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case Win32Native.WM_MOUSEACTIVATE:
                return new IntPtr(Win32Native.MA_NOACTIVATE);

            case Win32Native.WM_SETCURSOR:
                Win32Native.SetCursor(_isDragging ? GrabCursor : HandCursor);
                return new IntPtr(1);

            case Win32Native.WM_LBUTTONDOWN:
                _isDragging = true;
                Win32Native.SetCapture(hWnd);
                if (Win32Native.GetCursorPos(out var downPt))
                {
                    DragStarted?.Invoke(downPt.X, downPt.Y);
                }
                return IntPtr.Zero;

            case Win32Native.WM_MOUSEMOVE:
                if (_isDragging && Win32Native.GetCursorPos(out var movePt))
                {
                    DragMoved?.Invoke(movePt.X, movePt.Y);
                }
                return IntPtr.Zero;

            case Win32Native.WM_LBUTTONUP:
                FinishDrag(releaseCapture: true);
                return IntPtr.Zero;

            case Win32Native.WM_CAPTURECHANGED:
            case Win32Native.WM_CANCELMODE:
                FinishDrag(releaseCapture: false);
                return IntPtr.Zero;

            default:
                return Win32Native.DefWindowProc(hWnd, msg, wParam, lParam);
        }
    }

    private void FinishDrag(bool releaseCapture)
    {
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        if (releaseCapture)
        {
            try { Win32Native.ReleaseCapture(); } catch { }
        }

        DragEnded?.Invoke();
    }

    public void ForceEndDrag()
    {
        FinishDrag(releaseCapture: true);
    }

    public void SyncBounds(int pxLeft, int pxTop, int pxWidth, int pxHeight, bool visible)
    {
        if (_disposed || WindowHandle == IntPtr.Zero)
        {
            return;
        }

        if (!visible && !_isDragging)
        {
            if (_isVisible)
            {
                _isVisible = false;
                if (Environment.CurrentManagedThreadId == _ownerThreadId)
                {
                    Win32Native.ShowWindow(WindowHandle, Win32Native.SW_HIDE);
                }
                else
                {
                    Win32Native.ShowWindowAsync(WindowHandle, Win32Native.SW_HIDE);
                }
            }
            return;
        }

        // While dragging, keep window visible without fighting mouse capture
        if (_isDragging)
        {
            return;
        }

        int w = Math.Clamp(pxWidth, 40, 140);
        int h = Math.Clamp(pxHeight, 44, 150);

        bool moved = Math.Abs(pxLeft - _lastX) >= 2 || Math.Abs(pxTop - _lastY) >= 2 ||
                     Math.Abs(w - _lastW) >= 2 || Math.Abs(h - _lastH) >= 2;

        if (!_isVisible || moved)
        {
            _lastX = pxLeft;
            _lastY = pxTop;
            _lastW = w;
            _lastH = h;
            _isVisible = true;

            uint flags = Win32Native.SWP_NOACTIVATE | Win32Native.SWP_SHOWWINDOW | Win32Native.SWP_NOOWNERZORDER;
            if (Environment.CurrentManagedThreadId != _ownerThreadId)
            {
                flags |= Win32Native.SWP_ASYNCWINDOWPOS;
            }

            Win32Native.SetWindowPos(
                WindowHandle,
                Win32Native.HWND_TOPMOST,
                pxLeft,
                pxTop,
                w,
                h,
                flags);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        FinishDrag(releaseCapture: true);

        if (WindowHandle != IntPtr.Zero)
        {
            Instances.TryRemove(WindowHandle, out _);
            Win32Native.DestroyWindow(WindowHandle);
            WindowHandle = IntPtr.Zero;
        }
    }
}
