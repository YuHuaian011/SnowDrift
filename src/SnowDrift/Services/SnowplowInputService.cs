using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using SnowDrift.Interop;
using SnowDrift.Models;

namespace SnowDrift.Services;

/// <summary>
/// Manages global toggle hotkey registration (Ctrl+Alt+S or Alt+S) and on-demand WH_KEYBOARD_LL
/// interception for A/D/Left/Right/Esc strictly while snowplow driving mode is active.
/// </summary>
public sealed class SnowplowInputService : IDisposable
{
    private const int HotkeyId = 0x5344;
    private const string MessageClassName = "SnowDrift_Snowplow_Input_v1";

    private static readonly Win32Native.WndProcDelegate SharedWndProc = StaticWndProc;
    private static readonly ConcurrentDictionary<IntPtr, SnowplowInputService> Instances = new();
    private static bool _classRegistered;

    private readonly Win32Native.LowLevelKeyboardProc _hookProc;
    private IntPtr _hwnd;
    private IntPtr _hookHandle;
    private SnowplowHotkeyMode _hotkeyMode;

    private volatile bool _drivingActive;
    private volatile bool _leftDown;
    private volatile bool _rightDown;
    private volatile bool _swallowedEscDown;
    private volatile bool _fallbackEscWasDown;
    private long _lastLeftDownTick;
    private long _lastRightDownTick;
    private IntPtr _leftDownFgHwnd;
    private IntPtr _rightDownFgHwnd;
    private bool _hotkeyRegistered;
    private bool _disposed;

    public bool IsDrivingMode => _drivingActive;
    public SnowplowHotkeyMode HotkeyMode => _hotkeyMode;
    public bool IsHotkeyRegistered => _hotkeyRegistered;
    public string HotkeyStatusMessage { get; private set; } = string.Empty;

    public event Action? ToggleSnowplowRequested;
    public event Action? ExitDrivingRequested;

    public SnowplowInputService(SnowplowHotkeyMode initialMode)
    {
        _hookProc = HookCallback;
        _hotkeyMode = initialMode;

        EnsureClassRegistered();
        _hwnd = Win32Native.CreateWindowEx(
            0,
            MessageClassName,
            "SnowDrift Snowplow Hotkey Sink",
            0,
            0,
            0,
            0,
            0,
            Win32Native.HWND_MESSAGE,
            IntPtr.Zero,
            Win32Native.GetModuleHandle(null),
            IntPtr.Zero);

        if (_hwnd != IntPtr.Zero)
        {
            Instances[_hwnd] = this;
        }

        UpdateHotkey(initialMode);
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
            lpszClassName = MessageClassName
        };

