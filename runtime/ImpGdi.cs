// Win16 GDI and WinG imports, bridged to real GDI. Bitmap bits and BITMAPINFO structures live in
// the emulated address space, which is real memory, so they are passed straight through.
using System;
using System.Linq;
using static Recomp.Cpu;

namespace Recomp;

public static unsafe partial class Imp
{
    static void* P(uint far) => far == 0 ? null : Ptr(far);
    public static (uint sel, uint size) BigBuffer;
    /// <summary>Counts how often each palette index occurs in the full-screen buffer (diagnostics).</summary>
    public static string BufferIndexUsage()
    {
        if (BigBuffer.sel == 0) return "no buffer";
        var n = new long[256];
        byte* b = lin(BigBuffer.sel, 0);
        for (uint i = 0; i < BigBuffer.size; i++) n[b[i]]++;
        return string.Join(" ", System.Linq.Enumerable.Range(0, 256).Where(i => n[i] > 0).Select(i => $"{i}:{n[i]}"));
    }

    public static void GDI_1() { var a = new Args(6); IntPtr dc = a.Hnd(); a.Ret32(W.SetBkColor(dc, a.L())); }
    public static void GDI_2() { var a = new Args(4); IntPtr dc = a.Hnd(); a.Ret((uint)W.SetBkMode(dc, a.I())); }
    public static void GDI_76() { var a = new Args(2); a.Ret((uint)W.GetBkMode(a.Hnd())); }
    public static void GDI_9() { var a = new Args(6); IntPtr dc = a.Hnd(); a.Ret32(W.SetTextColor(dc, a.L())); }
    public static void GDI_13()         // SetViewportOrg
    {
        var a = new Args(6); IntPtr dc = a.Hnd(); int x = a.I(), y = a.I(); POINT o;
        W.SetViewportOrgEx(dc, x, y, &o);
        a.Ret32((uint)(ushort)o.x | ((uint)(ushort)o.y << 16));
    }
    public static void GDI_480()        // SetViewportOrgEx
    {
        var a = new Args(10); IntPtr dc = a.Hnd(); int x = a.I(), y = a.I(); uint lp = a.L(); POINT o;
        bool ok = W.SetViewportOrgEx(dc, x, y, &o);
        if (lp != 0) { short* p = (short*)Ptr(lp); p[0] = (short)o.x; p[1] = (short)o.y; }
        a.Ret(ok);
    }
    public static void GDI_19() { var a = new Args(6); IntPtr dc = a.Hnd(); int x = a.I(), y = a.I(); a.Ret(W.LineTo(dc, x, y)); }
    public static void GDI_20()         // MoveTo
    {
        var a = new Args(6); IntPtr dc = a.Hnd(); int x = a.I(), y = a.I(); POINT o;
        W.MoveToEx(dc, x, y, &o);
        a.Ret32((uint)(ushort)o.x | ((uint)(ushort)o.y << 16));
    }
    public static void GDI_24() { var a = new Args(10); IntPtr dc = a.Hnd(); int l = a.I(), t = a.I(), r = a.I(), b = a.I(); a.Ret(W.Ellipse(dc, l, t, r, b)); }
    public static void GDI_27() { var a = new Args(10); IntPtr dc = a.Hnd(); int l = a.I(), t = a.I(), r = a.I(), b = a.I(); a.Ret(W.Rectangle(dc, l, t, r, b)); }
    public static void GDI_29() { var a = new Args(14); IntPtr dc = a.Hnd(); int x = a.I(), y = a.I(), w = a.I(), h = a.I(); uint rop = a.L(); a.Ret(W.PatBlt(dc, x, y, w, h, rop)); }
    public static void GDI_34()         // BitBlt
    {
        var a = new Args(20); IntPtr d = a.Hnd(); int x = a.I(), y = a.I(), w = a.I(), h = a.I(); IntPtr s = a.Hnd(); int xs = a.I(), ys = a.I(); uint rop = a.L();
        if (Desktop.IsDesktopDc(s) && !Desktop.IsDesktopDc(d)) { Desktop.FillKey(d, x, y, w, h); a.Ret(true); return; }
        if (Desktop.IsDesktopDc(d) && rop == 0x00CC0020 && Desktop.Blit(d, x, y, w, h, s, xs, ys, w, h)) { a.Ret(true); return; }
        a.Ret(W.BitBlt(d, x, y, w, h, s, xs, ys, rop));
    }
    public static void GDI_35()         // StretchBlt
    {
        var a = new Args(24); IntPtr d = a.Hnd(); int x = a.I(), y = a.I(), w = a.I(), h = a.I(); IntPtr s = a.Hnd(); int xs = a.I(), ys = a.I(), ws = a.I(), hs = a.I(); uint rop = a.L();
        if (Desktop.IsDesktopDc(s) && !Desktop.IsDesktopDc(d)) { Desktop.FillKey(d, x, y, w, h); a.Ret(true); return; }
        if (Desktop.IsDesktopDc(d) && rop == 0x00CC0020 && Desktop.Blit(d, x, y, w, h, s, xs, ys, ws, hs)) { a.Ret(true); return; }
        W.SetStretchBltMode(d, 3);
        a.Ret(W.StretchBlt(d, x, y, w, h, s, xs, ys, ws, hs, rop));
    }
    public static void GDI_36()         // Polygon
    {
        var a = new Args(8); IntPtr dc = a.Hnd(); short* p = (short*)Ptr(a.L()); int n = a.I();
        POINT* pts = stackalloc POINT[Math.Max(n, 1)];
        for (int i = 0; i < n; i++) { pts[i].x = p[i * 2]; pts[i].y = p[i * 2 + 1]; }
        a.Ret(W.Polygon(dc, pts, n));
    }
    public static void GDI_45() { var a = new Args(4); IntPtr dc = a.Hnd(), o = a.Hnd(); a.RetH(W.SelectObject(dc, o)); }
    public static void GDI_51() { var a = new Args(6); IntPtr dc = a.Hnd(); int w = a.I(), h = a.I(); a.RetH(W.CreateCompatibleBitmap(dc, w, h)); }
    public static void GDI_52() { var a = new Args(2); a.RetH(W.CreateCompatibleDC(a.Hnd())); }
    public static void GDI_153()        // CreateIC
    {
        var a = new Args(16); string drv = a.S(); a.L(); a.L(); a.L();
        Host.Log($"CreateIC(\"{drv}\")");
        a.RetH(W.CreateCompatibleDC(IntPtr.Zero));
    }
    public static void GDI_56()         // CreateFont
    {
        var a = new Args(30); int h = a.I(), w = a.I(), esc = a.I(), ori = a.I(), weight = a.I();
        uint it = a.W() & 0xFF, ul = a.W() & 0xFF, so = a.W() & 0xFF, cs = a.W() & 0xFF, op = a.W() & 0xFF, cp = a.W() & 0xFF, q = a.W() & 0xFF, pf = a.W() & 0xFF;
        string face = a.S();
        a.RetH(W.CreateFontA(h, w, esc, ori, weight, it, ul, so, cs, op, cp, q, pf, face));
    }
    public static void GDI_61() { var a = new Args(8); int st = a.I(), w = a.I(); a.RetH(W.CreatePen(st, w, a.L())); }
    public static void GDI_66() { var a = new Args(4); a.RetH(W.CreateSolidBrush(a.L())); }
    public static void GDI_68() { var a = new Args(2); uint h = a.W(); bool ok = W.DeleteDC(H.From(h)); H.Free(h); a.Ret(ok); }
    public static void GDI_69() { var a = new Args(2); uint h = a.W(); Desktop.KeyBitmaps.Remove(Desktop.Low(H.From(h))); bool ok = W.DeleteObject(H.From(h)); if (ok) H.Free(h); a.Ret(ok); }
    public static void GDI_87() { var a = new Args(2); a.RetH(W.GetStockObject(a.I())); }
    public static void GDI_80()         // GetDeviceCaps
    {
        var a = new Args(4); IntPtr dc = a.Hnd(); int i = a.I();
        int r = W.GetDeviceCaps(dc, i);
        if (Desktop.Enabled && (i == 8 || i == 10)) { var wa = Desktop.WorkArea; r = i == 8 ? wa.r - wa.l : wa.b - wa.t; }
        Host.Log($"GetDeviceCaps({i}) -> {r}");
        a.Ret((uint)r & 0xFFFF);
    }
    public static void GDI_82()         // GetObject
    {
        var a = new Args(8); IntPtr o = a.Hnd(); int n = a.I(); uint lp = a.L();
        uint type = W.GetObjectType(o); int r = 0;
        if (type == 7)      // bitmap
        {
            BITMAP bm; r = W.GetObjectA(o, sizeof(BITMAP), &bm);
            if (r != 0 && n >= 14)
            {
                short* p = (short*)Ptr(lp); p[0] = 0; p[1] = (short)bm.bmWidth; p[2] = (short)bm.bmHeight; p[3] = (short)bm.bmWidthBytes;
                ((byte*)p)[8] = (byte)bm.bmPlanes; ((byte*)p)[9] = (byte)bm.bmBitsPixel; *(uint*)((byte*)p + 10) = 0;
                r = 14;
            }
        }
        else if (type == 5) { ushort cnt; r = W.GetObjectA(o, 2, &cnt); if (r != 0 && n >= 2) *(ushort*)Ptr(lp) = cnt; }   // palette
        else Host.Log($"GetObject on type {type} (not converted)");
        a.Ret((uint)r);
    }
    public static void GDI_91()         // GetTextExtent
    {
        var a = new Args(8); IntPtr dc = a.Hnd(); uint s = a.L(); int n = a.I();
        W.GetTextExtentPoint32A(dc, Ptr(s), n, out SIZE sz);
        a.Ret32((uint)(ushort)sz.cx | ((uint)(ushort)sz.cy << 16));
    }
    public static void GDI_93()         // GetTextMetrics
    {
        var a = new Args(6); IntPtr dc = a.Hnd(); uint lp = a.L();
        bool ok = W.GetTextMetricsA(dc, out TEXTMETRIC t);
        short* p = (short*)Ptr(lp); byte* b = (byte*)p;
        p[0] = (short)t.Height; p[1] = (short)t.Ascent; p[2] = (short)t.Descent; p[3] = (short)t.IntLead; p[4] = (short)t.ExtLead;
        p[5] = (short)t.AveCharWidth; p[6] = (short)t.MaxCharWidth; p[7] = (short)t.Weight;
        b[16] = t.Italic; b[17] = t.Underlined; b[18] = t.StruckOut; b[19] = t.First; b[20] = t.Last; b[21] = t.Default; b[22] = t.Break; b[23] = t.Pitch; b[24] = t.CharSet;
        *(short*)(b + 25) = (short)t.Overhang; *(short*)(b + 27) = (short)t.AspX; *(short*)(b + 29) = (short)t.AspY;
        a.Ret(ok);
    }

