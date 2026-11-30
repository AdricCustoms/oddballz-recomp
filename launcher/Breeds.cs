// Breed ("egg") files: reading their names, installing new ones, disabling installed ones.
// A breed is a folder under game\EGGZ holding NAME.ODD (+ optional NAME.ODX), both Windows 3.1
// resource-only DLLs. They are only ever read as data here, never run.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace OddLauncher;

public sealed class Breed
{
    public string Folder { get; set; }      // full path
    public string FileName { get; set; }    // e.g. DYNAROO
    public string BreedName { get; set; }   // from the file's TAG resource
    public string PetName { get; set; }     // from the save .INI, if hatched
    public string Detail { get; set; }
    public bool Enabled { get; set; }
    public string Title => string.IsNullOrEmpty(BreedName) ? FileName : BreedName;
    public bool Hatched { get; set; }
    public string Status => !Enabled ? "Disabled" : !Hatched ? "Unhatched egg" : string.IsNullOrEmpty(PetName) ? "Hatched" : "Hatched: " + PetName;
}

public static class NeFile
{
    public static bool IsNe(string path)
    {
        try
        {
            using var f = File.OpenRead(path); var h = new byte[0x40];
            if (f.Read(h, 0, 0x40) < 0x40 || h[0] != 'M' || h[1] != 'Z') return false;
            int o = BitConverter.ToInt32(h, 0x3C); if (o <= 0 || o > f.Length - 2) return false;
            f.Position = o; return f.ReadByte() == 'N' && f.ReadByte() == 'E';
        }
        catch { return false; }
    }

    /// <summary>All resources as (type, name) -> bytes location, with the Windows 3.0 name table applied.</summary>
    public static Dictionary<(string type, string name), (int off, int len)> Resources(byte[] d)
    {
        var res = new Dictionary<(string, string), (int, int)>();
        int o = BitConverter.ToInt32(d, 0x3C);
        int rt = o + BitConverter.ToUInt16(d, o + 0x24), rn = o + BitConverter.ToUInt16(d, o + 0x26);
        if (rt == rn) return res;
        int shift = BitConverter.ToUInt16(d, rt), p = rt + 2;
        var raw = new Dictionary<(int, int), (int, int)>();
        while (true)
        {
            int t = BitConverter.ToUInt16(d, p); if (t == 0) break;
            int n = BitConverter.ToUInt16(d, p + 2); p += 8;
            for (int i = 0; i < n; i++, p += 12)
                raw[(t & 0x7FFF, BitConverter.ToUInt16(d, p + 6) & 0x7FFF)] = (BitConverter.ToUInt16(d, p) << shift, BitConverter.ToUInt16(d, p + 2) << shift);
        }
        var named = new Dictionary<(int, int), (string, string)>();
        foreach (var kv in raw)
        {
            if (kv.Key.Item1 != 15) continue;
            int q = kv.Value.Item1;
            while (q + 6 <= d.Length)
            {
                int cb = BitConverter.ToUInt16(d, q); if (cb == 0) break;
                int ty = BitConverter.ToUInt16(d, q + 2) & 0x7FFF, id = BitConverter.ToUInt16(d, q + 4) & 0x7FFF;
                var parts = Encoding.Latin1.GetString(d, q + 6, cb - 6).Split('\0');
                named[(ty, id)] = (parts[0], parts.Length > 1 ? parts[1] : "");
                q += cb;
            }
        }
        foreach (var kv in raw)
        {
            var nm = named.TryGetValue(kv.Key, out var s) ? s : (kv.Key.Item1.ToString(), kv.Key.Item2.ToString());
            res[(nm.Item1.ToUpperInvariant(), nm.Item2.ToUpperInvariant())] = kv.Value;
        }
        return res;
    }

    public static string BreedName(string oddPath)
    {
        try
        {
            var d = File.ReadAllBytes(oddPath);
            foreach (var kv in Resources(d))
                if (kv.Key.type == "TAG")
                {
                    string s = Encoding.Latin1.GetString(d, kv.Value.off, Math.Min(64, kv.Value.len));
                    int e = s.IndexOfAny(new[] { '\r', '\n', '\0' });
                    return (e >= 0 ? s.Substring(0, e) : s).Trim();
                }
        }
        catch { }
        return null;
    }
}

