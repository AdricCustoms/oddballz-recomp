// Win16 USER imports, bridged to real windows.
using System;
using System.Runtime.InteropServices;
using System.Text;
using static Recomp.Cpu;

namespace Recomp;

public static unsafe partial class Imp
{
    static RECT RdRect(uint far) { short* p = (short*)Ptr(far); return new RECT { l = p[0], t = p[1], r = p[2], b = p[3] }; }
    static short Sh(int v) => (short)Math.Clamp(v, -32768, 32767);
    static void WrRect(uint far, RECT r) { short* p = (short*)Ptr(far); p[0] = Sh(r.l); p[1] = Sh(r.t); p[2] = Sh(r.r); p[3] = Sh(r.b); }
    static readonly IntPtr hInstReal = W.GetModuleHandleA(null);
    static int Cw(int v) => v == -32768 ? unchecked((int)0x80000000) : v;       // CW_USEDEFAULT

    public static void USER_5() { Ret(2, 1); }                                  // InitApp
    public static void USER_1()         // MessageBox
    {
        var a = new Args(12); IntPtr hwnd = a.Hnd(); string text = a.S(), cap = a.S(); uint type = a.W();
        Host.Log($"MessageBox(\"{cap}\", \"{text}\", {type:X})");
        int r = 1;
        if (Host.NoUi) Console.WriteLine($"MessageBox [{cap}] {text}");
        else r = W.MessageBoxA(hwnd, text, cap, type);
        a.Ret((uint)r);
    }
    public static void USER_6() { var a = new Args(2); W.PostQuitMessage((int)a.W()); a.Ret(); }
    public static void USER_10()        // SetTimer
    {
        var a = new Args(10); IntPtr h = a.Hnd(); uint id = a.W(), ms = a.W(), proc = a.L();
        Msg.TimerProcs[(h, id)] = proc;
        uint r = (uint)W.SetTimer(h, (UIntPtr)id, ms, IntPtr.Zero);
        Host.Log($"SetTimer({id}, {ms}ms, proc {proc:X8}) -> {r}");
        a.Ret(r & 0xFFFF);
    }
    public static void USER_12() { var a = new Args(4); IntPtr h = a.Hnd(); uint id = a.W(); a.Ret(W.KillTimer(h, (UIntPtr)id)); }
    public static void USER_13() { Ret32(0, (uint)Environment.TickCount); }
    public static void USER_16()        // ClipCursor
    {
        var a = new Args(4); uint lp = a.L();
        if (lp == 0) W.ClipCursor(null); else { RECT r = RdRect(lp); W.ClipCursor(&r); }
        a.Ret();
    }
    public static void USER_17() { var a = new Args(4); uint lp = a.L(); W.GetCursorPos(out POINT p); short* q = (short*)Ptr(lp); q[0] = Sh(p.x); q[1] = Sh(p.y); a.Ret(); }
    // SetCapture / ReleaseCapture: not while the runtime holds a pet itself (World.Hand), the player's mouse is busy elsewhere
    public static void USER_18() { var a = new Args(2); IntPtr h = a.Hnd(); if (World.Hand.Holding) { a.RetH(h); return; } a.RetH(W.SetCapture(h)); }
    public static void USER_19() { if (!World.Hand.Holding) W.ReleaseCapture(); Ret(0); }
    public static void USER_22() { var a = new Args(2); a.RetH(W.SetFocus(a.Hnd())); }
    public static void USER_23() { Ret(0, H.To16(W.GetFocus())); }
    static void PointConv(bool toScreen)
    {
        var a = new Args(6); IntPtr h = a.Hnd(); uint lp = a.L(); short* q = (short*)Ptr(lp);
        POINT p = new POINT { x = q[0], y = q[1] };
        if (toScreen) W.ClientToScreen(h, ref p); else W.ScreenToClient(h, ref p);
        q[0] = Sh(p.x); q[1] = Sh(p.y); a.Ret();
    }
    public static void USER_28() => PointConv(true);
    public static void USER_29() => PointConv(false);
    public static void USER_31() { var a = new Args(2); a.Ret(W.IsIconic(a.Hnd())); }
    public static void USER_272() { var a = new Args(2); a.Ret(W.IsZoomed(a.Hnd())); }
    public static void USER_49() { var a = new Args(2); a.Ret(W.IsWindowVisible(a.Hnd())); }
    public static void USER_32() { var a = new Args(6); IntPtr h = a.Hnd(); uint lp = a.L(); W.GetWindowRect(h, out RECT r); WrRect(lp, r); a.Ret(); }
    public static void USER_33() { var a = new Args(6); IntPtr h = a.Hnd(); uint lp = a.L(); W.GetClientRect(h, out RECT r); WrRect(lp, r); a.Ret(); }
    public static void USER_34() { var a = new Args(4); IntPtr h = a.Hnd(); a.Ret(W.EnableWindow(h, a.W() != 0)); }
    public static void USER_36() { var a = new Args(8); IntPtr h = a.Hnd(); uint lp = a.L(), n = a.W(); a.Ret((uint)W.GetWindowTextA(h, Ptr(lp), (int)n)); }
    public static void USER_37() { var a = new Args(6); IntPtr h = a.Hnd(); W.SetWindowTextA(h, a.S()); a.Ret(); }
    public static void USER_58() { var a = new Args(8); IntPtr h = a.Hnd(); uint lp = a.L(), n = a.W(); a.Ret((uint)W.GetClassNameA(h, Ptr(lp), (int)n)); }