        Win32Native.RegisterClassEx(ref wc);
        _classRegistered = true;
    }

    private static IntPtr StaticWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (Instances.TryGetValue(hWnd, out var service) &&
            msg == Win32Native.WM_HOTKEY &&
            wParam.ToInt32() == HotkeyId)
        {
            service.ToggleSnowplowRequested?.Invoke();
            return IntPtr.Zero;
        }

        return Win32Native.DefWindowProc(hWnd, msg, wParam, lParam);
    }

    public static string FormatHotkeyLabel(SnowplowHotkeyMode mode) =>
        mode == SnowplowHotkeyMode.AltS ? "Alt + S" : "Ctrl + Alt + S";

    public void UpdateHotkey(SnowplowHotkeyMode mode)
    {
        if (_disposed)
        {
            return;
        }

        _hotkeyMode = mode;
        if (_hwnd == IntPtr.Zero)
        {
            _hotkeyRegistered = false;
            HotkeyStatusMessage = "热键窗口初始化失败（可从系统托盘召唤）";
            return;
        }

        Win32Native.UnregisterHotKey(_hwnd, HotkeyId);

        uint mods = mode == SnowplowHotkeyMode.AltS
            ? Win32Native.MOD_ALT | Win32Native.MOD_NOREPEAT
            : Win32Native.MOD_CONTROL | Win32Native.MOD_ALT | Win32Native.MOD_NOREPEAT;

        _hotkeyRegistered = Win32Native.RegisterHotKey(_hwnd, HotkeyId, mods, Win32Native.VK_S);
        string label = FormatHotkeyLabel(mode);
        HotkeyStatusMessage = _hotkeyRegistered
            ? $"已启用 ({label})"
            : $"{label} 已被其他软件占用（请换另一组或在托盘召唤）";
    }

    public void SetDrivingActive(bool active)
    {
        if (_disposed)
        {
            return;
        }

        _drivingActive = active;
        if (active)
        {
            _fallbackEscWasDown = Win32Native.IsKeyDown(Win32Native.VK_ESCAPE);
            if (_hookHandle == IntPtr.Zero)
            {
                _hookHandle = Win32Native.SetWindowsHookEx(
                    Win32Native.WH_KEYBOARD_LL,
                    _hookProc,
                    Win32Native.GetModuleHandle(null),
                    0);
            }
        }
        else
        {
            ClearKeyStates();
            UnhookKeyboard();
        }
    }

    public int GetDriveDirection()
    {
        if (_disposed || !_drivingActive)
        {
            return 0;
        }

        // Only reset a hooked key as orphaned if ALL of:
        // 1) no repeat keydown arrived for >1500ms,
        // 2) foreground window changed away from where keydown occurred (e.g., UAC/elevated app),
        // 3) async key state reports the key is not physically down.
        long nowTick = Environment.TickCount64;
        IntPtr fgHwnd = Win32Native.GetForegroundWindow();

        if (_leftDown &&
            nowTick - Volatile.Read(ref _lastLeftDownTick) > 1500 &&
            fgHwnd != _leftDownFgHwnd &&
            !Win32Native.IsKeyDown(Win32Native.VK_A) &&
            !Win32Native.IsKeyDown(Win32Native.VK_LEFT))
        {
            _leftDown = false;
        }

        if (_rightDown &&
            nowTick - Volatile.Read(ref _lastRightDownTick) > 1500 &&
            fgHwnd != _rightDownFgHwnd &&
            !Win32Native.IsKeyDown(Win32Native.VK_D) &&
            !Win32Native.IsKeyDown(Win32Native.VK_RIGHT))
        {
            _rightDown = false;
        }

        // Physical GetAsyncKeyState fallback (for hook failure or elevated/UIPI foreground windows)
        bool hasModifier =
            Win32Native.IsKeyDown(Win32Native.VK_CONTROL) ||
            Win32Native.IsKeyDown(Win32Native.VK_MENU) ||
            Win32Native.IsKeyDown(Win32Native.VK_LWIN) ||
            Win32Native.IsKeyDown(Win32Native.VK_RWIN);

        bool escDown = Win32Native.IsKeyDown(Win32Native.VK_ESCAPE);
        if (escDown && !_fallbackEscWasDown && !hasModifier)
        {
            _fallbackEscWasDown = true;
            ExitDrivingRequested?.Invoke();
            return 0;
        }

        _fallbackEscWasDown = escDown;

        bool physicalLeft = !hasModifier && (Win32Native.IsKeyDown(Win32Native.VK_A) || Win32Native.IsKeyDown(Win32Native.VK_LEFT));
        bool physicalRight = !hasModifier && (Win32Native.IsKeyDown(Win32Native.VK_D) || Win32Native.IsKeyDown(Win32Native.VK_RIGHT));

        bool left = _leftDown || physicalLeft;
        bool right = _rightDown || physicalRight;
        return (right ? 1 : 0) - (left ? 1 : 0);
    }

    internal bool ProcessKeyEvent(int vk, bool isDown, bool isUp, bool hasModifier, IntPtr foregroundHwnd, long nowTick)
    {
        if (!_drivingActive || _disposed)
        {
            return false;
        }

        if (vk is Win32Native.VK_A or Win32Native.VK_LEFT)
        {
            if (isUp)
            {
                if (_leftDown)
                {
                    _leftDown = false;
                    return true;
                }

                return false;
            }

            if (isDown && !hasModifier)
            {
                _leftDown = true;
                Volatile.Write(ref _lastLeftDownTick, nowTick);
                _leftDownFgHwnd = foregroundHwnd;
                return true;
            }

            return false;
        }

        if (vk is Win32Native.VK_D or Win32Native.VK_RIGHT)
        {
            if (isUp)
            {
                if (_rightDown)
                {
                    _rightDown = false;
                    return true;
                }

                return false;
            }

            if (isDown && !hasModifier)
            {
                _rightDown = true;
                Volatile.Write(ref _lastRightDownTick, nowTick);
                _rightDownFgHwnd = foregroundHwnd;
                return true;
            }

            return false;
        }

        if (vk == Win32Native.VK_ESCAPE)
        {
            if (isDown && !hasModifier)
            {
                _swallowedEscDown = true;
                ClearKeyStates();
                ExitDrivingRequested?.Invoke();
                return true;
            }

            if (isUp && _swallowedEscDown)
            {
                _swallowedEscDown = false;
                return true;
            }
        }

        return false;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _drivingActive && !_disposed)
        {
            uint msg = unchecked((uint)wParam.ToInt64());
            bool isDown = msg is Win32Native.WM_KEYDOWN or Win32Native.WM_SYSKEYDOWN;
            bool isUp = msg is Win32Native.WM_KEYUP or Win32Native.WM_SYSKEYUP;

            if (isDown || isUp)
            {
                var info = Marshal.PtrToStructure<Win32Native.KBDLLHOOKSTRUCT>(lParam);
                if ((info.flags & Win32Native.LLKHF_INJECTED) == 0)
                {
                    bool hasModifier =
                        Win32Native.IsKeyDown(Win32Native.VK_CONTROL) ||
                        Win32Native.IsKeyDown(Win32Native.VK_MENU) ||
                        Win32Native.IsKeyDown(Win32Native.VK_LWIN) ||
                        Win32Native.IsKeyDown(Win32Native.VK_RWIN);

                    if (ProcessKeyEvent(
                        (int)info.vkCode,
                        isDown,
                        isUp,
                        hasModifier,
                        Win32Native.GetForegroundWindow(),
                        Environment.TickCount64))
                    {
                        return new IntPtr(1);
                    }
                }
            }
        }

        return Win32Native.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    private void ClearKeyStates()
    {
        _leftDown = false;
        _rightDown = false;
    }

    private void UnhookKeyboard()
    {
        if (_hookHandle != IntPtr.Zero)
        {
            Win32Native.UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _drivingActive = false;
        ClearKeyStates();
        _swallowedEscDown = false;
        UnhookKeyboard();

        if (_hwnd != IntPtr.Zero)
        {
            Win32Native.UnregisterHotKey(_hwnd, HotkeyId);
            Instances.TryRemove(_hwnd, out _);
            Win32Native.DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
    }
}
