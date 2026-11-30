// Static recompiler: 16-bit Windows NE executable -> C# source. C# port of recomp.py; it produces the same
// output byte for byte (checked with "OddballzGame.exe --gen"), so the two can be used interchangeably.
//
// Every reachable function becomes a C# method F<seg>_<off> that runs against the virtual CPU in
// runtime/Cpu.cs. Calls to imported Windows functions become calls to Imp.<MODULE>_<ordinal>.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace OddEngine;

public sealed class Func
{
    public int Seg, Entry;
    public Dictionary<int, Insn> Insns;
    public HashSet<int> Labels, Bad, Extra = new(), NoGap = new();
    public Dictionary<int, List<int>> Tables;
}

public sealed class Recompiler
{
    static readonly Dictionary<string, string> COND = new()
    {
        ["o"] = "of", ["no"] = "!of", ["b"] = "cf", ["ae"] = "!cf", ["z"] = "zf", ["nz"] = "!zf", ["be"] = "(cf || zf)", ["a"] = "!(cf || zf)",
        ["s"] = "sf", ["ns"] = "!sf", ["p"] = "pf", ["np"] = "!pf", ["l"] = "(sf != of)", ["ge"] = "(sf == of)",
        ["le"] = "(zf || sf != of)", ["g"] = "(!zf && sf == of)",
    };
    static readonly HashSet<string> TERMINAL = new() { "ret", "retf", "iret", "jmp", "jmpi", "jmpf", "jmpfi", "hlt" };
    static readonly byte[] PROLOG = { 0x55, 0x8B, 0xEC };     // push bp / mov bp, sp
    static readonly HashSet<string> JMPS = new() { "jmp", "jmpi", "jmpf", "jmpfi" }, LOOPS = new() { "loop", "loope", "loopne" };

    public readonly Ne ne; readonly string path;
    readonly Dictionary<int, byte[]> code = new();
    public readonly OrderedDictionary<(int, int), Func> funcs = new();
    readonly Queue<(int seg, int off, bool soft)> queue = new();
    public readonly Dictionary<string, int> unimpl = new();
    readonly HashSet<(int, int)> called = new();
    readonly List<(int, int)> labelSeeds;
    public string Log = "";

    public Recompiler(string path, byte[] file, IEnumerable<(int, int)> seeds, IEnumerable<(int, int)> labelSeeds)
    {
        ne = new Ne(file); this.path = path;
        foreach (var s in ne.Segs.Skip(1)) code[s.Idx] = (byte[])s.Data.Clone();
        this.labelSeeds = labelSeeds.ToList();
        Seed(ne.Cs, ne.Ip, called: true);
        foreach (var (_, seg, off) in ne.Entries) Seed(seg, off, called: true);
        foreach (var (seg, off) in seeds) Seed(seg, off, called: true);
        SeedStartupTables();
        // far pointers stored in code/data that point into code segments are almost always functions
        foreach (var (seg, off) in ne.FarTargets.OrderBy(t => t.seg).ThenBy(t => t.off))
            if (!ne.Segs[seg].IsData) Seed(seg, off, soft: true);
    }

    bool IsCodeSeg(int seg) => 1 <= seg && seg < ne.Segs.Count && !ne.Segs[seg].IsData;
    Func Get((int, int) k) => funcs.TryGetValue(k, out var f) ? f : null;

    void SeedStartupTables()
    {
        // Borland start-up/exit tables: 6-byte records {kind, priority, offset, segment} in the data segment,
        // located by 'mov si, start / mov di, end' pairs in the entry code. kind 0 records are near functions
        // in the entry segment and have no relocation to find them by.
        var c = code[ne.Cs]; var data = ne.Segs[ne.AutoData].Data;
        int ip = ne.Ip; (string name, long val)? prev = null;
        for (int k = 0; k < 200; k++)
        {
            Insn I;
            try { I = X86.Decode(c, ip); } catch (DecodeError) { break; }
            if (I.Op == "mov" && I.Ops[0].Kind == "reg" && I.Ops[1].Kind == "imm")
            {
                if (prev != null && prev.Value.name == "si" && I.Ops[0].Name == "di" && prev.Value.val < I.Ops[1].Val && I.Ops[1].Val <= data.Length)
                    for (long r = prev.Value.val; r < I.Ops[1].Val - 5; r += 6)
                        if (data[r] == 0) Seed(ne.Cs, data[r + 2] | data[r + 3] << 8, called: true);
                prev = (I.Ops[0].Name, I.Ops[1].Val);
            }
            else prev = null;
            ip = (I.Op == "jmp" && k == 0) ? (int)I.Ops[0].Val : I.Next;
        }
    }

    void Seed(int seg, int off, bool soft = false, bool called = false)
    {
        if (called) this.called.Add((seg, off));
        if (!funcs.ContainsKey((seg, off))) { funcs.Add((seg, off), null); queue.Enqueue((seg, off, soft)); }
    }

    void Drain()
    {
        while (queue.Count > 0)
        {
            var (seg, off, soft) = queue.Dequeue();
            var f = Analyze(seg, off, soft);
            if (f == null) funcs.Remove((seg, off)); else funcs[(seg, off)] = f;
        }
    }

