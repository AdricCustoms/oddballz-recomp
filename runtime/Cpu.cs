// Virtual 16-bit x86 machine state and instruction helpers used by the recompiled code.
// Every value is carried as a uint already masked to its operand size.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Recomp;

public sealed class ExitException : Exception { public int Code; public ExitException(int c) : base("exit " + c) { Code = c; } }
public sealed class Unimpl : Exception { public Unimpl(string s) : base("unimplemented: " + s) { } }

public static unsafe partial class Cpu
{
    public const int NumSel = 4096;
    public static byte* mem;

    // ---- registers ----
    public static uint eax, ebx, ecx, edx, esi, edi, ebp, esp;
    public static uint es, ss, ds, fs, gs;
    public static bool cf, zf, sf, of, af, df;
    static uint pres;   // low byte of the last result, for the parity flag
    public static bool pf { get => (System.Numerics.BitOperations.PopCount(pres & 0xFF) & 1) == 0; set => pres = value ? 0u : 1u; }

    public static uint ax { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => eax & 0xFFFF; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => eax = (eax & 0xFFFF0000) | (value & 0xFFFF); }
    public static uint bx { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => ebx & 0xFFFF; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => ebx = (ebx & 0xFFFF0000) | (value & 0xFFFF); }
    public static uint cx { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => ecx & 0xFFFF; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => ecx = (ecx & 0xFFFF0000) | (value & 0xFFFF); }
    public static uint dx { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => edx & 0xFFFF; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => edx = (edx & 0xFFFF0000) | (value & 0xFFFF); }
    public static uint si { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => esi & 0xFFFF; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => esi = (esi & 0xFFFF0000) | (value & 0xFFFF); }
    public static uint di { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => edi & 0xFFFF; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => edi = (edi & 0xFFFF0000) | (value & 0xFFFF); }
    public static uint bp { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => ebp & 0xFFFF; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => ebp = (ebp & 0xFFFF0000) | (value & 0xFFFF); }
    public static uint sp { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => esp & 0xFFFF; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => esp = (esp & 0xFFFF0000) | (value & 0xFFFF); }
    public static uint al { get => eax & 0xFF; set => eax = (eax & 0xFFFFFF00) | (value & 0xFF); }
    public static uint bl { get => ebx & 0xFF; set => ebx = (ebx & 0xFFFFFF00) | (value & 0xFF); }
    public static uint cl { get => ecx & 0xFF; set => ecx = (ecx & 0xFFFFFF00) | (value & 0xFF); }
    public static uint dl { get => edx & 0xFF; set => edx = (edx & 0xFFFFFF00) | (value & 0xFF); }
    public static uint ah { get => (eax >> 8) & 0xFF; set => eax = (eax & 0xFFFF00FF) | ((value & 0xFF) << 8); }
    public static uint bh { get => (ebx >> 8) & 0xFF; set => ebx = (ebx & 0xFFFF00FF) | ((value & 0xFF) << 8); }
    public static uint ch { get => (ecx >> 8) & 0xFF; set => ecx = (ecx & 0xFFFF00FF) | ((value & 0xFF) << 8); }
    public static uint dh { get => (edx >> 8) & 0xFF; set => edx = (edx & 0xFFFF00FF) | ((value & 0xFF) << 8); }

