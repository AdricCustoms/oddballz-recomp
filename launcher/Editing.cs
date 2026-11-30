// Breed edits shared by the editor window and the scripted sample: adding, removing and connecting balls,
// textures, importing images as textures, and writing breeds to disk. Every edit changes the breed text
// (LNZ) and re-poses the model, so the text stays the single source of truth.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OddLauncher;

public static class BreedEdits
{
    public const int MaxBalls = 255;        // the game refuses more than 255 balls in total

    /// <summary>Adds a ball hanging off another ball. Offsets are in the breed's own units (before scaling).
    /// Returns the new ball's number.</summary>
    public static int AddBall(BreedModel m, int baseBall, int x, int y, int z, int color, int size, int texture = -1, int outline = -1, int outlineColor = 0, int group = 0)
    {
        if (m.Balls.Count >= MaxBalls) throw new InvalidOperationException($"the game allows at most {MaxBalls} balls in a breed");
        if (baseBall < 0 || baseBall >= m.Balls.Count) throw new ArgumentException("choose the ball to attach the new ball to");
        // body area: which part of the pet reacts when this ball is touched; reuse what other balls on the same base use
        var rows = m.Lnz.Rows("Add Ball");
        int area = rows.Where(r => r.Length > 11 && (int)r[0] == baseBall).Select(r => (int)r[11]).FirstOrDefault(8);
        m.Lnz.AppendRow("Add Ball", $"{baseBall}, \t{x}, \t{y}, \t{z}, \t{color}, \t{outlineColor}, \t0, \t0, \t0, \t{outline}, \t{size}, \t{area}, \t{group}, \t{texture}");
        int index = m.Balls.Count;
        m.Pose();
        return index;
    }

    public static void MoveAdded(BreedModel m, Ball b, int x, int y, int z)
    {
        if (!b.Added) return;
        m.Lnz.SetValue("Add Ball", b.Row, 1, x); m.Lnz.SetValue("Add Ball", b.Row, 2, y); m.Lnz.SetValue("Add Ball", b.Row, 3, z);
        m.Pose();
    }

    /// <summary>Removes a ball. Skeleton balls are hidden through [Omissions] (they are part of every pet's animation);
    /// added balls are deleted and every reference to the balls after it is renumbered.</summary>
    /// <summary>Added balls hanging off this ball, directly or through other added balls (highest number first).</summary>
    public static List<int> AttachedTo(BreedModel m, int k)
    {
        var set = new HashSet<int>(); var todo = new Queue<int>(); todo.Enqueue(k);
        while (todo.Count > 0)
        {
            int p = todo.Dequeue();
            foreach (var b in m.Balls) if (b.Added && b.Base == p && b.Index != k && set.Add(b.Index)) todo.Enqueue(b.Index);
        }
        return set.OrderByDescending(i => i).ToList();
    }

    /// <summary>Removes a ball and the added balls attached to it.</summary>
    public static void RemoveBall(BreedModel m, int k)
    {
        foreach (int a in AttachedTo(m, k)) RemoveOne(m, a);     // highest first, so k keeps its number
        RemoveOne(m, k);
    }

