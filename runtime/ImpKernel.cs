// Win16 KERNEL imports, reimplemented on top of the host. Pascal calling convention:
// arguments are on the emulated stack above the far return address and the callee pops them
// (the last argument is nearest the return address, so A16(0)/A32(0) is the LAST parameter).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using static Recomp.Cpu;

namespace Recomp;

public static unsafe partial class Imp
{
    // ---- thunk plumbing ----
    public static uint A16(uint k) => r16(ss, sp + 4 + k);
    public static uint A32(uint k) => r32(ss, sp + 4 + k);
    public static int S16(uint k) => (short)r16(ss, sp + 4 + k);
    public static void Ret(uint argBytes) { sp = sp + 4 + argBytes; }
    public static void Ret(uint argBytes, uint v) { ax = v; sp = sp + 4 + argBytes; }
    public static void Ret32(uint argBytes, uint v) { ax = v; dx = v >> 16; sp = sp + 4 + argBytes; }
    public static byte* Ptr(uint far) => lin(far >> 16, far & 0xFFFF);
    public static string Str(uint far)
    {
        if (far == 0) return null;
        byte* p = Ptr(far); int n = 0; while (p[n] != 0) n++;
        return Encoding.Latin1.GetString(p, n);
    }
    public static void PutStr(uint far, string s, int max)
    {
        if (max <= 0 || far == 0) return;
        byte* p = Ptr(far); int n = Math.Min(s.Length, max - 1);
        for (int i = 0; i < n; i++) p[i] = (byte)s[i];
        p[n] = 0;
    }
    public static void Missing(string name) => throw new Unimpl("Windows API " + name);

    // ---- task start-up ----
    public static void KERNEL_91()      // InitTask
    {
        Host.Log("InitTask");
        w16(ss, 0x0A, Mem16.StackBottom + 0x80); w16(ss, 0x0C, Mem16.StackTop); w16(ss, 0x0E, Mem16.StackTop);
        sp = sp + 4;
        ax = 1; cx = Prog.StackSize; di = Prog.DataSel; si = 0; dx = 1 /* SW_SHOWNORMAL */;
        es = Host.PspSel; bx = 0x81;
    }
    public static void KERNEL_30() { Ret(2, 0); }                           // WaitEvent
    public static void KERNEL_132() { Ret32(0, 0x0425); }                   // GetWinFlags: pmode, 386, enhanced, FPU
    public static void KERNEL_36() { Ret(0, 0x1F7); }                       // GetCurrentTask
    public static void KERNEL_48() { Ret(2, 1); }                           // GetModuleUsage
    public static void KERNEL_3() { Ret32(0, 0x05000A03); }                 // GetVersion: Windows 3.10, DOS 5.0
    public static void KERNEL_107() { Ret(2, 0); }                          // SetErrorMode
    public static void KERNEL_115() { Host.Log("OutputDebugString: " + Str(A32(0))); Ret(4); }
    public static void KERNEL_203() { Host.Log("DebugBreak"); Ret(0); }
    public static void KERNEL_90() { string s = Str(A32(0)); Ret(4, (uint)(s?.Length ?? 0)); }   // lstrlen
    public static void KERNEL_51() { uint proc = A32(2); Ret32(6, proc); }   // MakeProcInstance
    public static void KERNEL_52() { Ret(4); }                              // FreeProcInstance

    public static void KERNEL_49()      // GetModuleFileName(hInst, lpBuf, nSize)
    {
        uint n = A16(0), buf = A32(2), h = A16(6);
        string path = Files.ToGame(NeModule.Get(h)?.Path ?? Host.MainModule.Path);
        PutStr(buf, path, (int)n);
        Host.Log("GetModuleFileName -> " + path);
        Ret(8, (uint)Math.Min(path.Length, (int)n - 1));
    }
    public static void KERNEL_134()     // GetWindowsDirectory(lpBuf, nSize)
    {
        uint n = A16(0), buf = A32(2);
        PutStr(buf, Files.Virtual, (int)n);
        Ret(6, (uint)Files.Virtual.Length);
    }
    static uint envSel;
    public static void KERNEL_131()     // GetDOSEnvironment
    {
        if (envSel == 0)
        {
            envSel = Mem16.Alloc(256);
            string env = "PATH=C:\\\0TEMP=C:\\\0\0";
            for (int i = 0; i < env.Length; i++) w8(envSel, (uint)i, env[i]);
        }
        Ret32(0, envSel << 16);
    }

