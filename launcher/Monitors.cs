// The monitors the game can be played on, and the launcher's remembered choice (Data\launcher.ini).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace OddLauncher;

public sealed record Monitor(string Device, int X, int Y, int Width, int Height, bool Primary)
{
    public string Label { get; init; } = Device;
    public override string ToString() => Label;
}

public static class Monitors
{
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int l, t, r, b; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MonitorInfoEx { public uint cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice; }
    delegate bool EnumProc(IntPtr mon, IntPtr dc, IntPtr rect, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, EnumProc f, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr mon, ref MonitorInfoEx info);

    /// <summary>All monitors, main screen first, then left to right.</summary>
    public static List<Monitor> List()
    {
        var list = new List<Monitor>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (mon, _, _, _) =>
        {
            var mi = new MonitorInfoEx { cbSize = (uint)Marshal.SizeOf<MonitorInfoEx>() };
            if (GetMonitorInfoW(mon, ref mi))
                list.Add(new Monitor(mi.szDevice, mi.rcMonitor.l, mi.rcMonitor.t, mi.rcMonitor.r - mi.rcMonitor.l, mi.rcMonitor.b - mi.rcMonitor.t, (mi.dwFlags & 1) != 0));
            return true;
        }, IntPtr.Zero);
        list = list.OrderByDescending(m => m.Primary).ThenBy(m => m.X).ThenBy(m => m.Y).ToList();
        var main = list.FirstOrDefault(m => m.Primary) ?? list.FirstOrDefault();
        return list.Select((m, i) =>
        {
            if (m == main) return m with { Label = $"Main screen  ({m.Width} × {m.Height})" };
            int dx = (m.X + m.Width / 2) - (main.X + main.Width / 2), dy = (m.Y + m.Height / 2) - (main.Y + main.Height / 2);
            string side = Math.Abs(dx) >= Math.Abs(dy) ? (dx > 0 ? "right of" : "left of") : (dy > 0 ? "below" : "above");
            return m with { Label = $"Screen {i + 1}, {side} the main one  ({m.Width} × {m.Height})" };
        }).ToList();
    }

    public static string Saved
    {
        get => Settings.Get("Monitor");
        set => Settings.Set("Monitor", value);
    }
}
