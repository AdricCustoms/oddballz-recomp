// 16-bit x86 (8086..386, 16-bit code segments) instruction decoder. C# port of x86.py.
using System;
using System.Collections.Generic;
using System.Linq;

namespace OddEngine;

public sealed class DecodeError : Exception { public DecodeError(string m) : base(m) { } }

public sealed class Operand
{
    public string Kind;          // reg imm rel far mem
    public string Name;          // reg
    public int Size;             // reg imm mem
    public bool SReg;
    public long Val;             // imm rel
    public int FarSeg, Off;      // far
    public string Seg;           // mem
    public List<string> Base;    // mem
    public long Disp;            // mem
    public int Asz;              // mem

    static readonly Dictionary<int, string> SizeName = new() { [8] = "byte", [16] = "word", [32] = "dword", [48] = "fword", [0] = "", [64] = "qword", [80] = "tbyte" };
    public override string ToString()
    {
        switch (Kind)
        {
            case "reg": return Name;
            case "imm": return $"0x{Val:X}";
            case "rel": return $"0x{Val:X4}";
            case "far": return $"{FarSeg:X4}:{Off:X4}";
        }
        var parts = new List<string>(Base);
        if (Disp != 0 || parts.Count == 0) parts.Add($"0x{Disp:X}");
        return $"{SizeName[Size]} ptr {Seg}:[{string.Join("+", parts)}]";
    }
}

public sealed class Insn
{
    public int Ip, Osz, Asz, SizeBytes, Next, Size, Fop, ModRm;
    public string Op, Rep, SegOv;
    public bool Lock;
    public List<Operand> Ops = new();
    public override string ToString() => $"{Ip:X4}: {(Rep != null ? Rep + " " : "")}{Op} {string.Join(", ", Ops)}";
}

public static class X86
{
    static readonly string[] R16 = { "ax", "cx", "dx", "bx", "sp", "bp", "si", "di" };
    static readonly string[] R8 = { "al", "cl", "dl", "bl", "ah", "ch", "dh", "bh" };
    static readonly string[] R32 = R16.Select(r => "e" + r).ToArray();
    static readonly string[] SEG = { "es", "cs", "ss", "ds", "fs", "gs" };
    static readonly string[] ALU = { "add", "or", "adc", "sbb", "and", "sub", "xor", "cmp" };
    static readonly string[] SHF = { "rol", "ror", "rcl", "rcr", "shl", "shr", "shl", "sar" };
    public static readonly string[] CC = { "o", "no", "b", "ae", "z", "nz", "be", "a", "s", "ns", "p", "np", "l", "ge", "le", "g" };

    static Operand Reg(int n, int size) => new() { Kind = "reg", Name = (size == 8 ? R8 : size == 16 ? R16 : R32)[n], Size = size };
    static Operand SReg(int n) { if (n > 5) throw new DecodeError("bad sreg"); return new() { Kind = "reg", Name = SEG[n], Size = 16, SReg = true }; }
    static Operand Imm(long v, int size) => new() { Kind = "imm", Val = v & ((1L << size) - 1), Size = size };

