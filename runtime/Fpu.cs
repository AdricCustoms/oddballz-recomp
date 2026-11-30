// x87 floating point, interpreted from the original opcode bytes (values held as doubles).
using System;
using static Recomp.Cpu;

namespace Recomp;

public static unsafe class Fpu
{
    static readonly double[] st = new double[8];
    static int top;
    static uint cw = 0x037F, sw;

    static ref double ST(int i) => ref st[(top + i) & 7];
    static void Push(double v) { top = (top - 1) & 7; st[top] = v; }
    static double Pop() { double v = st[top]; top = (top + 1) & 7; return v; }
    public static void Init() { top = 0; cw = 0x037F; sw = 0; }
    static uint Status => (sw & 0xC7FF) | ((uint)top << 11);

    static void Compare(double a, double b)
    {
        sw &= ~0x4500u;
        if (double.IsNaN(a) || double.IsNaN(b)) sw |= 0x4500;
        else if (a < b) sw |= 0x0100;
        else if (a == b) sw |= 0x4000;
    }
    static double Round(double v)
    {
        switch ((cw >> 10) & 3)
        {
            case 0: return Math.Round(v, MidpointRounding.ToEven);
            case 1: return Math.Floor(v);
            case 2: return Math.Ceiling(v);
            default: return Math.Truncate(v);
        }
    }
    static long ToInt(double v, long min, long max, long indefinite)
    {
        double r = Round(v);
        if (double.IsNaN(r) || r < min || r > max) return indefinite;
        return (long)r;
    }
    static double Arith(int k, double a, double b)
    {
        switch (k)
        {
            case 0: return a + b;
            case 1: return a * b;
            case 4: return a - b;
            case 5: return b - a;
            case 6: return a / b;
            default: return b / a;
        }
    }
    static double Load80(byte* p)
    {
        ulong m = *(ulong*)p; int se = *(ushort*)(p + 8);
        int e = se & 0x7FFF; bool neg = (se & 0x8000) != 0;
        double v;
        if (e == 0 && m == 0) v = 0;
        else if (e == 0x7FFF) v = (m << 1) == 0 ? double.PositiveInfinity : double.NaN;
        else v = Math.ScaleB((double)m, e - 16383 - 63);
        return neg ? -v : v;
    }
    static void Store80(byte* p, double v)
    {
        long bits = BitConverter.DoubleToInt64Bits(v);
        bool neg = bits < 0; int e = (int)((bits >> 52) & 0x7FF); ulong f = (ulong)bits & 0xFFFFFFFFFFFFFUL;
        ulong m; int se;
        if (e == 0 && f == 0) { m = 0; se = 0; }
        else if (e == 0x7FF) { m = 0x8000000000000000UL | (f << 11); se = 0x7FFF; }
        else if (e == 0) { int sh = System.Numerics.BitOperations.LeadingZeroCount(f); m = f << sh; se = 16383 - 1022 - (sh - 11); }
        else { m = 0x8000000000000000UL | (f << 11); se = e - 1023 + 16383; }
        *(ulong*)p = m; *(ushort*)(p + 8) = (ushort)(se | (neg ? 0x8000 : 0));
    }