    // ---- painting ----
    static readonly System.Collections.Generic.Dictionary<uint, PAINTSTRUCT> paints = new();
    public static void USER_39()        // BeginPaint
    {
        var a = new Args(6); IntPtr h = a.Hnd(); uint lp = a.L();
        IntPtr dc = W.BeginPaint(h, out PAINTSTRUCT ps);
        uint dc16 = H.To16(dc); paints[lp] = ps;
        byte* p = Ptr(lp); *(ushort*)p = (ushort)dc16; *(ushort*)(p + 2) = (ushort)ps.fErase;
        WrRect(lp + 4, ps.rc); *(ushort*)(p + 12) = 0; *(ushort*)(p + 14) = 0;
        a.Ret(dc16);
    }
    public static void USER_40()        // EndPaint
    {
        var a = new Args(6); IntPtr h = a.Hnd(); uint lp = a.L();
        if (paints.Remove(lp, out PAINTSTRUCT ps)) { W.EndPaint(h, ref ps); H.FreePtr(ps.hdc); }
        a.Ret();
    }
    public static void USER_66() { var a = new Args(2); IntPtr h = a.Hnd(); IntPtr dc = W.GetDC(h); if (dc != IntPtr.Zero) Desktop.WindowDcs[dc] = h; a.RetH(dc); }
    public static void USER_68() { var a = new Args(4); IntPtr h = a.Hnd(); uint dc16 = a.W(); IntPtr dc = H.From(dc16); Desktop.WindowDcs.Remove(dc); int r = W.ReleaseDC(h, dc); H.Free(dc16); a.Ret((uint)r); }
    public static void USER_124() { var a = new Args(2); W.UpdateWindow(a.Hnd()); a.Ret(); }
    public static void USER_125()       // InvalidateRect
    {
        var a = new Args(8); IntPtr h = a.Hnd(); uint lp = a.L(); bool erase = a.W() != 0;
        if (lp == 0) W.InvalidateRect(h, null, erase); else { RECT r = RdRect(lp); W.InvalidateRect(h, &r, erase); }
        a.Ret();
    }
    public static void USER_290()       // RedrawWindow
    {
        var a = new Args(10); IntPtr h = a.Hnd(); uint lp = a.L(); IntPtr rgn = a.Hnd(); uint fl = a.W();
        bool ok; if (lp == 0) ok = W.RedrawWindow(h, null, rgn, fl); else { RECT r = RdRect(lp); ok = W.RedrawWindow(h, &r, rgn, fl); }
        a.Ret(ok);
    }
    public static void USER_81() { var a = new Args(8); IntPtr dc = a.Hnd(); RECT r = RdRect(a.L()); IntPtr br = a.Hnd(); a.Ret((uint)W.FillRect(dc, ref r, br)); }
    public static void USER_83() { var a = new Args(8); IntPtr dc = a.Hnd(); RECT r = RdRect(a.L()); IntPtr br = a.Hnd(); a.Ret((uint)W.FrameRect(dc, ref r, br)); }
    public static void USER_85()        // DrawText
    {
        var a = new Args(14); IntPtr dc = a.Hnd(); uint s = a.L(); int n = a.I(); uint lprc = a.L(); uint fmt = a.W();
        RECT r = RdRect(lprc);
        int res = W.DrawTextA(dc, Ptr(s), n, ref r, fmt);
        if ((fmt & 0x400) != 0) WrRect(lprc, r);        // DT_CALCRECT
        a.Ret((uint)res & 0xFFFF);
    }
    public static void USER_282() { var a = new Args(6); IntPtr dc = a.Hnd(), pal = a.Hnd(); bool bg = a.W() != 0; a.RetH(W.SelectPalette(dc, pal, bg)); }
    public static void USER_283() { var a = new Args(2); a.Ret(W.RealizePalette(a.Hnd()) & 0xFFFF); }

