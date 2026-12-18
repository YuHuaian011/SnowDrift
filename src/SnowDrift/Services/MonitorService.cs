using System.Runtime.InteropServices;
using SnowDrift.Interop;
using SnowDrift.Models;

namespace SnowDrift.Services;

public sealed record MonitorDescriptor(
    IntPtr Handle,
    string DeviceName,
    bool IsPrimary,
    Win32Native.RECT PhysicalBounds,
    Win32Native.RECT PhysicalWorkArea,
    double DpiScaleX,
    double DpiScaleY)
{
    public double LogicalWidth => PhysicalBounds.Width / DpiScaleX;
    public double LogicalHeight => PhysicalBounds.Height / DpiScaleY;

    public double PhysicalToLocalDipX(double physicalX) =>
        (physicalX - PhysicalBounds.Left) / DpiScaleX;

    public double PhysicalToLocalDipY(double physicalY) =>
        (physicalY - PhysicalBounds.Top) / DpiScaleY;

    public bool ContainsPhysicalPoint(int x, int y) =>
        x >= PhysicalBounds.Left && x < PhysicalBounds.Right &&
        y >= PhysicalBounds.Top && y < PhysicalBounds.Bottom;
}

public static class MonitorService
{
    public static List<MonitorDescriptor> GetMonitors(MonitorMode mode)
    {
        var list = new List<MonitorDescriptor>();

        Win32Native.EnumDisplayMonitors(
            IntPtr.Zero,
            IntPtr.Zero,
            (IntPtr hMonitor, IntPtr _, ref Win32Native.RECT _, IntPtr _) =>
            {
                var info = new Win32Native.MONITORINFOEX
                {
                    cbSize = Marshal.SizeOf<Win32Native.MONITORINFOEX>()
                };

                if (!Win32Native.GetMonitorInfo(hMonitor, ref info))
                {
                    return true;
                }

                bool isPrimary = (info.dwFlags & Win32Native.MONITORINFOF_PRIMARY) != 0;
                double scaleX = 1.0;
                double scaleY = 1.0;

                try
                {
                    if (Win32Native.GetDpiForMonitor(hMonitor, Win32Native.MDT_EFFECTIVE_DPI, out uint dpiX, out uint dpiY) == 0)
                    {
                        if (dpiX >= 96) scaleX = dpiX / 96.0;
                        if (dpiY >= 96) scaleY = dpiY / 96.0;
                    }
                }
                catch
                {
                    scaleX = 1.0;
                    scaleY = 1.0;
                }

                list.Add(new MonitorDescriptor(
                    hMonitor,
                    info.szDevice,
                    isPrimary,
                    info.rcMonitor,
                    info.rcWork,
                    scaleX,
                    scaleY));

                return true;
            },
            IntPtr.Zero);

        if (mode == MonitorMode.PrimaryOnly)
        {
            var primary = list.Where(m => m.IsPrimary).ToList();
            if (primary.Count > 0)
            {
                return primary;
            }

            if (list.Count > 0)
            {
                return [list[0]];
            }
        }

        // Order primary monitor first, then left-to-right for deterministic indexing.
        list.Sort((a, b) =>
        {
            int p = b.IsPrimary.CompareTo(a.IsPrimary);
            if (p != 0) return p;
            int x = a.PhysicalBounds.Left.CompareTo(b.PhysicalBounds.Left);
            return x != 0 ? x : a.PhysicalBounds.Top.CompareTo(b.PhysicalBounds.Top);
        });

        return list;
    }
}