    public static void Mem(int op, int modrm, byte* p)
    {
        int k = (modrm >> 3) & 7;
        switch (op)
        {
            case 0xD8: case 0xDC: case 0xDA: case 0xDE:
                {
                    double v = op == 0xD8 ? *(float*)p : op == 0xDC ? *(double*)p : op == 0xDA ? *(int*)p : *(short*)p;
                    if (k == 2) Compare(ST(0), v);
                    else if (k == 3) { Compare(ST(0), v); Pop(); }
                    else ST(0) = Arith(k, ST(0), v);
                    return;
                }
            case 0xD9:
                switch (k)
                {
                    case 0: Push(*(float*)p); return;
                    case 2: *(float*)p = (float)ST(0); return;
                    case 3: *(float*)p = (float)Pop(); return;
                    case 4: cw = *(ushort*)p; sw = *(ushort*)(p + 2); top = (int)(sw >> 11) & 7; return;      // fldenv
                    case 5: cw = *(ushort*)p; return;
                    case 6: *(ushort*)p = (ushort)cw; *(ushort*)(p + 2) = (ushort)Status; *(ushort*)(p + 4) = 0; return; // fnstenv (14 bytes)
                    case 7: *(ushort*)p = (ushort)cw; return;
                }
                break;
            case 0xDB:
                switch (k)
                {
                    case 0: Push(*(int*)p); return;
                    case 2: *(int*)p = (int)ToInt(ST(0), int.MinValue, int.MaxValue, int.MinValue); return;
                    case 3: *(int*)p = (int)ToInt(Pop(), int.MinValue, int.MaxValue, int.MinValue); return;
                    case 5: Push(Load80(p)); return;
                    case 7: Store80(p, Pop()); return;
                }
                break;
            case 0xDD:
                switch (k)
                {
                    case 0: Push(*(double*)p); return;
                    case 2: *(double*)p = ST(0); return;
                    case 3: *(double*)p = Pop(); return;
                    case 4:     // frstor (94 bytes, 16-bit format)
                        cw = *(ushort*)p; sw = *(ushort*)(p + 2); top = (int)(sw >> 11) & 7;
                        for (int i = 0; i < 8; i++) ST(i) = Load80(p + 14 + i * 10);
                        return;
                    case 6:     // fnsave
                        *(ushort*)p = (ushort)cw; *(ushort*)(p + 2) = (ushort)Status; *(ushort*)(p + 4) = 0;
                        for (int i = 0; i < 8; i++) Store80(p + 14 + i * 10, ST(i));
                        Init();
                        return;
                    case 7: *(ushort*)p = (ushort)Status; return;
                }
                break;
            case 0xDF:
                switch (k)
                {
                    case 0: Push(*(short*)p); return;
                    case 2: *(short*)p = (short)ToInt(ST(0), short.MinValue, short.MaxValue, short.MinValue); return;
                    case 3: *(short*)p = (short)ToInt(Pop(), short.MinValue, short.MaxValue, short.MinValue); return;
                    case 5: Push(*(long*)p); return;
                    case 7: *(long*)p = ToInt(Pop(), long.MinValue, long.MaxValue, long.MinValue); return;
                }
                break;
        }
        throw new Unimpl($"x87 {op:X2} /{k} mem");
    }