    // ---- rectangles ----
    public static void USER_72() { var a = new Args(12); uint lp = a.L(); short* p = (short*)Ptr(lp); p[0] = (short)a.I(); p[1] = (short)a.I(); p[2] = (short)a.I(); p[3] = (short)a.I(); a.Ret(); }
    public static void USER_77() { var a = new Args(8); short* p = (short*)Ptr(a.L()); int dx_ = a.I(), dy = a.I(); p[0] += (short)dx_; p[2] += (short)dx_; p[1] += (short)dy; p[3] += (short)dy; a.Ret(); }
    public static void USER_78() { var a = new Args(8); short* p = (short*)Ptr(a.L()); int dx_ = a.I(), dy = a.I(); p[0] -= (short)dx_; p[2] += (short)dx_; p[1] -= (short)dy; p[3] += (short)dy; a.Ret(); }
    [DllImport("user32.dll")] static extern bool SubtractRect(out RECT d, ref RECT a, ref RECT b);
    public static void USER_373() { var a = new Args(12); uint d = a.L(); RECT r1 = RdRect(a.L()), r2 = RdRect(a.L()); bool ok = SubtractRect(out RECT o, ref r1, ref r2); WrRect(d, o); a.Ret(ok); }

    // ---- window classes and windows ----
    public static void USER_57()        // RegisterClass
    {
        var a = new Args(4); byte* p = Ptr(a.L());
        uint style = *(ushort*)p, proc = *(uint*)(p + 2); int clsExtra = *(ushort*)(p + 6), wndExtra = *(ushort*)(p + 8);
        uint hIcon = *(ushort*)(p + 12), hCursor = *(ushort*)(p + 14), hbr = *(ushort*)(p + 16), menu = *(uint*)(p + 18);
        string name = Str(*(uint*)(p + 22));
        Msg.ClassProcs[name] = proc;
        IntPtr pname = Marshal.StringToHGlobalAnsi(name);
        var wc = new WNDCLASS { style = style & ~0x4000u /* CS_GLOBALCLASS */, lpfnWndProc = Msg.HostProcPtr, cbClsExtra = clsExtra, cbWndExtra = wndExtra + 8,
            hInstance = hInstReal, hIcon = H.From(hIcon), hCursor = H.From(hCursor), hbrBackground = H.From(hbr), lpszClassName = pname };
        uint atom = W.RegisterClassA(ref wc);
        Host.Log($"RegisterClass(\"{name}\", proc {proc:X8}, style {style:X}, menu {menu:X8}) -> {atom:X}");
        a.Ret(atom != 0 ? atom : 1);
    }
    public static void USER_403() { var a = new Args(6); string cls = a.S(); a.W(); Msg.ClassProcs.Remove(cls); a.Ret(W.UnregisterClassA(cls, hInstReal)); }
    public static void USER_41()        // CreateWindow
    {
        var a = new Args(30); string cls = a.S(), name = a.S(); uint style = a.L(); int x = a.I(), y = a.I(), w = a.I(), h = a.I();
        IntPtr parent = a.Hnd(); uint menu = a.W(); a.W(); uint param = a.L();
        bool child = (style & 0x40000000) != 0;
        uint ex = Desktop.ExStyleFor(style, parent);
        if (ex != 0) { var wa = Desktop.WorkArea; if (x != -32768) x += wa.l; if (y != -32768) y += wa.t; }
        else if (!child && parent == IntPtr.Zero) Desktop.KeepOnMonitor(ref x, ref y, w, h);
        IntPtr hw = W.CreateWindowExA(ex, cls, name, style, Cw(x), Cw(y), Cw(w), Cw(h), parent, child ? (IntPtr)menu : H.From(menu), hInstReal, (IntPtr)param);
        Desktop.Created(hw, ex);
        Host.Log($"CreateWindow(\"{cls}\", \"{name}\", {style:X8}, {x},{y} {w}x{h}) -> {H.To16(hw):X4}{(hw == IntPtr.Zero ? " err " + Marshal.GetLastWin32Error() : "")}");
        a.RetH(hw);
    }
    public static void USER_53() { var a = new Args(2); a.Ret(W.DestroyWindow(a.Hnd())); }
    public static void USER_42() { var a = new Args(4); IntPtr h = a.Hnd(); a.Ret(W.ShowWindow(h, (int)a.W())); }
    public static void USER_45() { var a = new Args(2); W.BringWindowToTop(a.Hnd()); a.Ret(); }
    public static void USER_50() { var a = new Args(8); string cls = a.S(), name = a.S(); Host.Log($"FindWindow(\"{cls}\", \"{name}\")"); a.Ret(0); }
    public static void USER_54() { var a = new Args(8); a.L(); a.L(); Host.Log("EnumWindows (skipped)"); a.Ret(1); }
    public static void USER_225() { Ret(8, 1); }                                // EnumTaskWindows
    public static void USER_56()        // MoveWindow
    {
        var a = new Args(12); IntPtr h = a.Hnd(); int x = a.I(), y = a.I(), w = a.I(), hh = a.I(); bool rp = a.W() != 0;
        Desktop.Place(h, ref x, ref y);
        if (TopLevel(h)) Desktop.KeepOnMonitor(ref x, ref y, w, hh);
        a.Ret(W.MoveWindow(h, x, y, w, hh, rp));
    }
    /// <summary>An ordinary top-level window of the game (not a child, not owned, not a desktop-mode layer).</summary>
    static bool TopLevel(IntPtr h) => !Desktop.Windows.Contains(h) && (W.GetWindowLongA(h, -16) & 0x40000000) == 0 && W.GetParent(h) == IntPtr.Zero;
    public static void USER_232()       // SetWindowPos
    {
        var a = new Args(14); IntPtr h = a.Hnd(); uint after = a.W(); int x = a.I(), y = a.I(), cx_ = a.I(), cy = a.I(); uint fl = a.W();
        IntPtr ia = after == 0xFFFF ? (IntPtr)(-1) : after == 0xFFFE ? (IntPtr)(-2) : after <= 1 ? (IntPtr)after : H.From(after);
        if ((fl & 2) == 0) Desktop.Place(h, ref x, ref y);
        if ((fl & 2) == 0 && TopLevel(h))
        {
            int w = cx_, hh = cy;
            if ((fl & 1) != 0 && W.GetWindowRect(h, out RECT r)) { w = r.r - r.l; hh = r.b - r.t; }
            Desktop.KeepOnMonitor(ref x, ref y, w, hh);
        }
        if (Desktop.Windows.Contains(h) && ia == (IntPtr)(-2)) ia = (IntPtr)(-1);     // desktop-mode windows stay above other apps
        a.Ret(W.SetWindowPos(h, ia, x, y, cx_, cy, fl));
    }
    public static void USER_59() { var a = new Args(2); a.RetH(W.SetActiveWindow(a.Hnd())); }
    public static void USER_370()       // GetWindowPlacement
    {
        var a = new Args(6); IntPtr h = a.Hnd(); uint lp = a.L();
        var wp = new WINDOWPLACEMENT { length = (uint)sizeof(WINDOWPLACEMENT) };
        bool ok = W.GetWindowPlacement(h, ref wp);
        short* p = (short*)Ptr(lp); p[1] = (short)wp.flags; p[2] = (short)wp.showCmd;
        p[3] = Sh(wp.ptMin.x); p[4] = Sh(wp.ptMin.y); p[5] = Sh(wp.ptMax.x); p[6] = Sh(wp.ptMax.y); WrRect(lp + 14, wp.rcNormal);
        a.Ret(ok);
    }
    public static void USER_62() { var a = new Args(8); IntPtr h = a.Hnd(); int bar = a.I(), pos = a.I(); bool rd = a.W() != 0; a.Ret((uint)W.SetScrollPos(h, bar, pos, rd) & 0xFFFF); }
    public static void USER_63() { var a = new Args(4); IntPtr h = a.Hnd(); a.Ret((uint)W.GetScrollPos(h, a.I()) & 0xFFFF); }
    public static void USER_64() { var a = new Args(10); IntPtr h = a.Hnd(); int bar = a.I(), mn = a.I(), mx = a.I(); bool rd = a.W() != 0; W.SetScrollRange(h, bar, mn, mx, rd); a.Ret(); }
    public static void USER_482() { var a = new Args(6); a.W(); a.W(); a.W(); a.Ret(1); }       // EnableScrollBar