    public static Insn Decode(byte[] code, int ip)
    {
        var I = new Insn { Ip = ip };
        int p = ip, osz = 16, asz = 16;
        int? modrm = null;

        int U8() { if (p >= code.Length) throw new DecodeError("eof"); return code[p++]; }
        int U16() { if (p + 2 > code.Length) throw new DecodeError("eof"); int v = code[p] | code[p + 1] << 8; p += 2; return v; }
        long U32() { long lo = U16(); return lo | (long)U16() << 16; }
        int S8() { int v = U8(); return (v & 0x80) != 0 ? v - 256 : v; }
        long Uv() => osz == 16 ? U16() : U32();

        int b;
        while (true)
        {
            b = U8();
            if (b == 0x26) I.SegOv = "es";
            else if (b == 0x2E) I.SegOv = "cs";
            else if (b == 0x36) I.SegOv = "ss";
            else if (b == 0x3E) I.SegOv = "ds";
            else if (b == 0x64) I.SegOv = "fs";
            else if (b == 0x65) I.SegOv = "gs";
            else if (b == 0x66) osz = 32;
            else if (b == 0x67) asz = 32;
            else if (b == 0xF0) I.Lock = true;
            else if (b == 0xF2) I.Rep = "repne";
            else if (b == 0xF3) I.Rep = "rep";
            else break;
            if (p - ip > 8) throw new DecodeError("prefixes");
        }
        I.Osz = osz; I.Asz = asz;

        int GetModRm() { modrm ??= U8(); return modrm.Value; }
        Operand Rm(int size)
        {
            int m = GetModRm(), mod = m >> 6, r = m & 7;
            if (mod == 3) return Reg(r, size is 8 or 16 or 32 ? size : 16);
            if (asz == 16)
            {
                var bases = new[] { new[] { "bx", "si" }, new[] { "bx", "di" }, new[] { "bp", "si" }, new[] { "bp", "di" }, new[] { "si" }, new[] { "di" }, new[] { "bp" }, new[] { "bx" } };
                var bs16 = bases[r].ToList(); long disp16 = 0;
                if (mod == 0 && r == 6) { bs16 = new List<string>(); disp16 = U16(); }
                else if (mod == 1) disp16 = S8() & 0xFFFF;
                else if (mod == 2) disp16 = U16();
                string dseg16 = bs16.Contains("bp") ? "ss" : "ds";
                return new Operand { Kind = "mem", Size = size, Seg = I.SegOv ?? dseg16, Base = bs16, Disp = disp16, Asz = 16 };
            }
            var bs = new List<string>(); string dseg = "ds"; long? disp = 0;
            if (r == 4)
            {
                int sib = U8(), sc = sib >> 6, ix = (sib >> 3) & 7, bb = sib & 7;
                if (bb == 5 && mod == 0) disp = null;
                else { bs.Add(R32[bb]); if (bb == 4 || bb == 5) dseg = "ss"; }
                if (ix != 4) bs.Add(R32[ix] + (sc != 0 ? $"*{1 << sc}" : ""));
                if (disp == null) disp = U32();
            }
            else if (r == 5 && mod == 0) disp = U32();
            else { bs.Add(R32[r]); if (r == 5) dseg = "ss"; }
            if (mod == 1) disp = S8() & 0xFFFFFFFFL;
            else if (mod == 2) disp = U32();
            return new Operand { Kind = "mem", Size = size, Seg = I.SegOv ?? dseg, Base = bs, Disp = disp.Value, Asz = 32 };
        }
        Operand RegF(int size) => Reg((GetModRm() >> 3) & 7, size);
        int Sub() => (GetModRm() >> 3) & 7;
        void Set(string op, params Operand[] ops) { I.Op = op; I.Ops = ops.ToList(); }
        Operand Rel(long d) => new() { Kind = "rel", Val = (p + d) & 0xFFFF };
        Operand Far(int s, long o) => new() { Kind = "far", FarSeg = s, Off = (int)o };

        Operand e, r2;
        if (b < 0x40 && (b & 7) < 6)
        {
            string op = ALU[b >> 3]; int f = b & 7;
            if (f == 0) { e = Rm(8); Set(op, e, RegF(8)); }
            else if (f == 1) { e = Rm(osz); Set(op, e, RegF(osz)); }
            else if (f == 2) { e = Rm(8); Set(op, RegF(8), e); }
            else if (f == 3) { e = Rm(osz); Set(op, RegF(osz), e); }
            else if (f == 4) Set(op, Reg(0, 8), Imm(U8(), 8));
            else Set(op, Reg(0, osz), Imm(Uv(), osz));
        }
        else if (b is 0x06 or 0x0E or 0x16 or 0x1E) Set("push", SReg(b >> 3));
        else if (b is 0x07 or 0x17 or 0x1F) Set("pop", SReg(b >> 3));
        else if (b == 0x27) Set("daa");
        else if (b == 0x2F) Set("das");
        else if (b == 0x37) Set("aaa");
        else if (b == 0x3F) Set("aas");
        else if (b >= 0x40 && b < 0x48) Set("inc", Reg(b & 7, osz));
        else if (b >= 0x48 && b < 0x50) Set("dec", Reg(b & 7, osz));
        else if (b >= 0x50 && b < 0x58) Set("push", Reg(b & 7, osz));
        else if (b >= 0x58 && b < 0x60) Set("pop", Reg(b & 7, osz));
        else if (b == 0x60) Set("pusha");
        else if (b == 0x61) Set("popa");
        else if (b == 0x68) Set("push", Imm(Uv(), osz));
        else if (b == 0x69) { e = Rm(osz); r2 = RegF(osz); Set("imul3", r2, e, Imm(Uv(), osz)); }
        else if (b == 0x6A) Set("push", Imm(S8(), osz));
        else if (b == 0x6B) { e = Rm(osz); r2 = RegF(osz); Set("imul3", r2, e, Imm(S8(), osz)); }
        else if (b >= 0x70 && b < 0x80) { int d = S8(); Set("j" + CC[b & 15], Rel(d)); }
        else if (b is 0x80 or 0x82) { e = Rm(8); Set(ALU[Sub()], e, Imm(U8(), 8)); }
        else if (b == 0x81) { e = Rm(osz); Set(ALU[Sub()], e, Imm(Uv(), osz)); }
        else if (b == 0x83) { e = Rm(osz); Set(ALU[Sub()], e, Imm(S8(), osz)); }
        else if (b == 0x84) { e = Rm(8); Set("test", e, RegF(8)); }
        else if (b == 0x85) { e = Rm(osz); Set("test", e, RegF(osz)); }
        else if (b == 0x86) { e = Rm(8); Set("xchg", e, RegF(8)); }
        else if (b == 0x87) { e = Rm(osz); Set("xchg", e, RegF(osz)); }
        else if (b == 0x88) { e = Rm(8); Set("mov", e, RegF(8)); }
        else if (b == 0x89) { e = Rm(osz); Set("mov", e, RegF(osz)); }
        else if (b == 0x8A) { e = Rm(8); Set("mov", RegF(8), e); }
        else if (b == 0x8B) { e = Rm(osz); Set("mov", RegF(osz), e); }
        else if (b == 0x8C) { e = Rm(16); Set("mov", e, SReg(Sub())); }
        else if (b == 0x8D) { e = Rm(osz); if (e.Kind != "mem") throw new DecodeError("lea reg"); Set("lea", RegF(osz), e); }
        else if (b == 0x8E) { e = Rm(16); Set("mov", SReg(Sub()), e); }
        else if (b == 0x8F) { e = Rm(osz); Set("pop", e); }
        else if (b == 0x90) Set("nop");
        else if (b >= 0x91 && b < 0x98) Set("xchg", Reg(0, osz), Reg(b & 7, osz));
        else if (b == 0x98) Set(osz == 16 ? "cbw" : "cwde");
        else if (b == 0x99) Set(osz == 16 ? "cwd" : "cdq");
        else if (b == 0x9A) { long o = Uv(); int s = U16(); Set("callf", Far(s, o)); }
        else if (b == 0x9B) Set("fwait");
        else if (b == 0x9C) Set("pushf");
        else if (b == 0x9D) Set("popf");
        else if (b == 0x9E) Set("sahf");
        else if (b == 0x9F) Set("lahf");
        else if (b >= 0xA0 && b <= 0xA3)
        {
            int size = (b & 1) == 0 ? 8 : osz;
            long d = asz == 16 ? U16() : U32();
            var m = new Operand { Kind = "mem", Size = size, Seg = I.SegOv ?? "ds", Base = new List<string>(), Disp = d, Asz = asz };
            var a = Reg(0, size);
            if (b < 0xA2) Set("mov", a, m); else Set("mov", m, a);
        }
        else if (b is 0xA4 or 0xA5 or 0xA6 or 0xA7 or 0xAA or 0xAB or 0xAC or 0xAD or 0xAE or 0xAF or 0x6C or 0x6D or 0x6E or 0x6F)
        {
            string nm = (b & 0xFE) switch { 0xA4 => "movs", 0xA6 => "cmps", 0xAA => "stos", 0xAC => "lods", 0xAE => "scas", 0x6C => "ins", _ => "outs" };
            Set(nm); I.Size = (b & 1) != 0 ? osz : 8;
        }
        else if (b == 0xA8) Set("test", Reg(0, 8), Imm(U8(), 8));
        else if (b == 0xA9) Set("test", Reg(0, osz), Imm(Uv(), osz));
        else if (b >= 0xB0 && b < 0xB8) Set("mov", Reg(b & 7, 8), Imm(U8(), 8));
        else if (b >= 0xB8 && b < 0xC0) Set("mov", Reg(b & 7, osz), Imm(Uv(), osz));
        else if (b == 0xC0) { e = Rm(8); Set(SHF[Sub()], e, Imm(U8(), 8)); }
        else if (b == 0xC1) { e = Rm(osz); Set(SHF[Sub()], e, Imm(U8(), 8)); }
        else if (b == 0xC2) Set("ret", Imm(U16(), 16));
        else if (b == 0xC3) Set("ret");
        else if (b is 0xC4 or 0xC5) { e = Rm(osz); if (e.Kind != "mem") throw new DecodeError("les reg"); Set(b == 0xC4 ? "les" : "lds", RegF(osz), e); }
        else if (b == 0xC6) { e = Rm(8); Set("mov", e, Imm(U8(), 8)); }
        else if (b == 0xC7) { e = Rm(osz); Set("mov", e, Imm(Uv(), osz)); }
        else if (b == 0xC8) { int a = U16(); int l = U8(); Set("enter", Imm(a, 16), Imm(l, 8)); }
        else if (b == 0xC9) Set("leave");
        else if (b == 0xCA) Set("retf", Imm(U16(), 16));
        else if (b == 0xCB) Set("retf");
        else if (b == 0xCC) Set("int", Imm(3, 8));
        else if (b == 0xCD) Set("int", Imm(U8(), 8));
        else if (b == 0xCE) Set("into");
        else if (b == 0xCF) Set("iret");
        else if (b == 0xD0) { e = Rm(8); Set(SHF[Sub()], e, Imm(1, 8)); }
        else if (b == 0xD1) { e = Rm(osz); Set(SHF[Sub()], e, Imm(1, 8)); }
        else if (b == 0xD2) { e = Rm(8); Set(SHF[Sub()], e, Reg(1, 8)); }
        else if (b == 0xD3) { e = Rm(osz); Set(SHF[Sub()], e, Reg(1, 8)); }
        else if (b == 0xD4) Set("aam", Imm(U8(), 8));
        else if (b == 0xD5) Set("aad", Imm(U8(), 8));
        else if (b == 0xD7) Set("xlat");
        else if (b >= 0xD8 && b <= 0xDF)
        {
            e = Rm(0); Set("fpu"); I.Fop = b; I.ModRm = modrm.Value;
            if (e.Kind == "mem") I.Ops = new List<Operand> { e };
        }
        else if (b is 0xE0 or 0xE1 or 0xE2 or 0xE3) { int d = S8(); Set(new[] { "loopne", "loope", "loop", "jcxz" }[b - 0xE0], Rel(d)); }
        else if (b is 0xE4 or 0xE5) Set("in", Reg(0, b == 0xE4 ? 8 : osz), Imm(U8(), 8));
        else if (b is 0xE6 or 0xE7) Set("out", Imm(U8(), 8), Reg(0, b == 0xE6 ? 8 : osz));
        else if (b == 0xE8) { int d = U16(); Set("call", Rel(d)); }
        else if (b == 0xE9) { int d = U16(); Set("jmp", Rel(d)); }
        else if (b == 0xEA) { long o = Uv(); int s = U16(); Set("jmpf", Far(s, o)); }
        else if (b == 0xEB) { int d = S8(); Set("jmp", Rel(d)); }
        else if (b is 0xEC or 0xED) Set("in", Reg(0, b == 0xEC ? 8 : osz), Reg(2, 16));
        else if (b is 0xEE or 0xEF) Set("out", Reg(2, 16), Reg(0, b == 0xEE ? 8 : osz));
        else if (b == 0xF4) Set("hlt");
        else if (b == 0xF5) Set("cmc");
        else if (b is 0xF6 or 0xF7)
        {
            int size = b == 0xF6 ? 8 : osz;
            e = Rm(size); int k = Sub();
            if (k < 2) Set("test", e, Imm(size == 8 ? U8() : Uv(), size));
            else Set(new[] { "", "", "not", "neg", "mul", "imul", "div", "idiv" }[k], e);
        }
        else if (b == 0xF8) Set("clc");
        else if (b == 0xF9) Set("stc");
        else if (b == 0xFA) Set("cli");
        else if (b == 0xFB) Set("sti");
        else if (b == 0xFC) Set("cld");
        else if (b == 0xFD) Set("std");
        else if (b == 0xFE)
        {
            e = Rm(8); int k = Sub();
            if (k > 1) throw new DecodeError($"FE /{k}");
            Set(new[] { "inc", "dec" }[k], e);
        }
        else if (b == 0xFF)
        {
            int k = Sub();
            if (k == 7) throw new DecodeError("FF /7");
            if (k is 3 or 5) { e = Rm(osz == 16 ? 32 : 48); if (e.Kind != "mem") throw new DecodeError("far indirect reg"); }
            else e = Rm(osz);
            Set(new[] { "inc", "dec", "calli", "callfi", "jmpi", "jmpfi", "push" }[k], e);
        }
        else if (b == 0x0F)
        {
            int c = U8();
            if (c == 0x00)
            {
                e = Rm(16); int k = Sub();
                if (k != 4 && k != 5) throw new DecodeError($"0F00 /{k}");
                Set(k == 4 ? "verr" : "verw", e);
            }
            else if (c is 0x02 or 0x03) { e = Rm(16); Set(c == 2 ? "lar" : "lsl", RegF(osz), e); }
            else if (c >= 0x80 && c < 0x90) { long d = Uv(); Set("j" + CC[c & 15], Rel(d)); }
            else if (c >= 0x90 && c < 0xA0) { e = Rm(8); Set("set" + CC[c & 15], e); }
            else if (c == 0xA0) Set("push", SReg(4));
            else if (c == 0xA1) Set("pop", SReg(4));
            else if (c == 0xA8) Set("push", SReg(5));
            else if (c == 0xA9) Set("pop", SReg(5));
            else if (c is 0xA4 or 0xAC) { e = Rm(osz); r2 = RegF(osz); Set(c == 0xA4 ? "shld" : "shrd", e, r2, Imm(U8(), 8)); }
            else if (c is 0xA5 or 0xAD) { e = Rm(osz); Set(c == 0xA5 ? "shld" : "shrd", e, RegF(osz), Reg(1, 8)); }
            else if (c == 0xAF) { e = Rm(osz); Set("imul2", RegF(osz), e); }
            else if (c is 0xB6 or 0xBE) { e = Rm(8); Set(c == 0xB6 ? "movzx" : "movsx", RegF(osz), e); }
            else if (c is 0xB7 or 0xBF) { e = Rm(16); Set(c == 0xB7 ? "movzx" : "movsx", RegF(osz), e); }
            else if (c is 0xA3 or 0xAB or 0xB3 or 0xBB)
            { e = Rm(osz); Set(c switch { 0xA3 => "bt", 0xAB => "bts", 0xB3 => "btr", _ => "btc" }, e, RegF(osz)); }
            else if (c == 0xBA)
            {
                e = Rm(osz); int k = Sub();
                if (k < 4) throw new DecodeError("0FBA");
                Set(new[] { "bt", "bts", "btr", "btc" }[k - 4], e, Imm(U8(), 8));
            }
            else if (c is 0xBC or 0xBD) { e = Rm(osz); Set(c == 0xBC ? "bsf" : "bsr", RegF(osz), e); }
            else if (c is 0xB2 or 0xB4 or 0xB5) { e = Rm(osz); Set(c switch { 0xB2 => "lss", 0xB4 => "lfs", _ => "lgs" }, RegF(osz), e); }
            else throw new DecodeError($"0F {c:X2}");
        }
        else throw new DecodeError($"opcode {b:X2}");
        I.SizeBytes = p - ip; I.Next = p & 0xFFFF;
        return I;
    }
}
