// RESEARCH ONLY (RECOMP_POSPROBE=1): finds where the game keeps a pet's position. While exactly one pet-sized blob
// is on screen and moving, it snapshots the game's data memory; after enough snapshots it ranks every 16-bit and
// 32-bit value by how well it follows the blob's centre (correlation, so any scale or offset) and logs the best.
// Found (2026-11-30): the pet's world position is 16-bit x/y at +0x11F/+0x121 of its object (copies at +0x12D, +0x13D),
// about 1 unit per pixel; writing them does not move the pet (recomputed every frame), so World.Hand carries pets instead.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Recomp;

public static unsafe class PosProbe
{
    public static readonly bool On = Environment.GetEnvironmentVariable("RECOMP_POSPROBE") == "1";
    const int Want = 12;
    static readonly List<(int x, int y, Dictionary<uint, byte[]> mem)> snaps = new();
    static int lastX, lastY, lastT;
    static bool done;

    public static void Sample(List<World.Blob> blobs, int now)
    {
        if (!On) return;
        if (done) return;
        var pets = blobs.FindAll(b => b.PetSized);
        if (pets.Count != 1 || now - lastT < 500) return;
        var b = pets[0];
        if (Math.Abs(b.Cx - lastX) + Math.Abs(b.Cy - lastY) < 25) return;
        lastX = b.Cx; lastY = b.Cy; lastT = now;
        var mem = new Dictionary<uint, byte[]>();
        for (uint i = 0x21; i < 4096; i++)
        {
            uint sel = (i << 3) | 7;
            if (!Mem16.Valid(sel) || Mem16.IsCode(sel)) continue;
            int size = (int)Math.Min(Mem16.Size(sel), 4u << 20);
            var a = new byte[size];
            System.Runtime.InteropServices.Marshal.Copy((IntPtr)Imp.Ptr(sel << 16), a, 0, size);
            mem[i] = a;
        }
        snaps.Add((b.Cx, b.Cy, mem));
        if (mem.TryGetValue(0xC1, out var c1)) Host.Log($"PosProbe: C1 {b.Cx},{b.Cy}: " + string.Join(" ", Enumerable.Range(0, 40).Select(k => $"{0x110 + k * 2:X}={BitConverter.ToInt16(c1, 0x110 + k * 2)}")));
        Host.Log($"PosProbe: snapshot {snaps.Count} at {b.Cx},{b.Cy}");
        if (snaps.Count == Want) { done = true; Analyse(); }
    }

    static void Analyse()
    {
        var xs = snaps.Select(s => (double)s.x).ToArray(); var ys = snaps.Select(s => (double)s.y).ToArray();
        var best = new List<(double r, string what)>();
        var v = new double[snaps.Count];
        foreach (var sel in snaps[0].mem.Keys)
        {
            if (snaps.Any(s => !s.mem.TryGetValue(sel, out var m) || m.Length != snaps[0].mem[sel].Length)) continue;
            int len = snaps[0].mem[sel].Length;
            for (int o = 0; o + 2 <= len; o += 2)
                for (int wide = 0; wide < 2; wide++)
                {
                    if (wide == 1 && o + 4 > len) break;
                    for (int k = 0; k < snaps.Count; k++)
                        v[k] = wide == 1 ? BitConverter.ToInt32(snaps[k].mem[sel], o) : BitConverter.ToInt16(snaps[k].mem[sel], o);
                    if (v.Distinct().Count() < snaps.Count / 2) continue;
                    double rx = Corr(v, xs), ry = Corr(v, ys);
                    double sx = Slope(v, xs), sy = Slope(v, ys);
                    if (Math.Abs(rx) > 0.97) best.Add((Math.Abs(rx), $"x  {sel:X3}:{o:X4} {(wide == 1 ? "i32" : "i16")} r {rx:F3} per px {sx:G4} values {v.Min()}..{v.Max()}"));
                    if (Math.Abs(ry) > 0.97) best.Add((Math.Abs(ry), $"y  {sel:X3}:{o:X4} {(wide == 1 ? "i32" : "i16")} r {ry:F3} per px {sy:G4} values {v.Min()}..{v.Max()}"));
                }
        }
        foreach (var (r, what) in best.OrderByDescending(t => t.r).Take(120)) Host.Log("PosProbe: " + what);
        Host.Log($"PosProbe: {best.Count} candidates; screen x {xs.Min()}..{xs.Max()}, y {ys.Min()}..{ys.Max()}");
        // who points at the block holding the best x? (a pet list, the pet object's start)
        var top = best.OrderByDescending(t => t.r).FirstOrDefault(t => t.what.StartsWith("x") && t.what.Contains("i16"));
        if (top.what != null)
        {
            uint blk = Convert.ToUInt32(top.what.Substring(3, 3), 16), sel16 = (blk << 3) | 7;
            Host.Log($"PosProbe: block {blk:X3} = selector {sel16:X4}, size {Mem16.Size(sel16):X}");
            int hits = 0;
            for (uint i = 0x21; i < 4096 && hits < 60; i++)
            {
                uint sel = (i << 3) | 7;
                if (!Mem16.Valid(sel) || Mem16.IsCode(sel)) continue;
                uint size = Math.Min(Mem16.Size(sel), 4u << 20);
                byte* m = Imp.Ptr(sel << 16);
                for (uint o = 0; o + 4 <= size && hits < 60; o += 2)
                    if (*(ushort*)(m + o + 2) == sel16) { hits++; Host.Log($"PosProbe: pointer {sel16:X4}:{*(ushort*)(m + o):X4} at {i:X3}:{o:X4}{(sel == Prog.DataSel ? " (DS)" : "")}"); }
            }
        }
    }

    static double Corr(double[] a, double[] b)
    {
        double ma = a.Average(), mb = b.Average(), sab = 0, saa = 0, sbb = 0;
        for (int i = 0; i < a.Length; i++) { sab += (a[i] - ma) * (b[i] - mb); saa += (a[i] - ma) * (a[i] - ma); sbb += (b[i] - mb) * (b[i] - mb); }
        return saa == 0 || sbb == 0 ? 0 : sab / Math.Sqrt(saa * sbb);
    }
    static double Slope(double[] v, double[] px)
    {
        double mv = v.Average(), mp = px.Average(), s = 0, q = 0;
        for (int i = 0; i < v.Length; i++) { s += (v[i] - mv) * (px[i] - mp); q += (px[i] - mp) * (px[i] - mp); }
        return q == 0 ? 0 : s / q;
    }
}
