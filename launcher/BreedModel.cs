// Reads a breed's ball model: the shared skeleton (ODDZREZ.DLL: BHD sizes, BDT animation frames),
// the palette, and the breed's LNZ text, and poses it for the preview.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OddLauncher;

public sealed class Ball
{
    public int Index; public string Name;
    public double X, Y, Z, Size;            // posed position and diameter
    public int Color, Outline = -1, OutlineColor = 244, Fuzz;
    public bool Omitted, Added;
    public int Group;                       // added balls: 0 = always shown, otherwise a situational prop
    public bool Hidden;                     // a prop group that is not being shown
    public bool Visible => !Omitted && !Hidden;
    public int Texture = -1;                // index into the breed's [Texture List], -1 = plain colour
    public Color? TexColor;                 // average colour of a multi-colour texture
    public int Base = -1;                   // added balls hang off this ball
    public int Row = -1;                    // its row in [Add Ball] (added balls)
}
public sealed class Line { public int A, B, Color, LColor, RColor, Row; public double StartPct, EndPct; }

public sealed class Lnz
{
    public readonly List<(string name, List<string> lines)> Sections = new();
    public string Text;

    public static Lnz Parse(string text)
    {
        var l = new Lnz { Text = text };
        List<string> cur = null;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r', '\0');
            string t = line.Trim();
            if (t.StartsWith("[")) { int e = t.IndexOf(']'); cur = new List<string>(); l.Sections.Add((e > 0 ? t.Substring(1, e - 1).Trim() : t.Substring(1).Trim(), cur)); continue; }
            cur?.Add(line);
        }
        return l;
    }
    void Commit(string[] lines) { Text = string.Join("\n", lines); var fresh = Parse(Text); Sections.Clear(); Sections.AddRange(fresh.Sections); }
    string Eol => Text.Contains("\r\n") ? "\r" : "";

    static int SectionStart(string[] lines, string section)
    {
        int start = -1;
        for (int i = 0; i < lines.Length; i++)
        {
            string t = lines[i].Trim();
            int e = t.IndexOf(']');
            if (t.StartsWith("[") && e > 0 && t.Substring(1, e - 1).Trim().Equals(section, StringComparison.OrdinalIgnoreCase)) start = i;
        }
        return start;
    }
    static int SectionEnd(string[] lines, int start)
    {
        for (int i = start + 1; i < lines.Length; i++) if (lines[i].TrimStart().StartsWith("[")) return i;
        return lines.Length;
    }
    static string DataPart(string line)
    {
        int c = line.IndexOf(';'); if (c >= 0) line = line.Substring(0, c);
        c = line.IndexOf("//"); if (c >= 0) line = line.Substring(0, c);
        return line;
    }
    /// <summary>The numbers at the start of a line (stopping at the first word), with their positions.</summary>
    static List<(int at, int len, double v)> Numbers(string line)
    {
        var res = new List<(int, int, double)>();
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(DataPart(line), @"[^,\s]+"))
        {
            if (!double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) break;
            res.Add((m.Index, m.Length, v));
        }
        return res;
    }
    /// <summary>Line numbers of the data rows (rows that start with a number) of the last section with this name.</summary>
    static List<int> DataLines(string[] lines, string section)
    {
        var res = new List<int>();
        int start = SectionStart(lines, section); if (start < 0) return res;
        int end = SectionEnd(lines, start);
        for (int i = start + 1; i < end; i++) if (Numbers(lines[i]).Count > 0) res.Add(i);
        return res;
    }

    /// <summary>Rows of numbers in a section (comments and trailing words dropped).</summary>
    public List<double[]> Rows(string section)
    {
        var lines = Text.Split('\n');
        return DataLines(lines, section).Select(i => Numbers(lines[i]).Select(t => t.v).ToArray()).ToList();
    }

    /// <summary>Rewrites one number of a data row, leaving comments and spacing alone. A column just past the
    /// end of the row is appended. Returns false if the row does not exist or the column is further out.</summary>
    public bool SetValue(string section, int row, int column, double value)
    {
        var lines = Text.Split('\n');
        var idx = DataLines(lines, section); if (row < 0 || row >= idx.Count) return false;
        int li = idx[row]; var nums = Numbers(lines[li]);
        string v = ((int)Math.Round(value)).ToString(CultureInfo.InvariantCulture);
        if (column < nums.Count) lines[li] = lines[li].Substring(0, nums[column].at) + v + lines[li].Substring(nums[column].at + nums[column].len);
        else if (column == nums.Count)
        {
            int pos = nums.Count == 0 ? 0 : nums[^1].at + nums[^1].len;
            lines[li] = lines[li].Substring(0, pos) + ", " + v + lines[li].Substring(pos);
        }
        else return false;
        Commit(lines);
        return true;
    }
    /// <summary>Makes sure a data row has at least this many numbers, padding with the given value.</summary>
    public void EnsureColumns(string section, int row, int count, double pad)
    {
        var r = Rows(section); if (row < 0 || row >= r.Count) return;
        for (int c = r[row].Length; c < count; c++) SetValue(section, row, c, pad);
    }
    /// <summary>Adds a row after the last row of the section (the section is created if missing).</summary>
    public void AppendRow(string section, string row, bool textRows = false)
    {
        var lines = Text.Split('\n').ToList();
        int start = SectionStart(lines.ToArray(), section);
        if (start < 0)
        {
            int at = lines.Count; while (at > 0 && lines[at - 1].Trim().Length == 0) at--;
            lines.InsertRange(at, new[] { Eol, "[" + section + "]" + Eol, row + Eol });
        }
        else
        {
            int end = SectionEnd(lines.ToArray(), start), last = start;
            for (int i = start + 1; i < end; i++)
            {
                string t = lines[i].Trim();
                if (textRows ? (t.Length > 0 && !t.StartsWith(";")) : Numbers(lines[i]).Count > 0) last = i;
            }
            lines.Insert(last + 1, row + Eol);
        }
        Commit(lines.ToArray());
    }
    /// <summary>Deletes data rows of a section.</summary>
    public void DeleteRows(string section, IEnumerable<int> rows)
    {
        var lines = Text.Split('\n').ToList();
        var idx = DataLines(lines.ToArray(), section);
        foreach (int r in rows.Distinct().OrderByDescending(r => r)) if (r >= 0 && r < idx.Count) lines.RemoveAt(idx[r]);
        Commit(lines.ToArray());
    }
    /// <summary>Entries of [Texture List]: file path and whether it is a single-colour (tinted) texture.</summary>
    public List<(string path, bool single)> TextureList()
    {
        var res = new List<(string, bool)>();
        var sec = Sections.LastOrDefault(s => s.name.Equals("Texture List", StringComparison.OrdinalIgnoreCase));
        if (sec.lines == null) return res;
        foreach (var raw in sec.lines)
        {
            string t = raw.Trim(); if (t.Length == 0 || t.StartsWith(";")) continue;
            var parts = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            res.Add((parts[0], parts.Length > 1 && parts[1] == "1"));
        }
        return res;
    }

    public double Value(string section, int row, double def)
    {
        var r = Rows(section); return row < r.Count ? r[row][0] : def;
    }
    public string[] Names(string section)
    {
        var sec = Sections.LastOrDefault(s => s.name.Equals(section, StringComparison.OrdinalIgnoreCase));
        var names = new List<string>();
        if (sec.lines == null) return names.ToArray();
        foreach (var line in sec.lines)
        {
            string t = line.Trim(); if (t.Length == 0 || t.StartsWith(";")) continue;
            var parts = t.Split(new[] { ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            names.Add(parts.Length > 0 ? parts[^1] : "");
        }
        return names.ToArray();
    }
}

public sealed class Skeleton
{
    public int NumBalls; public int[] Sizes; public short[][] Frame0;      // [ball] = x, y, z
    public Color[] Palette = new Color[256];

    public static Skeleton Load(string gameDir)
    {
        var d = File.ReadAllBytes(Path.Combine(gameDir, "ODDZREZ.DLL"));
        var res = NeFile.Resources(d);
        var s = new Skeleton();
        var (bo, _) = res[("BHD", "ODD")];
        s.NumBalls = BitConverter.ToUInt16(d, bo + 6);
        s.Sizes = new int[s.NumBalls];
        for (int i = 0; i < s.NumBalls; i++) s.Sizes[i] = BitConverter.ToUInt16(d, bo + 28 + i * 2);
        // Preview pose: a symmetric four-on-the-floor stand (animation file ODD76, frame 78).
        // Each animation file is a 79-byte header followed by 418-byte frames.
        var (fo, _) = res[("BDT", "ODD76")];
        int p = fo + 79 + 78 * 418 + 16;    // 16-byte frame header (bounding box) precedes the ball positions
        s.Frame0 = new short[s.NumBalls][];
        for (int i = 0; i < s.NumBalls; i++, p += 6)
            s.Frame0[i] = new[] { BitConverter.ToInt16(d, p), BitConverter.ToInt16(d, p + 2), BitConverter.ToInt16(d, p + 4) };
        // palette: a text resource of quoted hex quads; the first quad is a header
        var (po, pl) = res[("OUT", "PAL")];
        string pal = Encoding.Latin1.GetString(d, po, pl);
        int n = -1, at = 0;
        while ((at = pal.IndexOf('\'', at)) >= 0)
        {
            int e = pal.IndexOf('\'', at + 1); if (e < 0) break;
            var hex = pal.Substring(at + 1, e - at - 1).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            at = e + 1;
            if (hex.Length < 3) continue;
            if (n >= 0 && n < 256) s.Palette[n] = Color.FromRgb(Convert.ToByte(hex[0], 16), Convert.ToByte(hex[1], 16), Convert.ToByte(hex[2], 16));
            n++;
        }
        return s;
    }
}

public sealed class BreedModel
{
    public string Path, Code, BreedName;
    public Lnz Lnz; public Skeleton Skel;
    public List<Ball> Balls = new(); public List<Line> Lines = new();
    public double PetScale = 1, BallScale = 1;
    public int ShowGroup;                   // which prop group to show besides the normal look (0 = none)
    public double[] ViewCentre;             // set while editing so the view does not shift as balls move
    public List<Tex> Textures = new();

    public sealed class Tex
    {
        public bool Single; public Color Avg;
        public int W, H; public byte[] Rgb;        // decoded pixels, 3 bytes each, top row first
        readonly Dictionary<int, BitmapSource> cache = new();
        /// <summary>The texture as a bitmap; single-colour textures are tinted with the given colour.</summary>
        public BitmapSource Image(Color tint)
        {
            int key = Single ? (tint.R << 16 | tint.G << 8 | tint.B) : -1;
            if (cache.TryGetValue(key, out var bmp)) return bmp;
            var px = new byte[W * H * 4];
            double avg = Math.Max(1, (Avg.R + Avg.G + Avg.B) / 3.0);
            for (int i = 0; i < W * H; i++)
            {
                byte r = Rgb[i * 3], g = Rgb[i * 3 + 1], b = Rgb[i * 3 + 2];
                if (Single)
                {
                    double k = (r + g + b) / 3.0 / avg;
                    r = (byte)Math.Clamp(tint.R * k, 0, 255); g = (byte)Math.Clamp(tint.G * k, 0, 255); b = (byte)Math.Clamp(tint.B * k, 0, 255);
                }
                px[i * 4] = b; px[i * 4 + 1] = g; px[i * 4 + 2] = r; px[i * 4 + 3] = 255;
            }
            bmp = BitmapSource.Create(W, H, 96, 96, PixelFormats.Bgra32, null, px, W * 4);
            bmp.Freeze();
            cache[key] = bmp;
            return bmp;
        }
    }

    /// <summary>Labels of the prop groups in [Add Ball], taken from the comment above each group's first ball.</summary>
    public SortedDictionary<int, string> GroupLabels()
    {
        var res = new SortedDictionary<int, string>();
        var sec = Lnz.Sections.LastOrDefault(s => s.name.Equals("Add Ball", StringComparison.OrdinalIgnoreCase));
        if (sec.lines == null) return res;
        string label = null;
        foreach (var raw in sec.lines)
        {
            string t = raw.Trim();
            if (t.StartsWith(";"))
            {
                string c = t.TrimStart(';').Trim();
                if (c.Length > 0 && !c.StartsWith("base", StringComparison.OrdinalIgnoreCase) && !c.StartsWith("first ball", StringComparison.OrdinalIgnoreCase)) label = c;
                continue;
            }
            var nums = System.Text.RegularExpressions.Regex.Matches(t.Split(';')[0], @"-?\d+");
            if (nums.Count < 13) continue;
            int g = int.Parse(nums[12].Value);
            if (g != 0 && !res.ContainsKey(g)) res[g] = label ?? "group " + g;
        }
        return res;
    }

    public static BreedModel Load(string oddPath, Skeleton skel)
    {
        var d = File.ReadAllBytes(oddPath);
        var res = NeFile.Resources(d);
        var m = new BreedModel { Path = oddPath, Skel = skel, BreedName = NeFile.BreedName(oddPath), FileData = d, Resources = res };
        m.Code = res.Keys.Where(k => k.type == "TAG").Select(k => k.name).FirstOrDefault();
        if (m.Code == null || !res.TryGetValue(("LNZ", m.Code), out var loc)) throw new InvalidDataException("this file has no breed definition (LNZ) matching its tag");
        m.Lnz = Lnz.Parse(Encoding.Latin1.GetString(d, loc.off, loc.len).TrimEnd('\0'));
        m.Pose();
        return m;
    }

    public byte[] FileData; public Dictionary<(string type, string name), (int off, int len)> Resources;

    /// <summary>Loads each entry of [Texture List]: from the breed file's own BMP resources if present, else from art\\textures.</summary>
    List<Tex> LoadTextures()
    {
        var list = new List<Tex>();
        var sec = Lnz.Sections.LastOrDefault(x => x.name.Equals("Texture List", StringComparison.OrdinalIgnoreCase));
        if (sec.lines == null) return list;
        foreach (var raw in sec.lines)
        {
            string t = raw.Trim(); if (t.Length == 0 || t.StartsWith(";")) continue;
            var parts = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            Tex tex = null;
            try
            {
                string stem = System.IO.Path.GetFileNameWithoutExtension(parts[0]).ToUpperInvariant();
                byte[] bmp = null; int off = 0;
                if (Resources != null && Resources.TryGetValue(("BMP", stem), out var loc)) { bmp = FileData; off = loc.off; }
                else
                {
                    string f = System.IO.Path.Combine(BreedStore.GameDir, parts[0].TrimStart('\\'));
                    if (File.Exists(f)) bmp = File.ReadAllBytes(f);
                }
                if (bmp != null) tex = DecodeBmp(bmp, off);
                if (tex != null) tex.Single = parts.Length > 1 && parts[1] == "1";
            }
            catch { tex = null; }
            list.Add(tex);
        }
        return list;
    }
    static Tex DecodeBmp(byte[] d, int o)
    {
        if (d[o] != 'B' || d[o + 1] != 'M') return null;
        int bits = BitConverter.ToInt32(d, o + 10), hdr = BitConverter.ToInt32(d, o + 14), w = BitConverter.ToInt32(d, o + 18), hraw = BitConverter.ToInt32(d, o + 22);
        int h = Math.Abs(hraw);
        if (BitConverter.ToUInt16(d, o + 28) != 8 || w <= 0 || h <= 0 || w > 1024 || h > 1024) return null;
        int pal = o + 14 + hdr, stride = (w + 3) & ~3; long r = 0, g = 0, b = 0;
        var rgb = new byte[w * h * 3];
        for (int y = 0; y < h; y++)
        {
            int srcRow = hraw > 0 ? h - 1 - y : y;      // bottom-up unless the height is negative
            for (int x = 0; x < w; x++)
            {
                int i = d[o + bits + srcRow * stride + x] * 4 + pal, k = (y * w + x) * 3;
                rgb[k] = d[i + 2]; rgb[k + 1] = d[i + 1]; rgb[k + 2] = d[i];
                r += d[i + 2]; g += d[i + 1]; b += d[i];
            }
        }
        long n = (long)w * h;
        return new Tex { W = w, H = h, Rgb = rgb, Avg = Color.FromRgb((byte)(r / n), (byte)(g / n), (byte)(b / n)) };
    }

    /// <summary>Builds the posed ball list from the skeleton's first frame and the LNZ text.</summary>
    public void Pose()
    {
        Balls.Clear(); Lines.Clear();
        var z = Lnz; var sk = Skel;
        var scales = z.Rows("Default Scales");
        PetScale = (scales.Count > 0 ? scales[0][0] : 256) / 256.0;
        BallScale = (scales.Count > 1 ? scales[1][0] : 256) / 256.0;
        var info = z.Rows("Ballz Info"); var names = z.Names("Ballz Info");
        for (int i = 0; i < sk.NumBalls; i++)
        {
            var b = new Ball { Index = i, Name = i < names.Length ? names[i].TrimEnd(',') : "ball " + i,
                X = sk.Frame0[i][0], Y = sk.Frame0[i][1], Z = sk.Frame0[i][2], Size = sk.Sizes[i] };
            if (i < info.Count)
            {
                var r = info[i];
                b.Color = (int)r[0]; if (r.Length > 1) b.OutlineColor = (int)r[1]; if (r.Length > 3) b.Fuzz = (int)r[3];
                if (r.Length > 4) b.Outline = (int)r[4]; if (r.Length > 5) b.Size += r[5];
                if (r.Length > 7) b.Texture = (int)r[7];
            }
            Balls.Add(b);
        }
        var eyes = z.Rows("Eyes");
        if (eyes.Count >= 2 && eyes[0].Length >= 2 && eyes[1].Length >= 2)
            for (int k = 0; k < 2; k++)
            {
                int eye = (int)eyes[0][k], iris = (int)eyes[1][k];
                if (eye < 0 || iris < 0 || eye >= Balls.Count || iris >= Balls.Count || iris >= info.Count) continue;
                double pct = info[iris].Length > 5 ? info[iris][5] : 50;
                Balls[iris].Size = Balls[eye].Size * Math.Clamp(pct, 5, 100) / 100.0;
            }
        foreach (var r in z.Rows("Omissions")) if ((int)r[0] < Balls.Count) Balls[(int)r[0]].Omitted = true;

        // proportions
        var head = new HashSet<int>(z.Rows("Head Balls").Select(r => (int)r[0]));
        double headPct = z.Value("Head Enlargement", 0, 100) / 100.0;
        var keys = z.Rows("Key Balls"); int headBall = keys.Count > 0 ? (int)keys[0][0] : 24;
        if (headPct != 1 && headBall >= 0 && headBall < Balls.Count)
        {
            var hc = Balls[headBall];
            foreach (int i in head) if (i < Balls.Count && i != headBall)
            {
                var b = Balls[i]; b.X = hc.X + (b.X - hc.X) * headPct; b.Y = hc.Y + (b.Y - hc.Y) * headPct; b.Z = hc.Z + (b.Z - hc.Z) * headPct; b.Size *= headPct;
            }
            hc.Size *= headPct;
        }
        foreach (var r in z.Rows("Project Ball"))
        {
            if (r.Length < 3) continue; int a = (int)r[0], bi = (int)r[1]; if (a >= Balls.Count || bi >= Balls.Count) continue;
            var A = Balls[a]; var B = Balls[bi]; double k = r[2] / 100.0;      // from the game's code: the ball ends up at this percentage of its distance from the anchor
            B.X = A.X + (B.X - A.X) * k; B.Y = A.Y + (B.Y - A.Y) * k; B.Z = A.Z + (B.Z - A.Z) * k;
        }
        foreach (var r in z.Rows("Move Up")) if (r.Length > 1 && (int)r[0] < Balls.Count) Balls[(int)r[0]].Y -= r[1];
        foreach (var r in z.Rows("Move Foward")) if (r.Length > 1 && (int)r[0] < Balls.Count) Balls[(int)r[0]].Z -= r[1];
        foreach (var r in z.Rows("Move Sideways")) if (r.Length > 1 && (int)r[0] < Balls.Count) Balls[(int)r[0]].X += r[1];

        foreach (var b in Balls) { b.X *= PetScale; b.Y *= PetScale; b.Z *= PetScale; b.Size *= BallScale; }

        // added balls: base, x, y, z, color, outline colour, speckle, fuzz, extra fuzz, outline, size, body area, group
        var addRows = z.Rows("Add Ball");
        for (int row = 0; row < addRows.Count; row++)
        {
            var r = addRows[row];
            if (r.Length < 11) continue;
            int bs = (int)r[0]; if (bs < 0 || bs >= Balls.Count) continue;
            var p = Balls[bs];
            int grp = r.Length > 12 ? (int)r[12] : 0;
            Balls.Add(new Ball { Index = Balls.Count, Name = "added " + (Balls.Count - sk.NumBalls + 1), Added = true, Base = bs,
                X = p.X + r[1] * PetScale, Y = p.Y + r[2] * PetScale, Z = p.Z + r[3] * PetScale,
                Color = (int)r[4], OutlineColor = (int)r[5], Fuzz = (int)r[7], Outline = (int)r[9], Size = r[10] * BallScale,
                Group = grp, Hidden = grp != 0 && grp != ShowGroup, Texture = r.Length > 13 ? (int)r[13] : -1, Row = row });
        }
        // textures: a multi-colour texture replaces the ball's colour; a single-colour one is tinted with it
        Textures = LoadTextures();
        foreach (var b in Balls)
            if (b.Texture >= 0 && b.Texture < Textures.Count && Textures[b.Texture] != null && !Textures[b.Texture].Single) b.TexColor = Textures[b.Texture].Avg;
        double defThick = z.Value("Default Linez Thickness", 0, 100);
        var lineRows = z.Rows("Linez");
        for (int row = 0; row < lineRows.Count; row++)
        {
            var r = lineRows[row];
            if (r.Length < 2) continue; int a = (int)r[0], b = (int)r[1]; if (a >= Balls.Count || b >= Balls.Count || a < 0 || b < 0) continue;
            Lines.Add(new Line { Row = row, A = a, B = b, Color = r.Length > 3 ? (int)r[3] : -1, LColor = r.Length > 4 ? (int)r[4] : -1, RColor = r.Length > 5 ? (int)r[5] : -1,
                StartPct = r.Length > 6 ? r[6] : defThick, EndPct = r.Length > 7 ? r[7] : defThick });
        }
    }
}
