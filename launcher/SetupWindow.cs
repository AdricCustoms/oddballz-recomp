// First-run setup for the "bring your own game" release: the player points at their own copy of Oddballz, the
// files are copied into Data\Game (the original is never changed) and the engine rebuilds the game from them.
// Also used after an engine update, when only the rebuild is needed.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OddLauncher;

public sealed class SetupWindow : Window
{
    const string KnownWadSha1 = "3d5a764dc5c0f01e437c9fa61ed35e90aa5a9c8a";   // Oddballz 1.0 (the version the recompilation was made from)
    static readonly Brush Fg = Brushes.White, Dim = new SolidColorBrush(Color.FromRgb(0xC9, 0xB8, 0xF0)), Warn = new SolidColorBrush(Color.FromRgb(0xFF, 0xD0, 0x80)),
        Bad = new SolidColorBrush(Color.FromRgb(0xFF, 0xB0, 0xB0));
    readonly bool needFiles;
    readonly TextBlock found = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    readonly TextBox log = new()
    {
        IsReadOnly = true, Height = 150, FontFamily = new FontFamily("Consolas"), FontSize = 12, TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x11, 0x33)),
        Foreground = Dim, BorderThickness = new Thickness(0), Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed,
    };
    readonly ProgressBar bar = new() { Height = 6, IsIndeterminate = true, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    readonly Button choose, go, cancel;
    string source;                  // the folder holding the player's ODDBALLZ.WAD
    bool busy, done;

    /// <summary>Set by the launcher's self-test: start from this folder without asking, snapshot to SnapFile.</summary>
    public string AutoSource, SnapFile;

    public SetupWindow(bool needFiles)
    {
        this.needFiles = needFiles;
        Title = "Set up Oddballz"; Width = 560; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x1B, 0x4D)); FontFamily = new FontFamily("Segoe UI"); FontSize = 13;
        var sp = new StackPanel { Margin = new Thickness(20) };
        TextBlock T(string s, Brush b, double size = 13, double after = 8) => new() { Text = s, Foreground = b, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, after) };
        if (needFiles)
        {
            sp.Children.Add(T("Welcome to Oddballz, recompiled", Fg, 20, 10));
            sp.Children.Add(T("This is a modern rebuild of PF.Magic's Oddballz (1996) that runs natively on Windows 10 and 11. " +
                "It does not include the game itself: it is made from your own copy.", Dim));
            sp.Children.Add(T("Choose the folder where Oddballz is installed (the one with ODDBALLZ.WAD in it). Its files are copied " +
                "here and never changed, and the game is rebuilt from them, which takes about a minute.", Dim));
        }
        else
        {
            sp.Children.Add(T("Updating the game", Fg, 20, 10));
            sp.Children.Add(T("The game engine has been updated, so Oddballz is rebuilt from your copy (about a minute). " +
                "Your Oddballz, their saves and your custom breeds are not touched.", Dim));
        }
        sp.Children.Add(found);
        sp.Children.Add(bar);
        sp.Children.Add(log);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        Button B(string s) => new() { Content = s, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0) };
        choose = B("Choose your Oddballz folder..."); go = B(needFiles ? "Set up Oddballz" : "Rebuild"); cancel = B("Cancel");
        go.IsDefault = true; go.IsEnabled = !needFiles; cancel.IsCancel = true;
        choose.Click += (_, _) => Choose();
        go.Click += async (_, _) => { if (done) DialogResult = true; else await Run(); };
        if (needFiles) buttons.Children.Add(choose);
        buttons.Children.Add(go); buttons.Children.Add(cancel);
        sp.Children.Add(buttons);
        Content = sp;
        Closing += (_, e) => { if (busy) e.Cancel = true; };
        Loaded += async (_, _) =>
        {
            if (AutoSource != null) { if (Use(AutoSource)) await Run(); }
            else if (!needFiles) await Run();
        };
    }

    void Choose()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Choose the folder where Oddballz is installed" };
        if (dlg.ShowDialog(this) == true) Use(dlg.FolderName);
    }

    /// <summary>Finds ODDBALLZ.WAD in the folder (or a few levels below it) and says what was found.</summary>
    bool Use(string folder)
    {
        source = null; go.IsEnabled = false;
        string wad = FindWad(folder, 3);
        if (wad == null)
        {
            found.Foreground = Bad;
            found.Text = $"There is no ODDBALLZ.WAD in {folder}. Choose the folder Oddballz was installed into (often C:\\ODDBALLZ or C:\\Program Files\\Oddballz).";
            return false;
        }
        string dir = Path.GetDirectoryName(wad);
        string sha = Convert.ToHexString(SHA1.HashData(File.ReadAllBytes(wad))).ToLowerInvariant();
        bool complete = Directory.Exists(Path.Combine(dir, "EGGZ")) && File.Exists(Path.Combine(dir, "ODDZREZ.DLL"));
        if (!complete)
        {
            found.Foreground = Bad;
            found.Text = $"Found ODDBALLZ.WAD in {dir}, but the folder is missing parts of the game (the EGGZ folder or ODDZREZ.DLL). Choose a complete installed copy.";
            return false;
        }
        source = dir; go.IsEnabled = true;
        found.Foreground = sha == KnownWadSha1 ? Fg : Warn;
        found.Text = sha == KnownWadSha1 ? $"Found Oddballz in {dir}." :
            $"Found Oddballz in {dir}, but it is a different version from the one this rebuild was made for. You can try it, but it may not work.";
        return true;
    }

    static string FindWad(string folder, int depth)
    {
        try
        {
            var f = Directory.EnumerateFiles(folder, "ODDBALLZ.WAD").FirstOrDefault();
            if (f != null || depth == 0) return f;
            foreach (var d in Directory.EnumerateDirectories(folder))
                if (FindWad(d, depth - 1) is string w) return w;
        }
        catch { }
        return null;
    }

    async Task Run()
    {
        busy = true; go.IsEnabled = choose.IsEnabled = cancel.IsEnabled = false;
        bar.Visibility = log.Visibility = Visibility.Visible;
        bool ok = false;
        try
        {
            if (needFiles)
            {
                string from = source, to = BreedStore.GameDir;
                Say("Copying your Oddballz files...");
                int n = await Task.Run(() => CopyGame(from, to));
                Say($"Copied {n} files.");
            }
            ok = await Task.Run(() => Build(Say));
        }
        catch (Exception e) { Say("Setup stopped: " + e.Message); }
        busy = false; bar.Visibility = Visibility.Collapsed; cancel.IsEnabled = true;
        if (ok)
        {
            Say("Ready. Have fun!");
            found.Text = ""; go.Content = "Continue"; go.IsEnabled = true; done = true;
            if (AutoSource != null) { Snap(); DialogResult = true; }
        }
        else
        {
            go.IsEnabled = needFiles ? source != null : true; choose.IsEnabled = true;
            if (AutoSource != null) { Snap(); DialogResult = false; }
        }
    }

    void Say(string s) => Dispatcher.Invoke(() => { log.AppendText((log.Text.Length > 0 ? "\n" : "") + s); log.ScrollToEnd(); });

    /// <summary>Copies the player's game into Data\Game through a temporary folder, so a stopped copy leaves nothing half done.</summary>
    static int CopyGame(string from, string to)
    {
        if (string.Equals(Path.GetFullPath(from).TrimEnd('\\'), Path.GetFullPath(to).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return 0;
        string tmp = to + ".partial";
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        int n = 0;
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string dest = Path.Combine(tmp, Path.GetRelativePath(from, f));
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            File.Copy(f, dest, true);
            var a = File.GetAttributes(dest); if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(dest, a & ~FileAttributes.ReadOnly);   // files copied from a CD are read-only
            n++;
        }
        if (Directory.Exists(to)) Directory.Delete(to, true);
        Directory.Move(tmp, to);
        return n;
    }

    /// <summary>Runs "OddballzGame.exe build", passing its progress lines on.</summary>
    public static bool Build(Action<string> say)
    {
        var psi = new ProcessStartInfo(BreedStore.GameExe, $"build \"{BreedStore.GameDir}\"")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = BreedStore.EngineDir };
        using var p = Process.Start(psi);
        p.OutputDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) say(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) say(e.Data); };
        p.BeginOutputReadLine(); p.BeginErrorReadLine();
        p.WaitForExit();
        return p.ExitCode == 0;
    }

    /// <summary>True when the engine's build of the game is present and matches the engine and the game files.</summary>
    public static bool UpToDate()
    {
        try
        {
            var psi = new ProcessStartInfo(BreedStore.GameExe, $"check \"{BreedStore.GameDir}\"") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = BreedStore.EngineDir };
            using var p = Process.Start(psi);
            return p.WaitForExit(60000) && p.ExitCode == 0;
        }
        catch { return false; }
    }

    void Snap()
    {
        if (SnapFile == null) return;
        try
        {
            UpdateLayout();
            var bmp = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bmp.Render((Visual)Content);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = File.Create(SnapFile); enc.Save(fs);
        }
        catch { }
    }
}