    public static void Reg(int op, int modrm)
    {
        int i = modrm & 7, k = (modrm >> 3) & 7;
        switch (op)
        {
            case 0xD8:
                if (k == 2) Compare(ST(0), ST(i));
                else if (k == 3) { Compare(ST(0), ST(i)); Pop(); }
                else ST(0) = Arith(k, ST(0), ST(i));
                return;
            case 0xDC:
                switch (k)
                {
                    case 0: ST(i) += ST(0); return;
                    case 1: ST(i) *= ST(0); return;
                    case 2: Compare(ST(0), ST(i)); return;
                    case 3: Compare(ST(0), ST(i)); Pop(); return;
                    case 4: ST(i) = ST(0) - ST(i); return;
                    case 5: ST(i) = ST(i) - ST(0); return;
                    case 6: ST(i) = ST(0) / ST(i); return;
                    default: ST(i) = ST(i) / ST(0); return;
                }
            case 0xDE:
                if (modrm == 0xD9) { Compare(ST(0), ST(1)); Pop(); Pop(); return; }
                switch (k)
                {
                    case 0: ST(i) += ST(0); break;
                    case 1: ST(i) *= ST(0); break;
                    case 4: ST(i) = ST(0) - ST(i); break;
                    case 5: ST(i) = ST(i) - ST(0); break;
                    case 6: ST(i) = ST(0) / ST(i); break;
                    case 7: ST(i) = ST(i) / ST(0); break;
                    default: throw new Unimpl($"x87 DE {modrm:X2}");
                }
                Pop();
                return;
            case 0xD9:
                if (k == 0) { double v = ST(i); Push(v); return; }
                if (k == 1) { double t = ST(0); ST(0) = ST(i); ST(i) = t; return; }
                switch (modrm)
                {
                    case 0xD0: return;
                    case 0xE0: ST(0) = -ST(0); return;
                    case 0xE1: ST(0) = Math.Abs(ST(0)); return;
                    case 0xE4: Compare(ST(0), 0); return;
                    case 0xE5:
                        {
                            double v = ST(0); sw &= ~0x4700u;
                            if (double.IsNaN(v)) sw |= 0x0100; else if (double.IsInfinity(v)) sw |= 0x0500; else if (v == 0) sw |= 0x4000; else sw |= 0x0400;
                            if (BitConverter.DoubleToInt64Bits(v) < 0) sw |= 0x0200;
                            return;
                        }
                    case 0xE8: Push(1.0); return;
                    case 0xE9: Push(Math.Log2(10)); return;
                    case 0xEA: Push(Math.Log2(Math.E)); return;
                    case 0xEB: Push(Math.PI); return;
                    case 0xEC: Push(Math.Log10(2)); return;
                    case 0xED: Push(Math.Log(2)); return;
                    case 0xEE: Push(0.0); return;
                    case 0xF0: ST(0) = Math.Pow(2, ST(0)) - 1; return;
                    case 0xF1: { double x = Pop(); ST(0) = ST(0) * Math.Log2(x); return; }
                    case 0xF2: ST(0) = Math.Tan(ST(0)); Push(1.0); sw &= ~0x0400u; return;
                    case 0xF3: { double x = Pop(); ST(0) = Math.Atan2(ST(0), x); return; }
                    case 0xF4:
                        {
                            double v = ST(0); int e = v == 0 ? 0 : Math.ILogB(v);
                            ST(0) = e; Push(v == 0 ? 0 : Math.ScaleB(v, -e)); return;
                        }
                    case 0xF5: ST(0) = Math.IEEERemainder(ST(0), ST(1)); sw &= ~0x0400u; return;
                    case 0xF6: top = (top - 1) & 7; return;
                    case 0xF7: top = (top + 1) & 7; return;
                    case 0xF8:
                        {
                            double a = ST(0), b = ST(1); double q = Math.Truncate(a / b);
                            ST(0) = a - q * b;
                            long iq = (long)Math.Abs(q); sw &= ~0x4700u;
                            if ((iq & 1) != 0) sw |= 0x0200; if ((iq & 2) != 0) sw |= 0x4000; if ((iq & 4) != 0) sw |= 0x0100;
                            return;
                        }
                    case 0xF9: { double x = Pop(); ST(0) = ST(0) * Math.Log2(x + 1); return; }
                    case 0xFA: ST(0) = Math.Sqrt(ST(0)); return;
                    case 0xFB: { double v = ST(0); ST(0) = Math.Sin(v); Push(Math.Cos(v)); sw &= ~0x0400u; return; }
                    case 0xFC: ST(0) = Round(ST(0)); return;
                    case 0xFD: ST(0) = Math.ScaleB(ST(0), (int)Math.Truncate(ST(1))); return;
                    case 0xFE: ST(0) = Math.Sin(ST(0)); sw &= ~0x0400u; return;
                    case 0xFF: ST(0) = Math.Cos(ST(0)); sw &= ~0x0400u; return;
                }
                break;
            case 0xDA:
                if (modrm == 0xE9) { Compare(ST(0), ST(1)); Pop(); Pop(); return; }
                break;
            case 0xDB:
                if (modrm == 0xE3) { Init(); return; }
                if (modrm == 0xE2) { sw &= 0x7F00; return; }
                if (modrm == 0xE0 || modrm == 0xE1 || modrm == 0xE4) return;
                break;
            case 0xDD:
                switch (k)
                {
                    case 0: return;                                 // ffree
                    case 2: ST(i) = ST(0); return;
                    case 3: ST(i) = ST(0); Pop(); return;
                    case 4: Compare(ST(0), ST(i)); return;
                    case 5: Compare(ST(0), ST(i)); Pop(); return;
                }
                break;
            case 0xDF:
                if (modrm == 0xE0) { ax = Status; return; }
                break;
        }
        throw new Unimpl($"x87 {op:X2} {modrm:X2}");
    }
}