    public HashSet<(int, int)> Covered()
    {
        var c = new HashSet<(int, int)>();
        foreach (var f in funcs.Values)
        {
            if (f == null) continue;
            foreach (var (ip, I) in f.Insns) for (int a = ip; a < ip + I.SizeBytes; a++) c.Add((f.Seg, a));
        }
        return c;
    }

    int SeedSplitPointers()
    {
        // Function pointers built from two instructions, e.g. 'mov [p+2], SEG f / mov [p], offset f' or
        // 'push SEG f / push offset f'. Only the segment half has a relocation; the offset is a plain
        // immediate in a neighbouring instruction.
        int found = 0, nsegs = ne.Segs.Count;
        foreach (var f in funcs.Values.ToList())
        {
            if (f == null) continue;
            var s = ne.Segs[f.Seg]; var c = code[f.Seg];
            var order = f.Insns.Keys.OrderBy(x => x).ToList();
            for (int k = 0; k < order.Count; k++)
            {
                int ip = order[k]; var I = f.Insns[ip];
                int hit = -1;
                for (int a = ip; a < ip + I.SizeBytes - 1; a++) if (s.RelocAt.TryGetValue(a, out int st) && st == 2) { hit = a; break; }
                if (hit < 0) continue;
                int tseg = ((c[hit] | c[hit + 1] << 8) >> 3) - Ne.BaseIdx;
                if (!(1 <= tseg && tseg < nsegs) || ne.Segs[tseg].IsData) continue;
                foreach (int j in new[] { k - 2, k - 1, k + 1, k + 2 })
                {
                    if (!(0 <= j && j < order.Count)) continue;
                    var J = f.Insns[order[j]];
                    if ((J.Op != "push" && J.Op != "mov") || J.Ops.Count == 0 || J.Ops[^1].Kind != "imm" || J.Ops[^1].Size != 16) continue;
                    bool rel = false;
                    for (int a = order[j]; a < order[j] + J.SizeBytes; a++) if (s.RelocAt.TryGetValue(a, out int st) && st != 0) { rel = true; break; }
                    if (rel) continue;
                    int v = (int)J.Ops[^1].Val;
                    if (0 < v && v < code[tseg].Length && !funcs.ContainsKey((tseg, v))) { Seed(tseg, v, soft: true); found++; }
                }
            }
        }
        return found;
    }

    static int Find(byte[] c, byte[] pat, int from)
    {
        for (int i = from; i <= c.Length - pat.Length; i++)
        {
            int k = 0; while (k < pat.Length && c[i + k] == pat[k]) k++;
            if (k == pat.Length) return i;
        }
        return -1;
    }

    public void Run()
    {
        Drain();
        for (int rounds = 0; rounds < 4; rounds++) { if (SeedSplitPointers() == 0) break; Drain(); }
        // Functions reached only through near pointers leave no relocation behind. Find them by their
        // entry sequence (push bp / mov bp,sp, optionally after inc bp) in bytes nothing else claimed.
        for (int rounds = 0; rounds < 4; rounds++)
        {
            var covered = Covered(); int found = 0;
            foreach (var s in ne.Segs.Skip(1))
            {
                if (s.IsData) continue;
                var c = code[s.Idx]; int i = 0;
                while (true)
                {
                    i = Find(c, PROLOG, i);
                    if (i < 0) break;
                    int start = i > 0 && c[i - 1] == 0x45 ? i - 1 : i;
                    if (!covered.Contains((s.Idx, i)) && !covered.Contains((s.Idx, start)) && !funcs.ContainsKey((s.Idx, start))) { Seed(s.Idx, start, soft: true); found++; }
                    i += 3;
                }
            }
            Drain();
            if (found == 0) break;
        }
        AttachLabels();
    }

