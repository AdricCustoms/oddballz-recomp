// DOS services (int 21h) and the shared file-handle table also used by the KERNEL file functions.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using static Recomp.Cpu;

namespace Recomp;

public static unsafe class Files
{
    static readonly Dictionary<uint, FileStream> open = new();
    public static string Cwd;           // as the game sees it (under Virtual)

    // The game was written for Windows 3.1: its path buffers hold about 144 characters and it does not expect
    // spaces. So it always sees its folder as a short made-up path (Virtual), wherever the files really are
    // (Real); paths are translated back when a file is opened.
    public static string Virtual = @"C:\ODDBALLZ", Real;
    static bool Under(string p, string root) => p.Equals(root, StringComparison.OrdinalIgnoreCase) || p.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
    public static void SetRoot(string real)
    {
        Real = real.TrimEnd('\\');
        if (Under(Real, Virtual)) Virtual = @"C:\ODDZPLAY";     // the real folder is itself under C:\ODDBALLZ
        Cwd = Virtual;
    }
    /// <summary>A real path as the game should see it.</summary>
    public static string ToGame(string real) => Real != null && Under(real, Real) ? Virtual + real.Substring(Real.Length) : real;
    static string ToReal(string full) => Real != null && Under(full, Virtual) ? Real + full.Substring(Virtual.Length) : full;

    public static string Resolve(string dosPath)
    {
        string p = dosPath.Replace('/', '\\').Trim();
        try
        {
            if (p.Length >= 2 && p[1] == ':' || p.StartsWith("\\\\")) return ToReal(Path.GetFullPath(p));
            if (p.StartsWith("\\")) return ToReal(Path.GetFullPath(Path.GetPathRoot(Cwd) + p.TrimStart('\\')));
            return ToReal(Path.GetFullPath(Path.Combine(Cwd, p)));
        }
        catch { return p; }
    }

    /// <summary>mode: 0 read, 1 write, 2 read/write. Returns 0 on failure with <paramref name="err"/> set to a DOS error.</summary>
    public static uint Open(string dosPath, uint mode, bool create, bool truncate, out uint err)
    {
        string path = Resolve(dosPath);
        err = 0;
        try
        {
            FileStream fs;
            if (create) fs = new FileStream(path, truncate ? FileMode.Create : FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
            else
            {
                var acc = (mode & 3) == 0 ? FileAccess.Read : FileAccess.ReadWrite;
                try { fs = new FileStream(path, FileMode.Open, acc, FileShare.ReadWrite); }
                catch (UnauthorizedAccessException) when (acc != FileAccess.Read) { fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); }
            }
            uint h = 5; while (open.ContainsKey(h)) h++;      // DOS hands out the lowest free handle; the C runtime's table is small
            open[h] = fs;
            Host.Log($"  open \"{path}\" -> {h}");
            return h;
        }
        catch (FileNotFoundException) { err = 2; }
        catch (DirectoryNotFoundException) { err = 3; }
        catch (Exception) { err = 5; }
        Host.Log($"  open \"{path}\" failed ({err})");
        return 0;
    }
    public static FileStream Get(uint h) => open.TryGetValue(h, out var f) ? f : null;
    public static bool Close(uint h) { if (!open.Remove(h, out var f)) return false; f.Dispose(); return true; }
    public static long Read(uint h, byte* p, long n)
    {
        var f = Get(h); if (f == null) return -1;
        if (n <= 0) return 0;
        return f.Read(new Span<byte>(p, (int)n));
    }
    public static long Write(uint h, byte* p, long n)
    {
        if (h == 1 || h == 2) { Console.Write(Encoding.Latin1.GetString(p, (int)n)); return n; }
        var f = Get(h); if (f == null || !f.CanWrite) return -1;
        if (n == 0) { f.SetLength(f.Position); return 0; }
        f.Write(new ReadOnlySpan<byte>(p, (int)n)); return n;
    }
    public static long Seek(uint h, long off, uint origin)
    {
        var f = Get(h); if (f == null) return -1;
        try { return f.Seek(off, origin == 0 ? SeekOrigin.Begin : origin == 1 ? SeekOrigin.Current : SeekOrigin.End); }
        catch { return -1; }
    }
}

public static unsafe class Dos
{
    static uint dtaSeg, dtaOff = 0x80;
    static readonly Dictionary<uint, (string[] names, int pos)> finds = new();

    static string DsDx() { byte* p = lin(ds, dx); int n = 0; while (p[n] != 0) n++; return Encoding.Latin1.GetString(p, n); }
    static void Fail(uint code) { ax = code; cf = true; }

    static void PackTime(DateTime t, out uint time, out uint date)
    {
        time = (uint)(t.Hour << 11 | t.Minute << 5 | t.Second / 2);
        date = (uint)((Math.Max(t.Year, 1980) - 1980) << 9 | t.Month << 5 | t.Day);
    }

    static bool FillDta(uint key)
    {
        var (names, pos) = finds[key];
        if (pos >= names.Length) return false;
        finds[key] = (names, pos + 1);
        var fi = new FileInfo(names[pos]);
        bool dir = (fi.Attributes & FileAttributes.Directory) != 0;
        byte* d = lin(dtaSeg, dtaOff);
        d[0x15] = (byte)(dir ? 0x10 : 0x20);
        PackTime(fi.Exists || dir ? File.GetLastWriteTime(names[pos]) : DateTime.Now, out uint tm, out uint dt);
        *(ushort*)(d + 0x16) = (ushort)tm; *(ushort*)(d + 0x18) = (ushort)dt;
        *(uint*)(d + 0x1A) = dir ? 0 : (uint)fi.Length;
        string nm = Path.GetFileName(names[pos]).ToUpperInvariant();
        if (nm.Length > 12) nm = nm.Substring(0, 12);
        for (int i = 0; i < 13; i++) d[0x1E + i] = i < nm.Length ? (byte)nm[i] : (byte)0;
        return true;
    }