    static void RemoveOne(BreedModel m, int k)
    {
        var b = m.Balls[k];
        if (!b.Added)
        {
            // The game still draws bands to a hidden ball (and does not redraw around it, leaving trails),
            // so its bands go too.
            var bands = m.Lnz.Rows("Linez");
            m.Lnz.DeleteRows("Linez", Enumerable.Range(0, bands.Count).Where(i => bands[i].Length >= 2 && ((int)bands[i][0] == k || (int)bands[i][1] == k)));
            if (!b.Omitted) m.Lnz.AppendRow("Omissions", k.ToString());
            m.Pose(); return;
        }
        var z = m.Lnz;
        int newBase = b.Base > k ? b.Base - 1 : b.Base;
        // balls hanging off the removed ball move to its base
        var add = z.Rows("Add Ball");
        for (int i = 0; i < add.Count; i++)
        {
            if (i == b.Row || add[i].Length == 0) continue;
            int v = (int)add[i][0], nv = v == k ? newBase : v > k ? v - 1 : v;
            if (nv != v) z.SetValue("Add Ball", i, 0, nv);
        }
        // lines to the removed ball go; later numbers shift down
        var lines = z.Rows("Linez"); var dropLines = new List<int>();
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].Length < 2) continue;
            if ((int)lines[i][0] == k || (int)lines[i][1] == k) { dropLines.Add(i); continue; }
            for (int c = 0; c < 2; c++) if ((int)lines[i][c] > k) z.SetValue("Linez", i, c, lines[i][c] - 1);
        }
        var oms = z.Rows("Omissions"); var dropOms = new List<int>();
        for (int i = 0; i < oms.Count; i++)
        {
            if ((int)oms[i][0] == k) dropOms.Add(i);
            else if ((int)oms[i][0] > k) z.SetValue("Omissions", i, 0, oms[i][0] - 1);
        }
        foreach (var (sec, cols) in new[] { ("Project Ball", 2), ("Move Up", 1), ("Move Foward", 1), ("Move Sideways", 1), ("Whiskers", 2), ("Head Balls", 1) })
        {
            var rr = z.Rows(sec);
            for (int i = 0; i < rr.Count; i++)
                for (int c = 0; c < Math.Min(cols, rr[i].Length); c++)
                    if ((int)rr[i][c] > k) z.SetValue(sec, i, c, rr[i][c] - 1);
        }
        z.DeleteRows("Linez", dropLines);
        z.DeleteRows("Omissions", dropOms);
        z.DeleteRows("Add Ball", new[] { b.Row });
        m.Pose();
    }

    /// <summary>Brings back a skeleton ball hidden through [Omissions].</summary>
    public static void RestoreBall(BreedModel m, int k)
    {
        var oms = m.Lnz.Rows("Omissions");
        m.Lnz.DeleteRows("Omissions", Enumerable.Range(0, oms.Count).Where(i => (int)oms[i][0] == k));
        m.Pose();
    }

    /// <summary>Joins two balls with a tapered band ("linez"). Thickness is a percentage of each ball's size;
    /// colour -1 takes the first ball's colour.</summary>
    public static void Connect(BreedModel m, int a, int b, int color = -1, int startPct = 100, int endPct = 100)
    {
        if (a == b) throw new ArgumentException("pick a different ball to connect to");
        if (m.Lines.Any(l => (l.A == a && l.B == b) || (l.A == b && l.B == a))) throw new ArgumentException("those balls are already connected");
        m.Lnz.AppendRow("Linez", $"{a}, \t{b}, \t1, \t{color}, \t-1, \t-1, \t{startPct}, \t{endPct}");
        m.Pose();
    }
    public static void Disconnect(BreedModel m, Line l) { m.Lnz.DeleteRows("Linez", new[] { l.Row }); m.Pose(); }
    public static void SetLine(BreedModel m, Line l, int color, int startPct, int endPct)
    {
        m.Lnz.SetValue("Linez", l.Row, 3, color); m.Lnz.SetValue("Linez", l.Row, 6, startPct); m.Lnz.SetValue("Linez", l.Row, 7, endPct);
        m.Pose();
    }

    /// <summary>Sets a ball's texture (index into [Texture List], -1 for a plain colour).</summary>
    public static void SetTexture(BreedModel m, Ball b, int texture)
    {
        if (b.Added) { m.Lnz.EnsureColumns("Add Ball", b.Row, 13, 0); m.Lnz.SetValue("Add Ball", b.Row, 13, texture); }
        else { m.Lnz.EnsureColumns("Ballz Info", b.Index, 7, 0); m.Lnz.SetValue("Ballz Info", b.Index, 7, texture); }
        m.Pose();
    }
    public static void SetColour(BreedModel m, Ball b, int color)
    {
        if (b.Added) m.Lnz.SetValue("Add Ball", b.Row, 4, color); else m.Lnz.SetValue("Ballz Info", b.Index, 0, color);
        m.Pose();
    }
    public static void SetSize(BreedModel m, Ball b, int size)
    {
        if (b.Added) m.Lnz.SetValue("Add Ball", b.Row, 10, size); else m.Lnz.SetValue("Ballz Info", b.Index, 5, size);
        m.Pose();
    }

    /// <summary>Adds a texture file (path as the game writes it, e.g. \art\textures\leopard.bmp) to the breed's
    /// texture list, or finds it if already there. Returns its index.</summary>
    public static int AddTexture(BreedModel m, string gamePath, bool single)
    {
        var list = m.Lnz.TextureList();
        int i = list.FindIndex(t => t.path.Equals(gamePath, StringComparison.OrdinalIgnoreCase) && t.single == single);
        if (i >= 0) return i;
        m.Lnz.AppendRow("Texture List", gamePath + " " + (single ? "1" : "0"), textRows: true);
        m.Pose();
        return list.Count;
    }

    /// <summary>Converts any picture to a 256-colour texture in the game's palette and saves it in art\textures.
    /// Returns the path as breed files write it.</summary>
    public static string ImportTexture(string imageFile, Skeleton skel, int maxSize = 128)
    {
        var frame = BitmapDecoder.Create(new Uri(Path.GetFullPath(imageFile)), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        BitmapSource src = frame;
        double scale = Math.Min(1.0, (double)maxSize / Math.Max(src.PixelWidth, src.PixelHeight));
        if (scale < 1) src = new TransformedBitmap(src, new ScaleTransform(scale, scale));
        src = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = src.PixelWidth, h = src.PixelHeight; var px = new byte[w * h * 4];
        src.CopyPixels(px, w * 4, 0);
        string stem = new string(Path.GetFileNameWithoutExtension(imageFile).ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
        if (stem.Length == 0) stem = "TEX";
        if (stem.Length > 8) stem = stem.Substring(0, 8);
        string dir = Path.Combine(BreedStore.GameDir, "ART", "TEXTURES"), name = stem;
        for (int n = 2; File.Exists(Path.Combine(dir, name + ".BMP")); n++) name = stem.Substring(0, Math.Min(stem.Length, 8 - n.ToString().Length)) + n;
        int stride = (w + 3) & ~3;
        var bmp = new byte[54 + 1024 + stride * h];
        void I32(int at, int v) => BitConverter.GetBytes(v).CopyTo(bmp, at);
        bmp[0] = (byte)'B'; bmp[1] = (byte)'M'; I32(2, bmp.Length); I32(10, 54 + 1024);
        I32(14, 40); I32(18, w); I32(22, h); bmp[26] = 1; bmp[28] = 8; I32(34, stride * h); I32(46, 256);
        for (int i = 0; i < 256; i++) { var c = skel.Palette[i]; bmp[54 + i * 4] = c.B; bmp[55 + i * 4] = c.G; bmp[56 + i * 4] = c.R; }
        var cache = new Dictionary<int, byte>();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int p = (y * w + x) * 4, key = px[p] << 16 | px[p + 1] << 8 | px[p + 2];
                if (!cache.TryGetValue(key, out byte best))
                {
                    int bd = int.MaxValue;
                    for (int i = 10; i < 246; i++)        // the system colours at both ends are left alone
                    {
                        var c = skel.Palette[i]; int dr = c.R - px[p + 2], dg = c.G - px[p + 1], db = c.B - px[p];
                        int d = dr * dr * 3 + dg * dg * 4 + db * db * 2;
                        if (d < bd) { bd = d; best = (byte)i; }
                    }
                    cache[key] = best;
                }
                bmp[54 + 1024 + (h - 1 - y) * stride + x] = best;
            }
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, name + ".BMP"), bmp);
        return @"\art\textures\" + name.ToLowerInvariant() + ".bmp";
    }
}

