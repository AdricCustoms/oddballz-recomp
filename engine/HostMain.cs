// Engine host. Modes:
//   OddballzGame.exe build <game folder>          recompile the player's ODDBALLZ.WAD into OddballzCode.dll + image.bin
//   OddballzGame.exe check <game folder>          exit code 0 if that build is present and current, 1 if not
//   OddballzGame.exe gen <ODDBALLZ.WAD> <out dir>  write the generated C# (to compare with recomp.py)
//   OddballzGame.exe [game arguments]             play (ODDBALLZ_DIR = game folder, as before)
// Progress lines from "build" go to stdout, which the launcher shows while it waits.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace OddEngine;

public static class HostMain
{
    /// <summary>The ODDBALLZ.WAD the seeds were made from (Oddballz 1.0 for Windows 3.1/95, with the Fun Pack).</summary>
    public const string KnownWadSha1 = "3d5a764dc5c0f01e437c9fa61ed35e90aa5a9c8a";
    public const string CodeFile = "OddballzCode.dll", ImageFile = "image.bin", StampFile = "build.txt";
    static string Dir => AppContext.BaseDirectory;

    static int Main(string[] args)
    {
        if (args.Length >= 2 && args[0] == "build") return Build(args[1]);
        if (args.Length >= 2 && args[0] == "check") return UpToDate(args[1]) ? 0 : 1;
        if (args.Length >= 3 && args[0] == "gen") return Gen(args[1], args[2]);
        return Play(args);
    }

    static void Say(string s) { Console.WriteLine(s); Console.Out.Flush(); }

    static string Resource(string name)
    {
        using var s = typeof(HostMain).Assembly.GetManifestResourceStream(name);
        return new StreamReader(s).ReadToEnd();
    }
    static List<(string name, string text)> RuntimeSources() =>
        typeof(HostMain).Assembly.GetManifestResourceNames().Where(n => n.StartsWith("runtime/")).OrderBy(n => n, StringComparer.Ordinal)
            .Select(n => (n, Resource(n))).ToList();
    /// <summary>The Windows functions the runtime implements (same rule as recomp.py).</summary>
    static HashSet<string> Implemented(IEnumerable<(string name, string text)> runtime) =>
        runtime.SelectMany(r => Regex.Matches(r.text, @"public static void ([A-Z0-9]+_\w+)\(\)").Select(m => m.Groups[1].Value)).ToHashSet();

    public static string Sha1(byte[] d) => Convert.ToHexString(SHA1.HashData(d)).ToLowerInvariant();
    /// <summary>Identifies this engine build, so a game built by an older engine is rebuilt.</summary>
    static string EngineStamp() => Sha1(Encoding.UTF8.GetBytes(string.Join("\0", RuntimeSources().Select(r => r.text)) + Resource("seeds_game.txt")
        + typeof(HostMain).Assembly.ManifestModule.ModuleVersionId)).Substring(0, 16);

    static Recompiler Recompile(string wad, out byte[] data)
    {
        data = File.ReadAllBytes(wad);
        var (seeds, labels) = Recompiler.ReadSeeds(Resource("seeds_game.txt").Split('\n'));
        var r = new Recompiler(wad, data, seeds, labels);
        r.Run();
        return r;
    }

    static int Gen(string wad, string outDir)
    {
        var r = Recompile(wad, out _);
        var (files, image, ninsn, missing) = r.Generate(Implemented(RuntimeSources()));
        Directory.CreateDirectory(outDir);
        foreach (var (name, text) in files) File.WriteAllText(Path.Combine(outDir, name), text.Replace("\n", "\r\n"), Encoding.Latin1);
        File.WriteAllBytes(Path.Combine(outDir, ImageFile), image);
        Say($"functions: {r.funcs.Values.Count(f => f != null)}   instructions emitted: {ninsn}   missing imports: {missing.Count}");
        return 0;
    }