public static class BreedStore
{
    // Layout of the finished game:   Oddballz.exe, Data\Engine\OddballzGame.exe, Data\Game\ (the game files)
    // Layout while developing:       game\ and bin\out_game\recomp_out_game.exe next to the launcher's project
    public static string Root;
    static bool packaged;
    public static string GameDir => packaged ? Path.Combine(Root, "Data", "Game") : Path.Combine(Root, "game");
    public static string Eggz => Path.Combine(GameDir, "EGGZ");
    public static string Disabled => Path.Combine(GameDir, "EGGZ_OFF");
    public static string GameExe => packaged ? Path.Combine(Root, "Data", "Engine", "OddballzGame.exe") : Path.Combine(Root, "bin", "out_game", "recomp_out_game.exe");

    public static string EngineDir => Path.Combine(Root, "Data", "Engine");
    /// <summary>The "bring your own game" release: the engine folder holds the C# compiler and builds the game from the
    /// player's own copy of Oddballz (Data\Game) on first run. Older releases had the game built into OddballzGame.exe.</summary>
    public static bool BuildsOwnGame => packaged && File.Exists(Path.Combine(EngineDir, "OddballzGame.dll")) && File.Exists(Path.Combine(EngineDir, "Microsoft.CodeAnalysis.CSharp.dll"));
    public static bool HasGameFiles => File.Exists(Path.Combine(GameDir, "ODDBALLZ.WAD"));