    // ---------- analysis ----------
    List<int> JumpTable(int seg, Insn I, Dictionary<int, Insn> insns)
    {
        // Targets of 'jmp word ptr cs:[reg+table]'.
        var m = I.Ops[0];
        if (m.Kind != "mem" || m.Seg != "cs" || m.Asz != 16 || m.Base.Count != 1) return null;
        var c = code[seg]; long tbl = m.Disp;
        var prevAll = insns.Keys.Where(a => a < I.Ip).OrderBy(a => a).ToList();
        var prev = prevAll.Skip(Math.Max(0, prevAll.Count - 10)).ToList();
        // Borland sparse switch: 'mov cx, N / mov bx, values / (search loop) / jmp cs:[bx + k*N*2]':
        // N case values (k words each) are followed by N target addresses.
        long n = 0; long? vals = null; long step = 2;
        foreach (int a in prev)
        {
            var P = insns[a];
            if (P.Op == "mov" && P.Ops[0].Kind == "reg" && P.Ops[1].Kind == "imm")
            {
                if (P.Ops[0].Name == "cx") n = P.Ops[1].Val;
                if (P.Ops[0].Name == "bx") vals = P.Ops[1].Val;
            }
            if (P.Op == "add" && P.Ops[0].Kind == "reg" && P.Ops[0].Name == "bx" && P.Ops[1].Kind == "imm") step = P.Ops[1].Val;
        }
        bool baseBx = m.Base.Count == 1 && m.Base[0] == "bx";
        if (n != 0 && vals != null && baseBx && step == 4 && vals + 6 * n <= c.Length)
        {
            // 32-bit case values: N dwords, then N target words
            long t0 = vals.Value + 4 * n;
            return Enumerable.Range(0, (int)n).Select(i => c[t0 + 2 * i] | c[t0 + 2 * i + 1] << 8).ToList();
        }
        if (n != 0 && vals != null && baseBx && (m.Disp == 2 * n || m.Disp == 4 * n || m.Disp == 6 * n) && vals + m.Disp + 2 * n <= c.Length)
        {
            long t0 = vals.Value + m.Disp;
            return Enumerable.Range(0, (int)n).Select(i => c[t0 + 2 * i] | c[t0 + 2 * i + 1] << 8).ToList();
        }
        long? bound = null;     // from a preceding 'cmp reg, imm' if we can see one
        prev = prev.Skip(Math.Max(0, prev.Count - 8)).ToList();
        for (int q = prev.Count - 1; q >= 0; q--)
        {
            var P = insns[prev[q]];
            if (P.Op == "cmp" && P.Ops[1].Kind == "imm" && P.Ops[0].Kind == "reg") { bound = P.Ops[1].Val + 1; break; }
        }
        var targets = new List<int>(); long lowest = c.Length;
        int ii = 0;
        while (tbl + 2 * ii + 1 < c.Length && tbl + 2 * ii < lowest)
        {
            if (bound != null && ii >= bound) break;
            int t = c[tbl + 2 * ii] | c[tbl + 2 * ii + 1] << 8;
            if (t >= c.Length) break;
            targets.Add(t);
            if (t > tbl) lowest = Math.Min(lowest, t);
            ii++;
            if (ii > 1024) break;
        }
        return targets;
    }

    static bool IsCondJump(string op) => (op[0] == 'j' && !JMPS.Contains(op)) || LOOPS.Contains(op);

    Func Analyze(int seg, int entry, bool soft)
    {
        var c = code[seg];
        var insns = new Dictionary<int, Insn>(); var labels = new HashSet<int> { entry }; var bad = new HashSet<int>(); var tables = new Dictionary<int, List<int>>();
        var work = new List<int> { entry };
        var calls = new List<(int, int)>();
        while (work.Count > 0)
        {
            int ip = work[^1]; work.RemoveAt(work.Count - 1);
            while (!insns.ContainsKey(ip) && !bad.Contains(ip))
            {
                Insn I;
                try { I = X86.Decode(c, ip); }
                catch (DecodeError)
                {
                    if (soft) return null;
                    bad.Add(ip); break;
                }
                insns[ip] = I;
                string op = I.Op;
                if (IsCondJump(op)) { labels.Add((int)I.Ops[0].Val); work.Add((int)I.Ops[0].Val); }
                else if (op == "jmp") { labels.Add((int)I.Ops[0].Val); work.Add((int)I.Ops[0].Val); break; }
                else if (op == "jmpi")
                {
                    var t = JumpTable(seg, I, insns);
                    if (t != null && t.Count > 0) { tables[ip] = t; foreach (var x in t) { labels.Add(x); work.Add(x); } }
                    break;
                }
                else if (op == "call") calls.Add((seg, (int)I.Ops[0].Val));
                else if (op == "callf") { var f = I.Ops[0]; if (f.FarSeg != Ne.ImpSel) calls.Add(((f.FarSeg >> 3) - Ne.BaseIdx, f.Off)); }
                else if (op == "jmpf") { var f = I.Ops[0]; if (f.FarSeg != Ne.ImpSel) calls.Add(((f.FarSeg >> 3) - Ne.BaseIdx, f.Off)); break; }
                else if (TERMINAL.Contains(op)) break;
                else if (soft && op is "ins" or "outs" or "in" or "out" or "hlt") return null;     // real code never does port I/O here: this is data
                ip = I.Next;
            }
            if (insns.ContainsKey(ip)) labels.Add(ip);
        }
        if (soft && bad.Count > 0) return null;
        if (soft && insns.Count < 2 && insns[entry].Op != "ret" && insns[entry].Op != "retf") return null;     // empty methods are a lone ret
        foreach (var cl in calls) if (IsCodeSeg(cl.Item1)) Seed(cl.Item1, cl.Item2, called: !soft);
        return new Func { Seg = seg, Entry = entry, Insns = insns, Labels = labels, Bad = bad, Tables = tables };
    }

    bool IsBoundary(int seg, int off)
    {
        if (called.Contains((seg, off))) return true;
        var c = code[seg];
        bool At(int o, params byte[] p) { if (o + p.Length > c.Length) return false; for (int i = 0; i < p.Length; i++) if (c[o + i] != p[i]) return false; return true; }
        return At(off, PROLOG) || At(off, 0x45, 0x55, 0x8B, 0xEC);
    }

