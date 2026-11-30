// Breed eggs: the FLH/FLM sprite pair named with the breed code.
//   FLH: u32, then 40-byte frame records <a, b, u32 dataOffset, left, top, right, bottom, ...name at +0x18>;
//        a record with an empty rectangle ends the list. Frame k's pixels start at record k+1's offset in FLM.
//   FLM: 8-bit pixels in the game's palette, rows top-down, each row padded to 4 bytes; 0xE1 is see-through.
// The 30 frames: 0 = in the carton, 1 = held, 2-10 = dropped (the shell opens into petals and flattens;
// 11-19 play those backwards), 20-29 = wobbling before it hatches.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OddLauncher;

public sealed class Egg
{
    public byte[] Flh, Flm;
    public const byte Clear = 0xE1;

    public static Egg Read(string odd)
    {
        var d = File.ReadAllBytes(odd); var res = NeFile.Resources(d);
        string code = res.Keys.Where(k => k.type == "TAG").Select(k => k.name).FirstOrDefault();
        if (code == null || !res.TryGetValue(("FLH", code), out var h) || !res.TryGetValue(("FLM", code), out var m)) return null;
        return new Egg { Flh = d.AsSpan(h.off, Math.Min(h.len, d.Length - h.off)).ToArray(), Flm = d.AsSpan(m.off, Math.Min(m.len, d.Length - m.off)).ToArray() };
    }

    public record struct Frame(int Index, int W, int H, int Offset, string Name)
    {
        public int Stride => (W + 3) & ~3;
    }

    public List<Frame> Frames()
    {
        var list = new List<Frame>();
        for (int k = 0; 4 + 40 * (k + 2) <= Flh.Length; k++)
        {
            int p = 4 + 40 * k;
            int l = BitConverter.ToInt16(Flh, p + 8), t = BitConverter.ToInt16(Flh, p + 10), r = BitConverter.ToInt16(Flh, p + 12), b = BitConverter.ToInt16(Flh, p + 14);
            if (r - l <= 0 || b - t <= 0) break;
            int off = BitConverter.ToInt32(Flh, p + 40 + 4);
            var f = new Frame(k, r - l, b - t, off, System.Text.Encoding.Latin1.GetString(Flh, p + 0x18, 16).Split('\0')[0]);
            if (off < 0 || off + f.Stride * f.H > Flm.Length) break;
            list.Add(f);
        }
        return list;
    }

