// Moving a breed's special tricks to another breed (see recomp\research\BEHAVIOUR_NOTES.md).
//   * behaviour script (SCP): actions 962-1003 are the breed's own block; they are copied from the donor, plus
//     any other action they call that differs between the two breeds. Sound numbers are re-pointed by file name.
//   * sounds: missing ones are added to the breed's sound list and their WAVs copied in.
//   * costume props: [Add Ball] groups 15+ (with their bands and textures) replace the target's; group numbers
//     are kept because the script switches prop group g with dial 40+g. Props pinned to a body ball the target
//     leaves out are re-pinned to the nearest one it has. Rows are written comma-separated (the game needs that).
//   * decision table (SDB in .ODD, RDB in .ODX): rows for events that lead to breed reactions (250, 282-301)
//     come from the donor. A hatched pet's own copy (CODE.RMB) is updated the same way.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace OddLauncher;

public static class Scp
{
    public sealed class Action { public int Count, From, To, Type, X, Flag; public List<ushort[]> Scripts = new(); }

    // argument types of opcodes 30000+n, from the game's own opcode table: a action, b ball, c cue, d sound,
    // f dial, o sprite, s frame, # number
    static readonly string[] Args = {
        "", "", "a", "", "b##", "", "", "f#", "c", "#", "f", "", "f", "o", "", "", "", "b", "", "", "##", "", "o", "", "",
        "a#", "a##", "a", "##", "f", "f", "ss", "s", "s", "f####", "f#", "f#", "f#", "f#", "#", "#", "#", "", "#", "#",
        "d", "dd", "ddd", "dddd", "ddddd", "d", "dd", "ddd", "dddd", "ddddd", "#", "#", "#", "", "#", "f", "f", "o###", "", "" };

    public static (byte[] head, List<Action> actions) Read(byte[] d)
    {
        int i = Array.IndexOf(d, (byte)0) + 1;
        int n = BitConverter.ToUInt16(d, i + 6);
        int code0 = i + 8 + 16 * n + 4;
        var list = new List<Action>();
        for (int k = 0; k < n; k++)
        {
            int p = i + 8 + 16 * k;
            ushort H(int o) => BitConverter.ToUInt16(d, p + o);
            var a = new Action { Count = H(0), From = H(2), To = H(4), Type = H(6), X = H(8), Flag = H(10) };
            int off = BitConverter.ToInt32(d, p + 12);
            for (int s = 0; s < a.Count; s++)
            {
                int at = code0 + 2 * off, len = BitConverter.ToUInt16(d, at);
                var w = new ushort[len - 1];
                for (int j = 0; j < w.Length; j++) w[j] = BitConverter.ToUInt16(d, at + 2 + 2 * j);
                a.Scripts.Add(w); off += len;
            }
            list.Add(a);
        }
        return (d.AsSpan(0, i + 8).ToArray(), list);
    }

    public static byte[] Write(byte[] head, List<Action> actions)
    {
        var table = new List<byte>(); var code = new List<ushort>();
        foreach (var a in actions)
        {
            int off = code.Count;
            foreach (var s in a.Scripts) { code.Add((ushort)(s.Length + 1)); code.AddRange(s); }
            foreach (int v in new[] { a.Count, a.From, a.To, a.Type, a.X, a.Flag }) table.AddRange(BitConverter.GetBytes((ushort)v));
            table.AddRange(BitConverter.GetBytes(off));
        }
        var outp = new List<byte>(head); outp.AddRange(table); outp.AddRange(BitConverter.GetBytes(code.Count));
        foreach (var w in code) outp.AddRange(BitConverter.GetBytes(w));
        return outp.ToArray();
    }