    // ---- palettes and DIBs ----
    public static void GDI_360()        // CreatePalette (also notes the game's colour for the desktop-mode transparent slot)
    {
        var a = new Args(4); uint lp = a.L();
        byte* src = Ptr(lp); int n = *(ushort*)(src + 2);
        byte* pal = stackalloc byte[4 + Math.Max(n, 1) * 4];
        Buffer.MemoryCopy(src, pal, 4 + n * 4, 4 + n * 4);
        if (n > Desktop.KeyIndex)
        {
            byte* e = pal + 4 + Desktop.KeyIndex * 4;
            Desktop.SlotRgb = (uint)(e[0] << 16 | e[1] << 8 | e[2]);
        }
        IntPtr p = W.CreatePalette(pal);
        Host.Log($"CreatePalette({n} entries) -> {H.To16(p):X}");
        a.RetH(p);
    }
    public static void GDI_374() { var a = new Args(2); a.Ret(W.GetSystemPaletteUse(a.Hnd())); }
    public static void GDI_375()        // GetSystemPaletteEntries
    {
        var a = new Args(10); IntPtr dc = a.Hnd(); uint start = a.W(), n = a.W(), lp = a.L();
        uint r = W.GetSystemPaletteEntries(dc, start, n, P(lp));
        if (r == 0 && lp != 0)
        {
            // true-colour desktop: hand back the standard 20 static colours and black for the rest
            IntPtr def = W.GetStockObject(15);
            byte* p = Ptr(lp);
            for (uint i = 0; i < n; i++)
            {
                uint idx = start + i; uint e = 0;
                if (idx < 10) W.GetPaletteEntries(def, idx, 1, &e); else if (idx >= 246 && idx < 256) W.GetPaletteEntries(def, idx - 236, 1, &e);
                *(uint*)(p + i * 4) = e;
            }
            r = n;
        }
        a.Ret(r);
    }
    const int KeyedSize = 8;
    static byte* Keyed(uint bmi, uint usage, byte* tmp) => (byte*)P(bmi);