    public BitmapSource Picture(int frame, Color[] palette, int scale = 3)
    {
        var all = Frames(); if (frame >= all.Count) return null;
        var f = all[frame];
        var px = new byte[f.W * scale * f.H * scale * 4];
        for (int y = 0; y < f.H; y++)
            for (int x = 0; x < f.W; x++)
            {
                byte c = Flm[f.Offset + y * f.Stride + x];
                if (c == Clear) continue;
                var col = palette[c];
                for (int dy = 0; dy < scale; dy++)
                    for (int dx = 0; dx < scale; dx++)
                    {
                        int p = ((y * scale + dy) * f.W * scale + x * scale + dx) * 4;
                        px[p] = col.B; px[p + 1] = col.G; px[p + 2] = col.R; px[p + 3] = 255;
                    }
            }
        var bmp = BitmapSource.Create(f.W * scale, f.H * scale, 96, 96, PixelFormats.Bgra32, null, px, f.W * scale * 4);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>A new egg from a picture: every frame of a base egg keeps its shape, outline and shading, and its
    /// colours come from the picture stretched over the frame (so the shell pieces of the opening animation
    /// carry the design too). The picture's see-through border is trimmed first.</summary>
    public static Egg FromPicture(string imageFile, Egg baseEgg, Color[] palette)
    {
        var src0 = BitmapDecoder.Create(new Uri(Path.GetFullPath(imageFile)), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        BitmapSource src = src0;
        double sc = Math.Min(1.0, 256.0 / Math.Max(src.PixelWidth, src.PixelHeight));
        if (sc < 1) src = new TransformedBitmap(src, new ScaleTransform(sc, sc));
        src = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int iw = src.PixelWidth, ih = src.PixelHeight; var img = new byte[iw * ih * 4];
        src.CopyPixels(img, iw * 4, 0);
        // trim the see-through border
        int x0 = iw, y0 = ih, x1 = -1, y1 = -1; long sr = 0, sg = 0, sb = 0, n = 0;
        for (int y = 0; y < ih; y++)
            for (int x = 0; x < iw; x++)
            {
                int p = (y * iw + x) * 4; if (img[p + 3] < 128) continue;
                x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                sb += img[p]; sg += img[p + 1]; sr += img[p + 2]; n++;
            }
        if (n == 0) throw new InvalidDataException("the picture is completely see-through");
        var avg = (r: (int)(sr / n), g: (int)(sg / n), b: (int)(sb / n));

        var egg = new Egg { Flh = (byte[])baseEgg.Flh.Clone(), Flm = (byte[])baseEgg.Flm.Clone() };
        var cache = new Dictionary<int, byte>();
        byte Nearest(int r, int g, int b)
        {
            int key = r << 16 | g << 8 | b;
            if (cache.TryGetValue(key, out byte best)) return best;
            int bd = int.MaxValue;
            for (int i = 10; i < 246; i++)        // not the system colours at the ends, nor the see-through slot
            {
                if (i == Clear) continue;
                var c = palette[i]; int dr = c.R - r, dg = c.G - g, db = c.B - b;
                int d = dr * dr * 3 + dg * dg * 4 + db * db * 2;
                if (d < bd) { bd = d; best = (byte)i; }
            }
            return cache[key] = best;
        }
        // brightness as the strongest channel, so a deep blue or red shell is not mistaken for the black outline
        static double Lum(Color c) => Math.Max(c.R, Math.Max(c.G, c.B));

        foreach (var f in baseEgg.Frames().GroupBy(f => f.Offset).Select(g => g.First()))   // some frames share pixels
        {
            double sum = 0; int cnt = 0;
            for (int y = 0; y < f.H; y++)
                for (int x = 0; x < f.W; x++)
                {
                    byte c = baseEgg.Flm[f.Offset + y * f.Stride + x];
                    if (c == Clear) continue;
                    double l = Lum(palette[c]); if (l < 40) continue;            // the dark outline stays as it is
                    sum += l; cnt++;
                }
            if (cnt == 0) continue;
            double mean = sum / cnt;
            for (int y = 0; y < f.H; y++)
                for (int x = 0; x < f.W; x++)
                {
                    int at = f.Offset + y * f.Stride + x;
                    byte c = baseEgg.Flm[at];
                    if (c == Clear) continue;
                    double l = Lum(palette[c]); if (l < 40) continue;
                    int sx = x0 + (int)((x + 0.5) / f.W * (x1 - x0 + 1)), sy = y0 + (int)((y + 0.5) / f.H * (y1 - y0 + 1));
                    sx = Math.Clamp(sx, 0, iw - 1); sy = Math.Clamp(sy, 0, ih - 1);
                    int p = (sy * iw + sx) * 4;
                    var (r, g, b) = img[p + 3] >= 128 ? (img[p + 2], img[p + 1], img[p]) : ((byte)avg.r, (byte)avg.g, (byte)avg.b);
                    double k = Math.Clamp(0.45 + 0.55 * l / mean, 0.55, 1.15);     // keep the base egg's light and shadow
                    egg.Flm[at] = Nearest(Math.Min(255, (int)(r * k)), Math.Min(255, (int)(g * k)), Math.Min(255, (int)(b * k)));
                }
        }
        return egg;
    }

    public void WriteTo(string odd, string code)
    {
        NeWriter.Replace(odd, "FLH", code, Flh);
        NeWriter.Replace(odd, "FLM", code, Flm);
    }
}