    public static bool Locate()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Data", "Game", "ODDBALLZ.WAD")) || File.Exists(Path.Combine(dir.FullName, "Data", "Engine", "OddballzGame.exe")))
            { Root = dir.FullName; packaged = true; return true; }
            if (File.Exists(Path.Combine(dir.FullName, "game", "ODDBALLZ.WAD"))) { Root = dir.FullName; return true; }
        }
        return false;
    }

    static string IniValue(string ini, string key)
    {
        if (!File.Exists(ini)) return null;
        foreach (var line in File.ReadAllLines(ini))
            if (line.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)) return line.Substring(key.Length + 1).Trim();
        return null;
    }

    public static List<Breed> List()
    {
        var list = new List<Breed>();
        foreach (var (root, enabled) in new[] { (Eggz, true), (Disabled, false) })
        {
            if (!Directory.Exists(root)) continue;
            foreach (var dir in Directory.GetDirectories(root).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var odd = Directory.GetFiles(dir, "*.odd").FirstOrDefault(); if (odd == null) continue;
                string name = Path.GetFileNameWithoutExtension(odd);
                bool odx = File.Exists(Path.ChangeExtension(odd, ".ODX"));
                long size = Directory.GetFiles(dir).Sum(f => new FileInfo(f).Length);
                string brandNew = IniValue(Path.Combine(dir, name + ".INI"), "Brand New Egg");
                list.Add(new Breed
                {
                    Folder = dir, FileName = name.ToUpperInvariant(), BreedName = NeFile.BreedName(odd), Enabled = enabled,
                    // a pet that has hatched has save files; every egg ships with "Brand New Egg=0", so that flag says nothing
                    Hatched = Directory.GetFiles(dir, "*.sav").Length > 0 || IniValue(Path.Combine(dir, name + ".INI"), "Last Day") != null,
                    PetName = IniValue(Path.Combine(dir, name + ".INI"), "Oddball Name"),
                    Detail = $"{name.ToUpperInvariant()}.ODD{(odx ? " + .ODX" : "")}  ·  {size / 1024.0 / 1024.0:0.0} MB",
                });
            }
        }
        return list;
    }

    /// <summary>Installs breeds from .odd files, folders or .zip archives. Returns a line per result.</summary>
    public static List<string> Install(IEnumerable<string> paths)
    {
        var log = new List<string>();
        foreach (var path in paths)
        {
            try
            {
                if (Directory.Exists(path)) InstallFromFolder(path, log);
                else if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    string tmp = Path.Combine(Path.GetTempPath(), "oddz_" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(tmp);
                    try { ZipFile.ExtractToDirectory(path, tmp); InstallFromFolder(tmp, log); }
                    finally { try { Directory.Delete(tmp, true); } catch { } }
                }
                else if (path.EndsWith(".odd", StringComparison.OrdinalIgnoreCase)) InstallOdd(path, log);
                else if (path.EndsWith(".odx", StringComparison.OrdinalIgnoreCase))
                {
                    string odd = Path.ChangeExtension(path, ".odd");
                    if (File.Exists(odd)) InstallOdd(odd, log); else log.Add($"{Path.GetFileName(path)}: needs its .ODD file next to it");
                }
                else log.Add($"{Path.GetFileName(path)}: not an Oddballz breed file (.odd, .odx, .zip or a folder)");
            }
            catch (Exception e) { log.Add($"{Path.GetFileName(path)}: {e.Message}"); }
        }
        return log;
    }

    static void InstallFromFolder(string folder, List<string> log)
    {
        var odds = Directory.GetFiles(folder, "*.odd", SearchOption.AllDirectories);
        if (odds.Length == 0) { log.Add($"{Path.GetFileName(folder)}: no .ODD breed files inside"); return; }
        foreach (var odd in odds) InstallOdd(odd, log);
    }

    static void InstallOdd(string odd, List<string> log)
    {
        string file = Path.GetFileName(odd);
        if (!NeFile.IsNe(odd)) { log.Add($"{file}: not a valid Oddballz breed file"); return; }
        // the 1996 game expects DOS-style names: up to 8 letters/digits
        string name = new string(Path.GetFileNameWithoutExtension(odd).ToUpperInvariant().Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
        if (name.Length == 0) name = "BREED";
        if (name.Length > 8) name = name.Substring(0, 8);
        string dest = Path.Combine(Eggz, name);
        if (Directory.Exists(dest) || Directory.Exists(Path.Combine(Disabled, name))) { log.Add($"{file}: a breed called {name} is already installed (remove it first to replace it)"); return; }
        Directory.CreateDirectory(dest);
        File.Copy(odd, Path.Combine(dest, name + ".ODD"));
        string odx = Directory.GetFiles(Path.GetDirectoryName(odd), Path.GetFileNameWithoutExtension(odd) + ".odx").FirstOrDefault();
        if (odx != null && NeFile.IsNe(odx)) File.Copy(odx, Path.Combine(dest, name + ".ODX"));
        File.WriteAllText(Path.Combine(dest, name + ".INI"), "[ODDBALLZ]\r\nBrand New Egg=1\r\n");
        string breed = NeFile.BreedName(Path.Combine(dest, name + ".ODD"));
        // its own textures into art	extures; an older breed file without them may have the pictures beside it
        var tex = BreedTextures.Unpack(Path.Combine(dest, name + ".ODD"));
        foreach (var f in Directory.GetFiles(Path.GetDirectoryName(odd), "*.bmp"))
        {
            string to = Path.Combine(BreedStore.GameDir, "ART", "TEXTURES", Path.GetFileName(f).ToUpperInvariant());
            if (!File.Exists(to)) { Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(f, to); tex.Add(Path.GetFileName(f)); }
        }
        log.Add($"Added {breed ?? name}{(odx == null ? " (no .ODX: fewer sounds and tricks)" : "")}{(tex.Count > 0 ? $" and its textures ({string.Join(", ", tex)})" : "")}");
    }

    /// <summary>Turns a hatched pet back into a fresh egg: its save files (.sav, .RMB) and stats (.INI) go to
    /// the Recycle Bin and the .INI is rewritten the way the eggs ship. The breed files are not touched.</summary>
    public static int ResetPet(Breed b, bool toRecycleBin = true)
    {
        string ini = Path.Combine(b.Folder, b.FileName + ".INI");
        var files = Directory.GetFiles(b.Folder, "*.sav").Concat(Directory.GetFiles(b.Folder, "*.rmb")).ToList();
        if (File.Exists(ini)) files.Add(ini);
        foreach (var f in files)
        {
            if (toRecycleBin) Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(f, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            else File.Delete(f);
        }
        File.WriteAllText(ini, "[ODDBALLZ]\r\nBrand New Egg=0\r\n");
        return files.Count;
    }

    public static void SetEnabled(Breed b, bool enabled)
    {
        string target = Path.Combine(enabled ? Eggz : Disabled, Path.GetFileName(b.Folder));
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        Directory.Move(b.Folder, target);
    }
}