    /// <summary>Every argument of a script: (type letter, position). A 'rand a b' argument gives two positions.</summary>
    public static IEnumerable<(char type, int pos)> Operands(ushort[] s)
    {
        for (int k = 0; k < s.Length; )
        {
            int w = s[k];
            if (w < 30000 || w > 30064) { k++; continue; }          // a single frame number
            k++;
            foreach (char t in Args[w - 30000])
            {
                if (k < s.Length && s[k] == 30028) { yield return (t, k + 1); yield return (t, k + 2); k += 3; }
                else { if (k < s.Length) yield return (t, k); k++; }
            }
        }
    }

    public static bool Same(Action a, Action b) =>
        a.From == b.From && a.To == b.To && a.Scripts.Count == b.Scripts.Count && a.Scripts.Zip(b.Scripts).All(z => z.First.AsSpan().SequenceEqual(z.Second));
}

public static class Tricks
{
    const int FirstAdded = 67;
    static readonly int[] Block = Enumerable.Range(962, 21).Concat(Enumerable.Range(984, 20)).ToArray();
    static readonly HashSet<int> BreedReactions = new(new[] { 250 }.Concat(Enumerable.Range(282, 20)));
    static readonly Dictionary<int, int> Fallback = new()
    {
        [9] = 8, [8] = 24, [11] = 10, [10] = 24, [48] = 47, [47] = 46, [46] = 45, [45] = 44, [44] = 43, [43] = 3,
        [41] = 0, [42] = 1, [4] = 6, [5] = 6, [7] = 24, [29] = 24, [30] = 24, [31] = 24, [55] = 24, [56] = 55,
        [63] = 24, [64] = 24, [65] = 24, [66] = 24,
    };

    public sealed class Plan
    {
        public string Donor, DonorTitle;
        public string Lnz;                                   // the target's breed text with the donor's props
        public byte[] Scp;
        // Lines of CODE_SND (first line is the header). Each breed has two parallel lists: the .ODD's "lite" one
        // (rarer sounds swapped for similar ones) and the .ODX's full one; a script's sound number means the
        // same slot in both, so they are kept apart and grown together.
        public List<string> SoundList, SoundListX;
        public bool SoundsChanged;
        public List<(string name, byte[] data)> Wavs = new();
        public Dictionary<int, int[]> Rows = new();          // event -> chance + three (reaction, weight, x)
        public List<string> Report = new();
    }

    static string Text(byte[] d, (int off, int len) r) => Encoding.Latin1.GetString(d, r.off, r.len).TrimEnd('\0').Replace("\r\n", "\n");
    static string OdxOf(string odd) => Directory.GetFiles(Path.GetDirectoryName(odd), Path.GetFileNameWithoutExtension(odd) + ".odx").FirstOrDefault();
    static string CodeOf(Dictionary<(string type, string name), (int off, int len)> res) => res.Keys.First(k => k.type == "TAG").name;

    static List<int> Nums(string line)
    {
        string body = line.Split(';')[0]; int c = body.IndexOf("//"); if (c >= 0) body = body[..c];
        return Regex.Matches(body, @"-?\d+").Select(m => int.Parse(m.Value)).ToList();
    }
    static bool IsRow(string l) => Regex.IsMatch(l, @"^\s*-?\d");

    sealed class Section { public string Name; public List<string> Lines = new(); }
    static List<Section> Sections(string text)
    {
        var res = new List<Section> { new() };
        foreach (var line in text.Split('\n'))
        {
            var m = Regex.Match(line, @"^\[(.+)\]\s*$");
            if (m.Success) res.Add(new Section { Name = m.Groups[1].Value, Lines = { line } });
            else res[^1].Lines.Add(line);
        }
        return res;
    }
    static Section Find(List<Section> s, string name) => s.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
    static List<List<int>> RowsOf(Section s) => s == null ? new() : s.Lines.Skip(1).Where(IsRow).Select(Nums).ToList();

