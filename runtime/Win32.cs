// Bridge to real Windows: P/Invoke declarations, 16-bit handle table, argument reader,
// calling back into recompiled 16-bit code, and scratch memory for converted structures.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using static Recomp.Cpu;

namespace Recomp;

[StructLayout(LayoutKind.Sequential)] public struct RECT { public int l, t, r, b; }
[StructLayout(LayoutKind.Sequential)] public struct POINT { public int x, y; }
[StructLayout(LayoutKind.Sequential)] public struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; public uint priv; }
[StructLayout(LayoutKind.Sequential)] public unsafe struct PAINTSTRUCT { public IntPtr hdc; public int fErase; public RECT rc; public int fRestore, fIncUpdate; public fixed byte res[32]; }
[StructLayout(LayoutKind.Sequential)] public struct WNDCLASS { public uint style; public IntPtr lpfnWndProc; public int cbClsExtra, cbWndExtra; public IntPtr hInstance, hIcon, hCursor, hbrBackground, lpszMenuName, lpszClassName; }
[StructLayout(LayoutKind.Sequential)] public struct TEXTMETRIC { public int Height, Ascent, Descent, IntLead, ExtLead, AveCharWidth, MaxCharWidth, Weight, Overhang, AspX, AspY; public byte First, Last, Default, Break, Italic, Underlined, StruckOut, Pitch, CharSet; }
[StructLayout(LayoutKind.Sequential)] public struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }
[StructLayout(LayoutKind.Sequential)] public struct SIZE { public int cx, cy; }
[StructLayout(LayoutKind.Sequential)] public struct WINDOWPLACEMENT { public uint length, flags, showCmd; public POINT ptMin, ptMax; public RECT rcNormal; }
[StructLayout(LayoutKind.Sequential)] public struct CREATESTRUCT { public IntPtr lpCreateParams, hInstance, hMenu, hwndParent; public int cy, cx, y, x; public int style; public IntPtr lpszName, lpszClass; public uint dwExStyle; }
[StructLayout(LayoutKind.Sequential)] public struct WINDOWPOS { public IntPtr hwnd, hwndInsertAfter; public int x, y, cx, cy; public uint flags; }
[StructLayout(LayoutKind.Sequential)] public struct MINMAXINFO { public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize; }

public delegate IntPtr WndProcD(IntPtr h, uint m, IntPtr w, IntPtr l);
public delegate bool EnumWindowsD(IntPtr h, IntPtr l);