    void AttachLabels()
    {
        // Code that is only entered by a non-local jump (C++ catch blocks, reached when the exception runtime
        // returns straight into the middle of a function) has to be a label inside the function that owns the
        // stack frame. Candidates: far-pointer targets and label seeds that land inside a function, and
        // undecoded code that follows an unconditional jump or return inside it.
        var bounds = new OrderedDictionary<int, List<int>>();
        foreach (var kv in funcs)
            if (kv.Value != null && IsBoundary(kv.Key.Item1, kv.Key.Item2))
            {
                if (!bounds.TryGetValue(kv.Key.Item1, out var l)) bounds.Add(kv.Key.Item1, l = new List<int>());
                l.Add(kv.Key.Item2);
            }
        var cands = new Dictionary<int, List<int>>(); var sure = new Dictionary<int, List<int>>();
        List<int> L(Dictionary<int, List<int>> d, int k) => d.TryGetValue(k, out var l) ? l : d[k] = new List<int>();
        foreach (var (seg, off) in ne.FarTargets) if (IsCodeSeg(seg)) L(cands, seg).Add(off);
        foreach (var (seg, off) in labelSeeds) if (IsCodeSeg(seg)) L(sure, seg).Add(off);
        foreach (var kv in bounds)
        {
            int seg = kv.Key; var offs = kv.Value; offs.Sort(); var c = code[seg];
            for (int i = 0; i < offs.Count; i++)
            {
                int entry = offs[i];
                int limit = i + 1 < offs.Count ? offs[i + 1] : c.Length;
                var f = funcs[(seg, entry)];
                var extra = new HashSet<int>(L(sure, seg).Where(x => entry < x && x < limit));
                foreach (int x in extra.Where(x => !f.Insns.ContainsKey(x)).OrderBy(x => x).ToList()) Extend(f, x, limit, hard: true);
                foreach (int x in L(cands, seg).Where(cc => entry < cc && cc < limit).Distinct().OrderBy(x => x).ToList())
                    if (f.Insns.ContainsKey(x) || Extend(f, x, limit, hard: false)) extra.Add(x);
                for (int rounds = 0; rounds < 6; rounds++)
                {
                    var nw = new HashSet<int>();
                    foreach (int ip in f.Insns.Keys.OrderBy(x => x).ToList())
                    {
                        var I = f.Insns[ip];
                        if ((I.Op == "jmp" || I.Op == "ret" || I.Op == "retf") && ip < limit)
                        {
                            int a = I.Next;
                            while (a < limit && (c[a] == 0x00 || c[a] == 0x90)) a++;     // padding
                            if (a < limit && !f.Insns.ContainsKey(a) && !f.Bad.Contains(a) && !f.NoGap.Contains(a))
                            {
                                if (Extend(f, a, limit, hard: false)) nw.Add(a);
                                else f.NoGap.Add(a);
                            }
                        }
                    }
                    extra.UnionWith(nw);
                    if (nw.Count == 0) break;
                }
                f.Extra = new HashSet<int>(extra.Where(x => f.Insns.ContainsKey(x)));
                f.Labels.UnionWith(f.Extra);
            }
        }
        Drain();
    }

    bool Extend(Func f, int start, int limit, bool hard)
    {
        // Decode more code into function f starting at start. Tentative (not hard) regions are dropped whole
        // if they do not look like code.
        var c = code[f.Seg];
        var insns = new Dictionary<int, Insn>(); var labels = new HashSet<int> { start }; var tables = new Dictionary<int, List<int>>(); var calls = new List<(int, int)>();
        var work = new List<int> { start };
        while (work.Count > 0)
        {
            int ip = work[^1]; work.RemoveAt(work.Count - 1);
            while (!insns.ContainsKey(ip) && !f.Insns.ContainsKey(ip))
            {
                Insn I;
                try { I = X86.Decode(c, ip); }
                catch (DecodeError)
                {
                    if (!hard) return false;
                    f.Bad.Add(ip); break;
                }
                if (!hard && (I.Op is "ins" or "outs" or "in" or "out" or "hlt" or "int" or "iret" or "aaa" or "aas" or "daa" or "das" or "aam" or "aad" or "into" or "xlat"
                              || I.Lock || ip >= limit)) return false;
                insns[ip] = I;
                string op = I.Op;
                if (IsCondJump(op)) { labels.Add((int)I.Ops[0].Val); work.Add((int)I.Ops[0].Val); }
                else if (op == "jmp") { labels.Add((int)I.Ops[0].Val); work.Add((int)I.Ops[0].Val); break; }
                else if (op == "jmpi")
                {
                    var merged = new Dictionary<int, Insn>(f.Insns); foreach (var kv in insns) merged[kv.Key] = kv.Value;
                    var t = JumpTable(f.Seg, I, merged);
                    if (t != null && t.Count > 0) { tables[ip] = t; foreach (var x in t) { labels.Add(x); work.Add(x); } }
                    break;
                }
                else if (op == "call") calls.Add((f.Seg, (int)I.Ops[0].Val));
                else if (op is "callf" or "jmpf")
                {
                    var fo = I.Ops[0];
                    if (fo.FarSeg != Ne.ImpSel) calls.Add(((fo.FarSeg >> 3) - Ne.BaseIdx, fo.Off));
                    if (op == "jmpf") break;
                }
                else if (TERMINAL.Contains(op)) break;
                ip = I.Next;
            }
            if (insns.ContainsKey(ip) || f.Insns.ContainsKey(ip)) labels.Add(ip);
        }
        if (!hard)
        {
            // a tentative region must be self-consistent: jumps stay in the segment, calls go to known functions
            foreach (int l in labels) if (l >= c.Length) return false;
            foreach (var cl in calls)
            {
                if (!IsCodeSeg(cl.Item1)) return false;
                if (Get(cl) == null) return false;
            }
            if (insns.Count < 3) return false;
        }
        foreach (var kv in insns) f.Insns[kv.Key] = kv.Value;
        f.Labels.UnionWith(labels); foreach (var kv in tables) f.Tables[kv.Key] = kv.Value;
        foreach (var cl in calls) if (IsCodeSeg(cl.Item1)) Seed(cl.Item1, cl.Item2, called: hard);
        return true;
    }