    public static void Int(uint n)
    {
        if (n != 0x21) { Host.Log($"int {n:X2}h ax={ax:X4} ignored"); return; }
        uint fn = ah;
        if (dtaSeg == 0) dtaSeg = Host.PspSel;
        cf = false;
        switch (fn)
        {
            case 0x0E: al = 26; break;
            case 0x19: al = (uint)(char.ToUpperInvariant(Files.Cwd[0]) - 'A'); break;
            case 0x1A: dtaSeg = ds; dtaOff = dx; break;
            case 0x25: break;
            case 0x2A: { var t = DateTime.Now; cx = (uint)t.Year; dh = (uint)t.Month; dl = (uint)t.Day; al = (uint)t.DayOfWeek; break; }
            case 0x2C: { var t = DateTime.Now; ch = (uint)t.Hour; cl = (uint)t.Minute; dh = (uint)t.Second; dl = (uint)(t.Millisecond / 10); break; }
            case 0x2F: es = dtaSeg; bx = dtaOff; break;
            case 0x30: ax = 0x0005; bx = 0; cx = 0; break;
            case 0x33: dl = 0; break;
            case 0x35: es = Host.PspSel; bx = 0; break;
            case 0x36: ax = 64; bx = 0x7FFF; cx = 512; dx = 0x7FFF; break;      // plenty of free disk space
            case 0x3B: { string p = Files.Resolve(DsDx()); if (Directory.Exists(p)) Files.Cwd = Files.ToGame(p); else Fail(3); break; }
            case 0x39: try { Directory.CreateDirectory(Files.Resolve(DsDx())); } catch { Fail(5); } break;
            case 0x3C: case 0x5B: { uint h = Files.Open(DsDx(), 2, true, true, out uint e); if (h == 0) Fail(e); else ax = h; break; }
            case 0x3D: { uint h = Files.Open(DsDx(), al, false, false, out uint e); if (h == 0) Fail(e); else ax = h; break; }
            case 0x3E: if (!Files.Close(bx) && bx >= 5) Fail(6); break;
            case 0x3F: { if (bx < 5) { ax = 0; break; } long r = Files.Read(bx, lin(ds, dx), cx); if (r < 0) Fail(6); else ax = (uint)r; break; }
            case 0x40: { long r = Files.Write(bx, lin(ds, dx), cx); if (r < 0) Fail(5); else ax = (uint)r; break; }
            case 0x41: try { string p = Files.Resolve(DsDx()); if (!File.Exists(p)) Fail(2); else File.Delete(p); } catch { Fail(5); } break;
            case 0x42: { long r = Files.Seek(bx, (int)((cx << 16) | dx), al); if (r < 0) Fail(6); else { ax = (uint)r; dx = (uint)(r >> 16); } break; }
            case 0x43:
                {
                    string p = Files.Resolve(DsDx());
                    if (Directory.Exists(p)) cx = 0x10; else if (File.Exists(p)) cx = 0x20; else Fail(2);
                    break;
                }
            case 0x44: if (al == 0) { dx = bx < 5 ? 0x80D3u : 0u; ax = dx; } else Fail(1); break;
            case 0x47:
                {
                    string c = Files.Cwd.Length > 3 ? Files.Cwd.Substring(3) : "";
                    byte* p = lin(ds, si); for (int i = 0; i < c.Length && i < 63; i++) p[i] = (byte)c[i]; p[Math.Min(c.Length, 63)] = 0;
                    break;
                }
            case 0x4C: throw new ExitException((int)al);
            case 0x4E:
                {
                    string spec = Files.Resolve(DsDx()); uint attr = cx;
                    uint key = (dtaSeg << 16) | dtaOff;
                    try
                    {
                        string dir = Path.GetDirectoryName(spec), pat = Path.GetFileName(spec);
                        var list = new List<string>();
                        if (Directory.Exists(dir))
                        {
                            list.AddRange(Directory.GetFiles(dir, pat));
                            if ((attr & 0x10) != 0) list.AddRange(Directory.GetDirectories(dir, pat));
                        }
                        finds[key] = (list.ToArray(), 0);
                    }
                    catch { finds[key] = (Array.Empty<string>(), 0); }
                    Host.Log($"  findfirst \"{spec}\" -> {finds[key].names.Length}");
                    if (!FillDta(key)) Fail(18);
                    break;
                }
            case 0x4F: { uint key = (dtaSeg << 16) | dtaOff; if (!finds.ContainsKey(key) || !FillDta(key)) Fail(18); break; }
            case 0x56:
                try { byte* q = lin(es, di); int k = 0; while (q[k] != 0) k++; File.Move(Files.Resolve(DsDx()), Files.Resolve(Encoding.Latin1.GetString(q, k))); }
                catch { Fail(5); }
                break;
            case 0x57:
                {
                    var f = Files.Get(bx); if (f == null) { Fail(6); break; }
                    if (al == 0) { PackTime(File.GetLastWriteTime(f.Name), out uint tm, out uint dt); cx = tm; dx = dt; }
                    break;
                }
            case 0x59: ax = 2; bx = 0x0803; ch = 1; break;
            case 0x67: break;
            default: throw new Unimpl($"int 21h ah={fn:X2}");
        }
        if (Host.Trace) Host.Log($"int 21h ah={fn:X2} -> ax={ax:X4} dx={dx:X4}{(cf ? " CF" : "")}");
    }
}
