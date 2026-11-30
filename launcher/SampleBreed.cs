// Builds the "Starhonk" sample breed by driving the real editor window step by step, the same way a
// person would, and saves a picture of the editor after each step for the guide.
//   ODDLAUNCHER_SELFTEST=1 ODDLAUNCHER_SAMPLE=<folder> OddballzLauncher.exe
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OddLauncher;

public static class SampleBreed
{
    public const string File8 = "STARHONK", Name = "Starhonk";

    public static List<string> Build(string outDir)
    {
        var log = new List<string>();
        Directory.CreateDirectory(outDir);
        // start fresh if the sample was made before
        foreach (var root in new[] { BreedStore.Eggz, BreedStore.Disabled })
        {
            string old = Path.Combine(root, File8);
            if (Directory.Exists(old)) { Directory.Delete(old, true); log.Add("removed the previous " + File8); }
        }
        var honker = BreedStore.List().First(b => b.FileName == "HONKER");

        // 1. Duplicate the Honker (what the launcher's Duplicate button does)
        string dest = BreedFiles.Duplicate(honker.Folder, File8, Name, BreedFiles.CodeOf(Directory.GetFiles(honker.Folder, "*.odd").First()), null);
        var copy = BreedStore.List().First(b => b.Folder == dest);
        var w = new EditorWindow(copy) { Width = 1240, Height = 820, WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40, ShowActivated = false };
        w.Show();
        var m = w.Model; var pal = m.Skel.Palette;
        int Nearest(byte r, byte g, byte b) => Enumerable.Range(10, 236).OrderBy(i => (pal[i].R - r) * (pal[i].R - r) + (pal[i].G - g) * (pal[i].G - g) + (pal[i].B - b) * (pal[i].B - b)).First();
        int yellow = Nearest(255, 220, 40);
        void Shot(string name) { w.UpdateLayout(); w.Snapshot(Path.Combine(outDir, name)); log.Add($"{name}: {w.Status}"); }
        w.SetView(0.75, 0.2);
        w.SelectBall(-1, true);
        Shot("01-duplicate.png");

        // 2. A new texture: a starfield picture imported into art\textures, put on the whole body
        foreach (var f in new[] { "STARS.BMP", "STARS2.BMP" })        // the sample's own texture from an earlier run
        {
            string p = Path.Combine(BreedStore.GameDir, "ART", "TEXTURES", f);
            if (File.Exists(p)) File.Delete(p);
        }
        string pic = Path.Combine(outDir, "stars.png");
        MakeStarfield(pic);
        string tex = BreedEdits.ImportTexture(pic, m.Skel);
        int ti = w.AddTexture(tex, false);
        w.SelectBall(2, true);                          // the belly
        w.SetSelectedTexture(ti, everyBallLikeIt: true);
        Shot("02-texture.png");

        // 3. Two antennae: new balls hanging off the head
        w.SelectBall(24, true);
        int left = w.AddBallToSelected(x: 30, y: -70, z: 10, size: 18, color: yellow);
        w.SelectBall(24, true);
        int right = w.AddBallToSelected(x: -30, y: -70, z: 10, size: 18, color: yellow);
        w.SelectBall(left, true);
        Shot("03-add-balls.png");

        // 4. Join each antenna tip to the head with a thin band
        w.SelectBall(24, true); w.ConnectSelectedTo(left);
        w.SelectBall(24, true); w.ConnectSelectedTo(right);
        foreach (var l in m.Lines.Where(l => l.A == 24 && (l.B == left || l.B == right)).ToList())
            BreedEdits.SetLine(m, l, yellow, 12, 40);
        w.SelectBall(24, true);
        Shot("04-connect.png");

        // 5. Remove the big honker nose and give it a small star nose instead
        // (the six whisker dots sat around the old nose, so they go too)
        foreach (int ball in new[] { 57, 58, 59, 60, 61, 62, 37 }) { w.SelectBall(ball, true); w.RemoveOrRestore(); }
        string removedNote = w.Status;
        w.SelectBall(24, true);
        int nose = w.AddBallToSelected(x: 0, y: 4, z: -62, size: 16, color: yellow);
        w.SelectBall(nose, true);
        Shot("05-remove.png");
        log.Add("  (removing the nose said: " + removedNote + ")");

        // 6. Save, and a last look from the side
        w.Save();
        w.SetView(1.4, 0.1); w.SelectBall(-1, true);
        Shot("06-saved.png");
        foreach (var (n, yaw, tilt) in new[] { ("final-front.png", 0.0, 0.1), ("final-34.png", 0.75, 0.2), ("final-side.png", Math.PI / 2, 0.1) })
            BallRenderer.SavePng(m, Path.Combine(outDir, n), yaw, tilt);
        var before = BreedModel.Load(Directory.GetFiles(honker.Folder, "*.odd").First(), m.Skel);
        BallRenderer.SavePng(before, Path.Combine(outDir, "honker-34.png"), 0.75, 0.2);
        log.Add($"balls {m.Balls.Count}, lines {m.Lines.Count}, texture {tex}, yellow = colour {yellow}");
        w.Close();

        // check the saved file reads back the same
        var back = BreedModel.Load(Path.Combine(dest, File8 + ".ODD"), m.Skel);
        log.Add($"saved file: name '{back.BreedName}', {back.Balls.Count} balls, {back.Lines.Count} lines, nose removed: {back.Balls[37].Omitted}");
        return log;
    }

    static void MakeStarfield(string path)
    {
        const int size = 64;
        var dv = new DrawingVisual();
        var rnd = new Random(7);
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(28, 30, 96)), null, new Rect(0, 0, size, size));
            for (int i = 0; i < 26; i++)
            {
                double x = rnd.NextDouble() * size, y = rnd.NextDouble() * size, r = 0.8 + rnd.NextDouble() * 1.6;
                var c = rnd.Next(3) == 0 ? Color.FromRgb(255, 255, 255) : Color.FromRgb(255, 214, 60);
                dc.DrawEllipse(new SolidColorBrush(c), null, new Point(x, y), r, r);
            }
        }
        var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(path); enc.Save(f);
    }
}