    // ---------- code generation ----------
    sealed class EmitError : Exception { public EmitError(string m) : base(m) { } }
    static string Fname(int seg, int off) => $"F{seg}_{off:X4}";
    string ImpName(int idx) { var (mod, what) = ne.Imports[idx]; return $"Imp.{mod}_{what}"; }
    static string SegName(string name, int cs) => name == "cs" ? $"0x{cs:X}u" : name;
    static string Ea(Operand m)
    {
        var parts = new List<string>(m.Base);
        if (m.Disp != 0 || parts.Count == 0) parts.Add($"0x{m.Disp:X}u");
        return string.Join(" + ", parts);
    }
    static string Rd(Operand o, int cs) => o.Kind switch
    {
        "reg" => SegName(o.Name, cs),
        "imm" => $"0x{o.Val:X}u",
        "mem" => $"r{o.Size}({SegName(o.Seg, cs)}, {Ea(o)})",
        _ => throw new EmitError("rd " + o.Kind),
    };
    static string Wr(Operand o, string e, int cs)
    {
        if (o.Kind == "reg") { if (o.Name == "cs") throw new EmitError("write cs"); return $"{o.Name} = {e};"; }
        if (o.Kind == "mem") return $"w{o.Size}({SegName(o.Seg, cs)}, {Ea(o)}, {e});";
        throw new EmitError("wr " + o.Kind);
    }

