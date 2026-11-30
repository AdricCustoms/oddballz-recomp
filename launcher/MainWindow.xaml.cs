using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace OddLauncher;

public partial class MainWindow : Window
{
    Process game;

    public MainWindow()
    {
        InitializeComponent();
        if (!BreedStore.Locate())
        {
            MessageBox.Show("Could not find the game files: the Data folder that came with Oddballz.exe should be next to it.", "Oddballz Launcher", MessageBoxButton.OK, MessageBoxImage.Error);
            Close(); return;
        }
        if (BreedStore.BuildsOwnGame && (!BreedStore.HasGameFiles || !SetupWindow.UpToDate()))
        {
            var setup = new SetupWindow(!BreedStore.HasGameFiles);
            string st = Environment.GetEnvironmentVariable("ODDLAUNCHER_SETUPTEST");      // "source folder;snapshot.png"
            if (st != null) { var p = st.Split(';'); setup.AutoSource = p[0]; setup.SnapFile = p.Length > 1 ? p[1] : null; }
            if (setup.ShowDialog() != true) { Close(); return; }
        }
        if (!File.Exists(BreedStore.GameExe)) { PlayButton.IsEnabled = false; SubTitle.Text = "The game engine is missing (Data\\Engine\\OddballzGame.exe)."; }
        FillMonitors();
        Refresh();
        string snap = Environment.GetEnvironmentVariable("ODDLAUNCHER_SNAP");                 // render this window to a PNG and close
        if (snap != null)
            ContentRendered += (_, _) =>
            {
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                rtb.Render((System.Windows.Media.Visual)Content);
                using (var fs = File.Create(snap)) { var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb)); enc.Save(fs); }
                File.WriteAllText(snap + ".txt", string.Join("\r\n", Monitors.List().Select(m => m.Device + " " + m.Label)) + "\r\nchosen: " + (MonitorBox.SelectedItem as Monitor)?.Device);
                if (Environment.GetEnvironmentVariable("ODDLAUNCHER_SNAPOPTIONS") != null) new OptionsDialog { Owner = this }.ShowDialog();
                Close();
            };
        if (Environment.GetEnvironmentVariable("ODDLAUNCHER_SELFTEST") == "1")
        {
            string render = Environment.GetEnvironmentVariable("ODDLAUNCHER_RENDER");     // "BREED;out prefix"
            if (render != null)
            {
                try
                {
                    var parts = render.Split(';'); var sk = Skeleton.Load(BreedStore.GameDir);
                    var m = BreedModel.Load(Path.Combine(BreedStore.Eggz, parts[0], parts[0] + ".ODD"), sk);
                    BallRenderer.SavePng(m, parts[1] + "_front.png", 0, 0);
                    BallRenderer.SavePng(m, parts[1] + "_side.png", Math.PI / 2, 0);
                    BallRenderer.SavePng(m, parts[1] + "_34.png", 0.6, 0.15);
                    var nl = Environment.NewLine;
                    File.WriteAllText(parts[1] + ".txt", $"{m.BreedName} code {m.Code}: {m.Balls.Count} balls, {m.Lines.Count} lines, pet scale {m.PetScale:0.00}, ball scale {m.BallScale:0.00}" + nl
                        + string.Join(nl, m.Balls.Where(x => !x.Omitted).OrderByDescending(x => x.Size).Take(30).Select(x => $"{x.Index} {x.Name} col {x.Color} tex {x.Texture} size {x.Size:0} at {x.X:0},{x.Y:0},{x.Z:0}")));
                    // every ball, omitted ones too, in breed (LNZ offset) units: positions / pet scale
                    File.WriteAllLines(parts[1] + "_all.txt", m.Balls.Select(x => $"{x.Index}\t{x.Name}\t{(x.Omitted ? "omitted" : x.Hidden ? "hidden" : "")}\t{x.X / m.PetScale:0}\t{x.Y / m.PetScale:0}\t{x.Z / m.PetScale:0}\tbase {(x.Added ? x.Base : -1)}"));
                }
                catch (Exception ex) { File.WriteAllText(render.Split(';')[1] + ".txt", ex.ToString()); }
            }
            string edit = Environment.GetEnvironmentVariable("ODDLAUNCHER_EDITTEST");      // "BREED;NEWFILE;out prefix"
            if (edit != null)
            {
                var parts = edit.Split(';');
                try
                {
                    var sk = Skeleton.Load(BreedStore.GameDir);
                    string src = Path.Combine(BreedStore.Eggz, parts[0], parts[0] + ".ODD");
                    var m = BreedModel.Load(src, sk);
                    var log = new System.Collections.Generic.List<string>();
                    int belly = 2; var before = m.Lnz.Rows("Ballz Info")[belly];
                    log.Add($"belly before: colour {before[0]} size diff {before[5]}");
                    log.Add("set colour: " + m.Lnz.SetValue("Ballz Info", belly, 0, 105) + ", set size: " + m.Lnz.SetValue("Ballz Info", belly, 5, before[5] + 40));
                    m.Pose();
                    BallRenderer.SavePng(m, parts[2] + "_edited.png", 0.6, 0.15);
                    string dest = Path.Combine(BreedStore.Eggz, parts[1]); Directory.CreateDirectory(dest);
                    string odd = Path.Combine(dest, parts[1] + ".ODD"); File.Copy(src, odd, true);
                    string big = m.Lnz.Text + "\r\n; padding to force the resource to grow\r\n" + new string(';', 40000);
                    NeWriter.Replace(odd, "LNZ", m.Code, System.Text.Encoding.Latin1.GetBytes(big));
                    var back = BreedModel.Load(odd, sk); var after = back.Lnz.Rows("Ballz Info")[belly];
                    log.Add($"reloaded from saved file: colour {after[0]} size diff {after[5]}, text length {back.Lnz.Text.Length}, tag still reads '{NeFile.BreedName(odd)}'");
                    log.Add($"file size {new FileInfo(src).Length} -> {new FileInfo(odd).Length}");
                    File.WriteAllLines(parts[2] + "_edit.txt", log);
                }
                catch (Exception ex) { File.WriteAllText(parts[2] + "_edit.txt", ex.ToString()); }
            }
            string open = Environment.GetEnvironmentVariable("ODDLAUNCHER_EDITOROPEN");    // breed file name: open and close the editor window
            if (open != null)
            {
                string outp = Path.Combine(BreedStore.Root, "launcher_editoropen.txt");
                try
                {
                    var b = BreedStore.List().First(x => x.FileName == open);
                    var w = new EditorWindow(b); w.Show(); w.UpdateLayout(); w.Close();
                    File.WriteAllText(outp, "editor window opened and closed for " + b.Title);
                }
                catch (Exception ex) { File.WriteAllText(outp, ex.ToString()); }
            }
            string rn = Environment.GetEnvironmentVariable("ODDLAUNCHER_RENAMETEXT");          // "file.odd;Old;New"
            if (rn != null)
            {
                var p = rn.Split(';'); var log = new System.Collections.Generic.List<string>();
                try
                {
                    string code = BreedFiles.CodeOf(p[0]);
                    foreach (var type in new[] { "INF", "DEF", "STB" })
                    {
                        var d = File.ReadAllBytes(p[0]); string t = BreedText.Read(d, NeFile.Resources(d), type, code);
                        if (t == null) { log.Add(type + ": missing"); continue; }
                        string n = t.Replace(p[1].ToUpperInvariant(), p[2].ToUpperInvariant()).Replace(p[1], p[2]);
                        NeWriter.Replace(p[0], type, code, BreedText.Bytes(n));
                        log.Add(type + ":\r\n" + n);
                    }
                }
                catch (Exception ex) { log.Add(ex.ToString()); }
                File.WriteAllLines(p[0] + ".rename.txt", log);
            }
            string rg = Environment.GetEnvironmentVariable("ODDLAUNCHER_RENDERGROUPS");        // "BREED;g1,g2,...;out prefix"
            if (rg != null)
            {
                var parts = rg.Split(';');
                try
                {
                    var m = BreedModel.Load(Path.Combine(BreedStore.Eggz, parts[0], parts[0] + ".ODD"), Skeleton.Load(BreedStore.GameDir));
                    foreach (var g in parts[1].Split(','))
                    {
                        m.ShowGroup = int.Parse(g); m.Pose();
                        BallRenderer.SavePng(m, $"{parts[2]}_g{g}_front.png", 0, 0);
                        BallRenderer.SavePng(m, $"{parts[2]}_g{g}_side.png", Math.PI / 2, 0);
                    }
                }
                catch (Exception ex) { File.WriteAllText(parts[2] + "_error.txt", ex.ToString()); }
            }
            string tt = Environment.GetEnvironmentVariable("ODDLAUNCHER_TRICKTEST");          // "target .odd;donor .odd;log file"
            if (tt != null)
            {
                var p = tt.Split(';'); var log = new System.Collections.Generic.List<string>();
                try
                {
                    var d = File.ReadAllBytes(p[0]); var res = NeFile.Resources(d); string code = res.Keys.First(k => k.type == "TAG").name;
                    var (o, l) = res[("LNZ", code)];
                    var plan = Tricks.Make(p[0], System.Text.Encoding.Latin1.GetString(d, o, l).TrimEnd('\0'), p[1], "donor");
                    log.Add("plan: " + string.Join(", ", plan.Report));
                    BreedFiles.Write(p[0], code, plan.Lnz, null);
                    Tricks.Write(plan, p[0], code);
                    log.Add("written");
                }
                catch (Exception ex) { log.Add(ex.ToString()); }
                File.WriteAllLines(p[2], log);
            }
            string tu = Environment.GetEnvironmentVariable("ODDLAUNCHER_TRICKUI");            // "test breed file;donor breed file;pet folder or -;out folder"
            if (tu != null)
            {
                var p = tu.Split(';'); var log = new System.Collections.Generic.List<string>();
                try
                {
                    string dir = Path.Combine(BreedStore.Eggz, p[0]);
                    if (!Directory.Exists(dir))
                    {
                        var hk = BreedStore.List().First(x => x.FileName == "HONKER");
                        BreedFiles.Duplicate(hk.Folder, p[0], "Trick test", BreedFiles.CodeOf(Directory.GetFiles(hk.Folder, "*.odd").First()), null);
                    }
                    if (p[2] != "-") foreach (var f in Directory.GetFiles(p[2])) File.Copy(f, Path.Combine(dir, Path.GetFileName(f)), true);
                    var b = BreedStore.List().First(x => x.FileName == p[0]);
                    var w = new EditorWindow(b) { Width = 1240, Height = 860 }; w.Show();
                    log.Add("use: " + w.TestTricks(p[1], Path.Combine(p[3], "tricks-tab.png")));
                    w.TestShowProp(32, Path.Combine(p[3], "tricks-prop32.png"));
                    w.AutoAnswerPetUpdate = MessageBoxResult.No;
                    log.Add("save: " + w.Save() + " / " + w.Status);
                    w.Close();
                }
                catch (Exception ex) { log.Add(ex.ToString()); }
                File.WriteAllLines(Path.Combine(p[3], "tricks-ui.txt"), log);
            }
            string ap = Environment.GetEnvironmentVariable("ODDLAUNCHER_APPLY");              // manifest: op<TAB>file<TAB>type<TAB>name<TAB>datafile
            if (ap != null)
            {
                var log = new System.Collections.Generic.List<string>();
                try
                {
                    foreach (var line in File.ReadAllLines(ap))
                    {
                        var f = line.Split('\t'); if (f.Length < 5) continue;
                        var data = File.ReadAllBytes(f[4]);
                        if (f[0] == "add") NeWriter.Add(f[1], f[2], f[3], data); else NeWriter.Replace(f[1], f[2], f[3], data);
                        var check = NeFile.Resources(File.ReadAllBytes(f[1]));
                        log.Add($"{f[0]} {Path.GetFileName(f[1])} {f[2]}/{f[3]} {data.Length} bytes -> {(check.ContainsKey((f[2].ToUpperInvariant(), f[3].ToUpperInvariant())) ? "ok" : "MISSING")}");
                    }
                }
                catch (Exception ex) { log.Add(ex.ToString()); }
                File.WriteAllLines(ap + ".log", log);
            }
            string et = Environment.GetEnvironmentVariable("ODDLAUNCHER_EGGTEST");             // "picture;output folder"
            if (et != null)
            {
                var p = et.Split(';'); var log = new System.Collections.Generic.List<string>();
                string dir = Path.Combine(BreedStore.Eggz, "ZZEGG");
                void Png(System.Windows.Media.Imaging.BitmapSource bs, string name)
                {
                    if (bs == null) return;
                    using var fs = File.Create(Path.Combine(p[1], name)); var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bs)); enc.Save(fs);
                }
                try
                {
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    var hk = BreedStore.List().First(x => x.FileName == "HONKER");
                    BreedFiles.Duplicate(hk.Folder, "ZZEGG", "Egg test", BreedFiles.CodeOf(Directory.GetFiles(hk.Folder, "*.odd").First()), null);
                    var b = BreedStore.List().First(x => x.FileName == "ZZEGG");
                    var w = new EditorWindow(b) { Width = 1240, Height = 860 }; w.Show();
                    w.SelectBall(2, true);
                    log.Add("dropdown entries: " + w.TextureEntries + ", picking COW2: " + w.TestPickGameTexture("COW2"));
                    Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
                    var tl = w.Model.Lnz.TextureList();
                    log.Add($"belly texture now {w.Model.Balls[2].Texture} = {(w.Model.Balls[2].Texture >= 0 ? tl[w.Model.Balls[2].Texture].path : "none")}; dropdown entries {w.TextureEntries}");
                    w.TestEggPicture(p[0]);
                    w.UpdateLayout(); Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background); w.Snapshot(Path.Combine(p[1], "egg-tab.png"));
                    log.Add("save: " + w.Save() + " / " + w.Status);
                    w.Close();
                    string odd = Path.Combine(dir, "ZZEGG.ODD");
                    var egg = Egg.Read(odd); var pal = Skeleton.Load(BreedStore.GameDir).Palette;
                    log.Add($"saved egg: {egg.Frames().Count} frames");
                    foreach (int k in new[] { 0, 1, 2, 4, 6, 20, 25 }) Png(egg.Picture(k, pal, 4), $"egg-frame{k}.png");
                    var m2 = BreedModel.Load(odd, Skeleton.Load(BreedStore.GameDir));
                    log.Add($"breed reloads: {m2.BreedName}, belly texture {m2.Balls[2].Texture} = {m2.Lnz.TextureList()[m2.Balls[2].Texture].path}");
                }
                catch (Exception ex) { log.Add(ex.ToString()); }
                finally { try { if (Directory.Exists(dir) && Environment.GetEnvironmentVariable("ODDLAUNCHER_INFOKEEP") == null) Directory.Delete(dir, true); } catch { } }
                File.WriteAllLines(Path.Combine(p[1], "egg-test.txt"), log);
            }
            string it = Environment.GetEnvironmentVariable("ODDLAUNCHER_INFOTEST");            // output folder
            if (it != null)
            {
                var log = new System.Collections.Generic.List<string>();
                string dir = Path.Combine(BreedStore.Eggz, "ZZINFO");
                try
                {
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    var hk = BreedStore.List().First(x => x.FileName == "HONKER");
                    BreedFiles.Duplicate(hk.Folder, "ZZINFO", "Info test", BreedFiles.CodeOf(Directory.GetFiles(hk.Folder, "*.odd").First()), null);
                    var b = BreedStore.List().First(x => x.FileName == "ZZINFO");
                    var w = new EditorWindow(b) { Width = 1240, Height = 860 }; w.Show();
                    w.TestInfo("A test breed description.\r\nSecond line.", "Favorite Thing:", "Hint one\r\nHint two", "ZOTT");
                    w.UpdateLayout(); w.Snapshot(Path.Combine(it, "info-tab.png"));
                    log.Add("save: " + w.Save() + " / " + w.Status);
                    w.Close();
                    string odd = Path.Combine(dir, "ZZINFO.ODD"); var d = File.ReadAllBytes(odd); var res = NeFile.Resources(d);
                    log.Add("INF: " + BreedText.Read(d, res, "INF", "HK"));
                    log.Add("DEF: " + BreedText.Read(d, res, "DEF", "HK"));
                    log.Add("STB: " + BreedText.Read(d, res, "STB", "HK").Replace("\r\n", " | "));
                    var zott = BreedStore.List().First(x => x.FileName == "ZOTT");
                    string zo = Directory.GetFiles(zott.Folder, "*.odd").First(); var zd = File.ReadAllBytes(zo); var zr = NeFile.Resources(zd);
                    log.Add("egg now matches Zott's: " + (BreedText.EggKey(odd) == BreedText.EggKey(zo))
                        + $" (FLM {res[("FLM", "HK")].len} vs {string.Join(",", zr.Where(k => k.Key.type == "FLM").Select(k => k.Key.name + " " + k.Value.len))})");
                    var ep = BreedText.EggPicture(odd, Skeleton.Load(BreedStore.GameDir).Palette);
                    if (ep != null) using (var fs = File.Create(Path.Combine(it, "info-egg.png"))) { var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(ep)); enc.Save(fs); }
                    var m2 = BreedModel.Load(odd, Skeleton.Load(BreedStore.GameDir));
                    log.Add($"breed still loads: {m2.BreedName}, {m2.Balls.Count} balls");
                }
                catch (Exception ex) { log.Add(ex.ToString()); }
                finally { try { if (Directory.Exists(dir) && Environment.GetEnvironmentVariable("ODDLAUNCHER_INFOKEEP") == null) Directory.Delete(dir, true); } catch { } }
                File.WriteAllLines(Path.Combine(it, "info-test.txt"), log);
            }
            string sy = Environment.GetEnvironmentVariable("ODDLAUNCHER_SYNCYOUNG");           // breed file name
            if (sy != null)
            {
                string outp = Path.Combine(BreedStore.Root, "launcher_syncyoung.txt");
                try
                {
                    var b = BreedStore.List().First(x => x.FileName == sy);
                    string odd = Directory.GetFiles(b.Folder, "*.odd").First();
                    var m = BreedModel.Load(odd, Skeleton.Load(BreedStore.GameDir));
                    File.WriteAllText(outp, "synced: " + BreedFiles.SyncYoung(odd, m.Lnz.Text));
                }
                catch (Exception ex) { File.WriteAllText(outp, ex.ToString()); }
            }
            string up = Environment.GetEnvironmentVariable("ODDLAUNCHER_UPDATEPET");           // breed file name
            if (up != null)
            {
                string outp = Path.Combine(BreedStore.Root, "launcher_updatepet.txt");
                try
                {
                    var b = BreedStore.List().First(x => x.FileName == up);
                    var m = BreedModel.Load(Directory.GetFiles(b.Folder, "*.odd").First(), Skeleton.Load(BreedStore.GameDir));
                    File.WriteAllText(outp, "updated: " + BreedFiles.UpdatePetLook(b.Folder, m));
                }
                catch (Exception ex) { File.WriteAllText(outp, ex.ToString()); }
            }
            string rt = Environment.GetEnvironmentVariable("ODDLAUNCHER_RESETTEST");          // breed file name (deleted, not recycled)
            if (rt != null)
            {
                string outp = Path.Combine(BreedStore.Root, "launcher_resettest.txt");
                try
                {
                    var b = BreedStore.List().First(x => x.FileName == rt);
                    string before = $"{b.Status}: {string.Join(" ", Directory.GetFiles(b.Folder).Select(Path.GetFileName))}";
                    int n = BreedStore.ResetPet(b, toRecycleBin: false);
                    var a = BreedStore.List().First(x => x.FileName == rt);
                    File.WriteAllText(outp, $"before {before}\nremoved {n}\nafter {a.Status}: {string.Join(" ", Directory.GetFiles(a.Folder).Select(Path.GetFileName))}\nini: {File.ReadAllText(Path.Combine(a.Folder, rt + ".INI")).Replace("\r\n", " | ")}");
                }
                catch (Exception ex) { File.WriteAllText(outp, ex.ToString()); }
            }
            string fix = Environment.GetEnvironmentVariable("ODDLAUNCHER_FIXBANDS");           // breed file name
            if (fix != null)
            {
                // removes bands that end at a removed (omitted) ball, keeping the breed's hatched pet
                string outp = Path.Combine(BreedStore.Root, "launcher_fixbands.txt");
                try
                {
                    var b = BreedStore.List().First(x => x.FileName == fix);
                    string odd = Directory.GetFiles(b.Folder, "*.odd").First();
                    var m = BreedModel.Load(odd, Skeleton.Load(BreedStore.GameDir));
                    var rows = m.Lnz.Rows("Linez");
                    var drop = Enumerable.Range(0, rows.Count).Where(i => rows[i].Length >= 2 && ((int)rows[i][0] < m.Balls.Count && m.Balls[(int)rows[i][0]].Omitted || (int)rows[i][1] < m.Balls.Count && m.Balls[(int)rows[i][1]].Omitted)).ToList();
                    var desc = drop.Select(i => $"{rows[i][0]}-{rows[i][1]}").ToList();
                    m.Lnz.DeleteRows("Linez", drop);
                    BreedFiles.Write(odd, m.Code, m.Lnz.Text, null);
                    File.WriteAllText(outp, $"removed {drop.Count} band(s): {string.Join(" ", desc)}");
                }
                catch (Exception ex) { File.WriteAllText(outp, ex.ToString()); }
            }
            string ft = Environment.GetEnvironmentVariable("ODDLAUNCHER_FIELDTEST");          // output file
            if (ft != null)
            {
                var log = new System.Collections.Generic.List<string>();
                string dir = Path.Combine(BreedStore.Eggz, "ZZFIELD");
                try
                {
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    var hk = BreedStore.List().First(x => x.FileName == "HONKER");
                    BreedFiles.Duplicate(hk.Folder, "ZZFIELD", "Field test", BreedFiles.CodeOf(Directory.GetFiles(hk.Folder, "*.odd").First()), null);
                    var w = new EditorWindow(BreedStore.List().First(x => x.FileName == "ZZFIELD")); w.Show();
                    void Pump(int ms)
                    {
                        var frame = new System.Windows.Threading.DispatcherFrame();
                        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
                        t.Tick += (_, _) => { t.Stop(); frame.Continue = false; }; t.Start();
                        System.Windows.Threading.Dispatcher.PushFrame(frame);
                    }
                    w.SelectBall(2, true); Pump(100);
                    double s0 = w.Model.Balls[2].Size; int o0 = w.Model.Balls[2].Outline;
                    w.Type("size", "120"); Pump(700);
                    w.Type("outline", "3"); Pump(700);
                    log.Add($"belly size {s0:0.0} -> {w.Model.Balls[2].Size:0.0}, outline {o0} -> {w.Model.Balls[2].Outline}; row now: {string.Join(",", w.Model.Lnz.Rows("Ballz Info")[2])}");
                    w.SelectBall(24, true); int nb = w.AddBallToSelected(); Pump(100);
                    w.Type("size", "55"); Pump(700); w.Type("outline", "2"); Pump(700); w.Type("x", "40"); Pump(700);
                    var ab = w.Model.Balls[nb];
                    log.Add($"added ball size {ab.Size:0.0}, outline {ab.Outline}; row now: {string.Join(",", w.Model.Lnz.Rows("Add Ball")[ab.Row])}");
                    log.Add("status: " + w.Status);
                    var bands = w.Model.Lines.Count(l => l.A == 37 || l.B == 37);
                    w.SelectBall(37, true); w.RemoveOrRestore();
                    log.Add($"nose had {bands} band(s); after removing: {w.Model.Lines.Count(l => l.A == 37 || l.B == 37)}; status: {w.Status}");
                    typeof(EditorWindow).GetProperty("Dirty").DeclaringType.GetProperty("Dirty");
                    w.Save(); w.Close();
                }
                catch (Exception ex) { log.Add(ex.ToString()); }
                finally { try { if (Directory.Exists(dir) && Environment.GetEnvironmentVariable("ODDLAUNCHER_INFOKEEP") == null) Directory.Delete(dir, true); } catch { } }
                File.WriteAllLines(ft, log);
            }
            string sample = Environment.GetEnvironmentVariable("ODDLAUNCHER_SAMPLE");          // output folder for the guide's pictures
            if (sample != null)
            {
                string log = Path.Combine(sample, "sample_log.txt");
                try { File.WriteAllLines(log, SampleBreed.Build(sample)); }
                catch (Exception ex) { File.WriteAllText(log, ex.ToString()); }
            }
            // "file.odd;LNZNAME;text file[;LNZNAME;text file...]": replaces breed text resources as written (research)
            string lnzw = Environment.GetEnvironmentVariable("ODDLAUNCHER_LNZWRITE");
            if (lnzw != null)
            {
                var p = lnzw.Split(';');
                for (int i = 1; i + 1 < p.Length; i += 2)
                    NeWriter.Replace(p[0], "LNZ", p[i], System.Text.Encoding.Latin1.GetBytes(File.ReadAllText(p[i + 1], System.Text.Encoding.Latin1).Replace("\r\n", "\n").Replace("\n", "\r\n")));
            }
            // "file.odd;tex.bmp[;tex2.bmp]": packs textures from art\textures into a breed file
            string emb = Environment.GetEnvironmentVariable("ODDLAUNCHER_EMBEDTEX");
            if (emb != null)
            {
                var p = emb.Split(';');
                var lines = p.Skip(1).Select(t => t + " " + BreedTextures.Embed(p[0], t)).ToList();
                lines.Add("listed: " + string.Join(", ", BreedTextures.Listed(p[0])));
                File.WriteAllLines(Path.Combine(BreedStore.Root, "launcher_embed.txt"), lines);
            }
            string add = Environment.GetEnvironmentVariable("ODDLAUNCHER_INSTALL");
            if (add != null) File.WriteAllLines(Path.Combine(BreedStore.Root, "launcher_install.txt"), BreedStore.Install(add.Split(';')));
            File.WriteAllLines(Path.Combine(BreedStore.Root, "launcher_selftest.txt"), BreedStore.List().Select(b => $"{b.Title} | {b.Detail} | {b.Status}"));
            Close();
        }
    }

    void Refresh()
    {
        var list = BreedStore.List();
        BreedList.ItemsSource = list;
        int on = list.Count(b => b.Enabled);
        CountText.Text = $"{on} enabled" + (list.Count > on ? $", {list.Count - on} disabled" : "");
        OnSelection(null, null);
    }

    bool GameRunning => game != null && !game.HasExited;

    bool fillingMonitors;
    void FillMonitors()
    {
        fillingMonitors = true;
        var list = Monitors.List(); string saved = Monitors.Saved;
        MonitorBox.ItemsSource = list;
        MonitorBox.SelectedItem = list.FirstOrDefault(m => m.Device.Equals(saved ?? "", StringComparison.OrdinalIgnoreCase)) ?? list.FirstOrDefault(m => m.Primary) ?? list.FirstOrDefault();
        MonitorBox.IsEnabled = list.Count > 1;
        fillingMonitors = false;
    }
    void OnMonitorDropDown(object sender, EventArgs e) => FillMonitors();         // screens may have been plugged in or out
    void OnMonitorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (fillingMonitors || MonitorBox.SelectedItem is not Monitor m) return;
        Monitors.Saved = m.Device;
        if (GameRunning) StatusText.Text = "The game will use that screen the next time it starts.";
    }

    void OnOptions(object sender, RoutedEventArgs e)
    {
        var d = new OptionsDialog(GameRunning) { Owner = this };
        if (d.ShowDialog() == true && GameRunning) StatusText.Text = "The new options take effect the next time Oddballz starts.";
    }

    void OnPlay(object sender, RoutedEventArgs e)
    {
        if (GameRunning) { StatusText.Text = "Oddballz is already running."; return; }
        var psi = new ProcessStartInfo(BreedStore.GameExe) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = BreedStore.GameDir };
        psi.Environment["ODDBALLZ_DIR"] = BreedStore.GameDir;
        try { BreedTextures.UnpackAll(); } catch { }      // a breed's own textures the game would otherwise not find
        psi.Environment["RECOMP_CRASHLOG"] = Path.Combine(BreedStore.Root, "crash.log");
        if (MonitorBox.SelectedItem is Monitor mon && Monitors.List().Any(x => x.Device == mon.Device)) psi.Environment["ODDBALLZ_MONITOR"] = mon.Device;
        Settings.Apply(psi);
        try
        {
            game = Process.Start(psi);
            game.EnableRaisingEvents = true;
            game.Exited += (_, _) => Dispatcher.BeginInvoke(() => { StatusText.Text = "Oddballz closed."; Refresh(); });
            StatusText.Text = "Oddballz is starting. The eggs take about 20 seconds to appear in the carton.";
        }
        catch (Exception ex) { StatusText.Text = "Could not start the game: " + ex.Message; }
    }

    bool BlockedByGame()
    {
        if (!GameRunning) return false;
        StatusText.Text = "Close Oddballz first: breeds can only be changed while the game is not running.";
        return true;
    }

    void Install(string[] paths)
    {
        if (BlockedByGame()) return;
        var log = BreedStore.Install(paths);
        Refresh();
        StatusText.Text = string.Join("\n", log);
    }

    void OnAdd(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Add Oddballz breeds", Multiselect = true, Filter = "Oddballz breeds (*.odd;*.odx;*.zip)|*.odd;*.odx;*.zip|All files|*.*" };
        if (dlg.ShowDialog(this) == true) Install(dlg.FileNames);
    }

    void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }
    void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) Install(files);
    }

    void OnSelection(object sender, SelectionChangedEventArgs e)
    {
        var b = BreedList.SelectedItem as Breed;
        ToggleButton.IsEnabled = FolderButton.IsEnabled = EditButton.IsEnabled = DuplicateButton.IsEnabled = b != null;
        ToggleButton.Content = b != null && !b.Enabled ? "Enable" : "Disable";
        ResetButton.IsEnabled = b != null && b.Hatched;
    }

    void OnReset(object sender, RoutedEventArgs e)
    {
        if (BreedList.SelectedItem is not Breed b || BlockedByGame()) return;
        string who = string.IsNullOrEmpty(b.PetName) ? "your " + b.Title : $"{b.PetName} the {b.Title}";
        var r = MessageBox.Show(this, $"Reset {who} to a fresh, unhatched egg?\n\nIts save files (what it has learned, its stats and name) go to the Recycle Bin. The breed itself is kept.",
            "Reset pet", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (r != MessageBoxResult.Yes) return;
        try { int n = BreedStore.ResetPet(b); StatusText.Text = $"{b.Title} is a fresh egg again ({n} save file{(n == 1 ? "" : "s")} moved to the Recycle Bin)."; }
        catch (Exception ex) { StatusText.Text = "Could not reset: " + ex.Message; }
        Refresh();
    }

    void OnToggle(object sender, RoutedEventArgs e)
    {
        if (BreedList.SelectedItem is not Breed b || BlockedByGame()) return;
        try
        {
            BreedStore.SetEnabled(b, !b.Enabled);
            StatusText.Text = b.Enabled ? $"{b.Title} is disabled. Its files and any hatched pet are kept; enable it to bring it back." : $"{b.Title} is back in the egg carton.";
        }
        catch (Exception ex) { StatusText.Text = "Could not move the breed: " + ex.Message; }
        Refresh();
    }

    void OnEdit(object sender, RoutedEventArgs e)
    {
        if (BreedList.SelectedItem is not Breed b || BlockedByGame()) return;
        OpenEditor(b);
    }
    void OpenEditor(Breed b)
    {
        try { new EditorWindow(b) { Owner = this }.ShowDialog(); }
        catch (Exception ex) { StatusText.Text = "Could not open the editor: " + ex.Message; }
        Refresh();
    }

    void OnDuplicate(object sender, RoutedEventArgs e)
    {
        if (BreedList.SelectedItem is not Breed b || BlockedByGame()) return;
        var dlg = new DuplicateDialog(b) { Owner = this };
        if (dlg.ShowDialog() != true) return;
        try
        {
            string odd = Directory.GetFiles(b.Folder, "*.odd").First();
            string dest = BreedFiles.Duplicate(b.Folder, dlg.FileName, dlg.BreedName, BreedFiles.CodeOf(odd), null);
            Refresh();
            var copy = BreedStore.List().FirstOrDefault(x => x.Folder.Equals(dest, StringComparison.OrdinalIgnoreCase));
            StatusText.Text = $"Made {dlg.BreedName} from {b.Title}. It is a new egg in the carton.";
            if (copy != null) { BreedList.SelectedItem = BreedList.Items.Cast<Breed>().FirstOrDefault(x => x.Folder == copy.Folder); OpenEditor(copy); }
        }
        catch (Exception ex) { StatusText.Text = "Could not duplicate: " + ex.Message; }
    }

    void OnShowFiles(object sender, RoutedEventArgs e)
    {
        if (BreedList.SelectedItem is Breed b) Process.Start("explorer.exe", "\"" + b.Folder + "\"");
    }
    void OnOpenEggz(object sender, RoutedEventArgs e) => Process.Start("explorer.exe", "\"" + BreedStore.Eggz + "\"");
}