    // ---- global memory ----
    public static void KERNEL_15()      // GlobalAlloc(flags, dwBytes)
    {
        uint bytes = A32(0), flags = A16(4);
        uint h = Mem16.Alloc(bytes);
        if (Host.TraceMem) Host.Log($"GlobalAlloc({flags:X}, {bytes}) -> {h:X4}");
        Ret(6, h);
    }
    public static void KERNEL_16()      // GlobalReAlloc(h, dwBytes, flags)
    {
        uint flags = A16(0), bytes = A32(2), h = A16(6);
        uint r = Mem16.ReAlloc(h, bytes);
        if (Host.TraceMem) Host.Log($"GlobalReAlloc({h:X4}, {bytes}) -> {r:X4}");
        Ret(8, r);
    }
    public static void KERNEL_17() { uint h = A16(0); Mem16.Free(h); Ret(2, 0); }                    // GlobalFree
    public static void KERNEL_18() { uint h = A16(0); Ret32(2, Mem16.Valid(h) ? h << 16 : 0); cx = dx; } // GlobalLock
    public static void KERNEL_19() { Ret(2, 0); }                                                   // GlobalUnlock
    public static void KERNEL_20() { uint h = A16(0); Ret32(2, Mem16.Size(h)); }                    // GlobalSize
    public static void KERNEL_21() { uint h = A16(0); Ret32(2, Mem16.Valid(h) ? (h << 16) | h : 0); } // GlobalHandle
    public static void KERNEL_184()     // GlobalDosAlloc(dwBytes) -> dx = real-mode segment, ax = selector
    {
        uint h = Mem16.Alloc(A32(0)); Ret32(4, (h << 16) | h);
        { uint t = ax; ax = dx; dx = t; }
    }
    public static void KERNEL_185() { Mem16.Free(A16(0)); Ret(2, 0); }
    public static void KERNEL_348()     // hmemcpy(dst, src, count)
    {
        uint n = A32(0), src = A32(4), dst = A32(8);
        Buffer.MemoryCopy(Ptr(src), Ptr(dst), n, n);
        Ret(12);
    }

    // ---- modules ----
    public static void KERNEL_95()      // LoadLibrary(lpName)
    {
        string name = Str(A32(0));
        string file = name; if (!Path.HasExtension(file)) file += ".DLL";
        bool hasDir = file.Contains('\\') || file.Contains('/') || file.Contains(':');
        string full = hasDir ? Files.Resolve(file) : Path.Combine(Host.GameDir, file);
        var m = NeModule.Load(full) ?? NeModule.Fake(Path.GetFileName(file).ToUpperInvariant());
        Host.Log($"LoadLibrary(\"{name}\") -> {m.Handle:X4} ({m.Resources.Count} resources)");
        Ret(4, m.Handle);
    }
    public static void KERNEL_96() { Host.Log($"FreeLibrary({A16(0):X4})"); Ret(2, 0); }
    static uint dllVersionStub;
    public static void KERNEL_50()      // GetProcAddress(hModule, lpName)
    {
        uint name = A32(0), h = A16(4);
        string what = (name >> 16) == 0 ? "#" + name : Str(name);
        uint r = 0;
        // the game's own DLLs hold resources plus one function, _GetDLLVersion, which returns 12
        var mod = NeModule.Get(h);
        if (mod != null && mod.Data.Length > 0 && (what == "#1" || what == "_GetDLLVersion"))
            r = dllVersionStub != 0 ? dllVersionStub : (dllVersionStub = NativeFar(() => { ax = 12; sp = sp + 4; }));
        Host.Log($"GetProcAddress({h:X4}, {what}) -> {r:X8}");
        Ret32(6, r);
    }
    public static void KERNEL_166()     // WinExec(lpCmdLine, nCmdShow)
    {
        string cmd = Str(A32(2));
        Host.Log($"WinExec(\"{cmd}\", {A16(0)})");
        Console.WriteLine("WinExec: " + cmd);
        Ret(6, 33);
    }