    /// <summary>Works out every change for giving the target (its file plus its current breed text) the donor's tricks.</summary>
    public static Plan Make(string targetOdd, string targetLnz, string donorOdd, string donorTitle)
    {
        var p = new Plan { Donor = donorOdd, DonorTitle = donorTitle };
        var td = File.ReadAllBytes(targetOdd); var tr = NeFile.Resources(td); string tcode = CodeOf(tr);
        var dd = File.ReadAllBytes(donorOdd); var dr = NeFile.Resources(dd); string dcode = CodeOf(dr);
        string todx = OdxOf(targetOdd), dodx = OdxOf(donorOdd);
        byte[] tx = todx != null ? File.ReadAllBytes(todx) : null, dx = dodx != null ? File.ReadAllBytes(dodx) : null;
        var txr = tx != null ? NeFile.Resources(tx) : null; var dxr = dx != null ? NeFile.Resources(dx) : null;

        // ---- sound lists
        List<string> List(byte[] a, Dictionary<(string, string), (int, int)> ar, string code)
        {
            if (a == null || !ar.TryGetValue(("TXT", code + "_SND"), out var r)) return null;
            var l = Text(a, r).Split('\n').Select(s => s.TrimEnd()).ToList();
            while (l.Count > 1 && l[^1].Trim().Length == 0) l.RemoveAt(l.Count - 1);
            return l;
        }
        p.SoundList = List(td, tr, tcode); p.SoundListX = List(tx, txr, tcode);
        if (p.SoundList == null && p.SoundListX == null) throw new InvalidDataException("no sound list in " + Path.GetFileName(targetOdd));
        var dsnd = List(dd, dr, dcode); var dsndX = List(dx, dxr, dcode) ?? dsnd; dsnd ??= dsndX;
        // match sounds by their full (.ODX) name, which tells apart the sounds the lite list merges
        var tfull = (p.SoundListX ?? p.SoundList).Skip(1).Select(s => s.Trim().ToUpperInvariant()).ToList();
        var dnames = dsndX.Skip(1).Select(s => s.Trim().ToUpperInvariant()).ToList();
        var added = new List<string>();
        int Sound(int n)
        {
            if (n < 0 || n >= dnames.Count) return n;
            int i = tfull.IndexOf(dnames[n]); if (i >= 0) return i;
            tfull.Add(dnames[n]); added.Add(dnames[n]);
            string lite = n + 1 < dsnd.Count ? dsnd[1 + n].Trim() : dsndX[1 + n].Trim();
            p.SoundList?.Add(lite); p.SoundListX?.Add(dsndX[1 + n].Trim());
            return tfull.Count - 1;
        }

        // ---- script
        var (thead, tacts) = Scp.Read(td.AsSpan(tr[("SCP", tcode)].off, tr[("SCP", tcode)].len).ToArray());
        var (_, dacts) = Scp.Read(dd.AsSpan(dr[("SCP", dcode)].off, dr[("SCP", dcode)].len).ToArray());
        var copy = new HashSet<int>(Block); var todo = new Stack<int>(Block); var extra = new List<int>();
        while (todo.Count > 0)
        {
            int a = todo.Pop();
            foreach (var s in dacts[a].Scripts)
                foreach (var (t, pos) in Scp.Operands(s))
                    if (t == 'a' && s[pos] < dacts.Count && !copy.Contains(s[pos]) && !Scp.Same(tacts[s[pos]], dacts[s[pos]]))
                    { copy.Add(s[pos]); todo.Push(s[pos]); extra.Add(s[pos]); }
        }
        foreach (int a in copy)
        {
            var src = dacts[a];
            var na = new Scp.Action { Count = src.Count, From = src.From, To = src.To, Type = src.Type, X = src.X, Flag = src.Flag };
            foreach (var s in src.Scripts)
            {
                var c = (ushort[])s.Clone();
                foreach (var (t, pos) in Scp.Operands(c)) if (t == 'd') c[pos] = (ushort)Sound(c[pos]);
                na.Scripts.Add(c);
            }
            tacts[a] = na;
        }
        p.Scp = Scp.Write(thead, tacts);
        p.Report.Add($"{copy.Count} trick actions" + (extra.Count > 0 ? $" (including {extra.Count} they use)" : ""));

        // ---- sounds to copy in
        p.SoundsChanged = added.Count > 0;
        foreach (var s in added)
        {
            string wav = Path.GetFileNameWithoutExtension(s.Replace('\\', '/')).ToUpperInvariant();
            if (dr.TryGetValue(("WAV", wav), out var w)) p.Wavs.Add((wav, dd.AsSpan(w.off, w.len).ToArray()));
            else if (dxr != null && dxr.TryGetValue(("WAV", wav), out w)) p.Wavs.Add((wav, dx.AsSpan(w.off, w.len).ToArray()));
        }
        if (added.Count > 0) p.Report.Add($"{added.Count} sounds");

        // ---- props
        p.Lnz = Props(targetLnz, Text(dd, dr[("LNZ", dcode)]), p.Report);

        // ---- decision table rows
        Dictionary<int, int[]> Table(byte[] a, Dictionary<(string, string), (int, int)> ar, string type, string code)
        {
            var rows = new Dictionary<int, int[]>();
            if (a == null || !ar.TryGetValue((type, code), out var r)) return rows;
            foreach (var line in Text(a, r).Split('\n'))
            {
                var v = Nums(line); if (v.Count == 11 && IsRow(line)) rows[v[0]] = v.Skip(1).ToArray();
            }
            return rows;
        }
        var trow = Table(tx, txr, "RDB", tcode); if (trow.Count == 0) trow = Table(td, tr, "SDB", tcode);
        var drow = Table(dx, dxr, "RDB", dcode); if (drow.Count == 0) drow = Table(dd, dr, "SDB", dcode);
        bool Special(int[] r) => r != null && (BreedReactions.Contains(r[1]) || BreedReactions.Contains(r[4]) || BreedReactions.Contains(r[7]));
        foreach (int ev in trow.Keys.Union(drow.Keys).OrderBy(e => e))
        {
            trow.TryGetValue(ev, out var t); drow.TryGetValue(ev, out var dv);
            if (!Special(t) && !Special(dv)) continue;
            if (dv != null) p.Rows[ev] = dv;
            else
            {
                var v = (int[])t.Clone();
                foreach (int k in new[] { 1, 4, 7 }) if (BreedReactions.Contains(v[k])) { v[k] = -1; v[k + 1] = 0; }
                p.Rows[ev] = v;
            }
        }
        p.Report.Add($"{p.Rows.Count} reactions");
        return p;
    }