    // ---- window words/longs ----
    public static void USER_133()       // GetWindowWord
    {
        var a = new Args(4); IntPtr h = a.Hnd(); int i = a.I(); uint r;
        if (i == -6) r = Prog.DataSel; else if (i == -8) r = H.To16(W.GetParent(h)); else if (i == -12) r = (uint)W.GetDlgCtrlID(h) & 0xFFFF;
        else r = W.GetWindowWord(h, i);
        a.Ret(r);
    }
    public static uint NativeProcFar(IntPtr native)
    {
        int i = Msg.NativeProcs.IndexOf(native);
        if (i < 0) { i = Msg.NativeProcs.Count; Msg.NativeProcs.Add(native); }
        return (Msg.NativeSel << 16) | (uint)i;
    }
    public static void USER_135()       // GetWindowLong
    {
        var a = new Args(4); IntPtr h = a.Hnd(); int i = a.I(); uint r;
        if (i == -4) { r = Msg.ProcOf(h); if (r == 0) r = NativeProcFar(W.GetWindowLongPtr(h, -4)); }
        else r = (uint)W.GetWindowLongA(h, i);
        a.Ret32(r);
    }
    public static void USER_136()       // SetWindowLong
    {
        var a = new Args(8); IntPtr h = a.Hnd(); int i = a.I(); uint v = a.L(); uint r;
        if (i == -4)
        {
            r = Msg.ProcOf(h);
            if ((v >> 16) == Msg.NativeSel) { Msg.WndProcs.Remove(h); IntPtr old = W.SetWindowLongPtr(h, -4, Msg.NativeProcs[(int)(v & 0xFFFF)]); if (r == 0) r = NativeProcFar(old); }
            else
            {
                Msg.WndProcs[h] = v;
                IntPtr old = W.SetWindowLongPtr(h, -4, Msg.HostProcPtr);
                if (r == 0) r = NativeProcFar(old);
            }
        }
        else r = (uint)W.SetWindowLongA(h, i, (int)v);
        a.Ret32(r);
    }
    public static void USER_130()       // SetClassWord
    {
        var a = new Args(6); IntPtr h = a.Hnd(); int i = a.I(); uint v = a.W();
        IntPtr old = (i == -10 || i == -12 || i == -14) ? W.SetClassLongPtr(h, i, H.From(v)) : IntPtr.Zero;
        a.Ret(H.To16(old));
    }