    string EmitInsn(Func f, Insn I, int cs)
    {
        // C# statements for one instruction (control-flow fallthrough is handled by the caller)
        string op = I.Op; var ops = I.Ops;
        string rd(Operand o) => Rd(o, cs);
        string wr(Operand o, string e) => Wr(o, e, cs);
        static string L(long t) => $"L_{t:X4}";
        string ret = $"0x{I.Next:X}u";
        string CS = $"0x{cs:X}u";
        string ovr = SegName(I.SegOv ?? "ds", cs);
        // after a call: if the callee did not return to this call site, it is a non-local jump (see AttachLabels)
        string chk = $"if (ra != 0x{((long)cs << 16) | (long)I.Next:X}u) goto L_nl;";
        switch (op)
        {
            case "mov": return wr(ops[0], rd(ops[1]));
            case "add": case "or": case "adc": case "sbb": case "and": case "sub": case "xor":
                return wr(ops[0], $"{op}{ops[0].Size}({rd(ops[0])}, {rd(ops[1])})");
            case "cmp": return $"sub{ops[0].Size}({rd(ops[0])}, {rd(ops[1])});";
            case "test": return $"and{ops[0].Size}({rd(ops[0])}, {rd(ops[1])});";
            case "inc": case "dec": case "neg": return wr(ops[0], $"{op}{ops[0].Size}({rd(ops[0])})");
            case "not": return wr(ops[0], $"~{rd(ops[0])} & 0x{(1L << ops[0].Size) - 1:X}u");
            case "mul": case "imul": case "div": case "idiv": return $"{op}{ops[0].Size}({rd(ops[0])});";
            case "imul3": return wr(ops[0], $"imul{ops[0].Size}_2({rd(ops[1])}, {rd(ops[2])})");
            case "imul2": return wr(ops[0], $"imul{ops[0].Size}_2({rd(ops[0])}, {rd(ops[1])})");
            case "rol": case "ror": case "rcl": case "rcr": case "shl": case "shr": case "sar":
                return wr(ops[0], $"{op}{ops[0].Size}({rd(ops[0])}, {rd(ops[1])})");
            case "shld": case "shrd": return wr(ops[0], $"{op}{ops[0].Size}({rd(ops[0])}, {rd(ops[1])}, {rd(ops[2])})");
            case "push": return $"push{ops[0].Size}({rd(ops[0])});";
            case "pop":
                if (ops[0].Kind == "reg") return wr(ops[0], $"pop{ops[0].Size}()");
                return $"{{ uint t = pop{ops[0].Size}(); {wr(ops[0], "t")} }}";
            case "xchg":
                if (ops[0].Kind == "reg" && ops[1].Kind == "reg" && ops[0].Name == ops[1].Name) return ";";
                return $"{{ uint t = {rd(ops[0])}; {wr(ops[0], rd(ops[1]))} {wr(ops[1], "t")} }}";
            case "lea": return wr(ops[0], Ea(ops[1]));
            case "les": case "lds": case "lss": case "lfs": case "lgs":
            {
                var m = ops[1]; string sg = SegName(m.Seg, cs), e = Ea(m); int n = ops[0].Size / 8;
                return $"{{ uint o = r{ops[0].Size}({sg}, {e}), s = r16({sg}, {e} + {n}u); {ops[0].Name} = o; {op[1..]} = s; }}";
            }
            case "cbw": return "ax = sx8(al);";
            case "cwde": return "eax = sx16(ax);";
            case "cwd": return "dx = (ax & 0x8000u) != 0 ? 0xFFFFu : 0u;";
            case "cdq": return "edx = (eax & 0x80000000u) != 0 ? 0xFFFFFFFFu : 0u;";
            case "movzx": return wr(ops[0], rd(ops[1]));
            case "movsx": return wr(ops[0], $"sx{ops[1].Size}({rd(ops[1])})");
            case "nop": case "fwait": case "cli": case "sti": return ";";
            case "lahf": case "sahf": case "pusha": case "popa": case "daa": case "das": case "aaa": case "aas": return op + "();";
            case "aam": case "aad": return $"{op}({rd(ops[0])});";
            case "pushf": return "push16(getflags());";
            case "popf": return "setflags(pop16());";
            case "clc": return "cf = false;";
            case "stc": return "cf = true;";
            case "cmc": return "cf = !cf;";
            case "cld": return "df = false;";
            case "std": return "df = true;";
            case "xlat": return $"al = r8({ovr}, bx + al);";
            case "enter":
                if (ops[1].Val != 0) throw new EmitError("enter level");
                return $"push16(bp); bp = sp; sp = sp - 0x{ops[0].Val:X}u;";
            case "leave": return "sp = bp; bp = pop16();";
        }
        if (op.StartsWith("set")) return wr(ops[0], $"{COND[op[3..]]} ? 1u : 0u");
        if (op == "bt" && ops[0].Kind == "reg") return $"bt({rd(ops[0])}, {rd(ops[1])}, {ops[0].Size});";
        if (op is "movs" or "stos" or "lods" or "scas" or "cmps")
        {
            if (I.Asz != 16) throw new EmitError("32-bit string op");
            string call = $"{op}{I.Size}({(op is "movs" or "lods" or "cmps" ? ovr : "")})";
            if (I.Rep == null) return call + ";";
            if (op is "scas" or "cmps")
            {
                string want = I.Rep == "rep" ? "true" : "false";
                return $"while (cx != 0) {{ {call}; cx = cx - 1; if (zf != {want}) break; }}";
            }
            return $"while (cx != 0) {{ {call}; cx = cx - 1; }}";
        }
        if (op is "verr" or "verw") return $"zf = SelValid({rd(ops[0])});";
        if (op == "lar") return $"if (zf = SelValid({rd(ops[1])})) {wr(ops[0], $"SelRights({rd(ops[1])})")}";
        if (op == "lsl") return $"if (zf = SelValid({rd(ops[1])})) {wr(ops[0], "0xFFFFu")}";
        if (op == "int") return $"Int({rd(ops[0])});";
        if (op == "fpu")
        {
            if (ops.Count > 0) return $"Fpu.Mem(0x{I.Fop:X}, 0x{I.ModRm:X}, lin({SegName(ops[0].Seg, cs)}, {Ea(ops[0])}));";
            return $"Fpu.Reg(0x{I.Fop:X}, 0x{I.ModRm:X});";
        }
        // ---- control flow ----
        if (op[0] == 'j' && COND.TryGetValue(op[1..], out var cond)) return $"if ({cond}) goto {L(ops[0].Val)};";
        if (op == "jcxz") return $"if (cx == 0) goto {L(ops[0].Val)};";
        if (op == "loop") return $"cx = cx - 1; if (cx != 0) goto {L(ops[0].Val)};";
        if (op == "loope") return $"cx = cx - 1; if (cx != 0 && zf) goto {L(ops[0].Val)};";
        if (op == "loopne") return $"cx = cx - 1; if (cx != 0 && !zf) goto {L(ops[0].Val)};";
        if (op == "jmp") return $"goto {L(ops[0].Val)};";
        if (op == "call")
        {
            var t = (f.Seg, (int)ops[0].Val);
            if (Get(t) == null) return $"push16({ret}); CallNear({CS}, 0x{ops[0].Val:X}u); {chk}";
            return $"push16({ret}); {Fname(t.Item1, t.Item2)}(); {chk}";
        }
        if (op is "callf" or "jmpf")
        {
            var fo = ops[0];
            string pre = op == "callf" ? $"push16({CS}); push16({ret}); " : "";
            string post = op == "jmpf" ? " return;" : "";
            if (fo.FarSeg == Ne.ImpSel)
            {
                if (op == "callf") return pre + $"ra = 0x{((long)cs << 16) | (long)I.Next:X}u; CallImp({fo.Off}); " + chk + " // " + ImpName(fo.Off);
                return pre + $"ra = r32(ss, sp); CallImp({fo.Off});" + post + " // " + ImpName(fo.Off);
            }
            if (op == "callf") post = " " + chk;
            var t = ((fo.FarSeg >> 3) - Ne.BaseIdx, fo.Off);
            if (Get(t) == null) return pre + $"CallFar(0x{fo.FarSeg:X}u, 0x{fo.Off:X}u);" + post;
            return pre + Fname(t.Item1, t.Item2) + "();" + post;
        }
        if (op == "calli") return $"{{ uint t = {rd(ops[0])}; push16({ret}); CallNear({CS}, t); }} {chk}";
        if (op is "callfi" or "jmpfi")
        {
            var m = ops[0]; string sg = SegName(m.Seg, cs), e = Ea(m);
            string pre = op == "callfi" ? $"push16({CS}); push16({ret}); " : "";
            string post = op == "jmpfi" ? " return;" : " " + chk;
            return $"{{ uint o = r16({sg}, {e}), s = r16({sg}, {e} + 2u); {pre}CallFar(s, o); }}{post}";
        }
        if (op == "jmpi")
        {
            if (f.Tables.TryGetValue(I.Ip, out var t) && t.Count > 0)
            {
                string cases = string.Join(" ", t.Distinct().OrderBy(x => x).Select(x => $"case 0x{x:X}u: goto {L(x)};"));
                return $"switch ({rd(ops[0])}) {{ {cases} default: BadJump({CS}, 0x{I.Ip:X}u, {rd(ops[0])}); return; }}";
            }
            return $"{{ uint t = {rd(ops[0])}; CallNear({CS}, t); return; }}";   // tail call through a pointer
        }
        long nn = ops.Count > 0 ? ops[0].Val : 0;
        if (op == "ret") return $"ra = ({CS} << 16) | pop16(); {(nn != 0 ? $"sp = sp + 0x{nn:X}u; " : "")}return;";
        if (op == "retf") return $"ra = pop32(); {(nn != 0 ? $"sp = sp + 0x{nn:X}u; " : "")}return;";
        if (op == "iret") return "ra = pop32(); sp = sp + 2u; return;";
        throw new EmitError("unimplemented " + op);
    }