    public static void GDI_439()        // StretchDIBits
    {
        var a = new Args(28); IntPtr dc = a.Hnd(); int x = a.I(), y = a.I(), w = a.I(), h = a.I(), xs = a.I(), ys = a.I(), ws = a.I(), hs = a.I();
        uint bits = a.L(), bmi = a.L(), usage = a.W(), rop = a.L();
        W.SetStretchBltMode(dc, 3);
        byte* tmp = stackalloc byte[KeyedSize]; byte* info = Keyed(bmi, usage, tmp);
        a.Ret((uint)W.StretchDIBits(dc, x, y, w, h, xs, ys, ws, hs, P(bits), info, usage, rop) & 0xFFFF);
    }
    public static void GDI_441()        // GetDIBits
    {
        var a = new Args(18); IntPtr dc = a.Hnd(); uint bmp16 = a.W(); IntPtr bmp = H.From(bmp16); uint start = a.W(), lines = a.W(), bits = a.L(), bmi = a.L(), usage = a.W();
        if (Host.Trace) Host.Log($"GetDIBits(bmp {bmp16:X4}={Desktop.Low(bmp):X8} keyed {Desktop.KeyBitmaps.Contains(Desktop.Low(bmp))} [{string.Join(",", System.Linq.Enumerable.Select(Desktop.KeyBitmaps, k => k.ToString("X8")))}], lines {lines}, bits {bits:X8}, hdr {(bmi != 0 ? *(int*)Ptr(bmi) : 0)} bpp {(bmi != 0 ? *(ushort*)(Ptr(bmi) + 14) : 0)})");
        if (Desktop.Enabled && Desktop.KeyBitmaps.Contains(Desktop.Low(bmp)) && bits != 0 && bmi != 0 && *(int*)Ptr(bmi) == 40)
        {
            // The game converts the "screen grab" to its palette itself. Hand it the transparent slot's own
            // colour (or the slot itself, for an 8-bit request) so every background pixel lands on that slot.
            byte* bi = Ptr(bmi); int bw = *(int*)(bi + 4), bh = Math.Abs(*(int*)(bi + 8)), bpp = *(ushort*)(bi + 14);
            if (bpp == 8 || bpp == 24 || bpp == 32)
            {
                int stride = ((bw * bpp + 31) / 32) * 4;
                uint n = Math.Min(lines, (uint)Math.Max(0, bh - (int)start));
                byte* o = Ptr(bits);
                byte cr = (byte)(Desktop.SlotRgb >> 16), cg = (byte)(Desktop.SlotRgb >> 8), cb = (byte)Desktop.SlotRgb;
                for (uint row = 0; row < n; row++)
                {
                    byte* line = o + row * stride;
                    if (bpp == 8) new Span<byte>(line, bw).Fill((byte)Desktop.KeyIndex);
                    else for (int x = 0; x < bw; x++) { byte* px = line + x * (bpp / 8); px[0] = cb; px[1] = cg; px[2] = cr; if (bpp == 32) px[3] = 0; }
                }
                Host.Log($"  desktop mode: {n} background lines ({bpp}-bit) set to the transparent slot's colour");
                a.Ret(n); return;
            }
        }
        byte* tmp = stackalloc byte[KeyedSize]; byte* info = Keyed(bmi, usage, tmp);
        // GDI picks the 256-colour indexes from the palette selected into the DC, which may still be the
        // default one; select a palette made from the caller's colour table so indexes match its table.
        IntPtr pal = IntPtr.Zero, oldPal = IntPtr.Zero;
        if (info != null && usage == 0 && bits != 0 && *(int*)info == 40 && *(ushort*)(info + 14) == 8)
        {
            int n = *(int*)(info + 32); if (n == 0 || n > 256) n = 256;
            byte* lp = stackalloc byte[4 + 256 * 4];
            *(ushort*)lp = 0x300; *(ushort*)(lp + 2) = (ushort)n;
            for (int i = 0; i < n; i++)
            {
                byte* q = info + 40 + i * 4; byte* e = lp + 4 + i * 4;
                e[0] = q[2]; e[1] = q[1]; e[2] = q[0]; e[3] = 0;
            }
            pal = W.CreatePalette(lp);
            if (pal != IntPtr.Zero) oldPal = W.SelectPalette(dc, pal, true);
        }
        int r = W.GetDIBits(dc, bmp, start, lines, P(bits), info, usage);
        if (pal != IntPtr.Zero) { W.SelectPalette(dc, oldPal, true); W.DeleteObject(pal); }
        a.Ret((uint)r & 0xFFFF);
    }
    public static void GDI_442()        // CreateDIBitmap
    {
        var a = new Args(20); IntPtr dc = a.Hnd(); uint hdr = a.L(), init = a.L(), bits = a.L(), bmi = a.L(), usage = a.W();
        a.RetH(W.CreateDIBitmap(dc, P(hdr), init, P(bits), P(bmi), usage));
    }
    public static void GDI_443()        // SetDIBitsToDevice
    {
        var a = new Args(26); IntPtr dc = a.Hnd(); int x = a.I(), y = a.I(); uint w = a.W(), h = a.W(); int xs = a.I(), ys = a.I(); uint start = a.W(), lines = a.W();
        uint bits = a.L(), bmi = a.L(), usage = a.W();
        byte* tmp = stackalloc byte[KeyedSize]; byte* info = Keyed(bmi, usage, tmp);
        a.Ret((uint)W.SetDIBitsToDevice(dc, x, y, w, h, xs, ys, start, lines, P(bits), info, usage) & 0xFFFF);
    }

