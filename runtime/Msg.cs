// Window procedures and message translation between real (32/64-bit) Windows and the 16-bit game.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using static Recomp.Cpu;

namespace Recomp;

public static unsafe class Msg
{
    public const uint NativeSel = 0x7F;     // far pointers NativeSel:n stand for real window procedures
    public static readonly Dictionary<string, uint> ClassProcs = new(StringComparer.OrdinalIgnoreCase);
    public static readonly Dictionary<IntPtr, uint> WndProcs = new();
    public static readonly Dictionary<(IntPtr, uint), uint> TimerProcs = new();
    public static readonly List<IntPtr> NativeProcs = new() { IntPtr.Zero };
    static readonly WndProcD hostProc = HostWndProc;
    public static readonly IntPtr HostProcPtr = Marshal.GetFunctionPointerForDelegate(hostProc);

    // the real message currently being handled by 16-bit code (so DefWindowProc gets the original)
    struct Ctx { public IntPtr h; public uint m; public IntPtr w, l; public uint m16; }
    static readonly Stack<Ctx> ctx = new();
    public static MSG Last;     // last message handed to the game by GetMessage/PeekMessage

    static readonly HashSet<uint> known = new()
    {
        0x01, 0x02, 0x03, 0x05, 0x06, 0x07, 0x08, 0x0A, 0x0B, 0x0C, 0x0F, 0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x18, 0x1A,
        0x1C, 0x1D, 0x1E, 0x1F, 0x20, 0x21, 0x22, 0x24, 0x30, 0x31, 0x46, 0x47, 0x81, 0x82, 0x84, 0x85, 0x86, 0x87,
        0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6, 0xA7, 0xA8, 0xA9, 0x100, 0x101, 0x102, 0x103, 0x104, 0x105, 0x106, 0x107,
        0x110, 0x111, 0x112, 0x113, 0x114, 0x115, 0x116, 0x117, 0x11F, 0x120, 0x121,
        0x132, 0x133, 0x134, 0x135, 0x136, 0x137, 0x138,
        0x200, 0x201, 0x202, 0x203, 0x204, 0x205, 0x206, 0x207, 0x208, 0x209, 0x210, 0x30F, 0x310, 0x311,
    };

    public static string ClassName(IntPtr h)
    {
        byte* b = stackalloc byte[128]; int n = W.GetClassNameA(h, b, 128);
        return Encoding.Latin1.GetString(b, n);
    }
    public static uint ProcOf(IntPtr h)
    {
        if (WndProcs.TryGetValue(h, out uint p)) return p;
        if (ClassProcs.TryGetValue(ClassName(h), out p)) { WndProcs[h] = p; return p; }
        return 0;
    }

    /// <summary>32 -> 16. Returns false when the message should not be shown to 16-bit code.</summary>
    public static bool To16(IntPtr h, uint m, IntPtr w, IntPtr l, out uint m16, out uint w16, out uint l16)
    {
        m16 = m; w16 = (uint)(long)w & 0xFFFF; l16 = (uint)(long)l;
        if (m < 0x400 && !known.Contains(m)) return false;
        uint wl = (uint)(long)w;
        switch (m)
        {
            case 0x111: w16 = wl & 0xFFFF; l16 = H.To16(l) | ((wl >> 16) << 16); break;                 // WM_COMMAND
            case 0x006: w16 = wl & 0xFFFF; l16 = ((wl >> 16) != 0 ? 1u : 0u) | (H.To16(l) << 16); break; // WM_ACTIVATE
            case 0x114: case 0x115: w16 = wl & 0xFFFF; l16 = (wl >> 16) | (H.To16(l) << 16); break;     // WM_xSCROLL
            case 0x132: case 0x133: case 0x134: case 0x135: case 0x136: case 0x137: case 0x138:
                m16 = 0x19; w16 = H.To16(w); l16 = H.To16(l) | ((m - 0x132) << 16); break;              // WM_CTLCOLOR
            case 0x007: case 0x008: case 0x020: case 0x021: case 0x110: case 0x311: case 0x014: case 0x116: case 0x030:
                w16 = H.To16(w); break;                                                                 // wParam is a handle
            case 0x11F: w16 = wl & 0xFFFF; l16 = (wl >> 16) | (H.To16(l) << 16); break;                 // WM_MENUSELECT
            case 0x00C: case 0x0D: case 0x083: return false;
        }
        return true;
    }