    void EmitFunc(Func f, List<string> o)
    {
        int cs = Ne.SelOf(f.Seg);
        o.Add($"    public static void {Fname(f.Seg, f.Entry)}()");
        o.Add("    {");
        var order = f.Insns.Keys.OrderBy(x => x).ToList();
        if (order.Count == 0) { o.Add($"        Bad(0x{cs:X}u, 0x{f.Entry:X}u, \"not code\"); }}"); o.Add(""); return; }
        if (order[0] != f.Entry) o.Add($"        goto L_{f.Entry:X4};");
        var pos = new Dictionary<int, int>(); for (int k = 0; k < order.Count; k++) pos[order[k]] = k;
        for (int k = 0; k < order.Count; k++)      // overlapping decodes fall through to a non-adjacent instruction
        {
            var I = f.Insns[order[k]];
            if (!TERMINAL.Contains(I.Op) && f.Insns.ContainsKey(I.Next) && (k + 1 >= order.Count || order[k + 1] != I.Next)) f.Labels.Add(I.Next);
        }
        for (int k = 0; k < order.Count; k++)
        {
            int ip = order[k]; var I = f.Insns[ip];
            string s;
            try { s = EmitInsn(f, I, cs); }
            catch (Exception e)
            {
                string msg = e is EmitError ? e.Message : e.GetType().Name + ": " + e.Message;
                unimpl[msg] = unimpl.GetValueOrDefault(msg) + 1;
                s = $"Bad(0x{cs:X}u, 0x{ip:X}u, \"{msg.Replace("\"", "'")}\");";
            }
            string lab = f.Labels.Contains(ip) ? $"L_{ip:X4}: " : "";
            o.Add($"        {lab}{s} // {I.ToString()[6..]}");
            if (!TERMINAL.Contains(I.Op))
            {
                int? nxt = k + 1 < order.Count ? order[k + 1] : null;
                if (I.Next != nxt)
                {
                    if (f.Insns.ContainsKey(I.Next)) o.Add($"        goto L_{I.Next:X4};");
                    else o.Add($"        Bad(0x{cs:X}u, 0x{I.Next:X}u, \"fell into undecodable bytes\"); return;");
                }
            }
        }
        foreach (int t in f.Labels.Where(x => !f.Insns.ContainsKey(x)).OrderBy(x => x))
            o.Add($"        L_{t:X4}: Bad(0x{cs:X}u, 0x{t:X}u, \"jump into undecodable bytes\"); return;");
        if (f.Extra.Count > 0)
        {
            string cases = string.Join(" ", f.Extra.OrderBy(x => x).Select(x => $"case 0x{((long)cs << 16) | (long)x:X}u: goto L_{x:X4};"));
            o.Add($"        L_nl: switch (ra) {{ {cases} }} return;");
        }
        else o.Add("        L_nl: return;");
        o.Add("    }");
        o.Add("");
    }

    /// <summary>The generated sources (file name -> text, lines joined with \n) and the segment image.</summary>
    public (List<(string name, string text)> files, byte[] image, int ninsn, List<string> missing) Generate(HashSet<string> implemented)
    {
        var files = new List<(string, string)>();
        var byseg = new OrderedDictionary<int, List<Func>>();
        foreach (var kv in funcs.OrderBy(k => k.Key.Item1).ThenBy(k => k.Key.Item2))
        {
            if (kv.Value == null) continue;
            if (!byseg.TryGetValue(kv.Key.Item1, out var l)) byseg.Add(kv.Key.Item1, l = new List<Func>());
            l.Add(kv.Value);
        }
        var head = new[] { "// Generated by recomp.py. Do not edit.", "#pragma warning disable CS0162, CS0164, CS1717, CS0219", "using static Recomp.Cpu;", "namespace Recomp;", "" };
        int ninsn = 0;
        foreach (var kv in byseg)
        {
            var o = new List<string>(head) { "public static unsafe partial class Prog", "{" };
            foreach (var f in kv.Value) { EmitFunc(f, o); ninsn += f.Insns.Count; }
            o.Add("}");
            files.Add(($"Seg{kv.Key:D2}.cs", string.Join("\n", o)));
        }
        // image + tables
        var t = new List<string>(head) { "public static unsafe partial class Prog", "{" };
        var n = ne;
        t.Add($"    public const string ModuleFile = \"{Path.GetFileName(path).ToUpperInvariant()}\";");
        t.Add($"    public const uint EntrySel = 0x{Ne.SelOf(n.Cs):X}u, EntryIp = 0x{n.Ip:X}u, DataSel = 0x{Ne.SelOf(n.AutoData):X}u, StackSel = 0x{Ne.SelOf(n.Ss):X}u;");
        t.Add($"    public const uint InitSp = 0x{n.Sp:X}u, HeapSize = 0x{n.Heap:X}u, StackSize = 0x{n.Stack:X}u;");
        t.Add("    public static readonly (uint sel, int size, bool data)[] Segments = {");
        foreach (var s in n.Segs.Skip(1)) t.Add($"        (0x{Ne.SelOf(s.Idx):X}u, 0x{s.Size:X}, {(s.IsData ? "true" : "false")}),");
        t.Add("    };");
        t.Add("    public static void Register()");
        t.Add("    {");
        foreach (var kv in funcs.OrderBy(k => k.Key.Item1).ThenBy(k => k.Key.Item2))
            if (kv.Value != null) t.Add($"        Funcs[0x{((long)Ne.SelOf(kv.Key.Item1) << 16) | (long)kv.Key.Item2:X}u] = {Fname(kv.Key.Item1, kv.Key.Item2)};");
        t.Add($"        ImportNames = new[] {{ {string.Join(", ", n.Imports.Select(i => $"\"{i.mod}_{i.what}\""))} }};");
        t.Add("        Imports = new System.Action[] {");
        var missing = new List<string>();
        foreach (var (mod, what) in n.Imports)
        {
            string name = $"{mod}_{what}";
            if (implemented.Contains(name)) t.Add($"            Imp.{name},");
            else { missing.Add(name); t.Add($"            () => Imp.Missing(\"{name}\"),"); }
        }
        t.Add("        };");
        t.Add("    }");
        t.Add("}");
        if (missing.Count > 0)
        {
            t.Add("public static unsafe partial class Imp");
            t.Add("{");
            foreach (var name in missing) t.Add($"    public static void {name}() => Missing(\"{name}\");");
            t.Add("}");
        }
        files.Add(("SegTables.cs", string.Join("\n", t)));
        // segment images
        var img = new MemoryStream();
        foreach (var s in n.Segs.Skip(1))
        {
            img.Write(BitConverter.GetBytes((uint)Ne.SelOf(s.Idx))); img.Write(BitConverter.GetBytes(s.Data.Length)); img.Write(s.Data);
        }
        return (files, img.ToArray(), ninsn, missing);
    }

    /// <summary>Reads a seeds file: "seg off" (hex offset) adds a function, "L seg off" a label; # starts a comment.</summary>
    public static (List<(int, int)> seeds, List<(int, int)> labels) ReadSeeds(IEnumerable<string> lines)
    {
        var seeds = new List<(int, int)>(); var labels = new List<(int, int)>();
        foreach (var raw in lines)
        {
            var w = raw.Split('#')[0].Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (w.Length == 2) seeds.Add((int.Parse(w[0]), Convert.ToInt32(w[1], 16)));
            if (w.Length == 3 && w[0] == "L") labels.Add((int.Parse(w[1]), Convert.ToInt32(w[2], 16)));
        }
        return (seeds, labels);
    }
}