    // ---- WinG ----
    public static void WING_1001() { Host.Log("WinGCreateDC"); Ret(0, H.To16(W.CreateCompatibleDC(IntPtr.Zero))); }
    public static void WING_1002()      // WinGRecommendDIBFormat(lpBITMAPINFO)
    {
        var a = new Args(4); byte* p = Ptr(a.L());
        *(int*)p = 40; *(int*)(p + 4) = 1; *(int*)(p + 8) = -1;        // top-down
        *(ushort*)(p + 12) = 1; *(ushort*)(p + 14) = 8; *(int*)(p + 16) = 0;
        *(int*)(p + 20) = 0; *(int*)(p + 24) = 0; *(int*)(p + 28) = 0; *(int*)(p + 32) = 0; *(int*)(p + 36) = 0;
        a.Ret(1);
    }
    public static void WING_1003()      // WinGCreateBitmap(hdc, lpBITMAPINFO, lplpBits)
    {
        var a = new Args(10); IntPtr dc = a.Hnd(); uint bmi = a.L(), lplp = a.L();
        byte* p = Ptr(bmi); int w = *(int*)(p + 4), h = *(int*)(p + 8), bpp = *(ushort*)(p + 14);
        uint size = (uint)(((w * bpp + 31) / 32) * 4 * Math.Abs(h));
        uint sel = Mem16.Alloc(size);
        // the DIB section is created directly over the emulated memory, so the game and GDI share the pixels
        IntPtr bmp = W.CreateDIBSection(dc, p, 0, out IntPtr bits, Cpu.MemSection, (sel >> 3) << 16);
        if (h < 0 && bmp != IntPtr.Zero) Desktop.TopDownBitmaps.Add(Desktop.Low(bmp));
        Host.Log($"WinGCreateBitmap({w}x{h}x{bpp}) -> {H.To16(bmp):X}, bits {sel:X4}:0000{(bmp == IntPtr.Zero ? " FAILED" : "")}");
        if (Host.Trace && bpp == 8)
        {
            uint* ct = (uint*)(p + *(int*)p);
            var seen = new System.Collections.Generic.Dictionary<uint, int>(); var dups = new System.Text.StringBuilder();
            for (int i = 0; i < 256; i++) { uint c = ct[i] & 0xFFFFFF; if (seen.TryGetValue(c, out int f)) dups.Append($" {i}={f}"); else seen[c] = i; }
            Host.Log($"  colour table duplicates:{dups}  first16: {string.Join(" ", System.Linq.Enumerable.Range(0, 16).Select(i => (ct[i] & 0xFFFFFF).ToString("X6")))}  last10: {string.Join(" ", System.Linq.Enumerable.Range(246, 10).Select(i => (ct[i] & 0xFFFFFF).ToString("X6")))}");
            if (w >= 640 && h != 0 && Math.Abs(h) >= 480) BigBuffer = (sel, (uint)(((w * bpp + 31) / 32) * 4 * Math.Abs(h)));
        }
        if (lplp != 0) *(uint*)Ptr(lplp) = sel << 16;
        a.RetH(bmp);
    }
    public static void WING_1009()      // WinGStretchBlt
    {
        var a = new Args(20); IntPtr d = a.Hnd(); int x = a.I(), y = a.I(), w = a.I(), h = a.I(); IntPtr s = a.Hnd(); int xs = a.I(), ys = a.I(), ws = a.I(), hs = a.I();
        if (Desktop.IsDesktopDc(d) && Desktop.Blit(d, x, y, w, h, s, xs, ys, ws, hs)) { a.Ret(true); return; }
        W.GdiFlush(); W.SetStretchBltMode(d, 3);
        a.Ret(W.StretchBlt(d, x, y, w, h, s, xs, ys, ws, hs, 0x00CC0020));
    }
}
