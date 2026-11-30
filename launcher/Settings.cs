// The launcher's remembered choices (Data\launcher.ini, [Launcher] key=value lines) and the game options they become.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace OddLauncher;

public static class Settings
{
    static string File_ => Path.Combine(Path.GetDirectoryName(BreedStore.GameDir), "launcher.ini");

    static Dictionary<string, string> Read()
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(File_))
                foreach (var l in File.ReadAllLines(File_))
                {
                    int i = l.IndexOf('=');
                    if (i > 0 && !l.StartsWith("[")) d[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim();
                }
        }
        catch { }
        return d;
    }

    public static string Get(string key) => Read().GetValueOrDefault(key);
    public static void Set(string key, string value)
    {
        var d = Read(); d[key] = value;
        try { File.WriteAllLines(File_, new[] { "[Launcher]" }.Concat(d.Select(kv => kv.Key + "=" + kv.Value))); } catch { }
    }
    static bool Flag(string key, bool def) => Get(key) is string v ? v == "1" : def;
    static void SetFlag(string key, bool v) => Set(key, v ? "1" : "0");

    // audio
    public static bool Sound { get => Flag("Sound", true); set => SetFlag("Sound", value); }
    public static int Volume { get => int.TryParse(Get("Volume"), out int v) ? Math.Clamp(v, 0, 100) : 100; set => Set("Volume", Math.Clamp(value, 0, 100).ToString()); }
    public static bool BackgroundSound { get => Flag("BackgroundSound", true); set => SetFlag("BackgroundSound", value); }
    // graphics
    public static bool HideLogo { get => Flag("HideLogo", true); set => SetFlag("HideLogo", value); }
    public static bool StartFullscreen { get => Flag("StartFullscreen", false); set => SetFlag("StartFullscreen", value); }
    /// <summary>The tips bar at the bottom of the playpen / screen: the game's own ODDBALLZ.INI setting
    /// "Show Context Sensitive Help", read and written there so it agrees with the game's own options.</summary>
    public static bool ShowTips
    {
        get
        {
            try { foreach (var l in File.ReadAllLines(GameIni)) if (l.Trim().StartsWith("Show Context Sensitive Help=", StringComparison.OrdinalIgnoreCase)) return l.Split('=', 2)[1].Trim() != "0"; }
            catch { }
            return true;
        }
        set
        {
            if (value == ShowTips) return;
            var lines = File.Exists(GameIni) ? File.ReadAllLines(GameIni).ToList() : new List<string>();
            int i = lines.FindIndex(l => l.Trim().StartsWith("Show Context Sensitive Help=", StringComparison.OrdinalIgnoreCase));
            string row = "Show Context Sensitive Help=" + (value ? "1" : "0");
            if (i >= 0) lines[i] = row;
            else
            {
                int sec = lines.FindIndex(l => l.Trim().Equals("[ODDBALLZ]", StringComparison.OrdinalIgnoreCase));
                if (sec < 0) { lines.Add("[ODDBALLZ]"); sec = lines.Count - 1; }
                lines.Insert(sec + 1, row);
            }
            File.WriteAllLines(GameIni, lines);
        }
    }
    static string GameIni => Path.Combine(BreedStore.GameDir, "ODDBALLZ.INI");

    // desktop mode extras
    public static bool PlayWithIcons { get => Flag("PlayWithIcons", false); set => SetFlag("PlayWithIcons", value); }
    public static bool RideWindows { get => Flag("RideWindows", false); set => SetFlag("RideWindows", value); }
    public static bool Reactions { get => Flag("Reactions", false); set => SetFlag("Reactions", value); }

    /// <summary>Hands the options to the game engine (runtime\Options.cs reads them).</summary>
    public static void Apply(ProcessStartInfo psi)
    {
        if (!Sound) psi.Environment["RECOMP_NOSOUND"] = "1";
        psi.Environment["ODDBALLZ_VOLUME"] = Volume.ToString();
        psi.Environment["ODDBALLZ_BACKGROUND_SOUND"] = BackgroundSound ? "1" : "0";
        psi.Environment["ODDBALLZ_HIDE_LOGO"] = HideLogo ? "1" : "0";
        psi.Environment["ODDBALLZ_START_FULLSCREEN"] = StartFullscreen ? "1" : "0";
        psi.Environment["ODDBALLZ_PUSH_ICONS"] = PlayWithIcons ? "1" : "0";
        psi.Environment["ODDBALLZ_RIDE_WINDOWS"] = RideWindows ? "1" : "0";
        psi.Environment["ODDBALLZ_REACTIONS"] = Reactions ? "1" : "0";
    }
}