    static string Props(string targetText, string donorText, List<string> report)
    {
        var ts = Sections(targetText.Replace("\r\n", "\n")); var ds = Sections(donorText);
        var tab = Find(ts, "Add Ball"); var dab = Find(ds, "Add Ball");
        var tv = RowsOf(tab); var dv = RowsOf(dab);
        var keep = Enumerable.Range(0, tv.Count).Where(i => tv[i].Count > 12 && tv[i][12] < 15).ToList();
        for (bool changed = true; changed; )
        {
            changed = false; var ks = new HashSet<int>(keep);
            foreach (int i in keep.ToList())
                if (tv[i][0] >= FirstAdded && !ks.Contains(tv[i][0] - FirstAdded)) { keep.Remove(i); changed = true; }
        }
        var tmap = keep.Select((old, k) => (old, k)).ToDictionary(x => FirstAdded + x.old, x => FirstAdded + x.k);
        var take = Enumerable.Range(0, dv.Count).Where(j => dv[j].Count > 12 && dv[j][12] >= 15).ToList();
        var dmap = take.Select((old, k) => (old, k)).ToDictionary(x => FirstAdded + x.old, x => FirstAdded + keep.Count + x.k);
        var omitted = RowsOf(Find(ts, "Omissions")).Where(v => v.Count > 0).Select(v => v[0]).ToHashSet();
        // textures
        List<string[]> Tex(List<Section> s) => Find(s, "Texture List")?.Lines.Skip(1).Where(l => l.Trim().Length > 0 && !l.Trim().StartsWith(";"))
            .Select(l => l.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)).Where(a => a.Length >= 2).ToList() ?? new();
        var ttex = Tex(ts); var dtex = Tex(ds); var newtex = new List<string[]>();
        int TexOf(int n)
        {
            if (n < 0 || n >= dtex.Count) return n;
            var all = ttex.Concat(newtex).ToList();
            int i = all.FindIndex(t => t[0].Equals(dtex[n][0], StringComparison.OrdinalIgnoreCase) && t[1] == dtex[n][1]);
            if (i >= 0) return i;
            newtex.Add(dtex[n]); return ttex.Count + newtex.Count - 1;
        }
        var rows = keep.Select(i => { var v = tv[i].ToList(); v[0] = tmap.GetValueOrDefault(v[0], v[0]); return v; }).ToList();
        int repinned = 0;
        foreach (int j in take)
        {
            var v = dv[j].ToList();
            if (v[0] >= FirstAdded) { if (!dmap.TryGetValue(v[0], out int nb)) continue; v[0] = nb; }
            else if (omitted.Contains(v[0]))
            {
                int b = v[0];
                while (omitted.Contains(b) && Fallback.TryGetValue(b, out int up)) b = up;
                if (omitted.Contains(b)) b = 24;
                v[0] = b; repinned++;
            }
            if (v.Count > 13) v[13] = TexOf(v[13]);
            rows.Add(v);
        }
        // bands
        var removed = Enumerable.Range(0, tv.Count).Where(i => !keep.Contains(i)).Select(i => FirstAdded + i).ToHashSet();
        var lines = new List<List<int>>();
        foreach (var v in RowsOf(Find(ts, "Linez")))
        {
            if (v.Count < 2 || removed.Contains(v[0]) || removed.Contains(v[1])) continue;
            var c = v.ToList(); c[0] = tmap.GetValueOrDefault(c[0], c[0]); c[1] = tmap.GetValueOrDefault(c[1], c[1]); lines.Add(c);
        }
        int bands = 0;
        foreach (var v in RowsOf(Find(ds, "Linez")))
        {
            if (v.Count < 2) continue;
            int a = v[0], b = v[1];
            bool ok = (dmap.ContainsKey(a) || dmap.ContainsKey(b)) && (dmap.ContainsKey(a) || a < FirstAdded) && (dmap.ContainsKey(b) || b < FirstAdded);
            if (!ok) continue;
            var c = v.ToList(); c[0] = dmap.GetValueOrDefault(a, a); c[1] = dmap.GetValueOrDefault(b, b); lines.Add(c); bands++;
        }
        string Row(List<int> v) => string.Join(",\t", v);           // the game reads comma-separated rows
        var outp = new List<string>();
        foreach (var s in ts)
        {
            switch (s.Name?.ToLowerInvariant())
            {
                case "add ball":
                    // rows with the comment lines in front of them kept (the comments name the props in the editor)
                    outp.Add(s.Lines[0]);
                    int r = 0;
                    void Emit(IEnumerable<string> src, Func<int, bool> wanted, bool header)
                    {
                        var pending = new List<string>(); int idx = 0;
                        foreach (var l in src)
                        {
                            if (IsRow(l)) { if (wanted(idx++)) { outp.AddRange(pending); outp.Add(Row(rows[r++])); } pending.Clear(); }
                            else if (l.Trim().StartsWith(";")) { if (header && idx == 0) outp.Add(l); else pending.Add(l); }
                        }
                    }
                    var keepSet = keep.ToHashSet(); var takeSet = take.Where(j => dv[j][0] < FirstAdded || dmap.ContainsKey(dv[j][0])).ToHashSet();
                    Emit(s.Lines.Skip(1), i => keepSet.Contains(i), true);
                    Emit(dab.Lines.Skip(1), j => takeSet.Contains(j), false);
                    outp.Add(""); break;
                case "linez":
                    outp.Add(s.Lines[0]); outp.AddRange(lines.Select(Row)); outp.Add(""); break;
                case "texture list":
                    outp.Add(s.Lines[0]); outp.AddRange(s.Lines.Skip(1).Where(l => l.Trim().Length > 0));
                    outp.AddRange(newtex.Select(t => $"{t[0]}        {t[1]}")); outp.Add(""); break;
                default: outp.AddRange(s.Lines); break;
            }
        }
        report.Add($"{take.Count} prop balls" + (repinned > 0 ? $" ({repinned} moved to the nearest body part this breed has)" : ""));
        return string.Join("\n", outp);
    }

    /// <summary>Writes everything except the breed text (the editor saves that) into a breed's files.</summary>
    public static void Write(Plan p, string odd, string code)
    {
        string odx = OdxOf(odd);
        NeWriter.Replace(odd, "SCP", code, p.Scp);
        if (p.SoundsChanged)
        {
            foreach (var (f, list) in new[] { (odd, p.SoundList ?? p.SoundListX), (odx, p.SoundListX ?? p.SoundList) })
                if (f != null && NeWriter.Has(f, "TXT", code + "_SND"))
                    NeWriter.Replace(f, "TXT", code + "_SND", Encoding.Latin1.GetBytes(string.Join("\r\n", list) + "\r\n\0"));
            foreach (var (name, data) in p.Wavs) NeWriter.Add(odx ?? odd, "WAV", name, data);
        }
        foreach (var (f, type) in new[] { (odd, "SDB"), (odx, "RDB") })
        {
            if (f == null || !NeWriter.Has(f, type, code)) continue;
            var d = File.ReadAllBytes(f); var r = NeFile.Resources(d)[(type, code)];
            var lines = Text(d, r).Split('\n').ToList(); var seen = new HashSet<int>();
            for (int i = 0; i < lines.Count; i++)
            {
                var v = Nums(lines[i]);
                if (v.Count == 11 && IsRow(lines[i]) && p.Rows.TryGetValue(v[0], out var nv)) { lines[i] = TableRow(v[0], nv); seen.Add(v[0]); }
            }
            int at = lines.FindLastIndex(l => IsRow(l)) + 1;
            foreach (var kv in p.Rows.Where(kv => !seen.Contains(kv.Key))) lines.Insert(at++, TableRow(kv.Key, kv.Value));
            NeWriter.Replace(f, type, code, Encoding.Latin1.GetBytes(string.Join("\r\n", lines) + "\0"));
        }
    }
    static string TableRow(int ev, int[] v) => "\t" + string.Join(" ", new[] { ev }.Concat(v).Select(x => x.ToString().PadLeft(4)));

    /// <summary>A hatched pet keeps its own copy of the decision table (CODE.RMB, rows by event number in the
    /// first section). Puts the new rows there too, keeping a copy of the old file. Returns false if there is none.</summary>
    public static bool UpdatePet(string folder, string code, Plan p)
    {
        string path = Path.Combine(folder, code + ".RMB");
        if (!File.Exists(path)) return false;
        var lines = File.ReadAllText(path, Encoding.Latin1).Split("\r\n").ToList();
        int start = lines.FindIndex(l => l.StartsWith("MTB Section 1")); if (start < 0) return false;
        // rows follow the header and one blank line, one per event, until the next section
        int first = start + 2;
        File.Copy(path, path + ".before-tricks", true);
        foreach (var kv in p.Rows)
        {
            int i = first + kv.Key;
            if (i < lines.Count && !lines[i].StartsWith("MTB")) lines[i] = "\t" + string.Join(" ", kv.Value.Select(x => x.ToString().PadLeft(4)));
        }
        File.WriteAllText(path, string.Join("\r\n", lines), Encoding.Latin1);
        return true;
    }
}
