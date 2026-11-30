// The editor's "Info & egg" tab: the breed's description (INF), notes template (DEF), playpen hints (STB)
// and its egg (the FLH/FLM sprite set, copied from another breed).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OddLauncher;

public static class BreedText
{
    public static string Read(byte[] d, Dictionary<(string type, string name), (int off, int len)> res, string type, string code)
    {
        if (!res.TryGetValue((type, code), out var loc)) return null;
        int n = 0; while (n < loc.len && loc.off + n < d.Length && d[loc.off + n] != 0) n++;
        return Encoding.Latin1.GetString(d, loc.off, n);
    }
    public static byte[] Bytes(string text) => Encoding.Latin1.GetBytes(text.Replace("\r\n", "\n").Replace("\n", "\r\n") + "\0");

    /// <summary>Playpen hints: "stringN=..." lines in the STB resource.</summary>
    public static List<string> Hints(string stb)
    {
        var res = new List<string>();
        if (stb == null) return res;
        foreach (var line in stb.Replace("\r", "").Split('\n'))
        {
            int eq = line.IndexOf('=');
            if (line.StartsWith("string", StringComparison.OrdinalIgnoreCase) && eq > 0) res.Add(line.Substring(eq + 1));
        }
        return res;
    }
    public static string HintsText(IEnumerable<string> hints)
    {
        var sb = new StringBuilder("[ODDBALLZ]\r\n"); int i = 0;
        foreach (var h in hints) sb.Append("string").Append(i++).Append('=').Append(h).Append("\r\n");
        return sb.ToString();
    }

    /// <summary>The first frame of a breed's egg sprite (the egg as it sits in the carton). Palette slot 225 is see-through.</summary>
    public static BitmapSource EggPicture(string odd, Color[] palette, int scale = 3) => Egg.Read(odd)?.Picture(0, palette, scale);

    /// <summary>A fingerprint of a breed's egg, to tell which installed egg a breed is using.</summary>
    public static string EggKey(string odd)
    {
        var d = File.ReadAllBytes(odd); var res = NeFile.Resources(d);
        string code = res.Keys.Where(k => k.type == "TAG").Select(k => k.name).FirstOrDefault();
        if (code == null || !res.TryGetValue(("FLM", code), out var m)) return null;
        // resource lengths are rounded up to the file's alignment, so ignore the zero padding at the end
        int n = Math.Min(m.len, d.Length - m.off); while (n > 0 && d[m.off + n - 1] == 0) n--;
        return Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(new ReadOnlySpan<byte>(d, m.off, n)));
    }

    /// <summary>Copies another breed's egg (all its sprite frames) into a breed file.</summary>
    public static void CopyEgg(string fromOdd, string toOdd, string toCode)
    {
        var d = File.ReadAllBytes(fromOdd); var res = NeFile.Resources(d);
        string code = res.Keys.Where(k => k.type == "TAG").Select(k => k.name).First();
        var (ho, hl) = res[("FLH", code)]; var (mo, ml) = res[("FLM", code)];
        NeWriter.Replace(toOdd, "FLH", toCode, d.AsSpan(ho, hl).ToArray());
        NeWriter.Replace(toOdd, "FLM", toCode, d.AsSpan(mo, ml).ToArray());
    }
}

/// <summary>The tab itself. EditorWindow calls Write after it has saved the breed text.</summary>
public sealed class InfoTab
{
    readonly TextBox info = new(), notes = new(), hints = new();
    readonly WrapPanel eggs = new();
    readonly TextBlock eggNote = new();
    readonly Action markDirty;
    readonly Color[] palette;
    readonly Breed breed;
    string eggFrom;            // folder of the breed whose egg was picked, or null for no change
    Egg customEgg;             // an egg made from a picture, or null
    readonly WrapPanel eggFrames = new() { Margin = new Thickness(0, 6, 0, 0) };
    string originalInfo, originalNotes, originalHints;
    bool loading;
    public UIElement Root { get; }

    static readonly Brush Fg = Brushes.White, Dim = new SolidColorBrush(Color.FromRgb(0xC9, 0xB8, 0xF0)), Panel = new SolidColorBrush(Color.FromRgb(0x3A, 0x27, 0x66));

