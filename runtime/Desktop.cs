// Desktop mode ("Fullscreen" button).
//
// The 1996 game showed a borderless full-screen window, read the screen back through it (relying on
// Windows 3.1 leaving the old desktop pixels there) and drew the pets over that frozen picture. On
// modern Windows that is a frozen, click-blocking image.
//
// Here the full-screen windows are layered windows whose picture the runtime supplies itself:
//  * the game's "screen grab" is replaced by a palette slot the game never draws with (KeyIndex);
//  * whenever the game copies its 256-colour frame to one of these windows, the runtime converts the
//    pixels itself into a 32-bit picture where that slot is fully transparent, and hands it to Windows
//    with UpdateLayeredWindow. No colour matching is involved anywhere.
// Transparent pixels let clicks through to the desktop and apps underneath; pets and the console catch them.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Recomp;

public static unsafe class Desktop
{
    // Palette slot 254 is the Windows system cyan (00FFFF): the game never draws with it and no other
    // palette colour is near it, so the game's own colour conversion maps pure cyan to exactly this slot.
    public const int KeyIndex = 254;
    public static uint SlotRgb = 0x00FFFF;              // the game's colour for the slot (R << 16 | G << 8 | B)
    public static bool Enabled = Environment.GetEnvironmentVariable("RECOMP_OLDFULLSCREEN") != "1";
    public static readonly HashSet<IntPtr> Windows = new();
    public static readonly Dictionary<IntPtr, IntPtr> WindowDcs = new();     // DC from GetDC -> window
    public static readonly HashSet<uint> KeyBitmaps = new();                 // "screen grab" bitmaps (low 32 bits of the handle:
                                                                             // GDI handles come back sign-extended or not)
    public static uint Low(IntPtr h) => (uint)(long)h;
    // GetObject reports the height of a top-down DIB section as positive, so the orientation is noted at creation
    public static readonly HashSet<uint> TopDownBitmaps = new();

    [DllImport("gdi32.dll")] static extern IntPtr GetCurrentObject(IntPtr dc, uint type);
    [DllImport("gdi32.dll")] static extern uint GetDIBColorTable(IntPtr dc, uint start, uint n, uint* colors);
    [DllImport("user32.dll")] static extern bool SystemParametersInfoA(uint action, uint p, out RECT r, uint f);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindowIndirect(IntPtr h, ref ULWInfo info);

    [StructLayout(LayoutKind.Sequential)]
    struct ULWInfo { public uint cbSize; public IntPtr hdcDst; public POINT* pptDst; public SIZE* psize; public IntPtr hdcSrc; public POINT* pptSrc; public uint crKey; public uint* pblend; public uint dwFlags; public RECT* prcDirty; }