public static unsafe class W
{
    const string U = "user32.dll", G = "gdi32.dll", K = "kernel32.dll";
    // kernel
    [DllImport(K, SetLastError = true)] public static extern IntPtr CreateFileMappingA(IntPtr file, IntPtr sa, uint protect, uint hi, uint lo, string name);
    [DllImport(K, SetLastError = true)] public static extern IntPtr MapViewOfFile(IntPtr map, uint access, uint hi, uint lo, UIntPtr bytes);
    [DllImport(K)] public static extern IntPtr GetModuleHandleA(string name);
    // user
    [DllImport(U, CharSet = CharSet.Ansi)] public static extern int MessageBoxA(IntPtr hwnd, string text, string caption, uint type);
    [DllImport(U, CharSet = CharSet.Ansi)] public static extern IntPtr FindWindowA(string cls, string name);
    [DllImport(U, SetLastError = true)] public static extern ushort RegisterClassA(ref WNDCLASS wc);
    [DllImport(U, CharSet = CharSet.Ansi)] public static extern bool UnregisterClassA(string cls, IntPtr hInst);
    [DllImport(U, CharSet = CharSet.Ansi, SetLastError = true)] public static extern IntPtr CreateWindowExA(uint ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport(U)] public static extern bool DestroyWindow(IntPtr h);
    [DllImport(U)] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport(U)] public static extern bool UpdateWindow(IntPtr h);
    [DllImport(U)] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hh, bool repaint);
    [DllImport(U)] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport(U)] public static extern bool BringWindowToTop(IntPtr h);
    [DllImport(U)] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport(U)] public static extern bool IsIconic(IntPtr h);
    [DllImport(U)] public static extern bool IsZoomed(IntPtr h);
    [DllImport(U)] public static extern bool IsWindow(IntPtr h);
    [DllImport(U)] public static extern bool EnableWindow(IntPtr h, bool e);
    [DllImport(U)] public static extern IntPtr SetActiveWindow(IntPtr h);
    [DllImport(U)] public static extern IntPtr SetFocus(IntPtr h);
    [DllImport(U)] public static extern IntPtr GetFocus();
    [DllImport(U)] public static extern IntPtr SetCapture(IntPtr h);
    [DllImport(U)] public static extern bool ReleaseCapture();
    [DllImport(U)] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport(U)] public static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport(U)] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport(U)] public static extern bool ScreenToClient(IntPtr h, ref POINT p);
    [DllImport(U)] public static extern bool GetCursorPos(out POINT p);
    [DllImport(U)] public static extern bool SetCursorPos(int x, int y);
    [DllImport(U)] public static extern IntPtr SetCursor(IntPtr c);
    [DllImport(U)] public static extern int ShowCursor(bool show);
    [DllImport(U)] public static extern bool ClipCursor(RECT* r);
    [DllImport(U)] public static extern IntPtr LoadCursorA(IntPtr inst, IntPtr name);
    [DllImport(U)] public static extern IntPtr LoadIconA(IntPtr inst, IntPtr name);
    [DllImport(U)] public static extern IntPtr CreateIconFromResourceEx(byte* bits, uint size, bool icon, uint ver, int cx, int cy, uint flags);
    [DllImport(U)] public static extern bool DestroyIcon(IntPtr h);
    [DllImport(U)] public static extern int GetWindowTextA(IntPtr h, byte* buf, int max);
    [DllImport(U, CharSet = CharSet.Ansi)] public static extern bool SetWindowTextA(IntPtr h, string s);
    [DllImport(U)] public static extern int GetClassNameA(IntPtr h, byte* buf, int max);
    [DllImport(U)] public static extern IntPtr BeginPaint(IntPtr h, out PAINTSTRUCT ps);
    [DllImport(U)] public static extern bool EndPaint(IntPtr h, ref PAINTSTRUCT ps);
    [DllImport(U)] public static extern IntPtr GetDC(IntPtr h);
    [DllImport(U)] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport(U)] public static extern bool InvalidateRect(IntPtr h, RECT* r, bool erase);
    [DllImport(U)] public static extern bool RedrawWindow(IntPtr h, RECT* r, IntPtr rgn, uint flags);
    [DllImport(U)] public static extern int FillRect(IntPtr dc, ref RECT r, IntPtr br);
    [DllImport(U)] public static extern int FrameRect(IntPtr dc, ref RECT r, IntPtr br);
    [DllImport(U)] public static extern int DrawTextA(IntPtr dc, byte* s, int n, ref RECT r, uint fmt);
    [DllImport(U)] public static extern int GetMessageA(out MSG m, IntPtr h, uint min, uint max);
    [DllImport(U)] public static extern bool PeekMessageA(out MSG m, IntPtr h, uint min, uint max, uint remove);
    [DllImport(U)] public static extern bool TranslateMessage(ref MSG m);
    [DllImport(U)] public static extern IntPtr DispatchMessageA(ref MSG m);
    [DllImport(U)] public static extern bool PostMessageA(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport(U)] public static extern IntPtr SendMessageA(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport(U)] public static extern IntPtr DefWindowProcA(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport(U)] public static extern IntPtr CallWindowProcA(IntPtr proc, IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport(U)] public static extern void PostQuitMessage(int code);
    [DllImport(U)] public static extern UIntPtr SetTimer(IntPtr h, UIntPtr id, uint ms, IntPtr proc);
    [DllImport(U)] public static extern bool KillTimer(IntPtr h, UIntPtr id);
    [DllImport(U)] public static extern short GetAsyncKeyState(int vk);
    [DllImport(U)] public static extern int GetSystemMetrics(int i);
    [DllImport(U)] public static extern uint GetSysColor(int i);
    [DllImport(U)] public static extern bool MessageBeep(uint t);
    [DllImport(U, EntryPoint = "GetWindowLongPtrA")] public static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport(U, EntryPoint = "SetWindowLongPtrA")] public static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport(U)] public static extern int GetWindowLongA(IntPtr h, int i);
    [DllImport(U)] public static extern int SetWindowLongA(IntPtr h, int i, int v);
    [DllImport(U)] public static extern ushort GetWindowWord(IntPtr h, int i);
    [DllImport(U)] public static extern ushort SetWindowWord(IntPtr h, int i, ushort v);
    [DllImport(U, EntryPoint = "SetClassLongPtrA")] public static extern IntPtr SetClassLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport(U)] public static extern bool EnumWindows(EnumWindowsD cb, IntPtr l);
    [DllImport(U)] public static extern bool GetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT wp);
    [DllImport(U)] public static extern IntPtr GetDlgItem(IntPtr h, int id);
    [DllImport(U)] public static extern int GetDlgCtrlID(IntPtr h);
    [DllImport(U)] public static extern IntPtr GetParent(IntPtr h);
    [DllImport(U)] public static extern bool SystemParametersInfoA(uint action, uint p, void* pv, uint f);
    [DllImport(G)] public static extern IntPtr SelectPalette(IntPtr dc, IntPtr pal, bool bg);
    [DllImport(G)] public static extern uint RealizePalette(IntPtr dc);
    [DllImport(U)] public static extern int SetScrollPos(IntPtr h, int bar, int pos, bool redraw);
    [DllImport(U)] public static extern int GetScrollPos(IntPtr h, int bar);
    [DllImport(U)] public static extern bool SetScrollRange(IntPtr h, int bar, int min, int max, bool redraw);
    [DllImport(U)] public static extern bool DestroyMenu(IntPtr h);
    // gdi
    [DllImport(G)] public static extern uint SetBkColor(IntPtr dc, uint c);
    [DllImport(G)] public static extern int SetBkMode(IntPtr dc, int m);
    [DllImport(G)] public static extern int GetBkMode(IntPtr dc);
    [DllImport(G)] public static extern uint SetTextColor(IntPtr dc, uint c);
    [DllImport(G)] public static extern bool SetViewportOrgEx(IntPtr dc, int x, int y, POINT* old);
    [DllImport(G)] public static extern bool LineTo(IntPtr dc, int x, int y);
    [DllImport(G)] public static extern bool MoveToEx(IntPtr dc, int x, int y, POINT* old);
    [DllImport(G)] public static extern bool Ellipse(IntPtr dc, int l, int t, int r, int b);
    [DllImport(G)] public static extern bool Rectangle(IntPtr dc, int l, int t, int r, int b);
    [DllImport(G)] public static extern bool PatBlt(IntPtr dc, int x, int y, int w, int h, uint rop);
    [DllImport(G)] public static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int xs, int ys, uint rop);
    [DllImport(G)] public static extern bool StretchBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int xs, int ys, int ws, int hs, uint rop);
    [DllImport(G)] public static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport(G)] public static extern bool Polygon(IntPtr dc, POINT* pts, int n);
    [DllImport(G)] public static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport(G)] public static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport(G)] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport(G, CharSet = CharSet.Ansi)] public static extern IntPtr CreateFontA(int h, int w, int esc, int orient, int weight, uint italic, uint underline, uint strike, uint charset, uint outp, uint clip, uint quality, uint pitch, string face);
    [DllImport(G)] public static extern IntPtr CreatePen(int style, int width, uint color);
    [DllImport(G)] public static extern IntPtr CreateSolidBrush(uint color);
    [DllImport(G)] public static extern bool DeleteDC(IntPtr dc);
    [DllImport(G)] public static extern bool DeleteObject(IntPtr o);
    [DllImport(G)] public static extern int GetDeviceCaps(IntPtr dc, int i);
    [DllImport(G)] public static extern int GetObjectA(IntPtr o, int n, void* buf);
    [DllImport(G)] public static extern uint GetObjectType(IntPtr o);
    [DllImport(G)] public static extern IntPtr GetStockObject(int i);
    [DllImport(G)] public static extern bool GetTextExtentPoint32A(IntPtr dc, byte* s, int n, out SIZE sz);
    [DllImport(G)] public static extern bool GetTextMetricsA(IntPtr dc, out TEXTMETRIC tm);
    [DllImport(G)] public static extern IntPtr CreatePalette(void* lp);
    [DllImport(G)] public static extern uint GetSystemPaletteUse(IntPtr dc);
    [DllImport(G)] public static extern uint GetSystemPaletteEntries(IntPtr dc, uint start, uint n, void* pe);
    [DllImport(G)] public static extern uint GetPaletteEntries(IntPtr pal, uint start, uint n, void* pe);
    [DllImport(G)] public static extern int StretchDIBits(IntPtr dc, int x, int y, int w, int h, int xs, int ys, int ws, int hs, void* bits, void* bmi, uint usage, uint rop);
    [DllImport(G)] public static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, void* bits, void* bmi, uint usage);
    [DllImport(G)] public static extern IntPtr CreateDIBitmap(IntPtr dc, void* hdr, uint init, void* bits, void* bmi, uint usage);
    [DllImport(G)] public static extern int SetDIBitsToDevice(IntPtr dc, int x, int y, uint w, uint h, int xs, int ys, uint start, uint lines, void* bits, void* bmi, uint usage);
    [DllImport(G)] public static extern IntPtr CreateDIBSection(IntPtr dc, void* bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport(G)] public static extern uint SetDIBColorTable(IntPtr dc, uint start, uint n, void* colors);
    [DllImport(G)] public static extern bool GdiFlush();
    [DllImport("winmm.dll")] public static extern bool sndPlaySoundA(byte* snd, uint flags);
}