public static class BreedFiles
{
    public static readonly string[] Stock = { "102", "DYNAROO", "GRINNZ", "HONKER", "JESTER", "LIPS", "MODVARK", "NORVIL", "QUADRPUS", "SKORCH", "SNOWBO", "WALRET", "ZOTT" };
    public static bool IsStock(string fileName) => Stock.Contains(fileName.ToUpperInvariant());
    /// <summary>The breed's internal code (the name of its TAG and LNZ resources, e.g. HK for the Honker).</summary>
    public static string CodeOf(string odd) => NeFile.Resources(File.ReadAllBytes(odd)).Keys.Where(k => k.type == "TAG").Select(k => k.name).First();

    public static string CleanFileName(string s) => new string((s ?? "").ToUpperInvariant().Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
    public static bool Exists(string file) => Directory.Exists(Path.Combine(BreedStore.Eggz, file)) || Directory.Exists(Path.Combine(BreedStore.Disabled, file));

    public static string SuggestFile(string from)
    {
        string stem = from.Length > 6 ? from.Substring(0, 6) : from;
        for (int i = 2; i < 100; i++) { string n = (stem + i).ToUpperInvariant(); if (!Exists(n)) return n; }
        return stem + "X";
    }

    /// <summary>Copies a breed to a new file name as a brand-new egg, optionally with new breed text and name.
    /// Returns the new folder.</summary>
    public static string Duplicate(string srcFolder, string file, string name, string code, string lnzText)
    {
        file = CleanFileName(file);
        if (file.Length == 0 || file.Length > 8) throw new ArgumentException("the file name must be 1 to 8 letters or digits");
        if (Exists(file)) throw new ArgumentException($"a breed called {file} already exists");
        string dest = Path.Combine(BreedStore.Eggz, file);
        Directory.CreateDirectory(dest);
        try
        {
            string odd = Path.Combine(dest, file + ".ODD");
            File.Copy(Directory.GetFiles(srcFolder, "*.odd").First(), odd);
            string srcOdx = Directory.GetFiles(srcFolder, "*.odx").FirstOrDefault();
            if (srcOdx != null) File.Copy(srcOdx, Path.Combine(dest, file + ".ODX"));
            File.WriteAllText(Path.Combine(dest, file + ".INI"), "[ODDBALLZ]\r\nBrand New Egg=1\r\n");
            Write(odd, code, lnzText, name);
            return dest;
        }
        catch { try { Directory.Delete(dest, true); } catch { } throw; }
    }

    /// <summary>The hatched pet's save file (CODE.sav next to the breed files), or null if it has not hatched.</summary>
    public static string PetSave(string folder, string code)
    {
        string p = Path.Combine(folder, code + ".sav");
        return File.Exists(p) ? p : null;
    }

    /// <summary>When a pet hatches the game saves its look: a colour for every skeleton ball and every always-shown
    /// added ball (in breed order), and the texture of each of those balls that has one (by ball number). Later
    /// changes to the breed do not reach that pet, and changes to the ball list make the saved colours land on the
    /// wrong balls. This rewrites those two lists from the breed as it is now; the rest of the save (what the pet
    /// has learned) is kept, and the previous file is kept as CODE.sav.before-edit.</summary>
    public static bool UpdatePetLook(string folder, BreedModel m)
    {
        string path = PetSave(folder, m.Code); if (path == null) return false;
        var lines = File.ReadAllText(path, Encoding.Latin1).Split("\r\n").ToList();
        // blocks are separated by empty lines: 0 = a header value, 1 = colours, 2 = textures, then the rest
        var seps = Enumerable.Range(0, lines.Count).Where(i => lines[i].Length == 0).ToList();
        if (seps.Count < 2) throw new InvalidDataException("the pet's save file is not in the expected format");
        int c0 = seps[0] + 1, c1 = seps[1], t0 = seps[1] + 1, t1 = seps.Count > 2 ? seps[2] : lines.Count;
        var shown = m.Balls.Where(b => !b.Added || b.Group == 0).OrderBy(b => b.Index).ToList();
        var colours = shown.Select(b => $"{b.Color} 0").ToList();
        var texList = m.Lnz.TextureList();
        var textures = shown.Where(b => b.Texture >= 0 && b.Texture < texList.Count)
            .Select(b => $"{b.Index} {texList[b.Texture].path} {(texList[b.Texture].single ? 1 : 0)}").ToList();
        File.Copy(path, path + ".before-edit", true);
        var result = lines.Take(c0).Concat(colours).Concat(lines.Skip(c1).Take(t0 - c1)).Concat(textures).Concat(lines.Skip(t1)).ToList();
        File.WriteAllText(path, string.Join("\r\n", result), Encoding.Latin1);
        return true;
    }

    /// <summary>The young version of a breed: the LNZ named under [Little one] (e.g. hk_small.lnz -> HK_SMALL).</summary>
    public static string YoungName(Lnz adult)
    {
        var sec = adult.Sections.LastOrDefault(s => s.name.Equals("Little one", StringComparison.OrdinalIgnoreCase));
        string f = sec.lines?.Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !l.StartsWith(";"));
        return f == null ? null : Path.GetFileNameWithoutExtension(f).ToUpperInvariant();
    }