    // ---- resources ----
    static object ResId(uint far)
    {
        if ((far >> 16) == 0) return (ushort)far;
        string s = Str(far);
        if (s.StartsWith("#") && ushort.TryParse(s.AsSpan(1), out ushort v)) return v;
        return s.ToUpperInvariant();
    }
    public static void KERNEL_60()      // FindResource(hInst, lpName, lpType)
    {
        object type = ResId(A32(0)), name = ResId(A32(4)); uint h = A16(8);
        var mod = NeModule.Get(h) ?? Host.MainModule;
        var r = mod.Find(type, name);
        uint hr = 0;
        if (r != null) { hr = (uint)NeModule.ResHandles.IndexOf(r); if (hr == 0xFFFFFFFF) { hr = (uint)NeModule.ResHandles.Count; NeModule.ResHandles.Add(r); } }
        Host.Log($"FindResource({mod.Name}, {name}, {type}) -> {hr}");
        Ret(10, hr);
    }
    public static uint LoadRes(Res r)
    {
        if (r.Handle == 0 || !Mem16.Valid(r.Handle))
        {
            r.Handle = Mem16.Alloc((uint)Math.Max(r.Length, 1));
            fixed (byte* src = r.Module.Data) Buffer.MemoryCopy(src + r.Offset, lin(r.Handle, 0), r.Length, Math.Min(r.Length, r.Module.Data.Length - r.Offset));
        }
        return r.Handle;
    }
    static Res ResOf(uint hr) => hr > 0 && hr < NeModule.ResHandles.Count ? NeModule.ResHandles[(int)hr] : null;
    public static void KERNEL_61() { var r = ResOf(A16(0)); Ret(4, r == null ? 0 : LoadRes(r)); }                 // LoadResource
    public static void KERNEL_62() { uint h = A16(0); Ret32(2, Mem16.Valid(h) ? h << 16 : 0); }                   // LockResource
    public static void KERNEL_63() { Ret(2, 0); }                                                                 // FreeResource
    public static void KERNEL_65() { var r = ResOf(A16(0)); Ret32(4, r == null ? 0 : (uint)r.Length); }           // SizeofResource
    public static void KERNEL_64()      // AccessResource(hInst, hRsrc) -> file handle positioned at the resource
    {
        var r = ResOf(A16(0));
        uint h = r == null ? 0 : Files.Open(r.Module.Path, 0, false, false, out _);
        if (h == 0) { Ret(4, 0xFFFF); return; }
        Files.Seek(h, r.Offset, 0);
        Ret(4, h);
    }

    // ---- files ----
    public static void KERNEL_85() { uint mode = A16(0); uint h = Files.Open(Str(A32(2)), mode & 3, false, false, out _); Ret(6, h == 0 ? 0xFFFF : h); }  // _lopen
    public static void KERNEL_83() { uint h = Files.Open(Str(A32(2)), 2, true, true, out _); Ret(6, h == 0 ? 0xFFFF : h); }                               // _lcreat
    public static void KERNEL_81() { Ret(2, Files.Close(A16(0)) ? 0u : 0xFFFF); }                                                                         // _lclose
    public static void KERNEL_82() { long r = Files.Read(A16(6), Ptr(A32(2)), A16(0)); Ret(8, (uint)r & 0xFFFF); }                                         // _lread
    public static void KERNEL_86() { long r = Files.Write(A16(6), Ptr(A32(2)), A16(0)); Ret(8, (uint)r & 0xFFFF); }                                        // _lwrite
    public static void KERNEL_84() { long r = Files.Seek(A16(6), (int)A32(2), A16(0)); Ret32(8, (uint)r); }                                               // _llseek
    public static void KERNEL_349() { long r = Files.Read(A16(8), Ptr(A32(4)), A32(0)); Ret32(10, (uint)r); }                                             // _hread
    public static void KERNEL_350() { long r = Files.Write(A16(8), Ptr(A32(4)), A32(0)); Ret32(10, (uint)r); }                                            // _hwrite
    public static void KERNEL_74()      // OpenFile(lpName, lpOFSTRUCT, wStyle)
    {
        uint style = A16(0), of = A32(2); string name = Str(A32(6));
        string full = Files.Resolve(name), shown = Files.ToGame(full);
        byte* o = Ptr(of);
        o[0] = 136; o[1] = 1; *(ushort*)(o + 2) = 0;
        for (int i = 0; i < 127; i++) o[8 + i] = i < shown.Length ? (byte)shown[i] : (byte)0;
        uint res;
        if ((style & 0x0100) != 0) res = 0;                                             // OF_PARSE
        else if ((style & 0x0200) != 0) { try { File.Delete(full); res = 1; } catch { res = 0xFFFF; } }   // OF_DELETE
        else if ((style & 0x4000) != 0) res = File.Exists(full) ? 1u : 0xFFFF;         // OF_EXIST
        else
        {
            uint h = Files.Open(name, style & 3, (style & 0x1000) != 0, (style & 0x1000) != 0, out uint e);
            res = h == 0 ? 0xFFFF : h;
            if (h == 0) *(ushort*)(o + 2) = (ushort)e;
        }
        if (res == 0xFFFF && *(ushort*)(o + 2) == 0) *(ushort*)(o + 2) = 2;
        Host.Log($"OpenFile(\"{name}\", {style:X}) -> {res:X}");
        Ret(10, res);
    }