    // ---- memory: selector index * 64K + offset ----
    public static IntPtr MemSection;    // the memory is a file mapping so GDI DIB sections can be created over it
    public static void InitMemory()
    {
        ulong size = (ulong)NumSel * 65536;
        MemSection = W.CreateFileMappingA((IntPtr)(-1), IntPtr.Zero, 4 /* PAGE_READWRITE */, (uint)(size >> 32), (uint)size, null);
        mem = (byte*)W.MapViewOfFile(MemSection, 0xF001F /* FILE_MAP_ALL_ACCESS */, 0, 0, (UIntPtr)size);
        if (mem == null) throw new OutOfMemoryException("cannot map emulated memory");
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte* lin(uint seg, uint off)
    {
        uint i = seg >> 3;
        if (i >= NumSel || i == 0) BadSel(seg, off);
        return mem + ((i << 16) + (off & 0xFFFF));
    }
    static void BadSel(uint seg, uint off) => throw new InvalidOperationException($"bad selector {seg:X4}:{off:X4}");

    [MethodImpl(MethodImplOptions.AggressiveInlining)] public static uint r8(uint seg, uint off) => *lin(seg, off);
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public static uint r16(uint seg, uint off) => *(ushort*)lin(seg, off);
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public static uint r32(uint seg, uint off) => *(uint*)lin(seg, off);
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public static void w8(uint seg, uint off, uint v) => *lin(seg, off) = (byte)v;
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public static void w16(uint seg, uint off, uint v) => *(ushort*)lin(seg, off) = (ushort)v;
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public static void w32(uint seg, uint off, uint v) => *(uint*)lin(seg, off) = v;

    public static void push16(uint v) { uint s = (sp - 2) & 0xFFFF; sp = s; w16(ss, s, v); }
    public static uint pop16() { uint v = r16(ss, sp); sp = sp + 2; return v; }
    public static void push32(uint v) { uint s = (sp - 4) & 0xFFFF; sp = s; w32(ss, s, v); }
    public static uint pop32() { uint v = r32(ss, sp); sp = sp + 4; return v; }
    public static void pusha() { uint t = sp; push16(ax); push16(cx); push16(dx); push16(bx); push16(t); push16(bp); push16(si); push16(di); }
    public static void popa() { di = pop16(); si = pop16(); bp = pop16(); pop16(); bx = pop16(); dx = pop16(); cx = pop16(); ax = pop16(); }

    // ---- flags ----
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void szp(uint r, uint s) { zf = r == 0; sf = (r & s) != 0; pres = r; }

    public static uint getflags() =>
        (cf ? 1u : 0) | 2u | (pf ? 4u : 0) | (af ? 0x10u : 0) | (zf ? 0x40u : 0) | (sf ? 0x80u : 0) | 0x200u | (df ? 0x400u : 0) | (of ? 0x800u : 0);
    public static void setflags(uint f) { cf = (f & 1) != 0; pf = (f & 4) != 0; af = (f & 0x10) != 0; zf = (f & 0x40) != 0; sf = (f & 0x80) != 0; df = (f & 0x400) != 0; of = (f & 0x800) != 0; }
    public static void lahf() { ah = getflags() & 0xFF; }
    public static void sahf() { uint f = ah; cf = (f & 1) != 0; pf = (f & 4) != 0; af = (f & 0x10) != 0; zf = (f & 0x40) != 0; sf = (f & 0x80) != 0; }

    static uint Add(uint a, uint b, uint c, uint m, uint s)
    {
        ulong t = (ulong)a + b + c; uint r = (uint)t & m;
        cf = t > m; of = ((~(a ^ b)) & (a ^ r) & s) != 0; af = ((a ^ b ^ r) & 0x10) != 0; szp(r, s); return r;
    }
    static uint Sub(uint a, uint b, uint c, uint m, uint s)
    {
        ulong bb = (ulong)b + c; uint r = (uint)((ulong)a - bb) & m;
        cf = a < bb; of = ((a ^ b) & (a ^ r) & s) != 0; af = ((a ^ b ^ r) & 0x10) != 0; szp(r, s); return r;
    }
    static uint Logic(uint r, uint s) { cf = false; of = false; af = false; szp(r, s); return r; }

    public static uint add8(uint a, uint b) => Add(a, b, 0, 0xFF, 0x80);
    public static uint add16(uint a, uint b) => Add(a, b, 0, 0xFFFF, 0x8000);
    public static uint add32(uint a, uint b) => Add(a, b, 0, 0xFFFFFFFF, 0x80000000);
    public static uint adc8(uint a, uint b) => Add(a, b, cf ? 1u : 0, 0xFF, 0x80);
    public static uint adc16(uint a, uint b) => Add(a, b, cf ? 1u : 0, 0xFFFF, 0x8000);
    public static uint adc32(uint a, uint b) => Add(a, b, cf ? 1u : 0, 0xFFFFFFFF, 0x80000000);
    public static uint sub8(uint a, uint b) => Sub(a, b, 0, 0xFF, 0x80);
    public static uint sub16(uint a, uint b) => Sub(a, b, 0, 0xFFFF, 0x8000);
    public static uint sub32(uint a, uint b) => Sub(a, b, 0, 0xFFFFFFFF, 0x80000000);
    public static uint sbb8(uint a, uint b) => Sub(a, b, cf ? 1u : 0, 0xFF, 0x80);
    public static uint sbb16(uint a, uint b) => Sub(a, b, cf ? 1u : 0, 0xFFFF, 0x8000);
    public static uint sbb32(uint a, uint b) => Sub(a, b, cf ? 1u : 0, 0xFFFFFFFF, 0x80000000);
    public static uint and8(uint a, uint b) => Logic(a & b, 0x80);
    public static uint and16(uint a, uint b) => Logic(a & b, 0x8000);
    public static uint and32(uint a, uint b) => Logic(a & b, 0x80000000);
    public static uint or8(uint a, uint b) => Logic(a | b, 0x80);
    public static uint or16(uint a, uint b) => Logic(a | b, 0x8000);
    public static uint or32(uint a, uint b) => Logic(a | b, 0x80000000);
    public static uint xor8(uint a, uint b) => Logic(a ^ b, 0x80);
    public static uint xor16(uint a, uint b) => Logic(a ^ b, 0x8000);
    public static uint xor32(uint a, uint b) => Logic(a ^ b, 0x80000000);

    static uint Inc(uint a, uint m, uint s) { bool c = cf; uint r = Add(a, 1, 0, m, s); cf = c; return r; }
    static uint Dec(uint a, uint m, uint s) { bool c = cf; uint r = Sub(a, 1, 0, m, s); cf = c; return r; }
    public static uint inc8(uint a) => Inc(a, 0xFF, 0x80);
    public static uint inc16(uint a) => Inc(a, 0xFFFF, 0x8000);
    public static uint inc32(uint a) => Inc(a, 0xFFFFFFFF, 0x80000000);
    public static uint dec8(uint a) => Dec(a, 0xFF, 0x80);
    public static uint dec16(uint a) => Dec(a, 0xFFFF, 0x8000);
    public static uint dec32(uint a) => Dec(a, 0xFFFFFFFF, 0x80000000);
    public static uint neg8(uint a) => Sub(0, a, 0, 0xFF, 0x80);
    public static uint neg16(uint a) => Sub(0, a, 0, 0xFFFF, 0x8000);
    public static uint neg32(uint a) => Sub(0, a, 0, 0xFFFFFFFF, 0x80000000);

    // ---- shifts and rotates ----
    static uint Shl(uint a, uint n, int bits)
    {
        n &= 31; if (n == 0) return a;
        uint m = bits == 32 ? 0xFFFFFFFF : (1u << bits) - 1, s = 1u << (bits - 1);
        ulong t = (ulong)a << (int)n; uint r = (uint)t & m;
        cf = ((t >> bits) & 1) != 0; of = ((r & s) != 0) != cf; szp(r, s); return r;
    }
    static uint Shr(uint a, uint n, int bits)
    {
        n &= 31; if (n == 0) return a;
        uint s = 1u << (bits - 1);
        uint r = n >= 32 ? 0 : a >> (int)n;
        cf = ((a >> (int)(n - 1)) & 1) != 0; of = (a & s) != 0; szp(r, s); return r;
    }
    static uint Sar(uint a, uint n, int bits)
    {
        n &= 31; if (n == 0) return a;
        uint m = bits == 32 ? 0xFFFFFFFF : (1u << bits) - 1, s = 1u << (bits - 1);
        long v = bits == 8 ? (sbyte)a : bits == 16 ? (short)a : (int)a;
        uint r = (uint)(v >> (int)n) & m;
        cf = ((v >> (int)(n - 1)) & 1) != 0; of = false; szp(r, s); return r;
    }
    static uint Rol(uint a, uint n, int bits)
    {
        if ((n & 31) == 0) return a;
        uint m = bits == 32 ? 0xFFFFFFFF : (1u << bits) - 1, s = 1u << (bits - 1);
        int k = (int)(n % (uint)bits);
        uint r = k == 0 ? a : ((a << k) | (a >> (bits - k))) & m;
        cf = (r & 1) != 0; of = ((r & s) != 0) != cf; return r;
    }
    static uint Ror(uint a, uint n, int bits)
    {
        if ((n & 31) == 0) return a;
        uint m = bits == 32 ? 0xFFFFFFFF : (1u << bits) - 1, s = 1u << (bits - 1);
        int k = (int)(n % (uint)bits);
        uint r = k == 0 ? a : ((a >> k) | (a << (bits - k))) & m;
        cf = (r & s) != 0; of = ((r & s) != 0) != ((r & (s >> 1)) != 0); return r;
    }
    static uint Rcl(uint a, uint n, int bits)
    {
        n = (n & 31) % (uint)(bits + 1); if (n == 0) return a;
        uint m = bits == 32 ? 0xFFFFFFFF : (1u << bits) - 1, s = 1u << (bits - 1);
        for (uint i = 0; i < n; i++) { bool c = (a & s) != 0; a = ((a << 1) | (cf ? 1u : 0)) & m; cf = c; }
        of = ((a & s) != 0) != cf; return a;
    }
    static uint Rcr(uint a, uint n, int bits)
    {
        n = (n & 31) % (uint)(bits + 1); if (n == 0) return a;
        uint s = 1u << (bits - 1);
        of = ((a & s) != 0) != cf;
        for (uint i = 0; i < n; i++) { bool c = (a & 1) != 0; a = (a >> 1) | (cf ? s : 0); cf = c; }
        return a;
    }
    public static uint shl8(uint a, uint n) => Shl(a, n, 8);
    public static uint shl16(uint a, uint n) => Shl(a, n, 16);
    public static uint shl32(uint a, uint n) => Shl(a, n, 32);
    public static uint shr8(uint a, uint n) => Shr(a, n, 8);
    public static uint shr16(uint a, uint n) => Shr(a, n, 16);
    public static uint shr32(uint a, uint n) => Shr(a, n, 32);
    public static uint sar8(uint a, uint n) => Sar(a, n, 8);
    public static uint sar16(uint a, uint n) => Sar(a, n, 16);
    public static uint sar32(uint a, uint n) => Sar(a, n, 32);
    public static uint rol8(uint a, uint n) => Rol(a, n, 8);
    public static uint rol16(uint a, uint n) => Rol(a, n, 16);
    public static uint rol32(uint a, uint n) => Rol(a, n, 32);
    public static uint ror8(uint a, uint n) => Ror(a, n, 8);
    public static uint ror16(uint a, uint n) => Ror(a, n, 16);
    public static uint ror32(uint a, uint n) => Ror(a, n, 32);
    public static uint rcl8(uint a, uint n) => Rcl(a, n, 8);
    public static uint rcl16(uint a, uint n) => Rcl(a, n, 16);
    public static uint rcl32(uint a, uint n) => Rcl(a, n, 32);
    public static uint rcr8(uint a, uint n) => Rcr(a, n, 8);
    public static uint rcr16(uint a, uint n) => Rcr(a, n, 16);
    public static uint rcr32(uint a, uint n) => Rcr(a, n, 32);
    public static uint shld16(uint a, uint b, uint n)
    {
        n &= 31; if (n == 0) return a; if (n > 16) return a;
        uint t = (a << 16) | b; uint r = ((t << (int)n) >> 16) & 0xFFFF;
        cf = ((a >> (int)(16 - n)) & 1) != 0; of = ((r ^ a) & 0x8000) != 0; szp(r, 0x8000); return r;
    }
    public static uint shrd16(uint a, uint b, uint n)
    {
        n &= 31; if (n == 0) return a; if (n > 16) return a;
        uint t = (b << 16) | a; uint r = (t >> (int)n) & 0xFFFF;
        cf = ((a >> (int)(n - 1)) & 1) != 0; of = ((r ^ a) & 0x8000) != 0; szp(r, 0x8000); return r;
    }
    public static uint shld32(uint a, uint b, uint n)
    {
        n &= 31; if (n == 0) return a;
        uint r = (a << (int)n) | (b >> (int)(32 - n));
        cf = ((a >> (int)(32 - n)) & 1) != 0; of = ((r ^ a) & 0x80000000) != 0; szp(r, 0x80000000); return r;
    }
    public static uint shrd32(uint a, uint b, uint n)
    {
        n &= 31; if (n == 0) return a;
        uint r = (a >> (int)n) | (b << (int)(32 - n));
        cf = ((a >> (int)(n - 1)) & 1) != 0; of = ((r ^ a) & 0x80000000) != 0; szp(r, 0x80000000); return r;
    }

    // ---- multiply / divide ----
    public static void mul8(uint v) { uint r = al * v; ax = r; cf = of = (r & 0xFF00) != 0; }
    public static void mul16(uint v) { uint r = ax * v; ax = r; dx = r >> 16; cf = of = dx != 0; }
    public static void mul32(uint v) { ulong r = (ulong)eax * v; eax = (uint)r; edx = (uint)(r >> 32); cf = of = edx != 0; }
    public static void imul8(uint v) { int r = (sbyte)al * (sbyte)v; ax = (uint)r; cf = of = r != (sbyte)r; }
    public static void imul16(uint v) { int r = (short)ax * (short)v; ax = (uint)r; dx = (uint)r >> 16; cf = of = r != (short)r; }
    public static void imul32(uint v) { long r = (long)(int)eax * (int)v; eax = (uint)r; edx = (uint)(r >> 32); cf = of = r != (int)r; }
    public static uint imul16_2(uint a, uint b) { int r = (short)a * (short)b; cf = of = r != (short)r; return (uint)r & 0xFFFF; }
    public static uint imul32_2(uint a, uint b) { long r = (long)(int)a * (int)b; cf = of = r != (int)r; return (uint)r; }
    static void DivErr() => throw new DivideByZeroException("x86 divide error");
    public static void div8(uint v) { if (v == 0) DivErr(); uint n = ax, q = n / v; if (q > 0xFF) DivErr(); al = q; ah = n % v; }
    public static void div16(uint v) { if (v == 0) DivErr(); uint n = (dx << 16) | ax, q = n / v; if (q > 0xFFFF) DivErr(); ax = q; dx = n % v; }
    public static void div32(uint v) { if (v == 0) DivErr(); ulong n = ((ulong)edx << 32) | eax, q = n / v; if (q > 0xFFFFFFFF) DivErr(); eax = (uint)q; edx = (uint)(n % v); }
    public static void idiv8(uint v) { int d = (sbyte)v; if (d == 0) DivErr(); int n = (short)ax, q = n / d; if (q != (sbyte)q) DivErr(); al = (uint)q; ah = (uint)(n % d); }
    public static void idiv16(uint v) { int d = (short)v; if (d == 0) DivErr(); long n = (int)((dx << 16) | ax), q = n / d; if (q != (short)q) DivErr(); ax = (uint)q; dx = (uint)(n % d); }
    public static void idiv32(uint v) { long d = (int)v; if (d == 0) DivErr(); long n = (long)(((ulong)edx << 32) | eax); long q = n / d; if (q != (int)q) DivErr(); eax = (uint)q; edx = (uint)(n % d); }

    public static uint sx8(uint v) => (uint)(int)(sbyte)v;
    public static uint sx16(uint v) => (uint)(int)(short)v;

    // ---- BCD ----
    public static void aam(uint b) { if (b == 0) DivErr(); uint a = al; ah = a / b; al = a % b; szp(al, 0x80); }
    public static void aad(uint b) { al = (al + ah * b) & 0xFF; ah = 0; szp(al, 0x80); }
    public static void daa()
    {
        uint a = al; bool c = cf;
        if ((a & 0xF) > 9 || af) { al = a + 6; af = true; } else af = false;
        if (a > 0x99 || c) { al = al + 0x60; cf = true; } else cf = false;
        szp(al, 0x80);
    }
    public static void das()
    {
        uint a = al; bool c = cf;
        if ((a & 0xF) > 9 || af) { al = a - 6; af = true; } else af = false;
        if (a > 0x99 || c) { al = al - 0x60; cf = true; } else cf = false;
        szp(al, 0x80);
    }
    public static void aaa() { if ((al & 0xF) > 9 || af) { ax = ax + 0x106; af = cf = true; } else af = cf = false; al = al & 0xF; }
    public static void aas() { if ((al & 0xF) > 9 || af) { ax = ax - 6; ah = ah - 1; af = cf = true; } else af = cf = false; al = al & 0xF; }

    // ---- bit tests (register/immediate bit index only) ----
    public static void bt(uint v, uint n, int bits) { cf = ((v >> (int)(n & (uint)(bits - 1))) & 1) != 0; }

    // ---- string instructions ----
    static uint Step(int n) => df ? (uint)(-n) : (uint)n;
    public static void movs8(uint seg) { w8(es, di, r8(seg, si)); si += Step(1); di += Step(1); }
    public static void movs16(uint seg) { w16(es, di, r16(seg, si)); si += Step(2); di += Step(2); }
    public static void movs32(uint seg) { w32(es, di, r32(seg, si)); si += Step(4); di += Step(4); }
    public static void stos8() { w8(es, di, al); di += Step(1); }
    public static void stos16() { w16(es, di, ax); di += Step(2); }
    public static void stos32() { w32(es, di, eax); di += Step(4); }
    public static void lods8(uint seg) { al = r8(seg, si); si += Step(1); }
    public static void lods16(uint seg) { ax = r16(seg, si); si += Step(2); }
    public static void lods32(uint seg) { eax = r32(seg, si); si += Step(4); }
    public static void scas8() { sub8(al, r8(es, di)); di += Step(1); }
    public static void scas16() { sub16(ax, r16(es, di)); di += Step(2); }
    public static void scas32() { sub32(eax, r32(es, di)); di += Step(4); }
    public static void cmps8(uint seg) { sub8(r8(seg, si), r8(es, di)); si += Step(1); di += Step(1); }
    public static void cmps16(uint seg) { sub16(r16(seg, si), r16(es, di)); si += Step(2); di += Step(2); }
    public static void cmps32(uint seg) { sub32(r32(seg, si), r32(es, di)); si += Step(4); di += Step(4); }

    // ---- indirect control flow ----
    public static readonly Dictionary<uint, Action> Funcs = new();
    public static Action[] Imports = Array.Empty<Action>();
    /// <summary>Where the last executed ret/retf returned to (cs &lt;&lt; 16 | ip). Call sites compare it with
    /// their own address to notice non-local jumps such as C++ exception unwinding.</summary>
    public static uint ra;
    public const uint ImpSel = 0x87;
    public static string[] ImportNames = Array.Empty<string>();
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void CallImp(int i)
    {
        if (TraceImp != null && TraceImp.Contains(i)) TraceCall((uint)i);
        Imports[i]();
    }
    public static HashSet<int> TraceImp;            // RECOMP_TRACEAPI=USER_66,GDI_34,...  logs those calls with their argument words
    static void TraceCall(uint off)
    {
        var sb = new System.Text.StringBuilder("API " + ImportNames[off] + " from " + (r16(ss, sp + 2)).ToString("X4") + ":" + r16(ss, sp).ToString("X4") + " args");
        for (uint i = 0; i < 12; i++) sb.Append(' ').Append(r16(ss, sp + 4 + i * 2).ToString("X4"));
        Host.Log(sb.ToString());
    }
    public const uint NativeFnSel = 0x77;       // far pointers NativeFnSel:n are functions implemented by the host
    public static readonly List<Action> NativeFuncs = new();
    public static uint NativeFar(Action f) { NativeFuncs.Add(f); return (NativeFnSel << 16) | (uint)(NativeFuncs.Count - 1); }

    public static void CallFar(uint seg, uint off)
    {
        if (seg == ImpSel)
        {
            ra = r32(ss, sp);
            if (TraceImp != null && TraceImp.Contains((int)off)) TraceCall(off);
            Imports[off](); return;
        }
        if (seg == NativeFnSel) { ra = r32(ss, sp); NativeFuncs[(int)off](); return; }
        if (Funcs.TryGetValue((seg << 16) | off, out var f)) { f(); return; }
        throw new Unimpl($"call to unknown function {seg:X4}:{off:X4} (seed seg {(seg >> 3) - 0x20} off {off:X4})");
    }
    public static void CallNear(uint cs, uint off) => CallFar(cs, off);
    public static void BadJump(uint cs, uint ip, uint target) => throw new Unimpl($"indirect jump at {cs:X4}:{ip:X4} to {target:X4}");
    public static void Bad(uint cs, uint ip, string what) => throw new Unimpl($"{what} at {cs:X4}:{ip:X4}");

    // ---- protected-mode selector queries (used by C runtimes to validate pointers) ----
    public static uint CodeSelFirst, CodeSelLast;   // module code segments, set by the host
    public static bool SelValid(uint sel) => Mem16.Valid(sel);
    public static uint SelRights(uint sel) => Mem16.IsCode(sel) ? 0xFB00u : 0xF300u;

    public static Action<uint> IntHandler = n => throw new Unimpl($"int {n:X2}h");
    public static void Int(uint n) => IntHandler(n);
}