/// <summary>16-bit handle values for real (pointer-sized) Windows handles.</summary>
public static class H
{
    static readonly IntPtr[] tab = new IntPtr[0x10000];
    static readonly Dictionary<IntPtr, uint> rev = new();
    static uint next = 0x100;

    public static uint To16(IntPtr p)
    {
        if (p == IntPtr.Zero) return 0;
        if (rev.TryGetValue(p, out uint v)) return v;
        long raw = p.ToInt64();
        if (raw > 0 && raw < 0x100) return (uint)raw;          // small pseudo-handles (system colours etc.)
        for (int tries = 0; tries < 0xFE00; tries++)
        {
            v = next; next += 2; if (next >= 0xFFF0) next = 0x100;
            if (tab[v] == IntPtr.Zero) { tab[v] = p; rev[p] = v; return v; }
        }
        throw new InvalidOperationException("out of 16-bit handles");
    }
    public static IntPtr From(uint v)
    {
        v &= 0xFFFF;
        if (v == 0) return IntPtr.Zero;
        IntPtr p = tab[v];
        return p != IntPtr.Zero ? p : (IntPtr)v;
    }
    public static void Free(uint v)
    {
        v &= 0xFFFF;
        if (tab[v] != IntPtr.Zero) { rev.Remove(tab[v]); tab[v] = IntPtr.Zero; }
    }
    public static void FreePtr(IntPtr p) { if (rev.TryGetValue(p, out uint v)) Free(v); }
}