    public InfoTab(Breed b, BreedModel m, Action dirty)
    {
        breed = b; palette = m.Skel.Palette; markDirty = dirty;
        loading = true;
        originalInfo = BreedText.Read(m.FileData, m.Resources, "INF", m.Code) ?? "";
        originalNotes = BreedText.Read(m.FileData, m.Resources, "DEF", m.Code) ?? "";
        originalHints = string.Join("\r\n", BreedText.Hints(BreedText.Read(m.FileData, m.Resources, "STB", m.Code)));
        info.Text = originalInfo.Replace("\r\n", "\n").Replace("\n", "\r\n");
        notes.Text = originalNotes.Replace("\r\n", "\n").Replace("\n", "\r\n");
        hints.Text = originalHints;
        loading = false;

        var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var sp = new StackPanel { Margin = new Thickness(8) };
        TextBlock L(string s) => new() { Text = s, Foreground = Dim, Margin = new Thickness(0, 8, 0, 3), TextWrapping = TextWrapping.Wrap };
        TextBox Box(TextBox t, double h)
        {
            t.Height = h; t.AcceptsReturn = true; t.TextWrapping = TextWrapping.Wrap; t.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            t.TextChanged += (_, _) => { if (!loading) markDirty(); };
            return t;
        }
        sp.Children.Add(L("Description and tips (the left box of the Oddball's info card)"));
        sp.Children.Add(Box(info, 140));
        sp.Children.Add(L("Notes template (what \"Type your notes here\" starts with)"));
        sp.Children.Add(Box(notes, 110));
        sp.Children.Add(L("Playpen hints (shown in the bar at the bottom of the playpen; one per line)"));
        sp.Children.Add(Box(hints, 90));
        sp.Children.Add(L("Egg (click one to use it for this breed, or make one from a picture)"));
        eggs.Margin = new Thickness(0, 2, 0, 0);
        sp.Children.Add(eggs);
        var add = new Button { Content = "Add new egg design...", Padding = new Thickness(10, 3, 10, 3), HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = "Pick a picture (PNG works best, with a see-through background). It is wrapped onto every frame of the egg selected above: in the carton, held, wobbling, and the shell opening when it is dropped." };
        add.Click += (_, _) => ChoosePicture();
        var addRow = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(add, Dock.Left); add.VerticalAlignment = VerticalAlignment.Center;
        addRow.Children.Add(add);
        addRow.Children.Add(new TextBlock
        {
            Foreground = Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), TextWrapping = TextWrapping.Wrap,
            Text = "Recommended: a PNG of an upside-down egg, about 150 × 200 pixels (3:4), on a see-through background. In the game it is shown at about 38 × 50.",
        });
        sp.Children.Add(addRow);
        sp.Children.Add(eggFrames);
        eggNote.Foreground = Dim; eggNote.TextWrapping = TextWrapping.Wrap; eggNote.Margin = new Thickness(0, 4, 0, 0);
        sp.Children.Add(eggNote);
        sv.Content = sp;
        Root = sv;
        FillEggs(BreedText.EggKey(m.Path));
    }

    void ChoosePicture()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Pick a picture for the egg", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All files|*.*" };
        if (dlg.ShowDialog() != true) return;
        try { UsePicture(dlg.FileName); }
        catch (Exception e) { MessageBox.Show("Could not make an egg from that picture: " + e.Message, "Add new egg design"); }
    }
    /// <summary>Makes an egg from a picture, using the egg currently chosen in the tab as the shape.</summary>
    public void UsePicture(string file)
    {
        var baseEgg = Egg.Read(Directory.GetFiles(eggFrom ?? breed.Folder, "*.odd").First());
        customEgg = Egg.FromPicture(file, baseEgg, palette);
        markDirty();
        FillEggs(null);
        eggNote.Text = $"This breed will use an egg made from {Path.GetFileName(file)} once you save. Above: in the carton, held, opening when dropped, and wobbling.";
    }

    void FillEggs(string currentKey)
    {
        eggs.Children.Clear(); eggFrames.Children.Clear();
        string currentName = null;
        if (customEgg != null)
        {
            var pic = customEgg.Picture(0, palette);
            var stack = new StackPanel();
            stack.Children.Add(new Image { Source = pic, Width = pic.PixelWidth, Height = pic.PixelHeight, HorizontalAlignment = HorizontalAlignment.Center });
            stack.Children.Add(new TextBlock { Text = "Your picture", Foreground = Fg, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center });
            eggs.Children.Add(new Border { Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(4), BorderThickness = new Thickness(2), BorderBrush = Brushes.Gold, Background = Panel, Child = stack });
            foreach (int k in new[] { 0, 1, 3, 4, 5, 20, 24 })
            {
                var fp = customEgg.Picture(k, palette, 2); if (fp == null) continue;
                eggFrames.Children.Add(new Border { Background = Panel, Margin = new Thickness(0, 0, 4, 4), Padding = new Thickness(3), VerticalAlignment = VerticalAlignment.Bottom,
                    Child = new Image { Source = fp, Width = fp.PixelWidth, Height = fp.PixelHeight } });
            }
        }
        foreach (var other in BreedStore.List())
        {
            string odd = Directory.GetFiles(other.Folder, "*.odd").FirstOrDefault(); if (odd == null) continue;
            BitmapSource pic = null; string key = null;
            try { pic = BreedText.EggPicture(odd, palette); key = BreedText.EggKey(odd); } catch { }
            if (pic == null) continue;
            bool chosen = customEgg == null && (eggFrom != null ? other.Folder == eggFrom : key == currentKey && other.Folder == breed.Folder);
            if (eggFrom == null && key == currentKey && currentName == null && other.Folder != breed.Folder) currentName = other.Title;
            var border = new Border
            {
                Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(4), Cursor = System.Windows.Input.Cursors.Hand,
                BorderThickness = new Thickness(2), BorderBrush = chosen ? Brushes.Gold : Brushes.Transparent, Background = Panel,
                ToolTip = other.Title + "'s egg",
            };
            var stack = new StackPanel();
            stack.Children.Add(new Image { Source = pic, Width = pic.PixelWidth, Height = pic.PixelHeight, HorizontalAlignment = HorizontalAlignment.Center });
            stack.Children.Add(new TextBlock { Text = other.Title, Foreground = Fg, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 80, TextTrimming = TextTrimming.CharacterEllipsis });
            border.Child = stack;
            string folder = other.Folder, title = other.Title;
            border.MouseLeftButtonUp += (_, _) =>
            {
                eggFrom = folder == breed.Folder ? null : folder;
                customEgg = null;
                markDirty();
                FillEggs(currentKey);
                eggNote.Text = eggFrom == null ? "Keeping this breed's own egg." : $"This breed will use {title}'s egg once you save.";
            };
            eggs.Children.Add(border);
        }
        if (eggFrom == null && eggNote.Text.Length == 0)
            eggNote.Text = currentName != null ? $"This breed currently uses the same egg as {currentName}." : "";
    }

    /// <summary>Writes the tab's changes into a breed file (the editor's own file, or a new copy).</summary>
    public string Write(string odd, string code)
    {
        var done = new List<string>();
        if (Norm(info.Text) != Norm(originalInfo) || IsCopy(odd)) { NeWriter.Replace(odd, "INF", code, BreedText.Bytes(info.Text)); done.Add("description"); }
        if (Norm(notes.Text) != Norm(originalNotes) || IsCopy(odd)) { NeWriter.Replace(odd, "DEF", code, BreedText.Bytes(notes.Text)); done.Add("notes"); }
        var lines = hints.Text.Replace("\r", "").Split('\n').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        if (Norm(string.Join("\n", lines)) != Norm(originalHints) || IsCopy(odd)) { NeWriter.Replace(odd, "STB", code, BreedText.Bytes(BreedText.HintsText(lines))); done.Add("hints"); }
        if (customEgg != null) { customEgg.WriteTo(odd, code); done.Add("egg"); }
        else if (eggFrom != null)
        {
            string src = Directory.GetFiles(eggFrom, "*.odd").First();
            BreedText.CopyEgg(src, odd, code); done.Add("egg");
        }
        return done.Count == 0 ? "" : " (" + string.Join(", ", done) + ")";
    }
    /// <summary>After saving into the editor's own file, what is now on disk becomes the new starting point.</summary>
    public void Saved(string odd)
    {
        if (IsCopy(odd)) return;
        originalInfo = info.Text; originalNotes = notes.Text;
        originalHints = string.Join("\r\n", hints.Text.Replace("\r", "").Split('\n').Select(s => s.Trim()).Where(s => s.Length > 0));
        if (eggFrom != null || customEgg != null) { eggFrom = null; customEgg = null; eggNote.Text = ""; FillEggs(BreedText.EggKey(odd)); }
    }
    public void Test(string i, string n, string h, string eggBreed)
    {
        info.Text = i; notes.Text = n; hints.Text = h;
        var b = BreedStore.List().FirstOrDefault(x => x.FileName == eggBreed);
        if (b != null) { eggFrom = b.Folder; markDirty(); FillEggs(null); }
    }
    bool IsCopy(string odd) => !Path.GetDirectoryName(odd).Equals(breed.Folder, StringComparison.OrdinalIgnoreCase);
    static string Norm(string s) => (s ?? "").Replace("\r\n", "\n").TrimEnd();
}