    /// <summary>While a pet is young the game blends its ball settings with the breed's young version, so a copied
    /// breed would look half like the breed it came from. This copies each ball's settings (colour, outline, size,
    /// texture...) from the breed text into the young version; its own growth settings (scales) stay.</summary>
    public static bool SyncYoung(string odd, string adultText)
    {
        var adult = Lnz.Parse(adultText.Replace("\r\n", "\n"));
        string young = YoungName(adult); if (young == null) return false;
        var d = File.ReadAllBytes(odd); var res = NeFile.Resources(d);
        if (!res.TryGetValue(("LNZ", young), out var loc)) return false;
        var y = Lnz.Parse(Encoding.Latin1.GetString(d, loc.off, loc.len).TrimEnd('\0').Replace("\r\n", "\n"));
        var a = adult.Rows("Ballz Info"); var yr = y.Rows("Ballz Info");
        for (int i = 0; i < Math.Min(a.Count, yr.Count); i++)
            for (int c = 0; c < a[i].Length && c < 8; c++)
                if (c >= yr[i].Length || yr[i][c] != a[i][c]) { y.EnsureColumns("Ballz Info", i, c, 0); y.SetValue("Ballz Info", i, c, a[i][c]); }
        NeWriter.Replace(odd, "LNZ", young, Encoding.Latin1.GetBytes(y.Text.Replace("\n", "\r\n")));
        return true;
    }

    /// <summary>Writes breed text and/or the breed name into a breed file (and keeps the young version in step).</summary>
    public static void Write(string odd, string code, string lnzText, string name)
    {
        if (lnzText != null) NeWriter.Replace(odd, "LNZ", code, Encoding.Latin1.GetBytes(lnzText.Replace("\r\n", "\n").Replace("\n", "\r\n")));
        if (lnzText != null) SyncYoung(odd, lnzText);
        if (!string.IsNullOrWhiteSpace(name))
        {
            // the TAG resource starts with the breed name; whatever follows the first line is kept
            var d = File.ReadAllBytes(odd); var (to, tl) = NeFile.Resources(d)[("TAG", code)];
            string tag = Encoding.Latin1.GetString(d, to, tl).TrimEnd('\0'); int nl = tag.IndexOf('\n');
            NeWriter.Replace(odd, "TAG", code, Encoding.Latin1.GetBytes(name.Trim() + "\r\n" + (nl >= 0 ? tag.Substring(nl + 1) : "")));
        }
    }
}