/// <summary>Reads Pascal-convention arguments in declaration order.</summary>
public ref struct Args
{
    uint p; readonly uint total;
    public Args(uint totalBytes) { total = totalBytes; p = sp + 4 + totalBytes; }
    public uint W() { p -= 2; return r16(ss, p); }
    public int I() { p -= 2; return (short)r16(ss, p); }
    public uint L() { p -= 4; return r32(ss, p); }
    public IntPtr Hnd() => H.From(W());
    public string S() => Imp.Str(L());
    /// <summary>False when a callback made during this call unwound past it (C++ exception): the stack and
    /// registers already belong to the catch block, so the thunk must not touch them.</summary>
    bool Done()
    {
        if (Host.Check()) return false;
        if (p != sp + 4) throw new InvalidOperationException("thunk argument size mismatch");
        sp = sp + 4 + total; return true;
    }
    public void Ret() { Done(); }
    public void Ret(uint v) { if (Done()) ax = v; }
    public void Ret(bool v) { if (Done()) ax = v ? 1u : 0u; }
    public void Ret32(uint v) { if (Done()) { ax = v; dx = v >> 16; } }
    public void RetH(IntPtr h) { if (Done()) ax = H.To16(h); }
}

/// <summary>16-bit code inside a callback returned to an address outside the callback (C++ unwinding).</summary>
public sealed class NonLocalJump : Exception { public uint Target; public NonLocalJump(uint t) : base($"non-local jump to {t >> 16:X4}:{t & 0xFFFF:X4}") { Target = t; } }

