// NE (16-bit Windows) executable loader: segments, relocations, entry table. C# port of ne.py.
//
// Selectors are fixed at build time: segment i (1-based) gets selector (BaseIdx+i)<<3|7 and lives at
// linear ((sel>>3)<<16), so far pointers in the patched images are plain constants.
using System;
using System.Collections.Generic;
using System.Text;

namespace OddEngine;

public sealed class NeSeg
{
    public int Idx, Flags, FileLen, MinAlloc, Size, FileOff;
    public bool IsData;
    public byte[] Data;
    public List<(int st, int rt, int off, int a, int b)> Relocs = new();
    public Dictionary<int, int> RelocAt = new();       // offset -> source type (last write wins)
}

public sealed class Ne
{
    public const int BaseIdx = 0x20;                    // first selector index used for the module's own segments
    public const int ImpSel = (0x10 << 3) | 7;          // far pointers to imported functions are ImpSel:import_id
    public static int SelOf(int seg) => ((BaseIdx + seg) << 3) | 7;

    public readonly byte[] D;
    public int Flags, AutoData, Heap, Stack, Ip, Cs, Sp, Ss;
    public List<string> Mods = new();
    public List<(int ord, int seg, int off)> Entries = new();     // in ordinal order
    public Dictionary<int, (int seg, int off)> EntryOf = new();
    public List<NeSeg> Segs = new() { null };
    public List<(string mod, string what)> Imports = new();
    readonly Dictionary<(string, string, bool), int> impIndex = new();
    public HashSet<(int seg, int off)> FarTargets = new();
    readonly int imptab;

    int H(int x) => D[x] | D[x + 1] << 8;

    public Ne(byte[] d)
    {
        D = d;
        int o = BitConverter.ToInt32(d, 0x3c);
        if (d[o] != 'N' || d[o + 1] != 'E') throw new FormatException("not an NE executable");
        Flags = H(o + 0x0c);
        AutoData = H(o + 0x0e); Heap = H(o + 0x10); Stack = H(o + 0x12);
        Ip = H(o + 0x14); Cs = H(o + 0x16);
        Sp = H(o + 0x18); Ss = H(o + 0x1a);
        int nseg = H(o + 0x1c), nmod = H(o + 0x1e);
        int segtab = o + H(o + 0x22);
        int modtab = o + H(o + 0x28); imptab = o + H(o + 0x2a);
        int enttab = o + H(o + 0x04);
        int shift = H(o + 0x32);
        for (int i = 0; i < nmod; i++)
        {
            int off = H(modtab + 2 * i), n = d[imptab + off];
            Mods.Add(Encoding.ASCII.GetString(d, imptab + off + 1, n));
        }
        // entry table
        int p = enttab, ordn = 1;
        while (true)
        {
            int n = d[p];
            if (n == 0) break;
            int ind = d[p + 1];
            p += 2;
            for (int k = 0; k < n; k++)
            {
                if (ind == 0) { }
                else if (ind == 0xFF) { int seg = d[p + 3], off = H(p + 4); p += 6; AddEntry(ordn, seg, off); }
                else { int off = H(p + 1); p += 3; AddEntry(ordn, ind, off); }
                ordn++;
            }
        }
        // segments
        for (int i = 0; i < nseg; i++)
        {
            int so = H(segtab + 8 * i), sl = H(segtab + 8 * i + 2), fl = H(segtab + 8 * i + 4), ma = H(segtab + 8 * i + 6);
            var s = new NeSeg { Idx = i + 1, Flags = fl, IsData = (fl & 1) != 0 };
            s.FileLen = so != 0 ? (sl != 0 ? sl : 65536) : 0;
            s.MinAlloc = ma != 0 ? ma : 65536;
            s.Size = Math.Max(s.FileLen, s.MinAlloc);
            s.FileOff = so << shift;
            int avail = Math.Max(0, Math.Min(s.FileLen, d.Length - s.FileOff));
            s.Data = new byte[avail + (s.Size - s.FileLen)];
            Array.Copy(d, s.FileOff, s.Data, 0, avail);
            Segs.Add(s);
        }
        foreach (var s in Segs)
        {
            if (s == null || (s.Flags & 0x100) == 0) continue;
            int q = s.FileOff + s.FileLen, n = H(q); q += 2;
            for (int k = 0; k < n; k++)
            {
                int r = q + 8 * k;
                s.Relocs.Add((d[r], d[r + 1], H(r + 2), H(r + 4), H(r + 6)));
            }
        }
        Apply();
    }

    void AddEntry(int ord, int seg, int off) { Entries.Add((ord, seg, off)); EntryOf[ord] = (seg, off); }

    int ImpId(string mod, string what, bool byName)
    {
        var key = (mod, what, byName);
        if (!impIndex.TryGetValue(key, out int i)) { i = Imports.Count; impIndex[key] = i; Imports.Add((mod, what)); }
        return i;
    }

    static int U16(byte[] b, int o) => b[o] | b[o + 1] << 8;
    static void P16(byte[] b, int o, int v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); }

    void Apply()
    {
        foreach (var s in Segs)
        {
            if (s == null) continue;
            foreach (var (st, rt, off0, a, b) in s.Relocs)
            {
                int t = rt & 3; bool additive = (rt & 4) != 0; int tsel, toff;
                if (t == 3) continue;               // OS fixup (floating point emulator); bytes are already real x87
                if (t == 0)
                {
                    int seg, o;
                    if ((a & 0xFF) == 0xFF) (seg, o) = EntryOf[b]; else { seg = a & 0xFF; o = b; }
                    tsel = SelOf(seg); toff = o;
                    if (st == 3 || st == 5) FarTargets.Add((seg, o));
                }
                else if (t == 1 && Mods[a - 1] == "KERNEL" && (b == 113 || b == 114)) { tsel = 0; toff = b == 113 ? 3 : 8; }
                else if (t == 1) { tsel = ImpSel; toff = ImpId(Mods[a - 1], b.ToString(), false); }
                else
                {
                    int n = D[imptab + b];
                    tsel = ImpSel; toff = ImpId(Mods[a - 1], Encoding.ASCII.GetString(D, imptab + b + 1, n), true);
                }
                int off = off0;
                while (true)
                {
                    int nxt = U16(s.Data, off);
                    s.RelocAt[off] = st;
                    if (st == 2) P16(s.Data, off, tsel);
                    else if (st == 3) { P16(s.Data, off, (toff + (additive ? nxt : 0)) & 0xFFFF); P16(s.Data, off + 2, tsel); }
                    else if (st == 5) P16(s.Data, off, (toff + (additive ? nxt : 0)) & 0xFFFF);
                    else if (st == 0) s.Data[off] = (byte)(toff & 0xFF);
                    else throw new FormatException("reloc src type " + st);
                    if (additive || nxt == 0xFFFF) break;
                    off = nxt;
                }
            }
        }
    }
}
