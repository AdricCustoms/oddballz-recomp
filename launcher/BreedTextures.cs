// Textures that travel inside a breed file.
//
// The shipped breeds already do this: a breed's string table lists its texture files from string 1000 on
// ("feathers.bmp", "cow2.bmp", ...) and the pictures are BMP resources named after them (FEATHERS, COW2). The game
// itself only loads textures from art\textures, so a breed whose texture isn't there stops the game with
// "File Not Found". Here:
//  * Embed puts a texture from art\textures into a breed file (BMP resource + list entry), so the breed can be
//    shared and imported elsewhere (the editor does it on Save for every texture the breed uses);
//  * Unpack writes a breed's listed textures that are missing from art\textures (on Add breeds, and before Play).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace OddLauncher;

public static class BreedTextures
{
    const int FirstString = 1000, Block = FirstString / 16 + 1;     // strings 992..1007 live in string block 63

    static string TextureDir => Path.Combine(BreedStore.GameDir, "ART", "TEXTURES");

    /// <summary>Resource table entries: (type id, resource id, data offset, data length, entry position).</summary>
    static IEnumerable<(int type, int id, int off, int len, int entry)> Entries(byte[] d)
    {
        int o = BitConverter.ToInt32(d, 0x3C);
        int rt = o + BitConverter.ToUInt16(d, o + 0x24), shift = BitConverter.ToUInt16(d, rt);
        for (int p = rt + 2; BitConverter.ToUInt16(d, p) != 0;)
        {
            int t = BitConverter.ToUInt16(d, p), n = BitConverter.ToUInt16(d, p + 2); p += 8;
            for (int i = 0; i < n; i++, p += 12)
                yield return (t & 0x7FFF, BitConverter.ToUInt16(d, p + 6) & 0x7FFF, BitConverter.ToUInt16(d, p) << shift, BitConverter.ToUInt16(d, p + 2) << shift, p);
        }
    }

    /// <summary>The 16 strings of the block holding strings 992-1007 (Win16: length byte + characters), or null.</summary>
    static string[] ReadBlock(byte[] d)
    {
        foreach (var e in Entries(d))
            if (e.type == 6 && e.id == Block)
            {
                var s = new string[16]; int q = e.off;
                for (int i = 0; i < 16 && q < e.off + e.len; i++) { int n = d[q]; s[i] = Encoding.Latin1.GetString(d, q + 1, n); q += 1 + n; }
                return s;
            }
        return null;
    }

    /// <summary>The texture files a breed lists as its own ("feathers.bmp", ...).</summary>
    public static List<string> Listed(string odd)
    {
        var block = ReadBlock(File.ReadAllBytes(odd));
        var list = new List<string>();
        if (block == null) return list;
        for (int i = FirstString - (Block - 1) * 16; i < 16 && !string.IsNullOrEmpty(block[i]); i++) list.Add(block[i]);
        return list;
    }

    /// <summary>Puts art\textures\file into the breed (replacing an older copy). False if the breed file can't
    /// take it (no texture list or no BMP resources to add to, as in a few shipped breeds).</summary>
    public static bool Embed(string odd, string file)
    {
        string src = Path.Combine(TextureDir, Path.GetFileName(file));
        if (!File.Exists(src)) return false;
        var d = File.ReadAllBytes(odd);
        var block = ReadBlock(d);
        if (block == null) return false;
        string name = Path.GetFileName(file).ToLowerInvariant(), stem = Path.GetFileNameWithoutExtension(name).ToUpperInvariant();
        int first = FirstString - (Block - 1) * 16, slot = -1;
        for (int i = first; i < 16; i++)
        {
            if (string.IsNullOrEmpty(block[i])) { slot = i; break; }
            if (block[i].Equals(name, StringComparison.OrdinalIgnoreCase)) { slot = -2; break; }
        }
        if (slot == -1) return false;                                       // the list is full
        try { NeWriter.Add(odd, "BMP", stem, File.ReadAllBytes(src)); }
        catch (InvalidDataException) { return false; }
        if (slot >= 0)
        {
            block[slot] = name;
            var ms = new MemoryStream();
            foreach (var s in block) { var b = Encoding.Latin1.GetBytes(s ?? ""); ms.WriteByte((byte)b.Length); ms.Write(b); }
            NeWriter.ReplaceById(odd, 6, Block, ms.ToArray());
        }
        return true;
    }

    /// <summary>Embeds every texture of the breed's [Texture List] that it doesn't carry yet. Returns how many.</summary>
    public static int EmbedUsed(string odd, IEnumerable<string> gamePaths)
    {
        var have = Listed(odd);
        int n = 0;
        foreach (var gp in gamePaths)
        {
            string f = Path.GetFileName(gp.Trim());
            if (f.Length == 0 || have.Any(h => h.Equals(f, StringComparison.OrdinalIgnoreCase))) continue;
            if (Embed(odd, f)) { n++; have.Add(f); }
        }
        return n;
    }

    /// <summary>Writes the breed's own textures that are missing from art\textures. Returns their names.</summary>
    public static List<string> Unpack(string odd)
    {
        var written = new List<string>();
        var d = File.ReadAllBytes(odd);
        var res = NeFile.Resources(d);
        Directory.CreateDirectory(TextureDir);
        foreach (var name in Listed(odd))
        {
            string dest = Path.Combine(TextureDir, name);
            if (File.Exists(dest)) continue;
            if (!res.TryGetValue(("BMP", Path.GetFileNameWithoutExtension(name).ToUpperInvariant()), out var loc)) continue;
            int size = loc.len;
            if (loc.len >= 6 && d[loc.off] == 'B' && d[loc.off + 1] == 'M') size = Math.Min(size, BitConverter.ToInt32(d, loc.off + 2));
            File.WriteAllBytes(dest, d.AsSpan(loc.off, size).ToArray());
            written.Add(name);
        }
        return written;
    }

    /// <summary>Unpack for every installed, enabled breed. Returns the textures written.</summary>
    public static List<string> UnpackAll()
    {
        var all = new List<string>();
        if (!Directory.Exists(BreedStore.Eggz)) return all;
        foreach (var odd in Directory.GetFiles(BreedStore.Eggz, "*.odd", SearchOption.AllDirectories))
            try { all.AddRange(Unpack(odd)); } catch { }
        return all;
    }
}
