// Host: loads the patched segment images, sets up the Win16 start-up state and runs the entry point.
using System;
using System.IO;
using static Recomp.Cpu;

namespace Recomp;

public static unsafe class Host
{
    public static string GameDir;       // where the original game files live
    public static string ExeName = "ODDBALLZ.EXE";
    public static string CmdLine = "";
    public static uint PspSel;
    public static bool Trace = Environment.GetEnvironmentVariable("RECOMP_TRACE") == "1";
    public static bool TraceMem = Environment.GetEnvironmentVariable("RECOMP_TRACEMEM") == "1";
    public static NeModule MainModule;
    public static bool NoSound = Environment.GetEnvironmentVariable("RECOMP_NOSOUND") == "1";
    public static bool NoDialogs = Environment.GetEnvironmentVariable("RECOMP_NODIALOGS") == "1";
    public static Exception Pending;    // raised inside a window procedure; rethrown once back in managed code
    /// <summary>Called when a thunk that may have run callbacks is about to return. Rethrows a fault raised
    /// in a callback; returns true if a callback unwound out of itself (ra then holds the jump target).</summary>
    public static bool Check()
    {
        if (Pending == null) return false;
        var e = Pending; Pending = null;
        if (e is NonLocalJump n) { ra = n.Target; Log("unwinding through a callback to " + n.Message); return true; }
        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e).Throw();
        return false;
    }
    public static bool NoUi = Environment.GetEnvironmentVariable("RECOMP_NOUI") == "1";
    static StreamWriter log;

    public static void Log(string s)
    {
        if (!Trace) return;
        log ??= new StreamWriter(Path.Combine(AppContext.BaseDirectory, "trace.log")) { AutoFlush = true };
        log.WriteLine(s);
        Console.WriteLine(s);
    }

    /// <summary>Always-on crash record, so a stop during normal play can be diagnosed afterwards.</summary>
    static void CrashReport(Exception e)
    {
        try
        {
            string path = Environment.GetEnvironmentVariable("RECOMP_CRASHLOG") ?? Path.Combine(AppContext.BaseDirectory, "crash.log");
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("==== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ====");
            sb.AppendLine(e.Message);
            sb.AppendLine($"ax={ax:X4} bx={bx:X4} cx={cx:X4} dx={dx:X4} si={si:X4} di={di:X4} bp={bp:X4} sp={sp:X4} ds={ds:X4} es={es:X4} ss={ss:X4} ra={ra:X8}");
            sb.AppendLine(e.StackTrace);
            File.AppendAllText(path, sb.ToString());
            if (!NoUi) W.MessageBoxA(IntPtr.Zero, "Oddballz (recompiled) stopped:\n\n" + e.Message + "\n\nDetails were saved to:\n" + path, "Oddballz recomp", 0x10);
        }
        catch { }
    }

    static int Main(string[] args)
    {
        GameDir = Environment.GetEnvironmentVariable("ODDBALLZ_DIR") ?? AppContext.BaseDirectory;
        GameDir = Path.GetFullPath(GameDir).TrimEnd('\\');
        CmdLine = string.Join(" ", args);
        InitMemory();
        var img = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "image.bin"));
        for (int p = 0; p < img.Length;)
        {
            uint sel = BitConverter.ToUInt32(img, p); int n = BitConverter.ToInt32(img, p + 4); p += 8;
            fixed (byte* src = &img[p]) Buffer.MemoryCopy(src, lin(sel, 0), 65536, n);
            p += n;
        }
        ExeName = Prog.ModuleFile;
        Files.SetRoot(GameDir);
        MainModule = NeModule.Load(Path.Combine(GameDir, ExeName), Prog.DataSel) ?? NeModule.Fake("MAIN");
        Prog.Register();
        var tr = Environment.GetEnvironmentVariable("RECOMP_TRACEAPI");
        if (!string.IsNullOrEmpty(tr))
        {
            var want = new System.Collections.Generic.HashSet<string>(tr.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);
            TraceImp = new System.Collections.Generic.HashSet<int>();
            for (int i = 0; i < ImportNames.Length; i++) if (want.Contains(ImportNames[i])) TraceImp.Add(i);
        }
        Mem16.Init(Prog.Segments);
        IntHandler = Dos.Int;

        // PSP with the command tail
        PspSel = Mem16.Alloc(256);
        var tail = " " + CmdLine;
        if (CmdLine.Length == 0) tail = "";
        w8(PspSel, 0x80, (uint)tail.Length);
        for (int i = 0; i < tail.Length; i++) w8(PspSel, (uint)(0x81 + i), tail[i]);
        w8(PspSel, (uint)(0x81 + tail.Length), 0x0D);

        // Win16 task start-up registers
        uint dsize = 0;
        foreach (var s in Prog.Segments) if (s.sel == Prog.DataSel) dsize = (uint)s.size;
        ds = ss = Prog.StackSel; es = PspSel;
        sp = Prog.InitSp != 0 ? Prog.InitSp : (dsize + Prog.StackSize) & 0xFFFE;
        Mem16.StackTop = sp; Mem16.StackBottom = dsize;
        ax = 0; bx = Prog.StackSize; cx = Prog.HeapSize; di = Prog.DataSel; si = 0; bp = 0;
        try
        {
            push16(0); push16(0);   // fake far return address
            if (Environment.GetEnvironmentVariable("RECOMP_USAGEDUMP") is string ud)
                new System.Threading.Timer(_ => { try { File.WriteAllText(ud, Imp.BufferIndexUsage()); } catch { } }, null, 20000, System.Threading.Timeout.Infinite);
            CallFar(Prog.EntrySel, Prog.EntryIp);
            if (ra != 0) throw new Unimpl($"non-local jump to {ra >> 16:X4}:{ra & 0xFFFF:X4} was not caught (label seed: L {(ra >> 19) - 0x20} {ra & 0xFFFF:X4})");
            Log("entry returned");
            return 0;
        }
        catch (ExitException e)
        {
            Log("exit code " + e.Code);
            return e.Code;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("RECOMP FAULT: " + e.Message);
            try
            {
                Console.Error.WriteLine($"  ax={ax:X4} bx={bx:X4} cx={cx:X4} dx={dx:X4} si={si:X4} di={di:X4} bp={bp:X4} sp={sp:X4} ds={ds:X4} es={es:X4} ss={ss:X4}");
                var sb = new System.Text.StringBuilder("  exception chain:");
                uint rec = r16(ss, 0x14);
                for (int i = 0; i < 12 && rec != 0xFFFF && rec != 0; i++) { sb.Append($" [{rec:X4} h={r16(ss, rec + 4):X4}:{r16(ss, rec + 2):X4} xt={r16(ss, rec + 8):X4}:{r16(ss, rec + 6):X4}]"); rec = r16(ss, rec); }
                Console.Error.WriteLine(sb.ToString());
            }
            catch { }
            Console.Error.WriteLine(e.StackTrace);
            CrashReport(e);
            Log("FAULT: " + e);
            return 99;
        }
    }
}