    static int Build(string gameDir)
    {
        try
        {
            var sw = Stopwatch.StartNew();
            string wad = Path.Combine(gameDir, "ODDBALLZ.WAD");
            if (!File.Exists(wad)) { Say("ERROR: ODDBALLZ.WAD is not in " + gameDir); return 2; }
            Say("Reading your copy of Oddballz...");
            var r = Recompile(wad, out var data);
            string sha = Sha1(data);
            if (sha != KnownWadSha1) Say("Note: this ODDBALLZ.WAD is a different version from the one this recompilation was made for; it may not work.");
            var runtime = RuntimeSources();
            var (files, image, ninsn, missing) = r.Generate(Implemented(runtime));
            Say($"Translated {r.funcs.Values.Count(f => f != null):N0} functions ({ninsn:N0} instructions) to C#.");
            if (r.unimpl.Count > 0) Say("  (" + string.Join(", ", r.unimpl.Select(kv => $"{kv.Value}x {kv.Key}")) + ")");

            Say("Compiling (this takes a minute or two)...");
            var opts = new CSharpParseOptions(LanguageVersion.Latest);
            var sources = runtime.Select(x => ("runtime/" + Path.GetFileName(x.name), x.text)).Concat(files.Select(f => ("game/" + f.name, f.text))).ToList();
            var trees = new Microsoft.CodeAnalysis.SyntaxTree[sources.Count];
            Parallel.For(0, sources.Count, i => trees[i] = CSharpSyntaxTree.ParseText(sources[i].Item2, opts, sources[i].Item1, Encoding.UTF8));
            var tpa = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator)
                .Where(p => p.Length > 0 && !Path.GetFileName(p).StartsWith("Microsoft.CodeAnalysis", StringComparison.OrdinalIgnoreCase)
                            && !Path.GetFileName(p).Equals("OddballzGame.dll", StringComparison.OrdinalIgnoreCase));
            var refs = tpa.Select(p => MetadataReference.CreateFromFile(p)).ToList();
            var quiet = new[] { "CS0162", "CS0164", "CS1717", "CS0219", "CS8981" }.ToDictionary(x => x, _ => ReportDiagnostic.Suppress);
            var copt = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release,
                allowUnsafe: true, platform: Platform.X64, nullableContextOptions: NullableContextOptions.Disable, concurrentBuild: true,
                specificDiagnosticOptions: quiet);
            var comp = CSharpCompilation.Create("OddballzCode", trees, refs, copt);
            string tmp = Path.Combine(Dir, CodeFile + ".new");
            Microsoft.CodeAnalysis.Emit.EmitResult res;
            using (var fs = File.Create(tmp)) res = comp.Emit(fs);
            if (!res.Success)
            {
                File.Delete(tmp);
                foreach (var d in res.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(20)) Say("ERROR: " + d);
                return 1;
            }
            File.WriteAllBytes(Path.Combine(Dir, ImageFile), image);
            File.Move(tmp, Path.Combine(Dir, CodeFile), true);
            File.WriteAllText(Path.Combine(Dir, StampFile), $"wad={sha}\nengine={EngineStamp()}\n");
            Say($"Done in {sw.Elapsed.TotalSeconds:0} seconds.");
            return 0;
        }
        catch (Exception e) { Say("ERROR: " + e); return 1; }
    }

    /// <summary>True when OddballzCode.dll was built by this engine from the WAD in the game folder.</summary>
    public static bool UpToDate(string gameDir)
    {
        try
        {
            var stamp = File.ReadAllLines(Path.Combine(Dir, StampFile)).Select(l => l.Split('=', 2)).Where(a => a.Length == 2).ToDictionary(a => a[0], a => a[1]);
            return File.Exists(Path.Combine(Dir, CodeFile)) && stamp.GetValueOrDefault("engine") == EngineStamp()
                && stamp.GetValueOrDefault("wad") == Sha1(File.ReadAllBytes(Path.Combine(gameDir, "ODDBALLZ.WAD")));
        }
        catch { return false; }
    }

    static int Play(string[] args)
    {
        string code = Path.Combine(Dir, CodeFile);
        if (!File.Exists(code))
        {
            MessageBoxW(IntPtr.Zero, "The game has not been set up yet. Start Oddballz.exe and choose your copy of Oddballz.", "Oddballz", 0x30);
            return 3;
        }
        var asm = AssemblyLoadContext.Default.LoadFromAssemblyPath(code);
        var main = asm.GetType("Recomp.Host").GetMethod("Main", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        try { return (int)main.Invoke(null, new object[] { args }); }
        catch (TargetInvocationException e) when (e.InnerException != null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            return 1;
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int MessageBoxW(IntPtr h, string text, string caption, uint type);
}
