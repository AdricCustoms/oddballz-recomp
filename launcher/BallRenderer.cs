// Draws a posed ball model: balls as flat circles and "linez" as tapered bands, painted far-to-near.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OddLauncher;

public static class BallRenderer
{
    public struct Placed { public Ball B; public double Sx, Sy, Depth, R; }

    /// <summary>Screen placement of each visible ball for a view rotated yaw (around the vertical axis) and tilt.</summary>
    public static List<Placed> Place(BreedModel m, double yaw, double tilt, double zoom, Point centre)
    {
        double cy = Math.Cos(yaw), sy = Math.Sin(yaw), ct = Math.Cos(tilt), st = Math.Sin(tilt);
        // centre the view on the middle of the model
        var vis = m.Balls.Where(b => b.Visible).ToList();
        double mx = m.ViewCentre != null ? m.ViewCentre[0] : vis.Count > 0 ? (vis.Min(b => b.X) + vis.Max(b => b.X)) / 2 : 0, my = m.ViewCentre != null ? m.ViewCentre[1] : vis.Count > 0 ? (vis.Min(b => b.Y) + vis.Max(b => b.Y)) / 2 : 0, mz = m.ViewCentre != null ? m.ViewCentre[2] : vis.Count > 0 ? (vis.Min(b => b.Z) + vis.Max(b => b.Z)) / 2 : 0;
        var list = new List<Placed>();
        foreach (var b in m.Balls)
        {
            double x = b.X - mx, y = b.Y - my, z = b.Z - mz;
            double x1 = x * cy + z * sy, z1 = -x * sy + z * cy;
            double y1 = y * ct - z1 * st, z2 = y * st + z1 * ct;
            list.Add(new Placed { B = b, Sx = centre.X + x1 * zoom, Sy = centre.Y + y1 * zoom, Depth = z2, R = Math.Max(0.5, b.Size / 2 * zoom) });
        }
        return list;
    }

    public static void Draw(DrawingContext dc, BreedModel m, double yaw, double tilt, double zoom, Point centre, int selected)
    {
        var pal = m.Skel.Palette;
        Color Col(int i) => i >= 0 && i < 256 ? pal[i] : Colors.Magenta;
        var placed = Place(m, yaw, tilt, zoom, centre);
        // Textures are laid on in screen space, as the game does: one texture pixel per model unit.
        var brushes = new Dictionary<(int, int), Brush>();
        Brush BrushFor(Ball b, int colorOverride = -1)
        {
            int ci = colorOverride >= 0 ? colorOverride : b.Color;
            var tex = colorOverride < 0 && b.Texture >= 0 && b.Texture < m.Textures.Count ? m.Textures[b.Texture] : null;
            var key = (tex == null ? -1 : b.Texture, ci);
            if (brushes.TryGetValue(key, out var br)) return br;
            if (tex == null) br = new SolidColorBrush(Col(ci));
            else br = new ImageBrush(tex.Image(Col(ci))) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(centre.X, centre.Y, tex.W * zoom, tex.H * zoom), Stretch = Stretch.Fill };
            br.Freeze(); brushes[key] = br; return br;
        }
        // paint order: far first. Larger depth = further from the viewer.
        var items = new List<(double depth, Action draw)>();
        foreach (var p in placed)
        {
            if (!p.B.Visible) continue;
            var pp = p;
            items.Add((p.Depth, () => dc.DrawEllipse(BrushFor(pp.B), null, new Point(pp.Sx, pp.Sy), pp.R, pp.R)));
            // The outline is a slightly larger disc pushed back by the ball's own radius, so neighbouring
            // balls of the same body part cover each other's outlines and the body reads as one shape.
            if (pp.B.Outline >= 0)
                items.Add((p.Depth + pp.R / Math.Max(zoom, 0.01), () => dc.DrawEllipse(new SolidColorBrush(Col(pp.B.OutlineColor)), null, new Point(pp.Sx, pp.Sy), pp.R + Math.Max(1, pp.B.Outline), pp.R + Math.Max(1, pp.B.Outline))));
            if (pp.B.Index == selected)
                items.Add((double.NegativeInfinity, () => dc.DrawEllipse(null, new Pen(Brushes.Yellow, 2) { DashStyle = DashStyles.Dash }, new Point(pp.Sx, pp.Sy), pp.R + 4, pp.R + 4)));
        }
        foreach (var l in m.Lines)
        {
            var a = placed[l.A]; var b = placed[l.B];
            if (a.B.Hidden || b.B.Hidden) continue;      // like the game, bands to a removed (omitted) ball are still drawn
            double dx = b.Sx - a.Sx, dy = b.Sy - a.Sy, len = Math.Sqrt(dx * dx + dy * dy); if (len < 0.01) continue;
            double nx = -dy / len, ny = dx / len, ra = a.R * l.StartPct / 100.0, rb = b.R * l.EndPct / 100.0;
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(new Point(a.Sx + nx * ra, a.Sy + ny * ra), true, true);
                g.LineTo(new Point(b.Sx + nx * rb, b.Sy + ny * rb), true, false);
                g.LineTo(new Point(b.Sx - nx * rb, b.Sy - ny * rb), true, false);
                g.LineTo(new Point(a.Sx - nx * ra, a.Sy - ny * ra), true, false);
            }
            geo.Freeze();
            // a line takes its colour from its first ball unless it names one; no edge is drawn, so it
            // blends into the balls it joins
            var brush = l.Color >= 0 ? BrushFor(a.B, l.Color) : BrushFor(a.B);
            items.Add(((a.Depth + b.Depth) / 2 + 0.01, () => dc.DrawGeometry(brush, null, geo)));
        }
        foreach (var it in items.OrderByDescending(i => i.depth)) it.draw();
    }

    /// <summary>Zoom at which the whole model fits a w x h view from any angle.</summary>
    public static double FitZoom(BreedModel m, double w, double h)
    {
        var vis = m.Balls.Where(b => b.Visible).ToList(); if (vis.Count == 0) return 1;
        double ext = Math.Max(Math.Max(vis.Max(b => b.X + b.Size / 2) - vis.Min(b => b.X - b.Size / 2), vis.Max(b => b.Y + b.Size / 2) - vis.Min(b => b.Y - b.Size / 2)),
                              vis.Max(b => b.Z + b.Size / 2) - vis.Min(b => b.Z - b.Size / 2));
        return Math.Min(w, h) * 0.85 / Math.Max(ext, 1);
    }

    public static void SavePng(BreedModel m, string path, double yaw, double tilt, int w = 520, int h = 520)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80)), null, new Rect(0, 0, w, h));
            Draw(dc, m, yaw, tilt, FitZoom(m, w, h), new Point(w / 2.0, h / 2.0), -1);
        }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = System.IO.File.Create(path); enc.Save(f);
    }
}