    // ---- .INI files ----
    static string IniPath(string file)
    {
        file ??= "WIN.INI";
        return file.Contains('\\') || file.Contains(':') ? Files.Resolve(file) : Path.Combine(Host.GameDir, file);
    }
    static string IniGet(string file, string section, string key)
    {
        string path = IniPath(file);
        if (!File.Exists(path)) return null;
        bool inSec = false;
        foreach (var raw in File.ReadAllLines(path, Encoding.Latin1))
        {
            string line = raw.Trim();
            if (line.StartsWith("[")) { inSec = line.TrimEnd().Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase); continue; }
            if (!inSec || line.StartsWith(";")) continue;
            int eq = line.IndexOf('=');
            if (eq > 0 && line.Substring(0, eq).Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) return line.Substring(eq + 1).Trim();
        }
        return null;
    }
    static void IniSet(string file, string section, string key, string value)
    {
        string path = IniPath(file);
        var lines = File.Exists(path) ? new List<string>(File.ReadAllLines(path, Encoding.Latin1)) : new List<string>();
        int sec = -1, end = lines.Count;
        for (int i = 0; i < lines.Count; i++)
        {
            string t = lines[i].Trim();
            if (!t.StartsWith("[")) continue;
            if (sec >= 0) { end = i; break; }
            if (t.Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase)) sec = i;
        }
        if (sec < 0) { lines.Add("[" + section + "]"); sec = lines.Count - 1; end = lines.Count; }
        if (key == null) { lines.RemoveRange(sec, end - sec); }
        else
        {
            int at = -1;
            for (int i = sec + 1; i < end; i++)
            {
                int eq = lines[i].IndexOf('=');
                if (eq > 0 && lines[i].Substring(0, eq).Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) { at = i; break; }
            }
            if (value == null) { if (at >= 0) lines.RemoveAt(at); }
            else if (at >= 0) lines[at] = key + "=" + value;
            else { while (end > sec + 1 && lines[end - 1].Trim().Length == 0) end--; lines.Insert(end, key + "=" + value); }
        }
        try { File.WriteAllLines(path, lines, Encoding.Latin1); } catch (Exception e) { Host.Log("ini write failed: " + e.Message); }
    }
    public static void KERNEL_127()     // GetPrivateProfileInt(section, key, default, file)
    {
        string file = Str(A32(0)); int def = S16(4); string key = Str(A32(6)), sec = Str(A32(10));
        string v = IniGet(file, sec, key);
        int r = def;
        if (v != null) { int n = 0; while (n < v.Length && (char.IsDigit(v[n]) || (n == 0 && v[n] == '-'))) n++; if (!int.TryParse(v.AsSpan(0, n), out r)) r = 0; }
        Host.Log($"GetPrivateProfileInt([{sec}] {key}, {file}) -> {r}");
        Ret(14, (uint)r & 0xFFFF);
    }
    public static void KERNEL_128()     // GetPrivateProfileString(section, key, default, buf, size, file)
    {
        string file = Str(A32(0)); uint size = A16(4), buf = A32(6); string def = Str(A32(10)) ?? "", key = Str(A32(14)), sec = Str(A32(18));
        string v = key == null ? "" : IniGet(file, sec, key) ?? def;
        PutStr(buf, v, (int)size);
        Host.Log($"GetPrivateProfileString([{sec}] {key}, {file}) -> \"{v}\"");
        Ret(22, (uint)Math.Min(v.Length, (int)size - 1));
    }
    public static void KERNEL_129()     // WritePrivateProfileString(section, key, string, file)
    {
        string file = Str(A32(0)), val = Str(A32(4)), key = Str(A32(8)), sec = Str(A32(12));
        Host.Log($"WritePrivateProfileString([{sec}] {key}={val}, {file})");
        if (sec != null) IniSet(file, sec, key, val);
        Ret(16, 1);
    }

    // ---- WIN87EM ----
    public static void WIN87EM_1()      // __fpMath: bx = function
    {
        uint fn = bx;
        if (fn == 0) Fpu.Init();
        else if (fn == 11) ax = 1;      // a coprocessor is present
        sp = sp + 4;
    }
}