    // ---- messages ----
    public static void USER_108()       // GetMessage
    {
        var a = new Args(10); uint lp = a.L(); IntPtr h = a.Hnd(); uint mn = a.W(), mx = a.W();
        Options.Poll();
        int r = W.GetMessageA(out Msg.Last, h, mn, mx);
        Msg.Write16(lp, Msg.Last);
        a.Ret(r > 0);
    }
    public static void USER_109()       // PeekMessage
    {
        var a = new Args(12); uint lp = a.L(); IntPtr h = a.Hnd(); uint mn = a.W(), mx = a.W(), rm = a.W();
        Options.Poll();
        bool r = W.PeekMessageA(out MSG m, h, mn, mx, rm);
        if (r) { Msg.Last = m; Msg.Write16(lp, m); }
        a.Ret(r);
    }
    public static void USER_113() { var a = new Args(4); MSG m = Msg.Read16(a.L()); a.Ret(W.TranslateMessage(ref m)); }
    public static void USER_114() { var a = new Args(4); MSG m = Msg.Read16(a.L()); IntPtr r = W.DispatchMessageA(ref m); a.Ret32((uint)(long)r); }
    public static void USER_107()       // DefWindowProc
    {
        var a = new Args(10); uint h = a.W(), m = a.W(), w = a.W(), l = a.L();
        IntPtr r = Msg.DefProc(h, m, w, l);
        a.Ret32(m == 0x19 ? H.To16(r) : (uint)(long)r);
    }
    public static void USER_110()       // PostMessage
    {
        var a = new Args(10); IntPtr h = a.Hnd(); uint m16 = a.W(), w16 = a.W(), l16 = a.L();
        Msg.To32(m16, w16, l16, out uint m, out IntPtr w, out IntPtr l);
        a.Ret(W.PostMessageA(h, m, w, l));
    }
    static uint SendPlain(IntPtr h, uint m16, uint w16, uint l16)
    {
        Msg.To32(m16, w16, l16, out uint m, out IntPtr w, out IntPtr l);
        return (uint)(long)W.SendMessageA(h, m, w, l);
    }
    public static void USER_111()       // SendMessage
    {
        var a = new Args(10); IntPtr h = a.Hnd(); uint m16 = a.W(), w16 = a.W(), l16 = a.L();
        a.Ret32(Msg.WndProcs.ContainsKey(h) ? SendPlain(h, m16, w16, l16) : SendToControl(h, m16, w16, l16));
    }
    public static void USER_122()       // CallWindowProc
    {
        var a = new Args(14); uint proc = a.L(), h16 = a.W(), m16 = a.W(), w16 = a.W(), l16 = a.L();
        uint r;
        if ((proc >> 16) == Msg.NativeSel)
        {
            Msg.To32(m16, w16, l16, out uint m, out IntPtr w, out IntPtr l);
            r = (uint)(long)W.CallWindowProcA(Msg.NativeProcs[(int)(proc & 0xFFFF)], H.From(h16), m, w, l);
        }
        else if (proc == 0) r = (uint)(long)Msg.DefProc(h16, m16, w16, l16);
        else r = Call.Far(proc, (h16, false), (m16, false), (w16, false), (l16, true));
        a.Ret32(r);
    }
    public static void USER_104() { var a = new Args(2); W.MessageBeep(a.W()); a.Ret(); }
    public static void USER_249()       // GetAsyncKeyState; the right button is down while the runtime holds a pet (World.Hand)
    {
        var a = new Args(2); int vk = (int)a.W();
        if (World.Hand.Holding && (vk == 1 || vk == 2)) { a.Ret(vk == 2 ? 0x8000u : 0u); return; }
        a.Ret((uint)(ushort)W.GetAsyncKeyState(vk));
    }
    public static void USER_179()       // GetSystemMetrics: the "screen" is the work area, so desktop mode leaves the taskbar free
    {
        var a = new Args(2); int i = a.I();
        if (Desktop.Enabled && (i == 0 || i == 1)) { var wa = Desktop.WorkArea; a.Ret((uint)(i == 0 ? wa.r - wa.l : wa.b - wa.t)); return; }
        a.Ret((uint)W.GetSystemMetrics(i) & 0xFFFF);
    }
    public static void USER_180() { var a = new Args(2); a.Ret32(W.GetSysColor(a.I())); }
    public static void USER_483()       // SystemParametersInfo
    {
        var a = new Args(10); uint action = a.W(), param = a.W(), lp = a.L(); a.W();
        Host.Log($"SystemParametersInfo({action}, {param})");
        a.Ret(0);
    }
    public static void USER_171() { var a = new Args(12); a.W(); string f = a.S(); uint cmd = a.W(); a.L(); Host.Log($"WinHelp(\"{f}\", {cmd})"); a.Ret(1); }