    /// <summary>16 -> 32 for messages the game sends or passes to DefWindowProc.</summary>
    public static void To32(uint m16, uint w16, uint l16, out uint m, out IntPtr w, out IntPtr l)
    {
        m = m16; w = (IntPtr)w16; l = (IntPtr)(int)l16;
        switch (m16)
        {
            case 0x111: w = (IntPtr)(w16 | ((l16 >> 16) << 16)); l = H.From(l16 & 0xFFFF); break;
            case 0x006: w = (IntPtr)(w16 | ((l16 & 0xFFFF) << 16)); l = H.From(l16 >> 16); break;
            case 0x114: case 0x115: w = (IntPtr)(w16 | ((l16 & 0xFFFF) << 16)); l = H.From(l16 >> 16); break;
            case 0x019: m = 0x132 + (l16 >> 16); w = H.From(w16); l = H.From(l16 & 0xFFFF); break;
            case 0x007: case 0x008: case 0x020: case 0x021: case 0x311: case 0x014: case 0x030: case 0x116:
                w = H.From(w16); break;
            case 0x00C: l = l16 == 0 ? IntPtr.Zero : (IntPtr)Imp.Ptr(l16); break;                       // WM_SETTEXT
            case 0x00D: l = l16 == 0 ? IntPtr.Zero : (IntPtr)Imp.Ptr(l16); break;                       // WM_GETTEXT
        }
    }

    static IntPtr HostWndProc(IntPtr h, uint m, IntPtr w, IntPtr l)
    {
        if (Host.Pending != null) return W.DefWindowProcA(h, m, w, l);
        try
        {
            uint proc = ProcOf(h);
            if (proc == 0) return W.DefWindowProcA(h, m, w, l);
            if (m == 0x113 && TimerProcs.TryGetValue((h, (uint)(long)w), out uint tp) && tp != 0)
            {
                Call.Far(tp, (H.To16(h), false), (0x113, false), ((uint)(long)w, false), ((uint)Environment.TickCount, true));
                return IntPtr.Zero;
            }
            if (!To16(h, m, w, l, out uint m16, out uint w16, out uint l16)) return Finish(h, m, W.DefWindowProcA(h, m, w, l));
            uint mark = Call.ScratchMark();
            uint h16 = H.To16(h);
            // messages whose lParam points at a structure
            if (m == 0x01 || m == 0x81)
            {
                var cs = (CREATESTRUCT*)l; uint f = Call.Scratch(34); byte* p = Imp.Ptr(f);
                *(uint*)p = (uint)(long)cs->lpCreateParams; *(ushort*)(p + 4) = (ushort)Prog.DataSel;
                *(ushort*)(p + 6) = (ushort)H.To16(cs->hMenu); *(ushort*)(p + 8) = (ushort)H.To16(cs->hwndParent);
                *(short*)(p + 10) = (short)cs->cy; *(short*)(p + 12) = (short)cs->cx; *(short*)(p + 14) = (short)cs->y; *(short*)(p + 16) = (short)cs->x;
                *(int*)(p + 18) = cs->style;
                *(uint*)(p + 22) = ((long)cs->lpszName >> 16) == 0 ? 0 : Call.ScratchStr(Marshal.PtrToStringAnsi(cs->lpszName));
                *(uint*)(p + 26) = ((long)cs->lpszClass >> 16) == 0 ? 0 : Call.ScratchStr(Marshal.PtrToStringAnsi(cs->lpszClass));
                *(uint*)(p + 30) = cs->dwExStyle;
                l16 = f;
            }
            else if (m == 0x24)
            {
                var mm = (int*)l; uint f = Call.Scratch(20); short* p = (short*)Imp.Ptr(f);
                for (int i = 0; i < 10; i++) p[i] = (short)Math.Clamp(mm[i], -32768, 32767);
                l16 = f;
            }
            else if (m == 0x46 || m == 0x47)
            {
                var wp = (WINDOWPOS*)l; uint f = Call.Scratch(14); short* p = (short*)Imp.Ptr(f);
                p[0] = (short)H.To16(wp->hwnd); p[1] = (short)H.To16(wp->hwndInsertAfter);
                p[2] = (short)wp->x; p[3] = (short)wp->y; p[4] = (short)wp->cx; p[5] = (short)wp->cy; p[6] = (short)wp->flags;
                l16 = f;
            }
            ctx.Push(new Ctx { h = h, m = m, w = w, l = l, m16 = m16 });
            uint r;
            try { r = Call.Far(proc, (h16, false), (m16, false), (w16, false), (l16, true)); }
            finally { ctx.Pop(); }
            if (m == 0x24) { var mm = (int*)l; short* p = (short*)Imp.Ptr(l16); for (int i = 0; i < 10; i++) mm[i] = p[i]; }
            else if (m == 0x46)
            {
                var wp = (WINDOWPOS*)l; short* p = (short*)Imp.Ptr(l16);
                wp->x = p[2]; wp->y = p[3]; wp->cx = p[4]; wp->cy = p[5]; wp->flags = (wp->flags & 0xFFFF0000) | (ushort)p[6];
            }
            Call.ScratchRelease(mark);
            IntPtr res = m16 == 0x19 ? H.From(r & 0xFFFF) : (IntPtr)(int)r;
            return Finish(h, m, res);
        }
        catch (Exception e)
        {
            Host.Pending = e;
            return IntPtr.Zero;
        }
    }
    static IntPtr Finish(IntPtr h, uint m, IntPtr r)
    {
        if (m == 0x82) { WndProcs.Remove(h); H.FreePtr(h); }     // WM_NCDESTROY
        return r;
    }