public static unsafe class Call
{
    public static uint ScratchSel; static uint scratchTop;

    public static uint ScratchMark() => scratchTop;
    public static void ScratchRelease(uint mark) => scratchTop = mark;
    /// <summary>Temporary 16-bit memory valid until the matching ScratchRelease.</summary>
    public static uint Scratch(int bytes)
    {
        if (ScratchSel == 0) ScratchSel = Mem16.Alloc(0x10000);
        uint at = scratchTop; scratchTop = (uint)((scratchTop + bytes + 1) & ~1);
        if (scratchTop > 0xFFF0) throw new InvalidOperationException("scratch overflow");
        new Span<byte>(lin(ScratchSel, at), bytes).Clear();
        return (ScratchSel << 16) | at;
    }
    public static uint ScratchStr(string s)
    {
        if (s == null) return 0;
        uint f = Scratch(s.Length + 1); byte* p = Imp.Ptr(f);
        for (int i = 0; i < s.Length; i++) p[i] = (byte)s[i];
        return f;
    }

    /// <summary>Calls a 16-bit Pascal far function; each argument is (value, isLong).</summary>
    public static uint Far(uint proc, params (uint v, bool l)[] args)
    {
        uint seax = eax, sebx = ebx, secx = ecx, sedx = edx, sesi = esi, sedi = edi, sebp = ebp, sesp = esp, sds = ds, ses = es;
        bool sdf = df; uint sra = ra;
        foreach (var a in args) { if (a.l) push32(a.v); else push16(a.v); }
        push16(0); push16(0);           // return address (never used: returning pops it)
        ds = es = Prog.DataSel; ax = Prog.DataSel; df = false;
        uint r;
        try
        {
            CallFar(proc >> 16, proc & 0xFFFF); r = (dx << 16) | ax;
            if (ra != 0) throw new NonLocalJump(ra);    // unwinding continues in the code that called into Windows
        }
        catch (NonLocalJump) { throw; }
        catch { esp = sesp; ebp = sebp; ds = sds; es = ses; throw; }
        ra = sra;       // the callback's own return must not look like a jump to the code that called into Windows
        eax = seax; ebx = sebx; ecx = secx; edx = sedx; esi = sesi; edi = sedi; ebp = sebp; esp = sesp; ds = sds; es = ses; df = sdf;
        return r;
    }
}