    // ---- cursors, icons, bitmaps, strings ----
    public static void USER_69()        // SetCursor; left alone while the cursor is over another program (World.Cursor)
    {
        var a = new Args(2); IntPtr c = a.Hnd();
        if (Options.Reactions && World.Cursor.Elsewhere) { a.RetH(c); return; }
        a.RetH(W.SetCursor(c));
    }
    public static void USER_70() { var a = new Args(4); int x = a.I(), y = a.I(); W.SetCursorPos(x, y); a.Ret(); }
    public static void USER_71() { var a = new Args(2); a.Ret((uint)W.ShowCursor(a.W() != 0) & 0xFFFF); }
    static IntPtr LoadIconish(uint hInst, uint name, bool icon)
    {
        if (hInst == 0) return icon ? W.LoadIconA(IntPtr.Zero, (IntPtr)(name & 0xFFFF)) : W.LoadCursorA(IntPtr.Zero, (IntPtr)(name & 0xFFFF));
        var mod = NeModule.Get(hInst) ?? Host.MainModule;
        var grp = mod.Find((ushort)(icon ? 14 : 12), ResId(name));
        if (grp == null) { Host.Log($"  {(icon ? "icon" : "cursor")} {ResId(name)} not found"); return IntPtr.Zero; }
        var d = mod.Data; int count = BitConverter.ToUInt16(d, grp.Offset + 4);
        int best = -1, bestScore = -1;
        for (int i = 0; i < count; i++)
        {
            int e = grp.Offset + 6 + i * 14; int id = BitConverter.ToUInt16(d, e + 12);
            int score = icon ? (d[e] == 32 ? 100 : 0) + BitConverter.ToUInt16(d, e + 6) : 1;
            if (score > bestScore) { bestScore = score; best = id; }
        }
        var r = mod.Find((ushort)(icon ? 3 : 1), (ushort)best);
        if (r == null) return IntPtr.Zero;
        fixed (byte* p = d) return W.CreateIconFromResourceEx(p + r.Offset, (uint)r.Length, icon, 0x00030000, 0, 0, 0);
    }
    public static void USER_173() { var a = new Args(6); uint hi = a.W(), name = a.L(); IntPtr c = LoadIconish(hi, name, false); Host.Log($"LoadCursor({hi:X}, {ResId(name)}) -> {(long)c:X}"); a.RetH(c); }
    public static void USER_174() { var a = new Args(6); uint hi = a.W(), name = a.L(); IntPtr c = LoadIconish(hi, name, true); Host.Log($"LoadIcon({hi:X}, {ResId(name)}) -> {(long)c:X}"); a.RetH(c); }
    public static void USER_457() { var a = new Args(2); a.Ret(W.DestroyIcon(a.Hnd())); }
    public static void USER_175()       // LoadBitmap
    {
        var a = new Args(6); uint hi = a.W(), name = a.L();
        IntPtr bmp = IntPtr.Zero;
        var mod = NeModule.Get(hi) ?? Host.MainModule;
        var r = hi == 0 ? null : mod.Find((ushort)2, ResId(name));
        if (r != null)
        {
            fixed (byte* d = mod.Data)
            {
                byte* hdr = d + r.Offset; int size = *(int*)hdr, bits = *(ushort*)(hdr + 14), used = *(int*)(hdr + 32);
                int colors = bits <= 8 ? (used != 0 ? used : 1 << bits) : 0;
                IntPtr dc = W.GetDC(IntPtr.Zero);
                bmp = W.CreateDIBitmap(dc, hdr, 4 /* CBM_INIT */, hdr + size + colors * 4, hdr, 0);
                W.ReleaseDC(IntPtr.Zero, dc);
            }
        }
        Host.Log($"LoadBitmap({hi:X}, {ResId(name)}) -> {(long)bmp:X}");
        a.RetH(bmp);
    }
    public static void USER_176()       // LoadString
    {
        var a = new Args(10); uint hi = a.W(), id = a.W(), buf = a.L(), max = a.W();
        string s = (NeModule.Get(hi) ?? Host.MainModule).LoadString(id) ?? "";
        PutStr(buf, s, (int)max);
        Host.Log($"LoadString({id}) -> \"{s}\"");
        a.Ret((uint)Math.Min(s.Length, Math.Max((int)max - 1, 0)));
    }
    public static void USER_150() { var a = new Args(6); uint hi = a.W(), name = a.L(); Host.Log($"LoadMenu({ResId(name)}) (not implemented)"); a.Ret(0); }
    public static void USER_152() { var a = new Args(2); a.W(); a.Ret(1); }