    /// <summary>The usable part of the game's screen (without the taskbar): the monitor named in ODDBALLZ_MONITOR
    /// (e.g. \\.\DISPLAY2, chosen in the launcher), or the primary screen.</summary>
    public static RECT WorkArea
    {
        get
        {
            if (ChosenMonitor() is RECT m) return m;
            if (SystemParametersInfoA(0x30 /* SPI_GETWORKAREA */, 0, out RECT r, 0) && r.r > r.l && r.b > r.t) return r;
            return new RECT { l = 0, t = 0, r = W.GetSystemMetrics(0), b = W.GetSystemMetrics(1) };
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    struct MonitorInfoEx { public uint cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice; }
    delegate bool MonitorEnumProc(IntPtr mon, IntPtr dc, IntPtr rect, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnumProc f, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Ansi)] static extern bool GetMonitorInfoA(IntPtr mon, ref MonitorInfoEx info);
    static readonly string monitorName = Environment.GetEnvironmentVariable("ODDBALLZ_MONITOR");

    /// <summary>The work area of the chosen monitor, looked up each time (monitors can be rearranged while playing).</summary>
    static RECT? ChosenMonitor()
    {
        if (string.IsNullOrEmpty(monitorName)) return null;
        RECT? found = null;
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (mon, _, _, _) =>
        {
            var mi = new MonitorInfoEx { cbSize = (uint)Marshal.SizeOf<MonitorInfoEx>() };
            if (GetMonitorInfoA(mon, ref mi) && string.Equals(mi.szDevice, monitorName, StringComparison.OrdinalIgnoreCase)) { found = mi.rcWork; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>Keeps the windowed playpen on the chosen monitor: a position that would put most of it elsewhere
    /// (e.g. the one saved while playing on another monitor) is moved to the middle of the chosen one.</summary>
    public static void KeepOnMonitor(ref int x, ref int y, int w, int h)
    {
        if (ChosenMonitor() is not RECT m || x == -32768 || y == -32768) return;
        int cx = x + w / 2, cy = y + h / 2;
        if (cx >= m.l && cx < m.r && cy >= m.t && cy < m.b) return;
        x = m.l + Math.Max(0, (m.r - m.l - w) / 2); y = m.t + Math.Max(0, (m.b - m.t - h) / 2);
    }

    /// <summary>Extended style for a new top-level window: full-screen popups become layered, topmost tool windows.</summary>
    public static uint ExStyleFor(uint style, IntPtr parent)
    {
        if (!Enabled || parent != IntPtr.Zero || (style & 0x80000000) == 0 || (style & 0x40000000) != 0) return 0;
        return 0x80000 /* LAYERED */ | 0x80 /* TOOLWINDOW */ | 0x8 /* TOPMOST */;
    }
    public static void Created(IntPtr h, uint exStyle)
    {
        if ((exStyle & 0x80000) == 0 || h == IntPtr.Zero) return;
        Windows.Add(h);
        Host.Log($"  desktop-mode window {H.To16(h):X4} is a layered window drawn by the runtime");
    }
    public static bool IsDesktopDc(IntPtr dc) => Enabled && WindowDcs.TryGetValue(dc, out var h) && Windows.Contains(h);

    /// <summary>The game is reading the screen back through one of the desktop windows: give it the transparent slot instead.</summary>
    public static void FillKey(IntPtr dc, int x, int y, int w, int h)
    {
        if (w < 0) { x += w; w = -w; }
        if (h < 0) { y += h; h = -h; }
        IntPtr bmp = GetCurrentObject(dc, 7 /* OBJ_BITMAP */);
        var bi = ReadDib(bmp);
        if (bi.bits != null && bi.bpp == 8)
        {
            int x0 = Math.Max(0, x), x1 = Math.Min(bi.w, x + w), y0 = Math.Max(0, y), y1 = Math.Min(bi.h, y + h);
            for (int row = y0; row < y1; row++)
                if (x1 > x0) new Span<byte>(bi.bits + (long)(bi.topDown ? row : bi.h - 1 - row) * bi.stride + x0, x1 - x0).Fill(KeyIndex);
            Host.Log($"  desktop mode: screen grab replaced by the transparent slot ({x1 - x0}x{y1 - y0})");
            return;
        }
        // a full-colour bitmap: the game converts it to its palette later through GetDIBits, which is caught there
        if (bmp != IntPtr.Zero) KeyBitmaps.Add(Low(bmp));
        Host.Log($"  desktop mode: screen grab into a {bi.bpp}-bit bitmap; its 256-colour conversion will give the transparent slot");
    }

    struct Dib { public byte* bits; public int w, h, stride, bpp; public bool topDown; }
    static Dib ReadDib(IntPtr bmp)
    {
        var r = new Dib();
        if (bmp == IntPtr.Zero) return r;
        byte* ds = stackalloc byte[128];
        int got = W.GetObjectA(bmp, 128, ds);           // DIBSECTION on x64: BITMAP (32 bytes) then BITMAPINFOHEADER
        if (got < 32) return r;
        r.w = *(int*)(ds + 4); r.h = *(int*)(ds + 8); r.stride = *(int*)(ds + 12); r.bpp = *(ushort*)(ds + 18);
        r.bits = (byte*)*(IntPtr*)(ds + 24);
        r.topDown = TopDownBitmaps.Contains(Low(bmp)) || (got >= 44 && *(int*)(ds + 40) < 0);
        return r;
    }

    // ---- the runtime's own picture of each desktop window ----
    sealed class Surface { public IntPtr Dc, Bmp; public uint* Px; public int W, H; public bool Shown; }
    static readonly Dictionary<IntPtr, Surface> surfaces = new();

    static Surface SurfaceFor(IntPtr hwnd)
    {
        W.GetWindowRect(hwnd, out RECT wr);
        int w = Math.Max(1, wr.r - wr.l), h = Math.Max(1, wr.b - wr.t);
        if (surfaces.TryGetValue(hwnd, out var s) && s.W == w && s.H == h) return s;
        if (s != null) { W.DeleteDC(s.Dc); W.DeleteObject(s.Bmp); }
        byte* bmi = stackalloc byte[44];
        new Span<byte>(bmi, 44).Clear();
        *(int*)bmi = 40; *(int*)(bmi + 4) = w; *(int*)(bmi + 8) = -h; *(ushort*)(bmi + 12) = 1; *(ushort*)(bmi + 14) = 32;
        s = new Surface { W = w, H = h, Dc = W.CreateCompatibleDC(IntPtr.Zero) };
        s.Bmp = W.CreateDIBSection(IntPtr.Zero, bmi, 0, out IntPtr bits, IntPtr.Zero, 0);
        s.Px = (uint*)bits;
        W.SelectObject(s.Dc, s.Bmp);
        surfaces[hwnd] = s;
        return s;
    }

    /// <summary>The runtime's pictures of the desktop-mode windows that are showing: where each is on screen and its
    /// 32-bit pixels (alpha 0 = see-through). Used by World to find the pets.</summary>
    public static System.Collections.Generic.List<(RECT at, IntPtr px, int w, int h)> Pictures()
    {
        var list = new System.Collections.Generic.List<(RECT, IntPtr, int, int)>();
        foreach (var kv in surfaces)
            if (kv.Value.Shown && W.IsWindowVisible(kv.Key) && W.GetWindowRect(kv.Key, out RECT r))
                list.Add((r, (IntPtr)kv.Value.Px, kv.Value.W, kv.Value.H));
        return list;
    }

    /// <summary>A copy from a 256-colour bitmap to a desktop window: converts it into the window's picture,
    /// with the transparent slot fully see-through, and shows the changed area. Returns false if the source
    /// is not a 256-colour bitmap (the caller then does the ordinary copy).</summary>
    const int LogoW = 160, LogoH = 110;        // the logo is 146x99 at the corner
    public static bool Blit(IntPtr dstDc, int x, int y, int w, int h, IntPtr srcDc, int xs, int ys, int ws, int hs)
    {
        if (!WindowDcs.TryGetValue(dstDc, out IntPtr hwnd)) return false;
        var src = ReadDib(GetCurrentObject(srcDc, 7));
        if (src.bits == null || src.bpp != 8) { Host.Log($"  desktop mode: copy from a {src.bpp}-bit source not shown"); return false; }
        uint* table = stackalloc uint[256];
        uint n = GetDIBColorTable(srcDc, 0, 256, table);
        for (uint i = n; i < 256; i++) table[i] = 0;
        var s = SurfaceFor(hwnd);
        // the game stamps its www.oddballz.com logo into the top-right corner of the full-screen background;
        // on the desktop that background is otherwise all see-through, and the logo would only sit over other
        // programs' close buttons, so clear that corner of the background whenever it is copied
        if (Options.HideLogo && src.w == s.W && src.h == s.H)
            for (int yy = 0; yy < Math.Min(LogoH, src.h); yy++)
            {
                byte* row = src.bits + (long)(src.topDown ? yy : src.h - 1 - yy) * src.stride;
                for (int xx = Math.Max(0, src.w - LogoW); xx < src.w; xx++) row[xx] = (byte)KeyIndex;
            }
        if (Host.Trace && w * h > 20000)
        {
            var hist = new int[256]; long cnt = 0;
            for (int yy = 0; yy < src.h; yy += 4) for (int xx = 0; xx < src.w; xx += 4) { hist[src.bits[(long)yy * src.stride + xx]]++; cnt++; }
            var top = System.Linq.Enumerable.Take(System.Linq.Enumerable.OrderByDescending(System.Linq.Enumerable.Range(0, 256), i => hist[i]), 5);
            Host.Log($"  desktop blit {w}x{h} at {x},{y} from {xs},{ys} ({ws}x{hs}); source {src.w}x{src.h} stride {src.stride} topdown {src.topDown} bits {(long)src.bits:X}; colours {string.Join(" ", System.Linq.Enumerable.Select(top, i => $"{i}:{hist[i] * 100 / Math.Max(1, cnt)}%"))}; surface {s.W}x{s.H}");
        }
        // mirrored copies come as negative sizes
        bool flipX = (w < 0) != (ws < 0), flipY = (h < 0) != (hs < 0);
        if (w < 0) { x += w; w = -w; }
        if (h < 0) { y += h; h = -h; }
        if (ws < 0) { xs += ws; ws = -ws; }
        if (hs < 0) { ys += hs; hs = -hs; }
        if (w == 0 || h == 0 || ws == 0 || hs == 0) return true;
        int x0 = Math.Max(0, x), x1 = Math.Min(s.W, x + w), y0 = Math.Max(0, y), y1 = Math.Min(s.H, y + h);
        for (int dy = y0; dy < y1; dy++)
        {
            int ry = (int)((long)(dy - y) * hs / h); if (flipY) ry = hs - 1 - ry;
            int sy = ys + ry; if (sy < 0 || sy >= src.h) continue;
            byte* srow = src.bits + (long)(src.topDown ? sy : src.h - 1 - sy) * src.stride;
            uint* drow = s.Px + (long)dy * s.W;
            for (int dx = x0; dx < x1; dx++)
            {
                int rx = (int)((long)(dx - x) * ws / w); if (flipX) rx = ws - 1 - rx;
                int sx = xs + rx; if (sx < 0 || sx >= src.w) continue;
                byte idx = srow[sx];
                drow[dx] = idx == KeyIndex ? 0u : 0xFF000000u | (table[idx] & 0xFFFFFF);
            }
        }
        if (x1 > x0 && y1 > y0) Present(hwnd, s, new RECT { l = x0, t = y0, r = x1, b = y1 });
        return true;
    }

    static void Present(IntPtr hwnd, Surface s, RECT dirty)
    {
        W.GetWindowRect(hwnd, out RECT wr);
        var pos = new POINT { x = wr.l, y = wr.t }; var size = new SIZE { cx = s.W, cy = s.H }; var zero = new POINT();
        uint blend = 0x01FF0000;        // AC_SRC_OVER, flags 0, constant alpha 255, AC_SRC_ALPHA
        var info = new ULWInfo { cbSize = (uint)sizeof(ULWInfo), hdcSrc = s.Dc, pptDst = &pos, psize = &size, pptSrc = &zero, pblend = &blend, dwFlags = 2 /* ULW_ALPHA */, prcDirty = s.Shown ? &dirty : null };
        W.GdiFlush();
        bool ok = UpdateLayeredWindowIndirect(hwnd, ref info);
        if (!ok && s.Shown) { info.prcDirty = null; ok = UpdateLayeredWindowIndirect(hwnd, ref info); }
        if (ok) s.Shown = true;
        else Host.Log($"  desktop mode: UpdateLayeredWindow failed ({Marshal.GetLastWin32Error()})");
    }

    /// <summary>Shifts a full-screen rectangle so it starts at the work area's corner.</summary>
    public static void Place(IntPtr h, ref int x, ref int y)
    {
        if (!Enabled || !Windows.Contains(h)) return;
        var wa = WorkArea; x += wa.l; y += wa.t;
    }
}