    public static IntPtr DefProc(uint h16, uint m16, uint w16, uint l16)
    {
        IntPtr h = H.From(h16);
        if (ctx.Count > 0)
        {
            var c = ctx.Peek();
            if (c.h == h && c.m16 == m16) return W.DefWindowProcA(c.h, c.m, c.w, c.l);
        }
        To32(m16, w16, l16, out uint m, out IntPtr w, out IntPtr l);
        return W.DefWindowProcA(h, m, w, l);
    }

    public static void Write16(uint far, in MSG m)
    {
        To16(m.hwnd, m.message, m.wParam, m.lParam, out uint m16, out uint w16, out uint l16);
        byte* p = Imp.Ptr(far);
        *(ushort*)p = (ushort)H.To16(m.hwnd); *(ushort*)(p + 2) = (ushort)m16; *(ushort*)(p + 4) = (ushort)w16; *(uint*)(p + 6) = l16;
        *(uint*)(p + 10) = m.time; *(short*)(p + 14) = (short)m.pt.x; *(short*)(p + 16) = (short)m.pt.y;
    }
    /// <summary>The real message behind a 16-bit MSG the game hands back.</summary>
    public static MSG Read16(uint far)
    {
        byte* p = Imp.Ptr(far);
        uint h16 = *(ushort*)p, m16 = *(ushort*)(p + 2), w16 = *(ushort*)(p + 4), l16 = *(uint*)(p + 6);
        if (H.From(h16) == Last.hwnd && *(uint*)(p + 10) == Last.time)
        {
            To16(Last.hwnd, Last.message, Last.wParam, Last.lParam, out uint lm, out uint lw, out uint ll);
            if (lm == m16 && lw == w16 && ll == l16) return Last;
        }
        var m = new MSG { hwnd = H.From(h16), time = *(uint*)(p + 10) };
        To32(m16, w16, l16, out m.message, out m.wParam, out m.lParam);
        m.pt.x = *(short*)(p + 14); m.pt.y = *(short*)(p + 16);
        return m;
    }
}