/// <summary>Selector allocator: every global block gets a run of 64K selectors (handle == first selector).</summary>
public static unsafe class Mem16
{
    static int[] run = new int[NumSel];     // run length at the first index of an allocated run, else 0
    static bool[] used = new bool[NumSel];
    static uint[] size = new uint[NumSel];
    static bool[] code = new bool[NumSel];
    public static bool IsCode(uint sel) { uint i = sel >> 3; return i < NumSel && code[i]; }
    static int first;
    public static uint StackTop, StackBottom;

    public static void Init((uint sel, int size, bool data)[] segs)
    {
        for (int i = 0; i < 0x21; i++) used[i] = true;
        foreach (var s in segs) { int i = (int)(s.sel >> 3); used[i] = true; run[i] = 1; size[i] = (uint)s.size; code[i] = !s.data; }
        first = 0x21 + segs.Length;
    }
    public static uint Alloc(uint bytes)
    {
        int n = (int)((Math.Max(bytes, 1) + 0xFFFF) >> 16);
        for (int i = first; i + n <= NumSel; i++)
        {
            int k = 0; while (k < n && !used[i + k]) k++;
            if (k < n) { i += k; continue; }
            for (k = 0; k < n; k++) used[i + k] = true;
            run[i] = n; size[i] = bytes;
            new Span<byte>(mem + ((long)i << 16), n << 16).Clear();
            return (uint)(i << 3) | 7;
        }
        return 0;
    }
    public static bool Valid(uint sel) { uint i = sel >> 3; return i < NumSel && run[i] != 0; }
    public static void Free(uint sel)
    {
        int i = (int)(sel >> 3); if (i >= NumSel || run[i] == 0) return;
        for (int k = 0; k < run[i]; k++) used[i + k] = false;
        run[i] = 0; size[i] = 0;
    }
    public static uint Size(uint sel) { uint i = sel >> 3; return i < NumSel ? size[i] : 0; }
    public static uint ReAlloc(uint sel, uint bytes)
    {
        int i = (int)(sel >> 3); if (i >= NumSel || run[i] == 0) return 0;
        int n = (int)((Math.Max(bytes, 1) + 0xFFFF) >> 16);
        if (n <= run[i]) { size[i] = bytes; return sel; }
        // try to grow in place
        bool ok = true;
        for (int k = run[i]; k < n; k++) if (i + k >= NumSel || used[i + k]) { ok = false; break; }
        if (ok)
        {
            for (int k = run[i]; k < n; k++) used[i + k] = true;
            new Span<byte>(mem + ((long)(i + run[i]) << 16), (n - run[i]) << 16).Clear();
            run[i] = n; size[i] = bytes; return sel;
        }
        uint ns = Alloc(bytes); if (ns == 0) return 0;
        Buffer.MemoryCopy(lin(sel, 0), lin(ns, 0), (long)n << 16, (long)run[i] << 16);
        Free(sel);
        return ns;
    }
}