    public static void USER_91() { var a = new Args(4); IntPtr h = a.Hnd(); a.RetH(W.GetDlgItem(h, a.I())); }
    public static void USER_277() { var a = new Args(2); a.Ret((uint)W.GetDlgCtrlID(a.Hnd()) & 0xFFFF); }

    public static void USER_420()       // _wsprintf(lpOut, lpFmt, ...)  -- C calling convention, caller pops
    {
        uint outp = A32(0); string fmt = Str(A32(4));
        uint arg = 8;
        var sb = new StringBuilder();
        for (int i = 0; i < fmt.Length; i++)
        {
            char c = fmt[i];
            if (c != '%') { sb.Append(c); continue; }
            i++;
            if (i >= fmt.Length) break;
            if (fmt[i] == '%') { sb.Append('%'); continue; }
            bool left = false, zero = false, lng = false; int width = 0, prec = -1;
            for (; i < fmt.Length && (fmt[i] == '-' || fmt[i] == '#' || fmt[i] == '0'); i++) { if (fmt[i] == '-') left = true; if (fmt[i] == '0') zero = true; }
            for (; i < fmt.Length && char.IsDigit(fmt[i]); i++) width = width * 10 + fmt[i] - '0';
            if (i < fmt.Length && fmt[i] == '.') { prec = 0; for (i++; i < fmt.Length && char.IsDigit(fmt[i]); i++) prec = prec * 10 + fmt[i] - '0'; }
            if (i < fmt.Length && fmt[i] == 'l') { lng = true; i++; }
            if (i >= fmt.Length) break;
            string s;
            switch (fmt[i])
            {
                case 's': { s = Str(A32(arg)) ?? ""; arg += 4; if (prec >= 0 && s.Length > prec) s = s.Substring(0, prec); break; }
                case 'c': s = ((char)(A16(arg) & 0xFF)).ToString(); arg += 2; break;
                case 'd': case 'i': if (lng) { s = ((int)A32(arg)).ToString(); arg += 4; } else { s = ((short)A16(arg)).ToString(); arg += 2; } break;
                case 'u': if (lng) { s = A32(arg).ToString(); arg += 4; } else { s = A16(arg).ToString(); arg += 2; } break;
                case 'x': case 'X':
                    if (lng) { s = A32(arg).ToString(fmt[i] == 'x' ? "x" : "X"); arg += 4; } else { s = A16(arg).ToString(fmt[i] == 'x' ? "x" : "X"); arg += 2; }
                    break;
                default: s = "%" + fmt[i]; break;
            }
            if (s.Length < width) s = left ? s.PadRight(width) : s.PadLeft(width, zero ? '0' : ' ');
            sb.Append(s);
        }
        string res = sb.ToString();
        PutStr(outp, res, 1024);
        ax = (uint)res.Length;
        sp = sp + 4;    // far return only; the caller removes the arguments
    }
}
