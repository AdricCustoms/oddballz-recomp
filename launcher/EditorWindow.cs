// The breed editor: a rotatable ball preview, the ball list with properties, lines and textures, the raw
// breed text, and saving. The breed text (LNZ) is the single source of truth: every edit goes through
// BreedEdits, which rewrites the text and re-poses the model.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OddLauncher;

sealed class PreviewCanvas : FrameworkElement
{
    public BreedModel Model; public double Yaw = 0.6, Tilt = 0.15, ZoomMul = 1; public int Selected = -1;
    public double? FixedZoom;
    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80)), null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (Model == null) return;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)));
        BallRenderer.Draw(dc, Model, Yaw, Tilt, Zoom, Centre, Selected);
        dc.Pop();
    }
    public double Zoom => FixedZoom ?? BallRenderer.FitZoom(Model, ActualWidth, ActualHeight) * ZoomMul;
    public Point Centre => new Point(ActualWidth / 2, ActualHeight / 2);
}

public sealed class EditorWindow : Window
{
    readonly Breed breed; readonly BreedModel model; readonly Skeleton skel; readonly bool stock;
    readonly PreviewCanvas view = new();
    readonly ListBox ballList = new(), lineList = new(); readonly TextBox lnzBox = new();
    readonly TextBox colorBox = new(), sizeBox = new(), outlineBox = new(), xBox = new(), yBox = new(), zBox = new(), nameBox = new(), fileBox = new();
    readonly TextBox lineColorBox = new(), lineStartBox = new(), lineEndBox = new();
    readonly TextBlock ballTitle = new(), status = new(); readonly Border swatch = new();
    readonly StackPanel offsetPanel = new(), linePanel = new();
    readonly ComboBox propBox = new(), textureBox = new();
    readonly CheckBox showRemoved = new() { Content = "Show removed balls" };
    readonly CheckBox allLikeIt = new() { Content = "Also every ball that looks like this one" };
    readonly Button removeButton, connectButton, saveButton;
    InfoTab infoTab;
    Tricks.Plan pendingTricks;                         // tricks chosen in the Tricks tab, written at the next save
    readonly ComboBox tricksBox = new();
    readonly TextBlock tricksNote = new(), tricksList = new();
    TabControl tabs;
    Point dragFrom; bool dragging, moved, loading, connecting, moving;
    double[] moveStart; Vector moveAcc;
    public bool Dirty { get; private set; }

    static readonly Brush Fg = Brushes.White, Dim = new SolidColorBrush(Color.FromRgb(0xC9, 0xB8, 0xF0)), Panel = new SolidColorBrush(Color.FromRgb(0x3A, 0x27, 0x66));

    public EditorWindow(Breed b)
    {
        breed = b;
        stock = BreedFiles.IsStock(b.FileName);
        Title = "Oddballz Breed Editor - " + b.Title + (stock ? " (original breed: save changes as a new breed)" : "");
        Width = 1240; Height = 820; MinWidth = 960; MinHeight = 640;
        Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x1B, 0x4D)); FontFamily = new FontFamily("Segoe UI"); FontSize = 13;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        skel = Skeleton.Load(BreedStore.GameDir);
        model = BreedModel.Load(Directory.GetFiles(b.Folder, "*.odd").First(), skel);
        view.Model = model;
        removeButton = Btn("Remove ball", (_, _) => RemoveOrRestore());
        connectButton = Btn("Connect to...", (_, _) => StartConnect());
        saveButton = Btn("Save", (_, _) => Save());
        Content = Build();
        nameBox.Text = model.BreedName ?? b.FileName; fileBox.Text = BreedFiles.SuggestFile(b.FileName);
        saveButton.IsEnabled = !stock;
        saveButton.ToolTip = stock ? "The original breeds are kept as they are. Use Save as new breed, or Duplicate in the launcher." : "Save the changes into this breed";
        lnzBox.Text = Crlf(model.Lnz.Text);
        FillProps(); FillBalls();
        status.Text = "Drag the preview to turn it, scroll to zoom, click a ball to select it. Added balls can be dragged to move them.";
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && connecting) { connecting = false; status.Text = "Connecting cancelled."; }
            else if (e.Key == Key.Delete && Keyboard.FocusedElement is not TextBox && view.Selected >= 0) RemoveOrRestore();
        };
        Closing += (_, e) =>
        {
            if (!Dirty) return;
            var r = MessageBox.Show(this, "This breed has unsaved changes. Close the editor anyway?", "Oddballz Breed Editor", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) e.Cancel = true;
        };
    }

    static string Crlf(string s) => s.Replace("\r\n", "\n").Replace("\n", "\r\n");
    TextBlock Label(string s) => new() { Text = s, Foreground = Dim, Margin = new Thickness(0, 6, 0, 2) };
    static Button Btn(string s, RoutedEventHandler h)
    {
        var b = new Button { Content = s, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 6, 0), FontWeight = FontWeights.SemiBold,
            Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xA6, 0x3A)), Foreground = new SolidColorBrush(Color.FromRgb(0x2B, 0x1B, 0x4D)) };
        b.Click += h; return b;
    }
    StackPanel Field(string label, TextBox box, Action apply, double width = 64)
    {
        box.Width = width; box.Margin = new Thickness(0, 0, 8, 0);
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        timer.Tick += (_, _) => { timer.Stop(); apply(); };
        box.TextChanged += (_, _) => { if (loading) return; timer.Stop(); timer.Start(); };
        box.LostFocus += (_, _) => { timer.Stop(); apply(); };
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { timer.Stop(); apply(); } };
        var sp = new StackPanel(); sp.Children.Add(Label(label)); sp.Children.Add(box); return sp;
    }

    UIElement Build()
    {
        var grid = new Grid { Margin = new Thickness(14) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(470) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var frame = new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(0x5B, 0x44, 0xA0)), BorderThickness = new Thickness(1), Child = view, Margin = new Thickness(0, 0, 14, 0) };
        view.MouseLeftButtonDown += (_, e) => PreviewDown(e.GetPosition(view));
        view.MouseMove += (_, e) => PreviewMove(e.GetPosition(view));
        view.MouseLeftButtonUp += (_, e) => PreviewUp(e.GetPosition(view));
        view.MouseWheel += (_, e) => { view.ZoomMul = Math.Clamp(view.ZoomMul * (e.Delta > 0 ? 1.15 : 1 / 1.15), 0.3, 12); view.InvalidateVisual(); };
        Grid.SetRow(frame, 0); grid.Children.Add(frame);

        tabs = new TabControl { Background = Panel };
        // --- balls tab
        var ballsTab = new DockPanel { Margin = new Thickness(8) };
        var top = new StackPanel { Margin = new Thickness(0, 0, 0, 6) }; DockPanel.SetDock(top, Dock.Top);
        var propRow = new DockPanel();
        var propLabel = new TextBlock { Text = "Show prop:", Foreground = Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        DockPanel.SetDock(propLabel, Dock.Left); propRow.Children.Add(propLabel);
        propBox.SelectionChanged += (_, _) =>
        {
            if (loading || propBox.SelectedItem is not ComboBoxItem it) return;
            model.ShowGroup = (int)it.Tag; model.Pose(); FillBalls(); view.InvalidateVisual();
        };
        propRow.Children.Add(propBox);
        top.Children.Add(propRow);
        showRemoved.Foreground = Dim; showRemoved.Margin = new Thickness(0, 6, 0, 0);
        showRemoved.Checked += (_, _) => FillBalls(); showRemoved.Unchecked += (_, _) => FillBalls();
        top.Children.Add(showRemoved);
        ballsTab.Children.Add(top);

        var props = new StackPanel(); DockPanel.SetDock(props, Dock.Bottom);
        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        actions.Children.Add(Btn("Add ball", (_, _) => AddBallToSelected()));
        actions.Children.Add(removeButton);
        actions.Children.Add(connectButton);
        props.Children.Add(actions);
        ballTitle.Foreground = Fg; ballTitle.FontSize = 15; ballTitle.FontWeight = FontWeights.SemiBold; ballTitle.Margin = new Thickness(0, 10, 0, 0);
        props.Children.Add(ballTitle);
        var row1 = new StackPanel { Orientation = Orientation.Horizontal };
        row1.Children.Add(Field("Colour", colorBox, ApplyFields));
        swatch.Width = 26; swatch.Height = 22; swatch.BorderBrush = Brushes.White; swatch.BorderThickness = new Thickness(1); swatch.VerticalAlignment = VerticalAlignment.Bottom; swatch.Margin = new Thickness(0, 0, 4, 0);
        row1.Children.Add(swatch);
        var pick = Btn("Pick...", (_, _) => PickColour(colorBox, swatch, ApplyFields)); pick.VerticalAlignment = VerticalAlignment.Bottom; pick.Padding = new Thickness(6, 2, 6, 2);
        row1.Children.Add(pick);
        row1.Children.Add(Field("Size", sizeBox, ApplyFields)); row1.Children.Add(Field("Outline", outlineBox, ApplyFields));
        props.Children.Add(row1);
        var row2 = new StackPanel { Orientation = Orientation.Horizontal };
        var texPanel = new StackPanel(); texPanel.Children.Add(Label("Texture"));
        textureBox.Width = 260; textureBox.Margin = new Thickness(0, 0, 8, 0);
        textureBox.SelectionChanged += (_, _) =>
        {
            if (loading || textureBox.SelectedItem is not ComboBoxItem it) return;
            if (it.Tag is int i) SetSelectedTexture(i);
            else if (it.Tag is string path)       // a game texture this breed does not list yet: add it, then use it
                Dispatcher.BeginInvoke(() => { int n = AddTexture(path, false); if (n >= 0) SetSelectedTexture(n); });
        };
        texPanel.Children.Add(textureBox); row2.Children.Add(texPanel);
        var addTex = Btn("Add texture...", (_, _) => ChooseTexture()); addTex.VerticalAlignment = VerticalAlignment.Bottom; addTex.Padding = new Thickness(6, 2, 6, 2);
        row2.Children.Add(addTex);
        props.Children.Add(row2);
        allLikeIt.Foreground = Dim; allLikeIt.Margin = new Thickness(0, 4, 0, 0);
        allLikeIt.ToolTip = "Changes the texture of all balls that currently have the same colour and texture as the selected ball";
        props.Children.Add(allLikeIt);
        offsetPanel.Orientation = Orientation.Horizontal;
        offsetPanel.Children.Add(Field("Offset X", xBox, ApplyFields)); offsetPanel.Children.Add(Field("Offset Y", yBox, ApplyFields)); offsetPanel.Children.Add(Field("Offset Z", zBox, ApplyFields));
        offsetPanel.Children.Add(new TextBlock { Text = "or drag it\nin the preview", Foreground = Dim, VerticalAlignment = VerticalAlignment.Bottom, FontSize = 11 });
        props.Children.Add(offsetPanel);
        props.Children.Add(Label("Lines from this ball (line colour -1 = the ball's colour)"));
        lineList.Height = 78; lineList.Background = Panel; lineList.Foreground = Fg; lineList.BorderThickness = new Thickness(0);
        lineList.SelectionChanged += (_, _) => { if (!loading) ShowLine(); };
        props.Children.Add(lineList);
        linePanel.Orientation = Orientation.Horizontal;
        linePanel.Children.Add(Field("Line colour", lineColorBox, ApplyLine, 70));
        linePanel.Children.Add(Field("Start %", lineStartBox, ApplyLine, 50)); linePanel.Children.Add(Field("End %", lineEndBox, ApplyLine, 50));
        var rmLine = Btn("Remove line", (_, _) => RemoveSelectedLine()); rmLine.VerticalAlignment = VerticalAlignment.Bottom; rmLine.Padding = new Thickness(6, 2, 6, 2);
        linePanel.Children.Add(rmLine);
        props.Children.Add(linePanel);
        ballsTab.Children.Add(props);
        ballList.Background = Panel; ballList.Foreground = Fg; ballList.BorderThickness = new Thickness(0);
        ballList.SelectionChanged += (_, _) => { if (!loading && ballList.SelectedItem is ListBoxItem it) SelectBall(((Ball)it.Tag).Index, false); };
        ballsTab.Children.Add(ballList);
        tabs.Items.Add(new TabItem { Header = "Balls", Content = ballsTab });
        infoTab = new InfoTab(breed, model, () => { if (!loading) Dirty = true; });
        tabs.Items.Add(new TabItem { Header = "Info & egg", Content = infoTab.Root });
        tabs.Items.Add(new TabItem { Header = "Tricks", Content = BuildTricksTab() });
        // --- text tab
        var textTab = new DockPanel { Margin = new Thickness(8) };
        var apply = Btn("Apply text to preview", (_, _) => ApplyText()); DockPanel.SetDock(apply, Dock.Bottom); apply.Margin = new Thickness(0, 8, 0, 0); apply.HorizontalAlignment = HorizontalAlignment.Left;
        textTab.Children.Add(apply);
        lnzBox.AcceptsReturn = true; lnzBox.AcceptsTab = true; lnzBox.FontFamily = new FontFamily("Consolas"); lnzBox.FontSize = 12;
        lnzBox.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; lnzBox.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        textTab.Children.Add(lnzBox);
        tabs.Items.Add(new TabItem { Header = "Breed text (LNZ)", Content = textTab });
        Grid.SetColumn(tabs, 1); grid.Children.Add(tabs);

        var bottom = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var saveRow = new StackPanel { Orientation = Orientation.Horizontal };
        var nm = new StackPanel(); nm.Children.Add(Label("Breed name")); nameBox.Width = 180; nameBox.Margin = new Thickness(0, 0, 10, 0); nm.Children.Add(nameBox); saveRow.Children.Add(nm);
        nameBox.TextChanged += (_, _) => { if (!loading) Dirty = true; };
        saveButton.VerticalAlignment = VerticalAlignment.Bottom; saveRow.Children.Add(saveButton);
        var fl = new StackPanel { Margin = new Thickness(24, 0, 0, 0) }; fl.Children.Add(Label("New file name (up to 8 letters)")); fileBox.Width = 150; fileBox.Margin = new Thickness(0, 0, 10, 0); fileBox.MaxLength = 8; fl.Children.Add(fileBox); saveRow.Children.Add(fl);
        var saveNew = Btn("Save as new breed", (_, _) => SaveAsNew()); saveNew.VerticalAlignment = VerticalAlignment.Bottom; saveRow.Children.Add(saveNew);
        bottom.Children.Add(saveRow);
        status.Foreground = Dim; status.Margin = new Thickness(0, 10, 0, 0); status.TextWrapping = TextWrapping.Wrap; bottom.Children.Add(status);
        Grid.SetRow(bottom, 1); Grid.SetColumnSpan(bottom, 2); grid.Children.Add(bottom);
        return grid;
    }

    // ---------- lists ----------
    void FillProps()
    {
        loading = true;
        propBox.Items.Clear();
        propBox.Items.Add(new ComboBoxItem { Content = "None (normal look)", Tag = 0 });
        foreach (var kv in model.GroupLabels()) propBox.Items.Add(new ComboBoxItem { Content = $"{kv.Value} (group {kv.Key})", Tag = kv.Key });
        propBox.SelectedIndex = Math.Max(0, propBox.Items.Cast<ComboBoxItem>().ToList().FindIndex(i => (int)i.Tag == model.ShowGroup));
        loading = false;
    }

    string BallName(int i) => i >= 0 && i < model.Balls.Count ? model.Balls[i].Name.Replace("eBall_", "") : "?";

    void FillBalls()
    {
        loading = true;
        int keep = view.Selected;
        ballList.Items.Clear();
        foreach (var b in model.Balls)
        {
            if (b.Hidden || (b.Omitted && showRemoved.IsChecked != true)) continue;
            ballList.Items.Add(new ListBoxItem { Content = $"{b.Index,3}  {BallName(b.Index)}{(b.Omitted ? "   (removed)" : "")}", Tag = b,
                Foreground = b.Omitted ? Dim : Fg, FontStyle = b.Omitted ? FontStyles.Italic : FontStyles.Normal });
        }
        loading = false;
        SelectBall(keep < model.Balls.Count ? keep : -1, true);
    }

    void FillTextures(Ball b)
    {
        textureBox.Items.Clear();
        textureBox.Items.Add(new ComboBoxItem { Content = "None (plain colour)", Tag = -1 });
        var list = model.Lnz.TextureList();
        for (int i = 0; i < list.Count; i++)
            textureBox.Items.Add(new ComboBoxItem { Content = $"{i}: {Path.GetFileNameWithoutExtension(list[i].path)}{(list[i].single ? "  (tinted with the ball colour)" : "")}", Tag = i });
        // every other texture in the game's art\textures folder; choosing one adds it to this breed's list
        string dir = Path.Combine(BreedStore.GameDir, "ART", "TEXTURES");
        if (Directory.Exists(dir))
        {
            bool first = true;
            foreach (var f in Directory.GetFiles(dir, "*.bmp").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                string gamePath = @"\art\textures\" + Path.GetFileName(f).ToLowerInvariant();
                if (list.Any(t => !t.single && Path.GetFileName(t.path).Equals(Path.GetFileName(f), StringComparison.OrdinalIgnoreCase))) continue;
                if (first) { textureBox.Items.Add(new ComboBoxItem { Content = "--- more textures from the game's art folder ---", IsEnabled = false, Tag = -2 }); first = false; }
                textureBox.Items.Add(new ComboBoxItem { Content = Path.GetFileNameWithoutExtension(f), Tag = gamePath });
            }
        }
        int t = b?.Texture ?? -1;
        textureBox.SelectedIndex = Math.Max(0, textureBox.Items.Cast<ComboBoxItem>().ToList().FindIndex(i => i.Tag is int n && n == t));
        textureBox.IsEnabled = b != null;
    }

    void FillLines(Ball b)
    {
        lineList.Items.Clear();
        if (b == null) { ShowLine(); return; }
        foreach (var l in model.Lines.Where(l => l.A == b.Index || l.B == b.Index))
        {
            int other = l.A == b.Index ? l.B : l.A;
            lineList.Items.Add(new ListBoxItem { Content = $"to {other} {BallName(other)}   ({l.StartPct:0}% to {l.EndPct:0}%{(l.Color >= 0 ? ", colour " + l.Color : "")})", Tag = l, Foreground = Fg });
        }
        ShowLine();
    }
    void ShowLine()
    {
        var l = (lineList.SelectedItem as ListBoxItem)?.Tag as Line;
        linePanel.IsEnabled = l != null;
        Put(lineColorBox, l?.Color.ToString() ?? ""); Put(lineStartBox, l?.StartPct.ToString("0") ?? ""); Put(lineEndBox, l?.EndPct.ToString("0") ?? "");
    }

    // ---------- preview mouse ----------
    (Vector right, Vector3 r3, Vector3 u3) ViewAxes()
    {
        double cy = Math.Cos(view.Yaw), sy = Math.Sin(view.Yaw), ct = Math.Cos(view.Tilt), st = Math.Sin(view.Tilt);
        return (default, new Vector3(cy, 0, sy), new Vector3(sy * st, ct, -cy * st));
    }
    record struct Vector3(double X, double Y, double Z);

    BallRenderer.Placed? HitTest(Point p) => BallRenderer.Place(model, view.Yaw, view.Tilt, view.Zoom, view.Centre)
        .Where(q => q.B.Visible && (q.Sx - p.X) * (q.Sx - p.X) + (q.Sy - p.Y) * (q.Sy - p.Y) <= Math.Max(q.R, 4) * Math.Max(q.R, 4))
        .OrderBy(q => q.Depth).Select(q => (BallRenderer.Placed?)q).FirstOrDefault();

    void PreviewDown(Point p)
    {
        dragFrom = p; dragging = true; moved = false; moving = false; view.CaptureMouse();
        var hit = HitTest(p);
        if (!connecting && hit != null && hit.Value.B.Index == view.Selected && hit.Value.B.Added)
        {
            // dragging the selected added ball moves it in the plane of the screen
            moving = true; moveAcc = default;
            var b = hit.Value.B; moveStart = new double[] { b.X, b.Y, b.Z };
            var vis = model.Balls.Where(x => x.Visible).ToList();
            model.ViewCentre = new[] { (vis.Min(x => x.X) + vis.Max(x => x.X)) / 2, (vis.Min(x => x.Y) + vis.Max(x => x.Y)) / 2, (vis.Min(x => x.Z) + vis.Max(x => x.Z)) / 2 };
            view.FixedZoom = view.Zoom;
        }
    }
    void PreviewMove(Point p)
    {
        if (!dragging) return;
        if (Math.Abs(p.X - dragFrom.X) + Math.Abs(p.Y - dragFrom.Y) > 3) moved = true;
        if (!moved) return;
        if (moving)
        {
            moveAcc += p - dragFrom;
            var (_, r, u) = ViewAxes(); double z = view.Zoom;
            var b = model.Balls[view.Selected];
            b.X = moveStart[0] + (r.X * moveAcc.X + u.X * moveAcc.Y) / z;
            b.Y = moveStart[1] + (r.Y * moveAcc.X + u.Y * moveAcc.Y) / z;
            b.Z = moveStart[2] + (r.Z * moveAcc.X + u.Z * moveAcc.Y) / z;
        }
        else { view.Yaw += (p.X - dragFrom.X) * 0.01; view.Tilt = Math.Clamp(view.Tilt + (p.Y - dragFrom.Y) * 0.01, -1.4, 1.4); }
        dragFrom = p; view.InvalidateVisual();
    }
    void PreviewUp(Point p)
    {
        view.ReleaseMouseCapture(); dragging = false;
        if (moving)
        {
            moving = false;
            var b = model.Balls[view.Selected];
            double dx = b.X - moveStart[0], dy = b.Y - moveStart[1], dz = b.Z - moveStart[2];
            var row = model.Lnz.Rows("Add Ball")[b.Row];
            Edit($"Moved {BallName(b.Index)}.", () => BreedEdits.MoveAdded(model, b, (int)Math.Round(row[1] + dx / model.PetScale), (int)Math.Round(row[2] + dy / model.PetScale), (int)Math.Round(row[3] + dz / model.PetScale)));
            model.ViewCentre = null; view.FixedZoom = null; view.InvalidateVisual();
            return;
        }
        if (moved) return;
        var hit = HitTest(p);
        if (connecting)
        {
            connecting = false;
            if (hit == null) { status.Text = "Connecting cancelled: that was not a ball."; return; }
            ConnectSelectedTo(hit.Value.B.Index);
            return;
        }
        SelectBall(hit?.B.Index ?? -1, true);
    }

    // ---------- selection and properties ----------
    public void SelectBall(int index, bool syncList)
    {
        view.Selected = index; view.InvalidateVisual();
        var b = index >= 0 && index < model.Balls.Count ? model.Balls[index] : null;
        loading = true;
        if (syncList)
        {
            ballList.SelectedItem = ballList.Items.Cast<ListBoxItem>().FirstOrDefault(i => ((Ball)i.Tag).Index == index);
            if (ballList.SelectedItem != null) ballList.ScrollIntoView(ballList.SelectedItem);
        }
        ballTitle.Text = b == null ? "No ball selected" : $"{BallName(b.Index)} (ball {b.Index}{(b.Added ? ", added to " + BallName(b.Base) : ", part of the skeleton")}{(b.Omitted ? ", removed" : "")})";
        Put(colorBox, b?.Color.ToString() ?? ""); Put(outlineBox, b?.Outline.ToString() ?? "");
        swatch.Background = b != null && b.Color >= 0 && b.Color < 256 ? new SolidColorBrush(skel.Palette[b.Color]) : Brushes.Transparent;
        offsetPanel.Visibility = b != null && b.Added ? Visibility.Visible : Visibility.Collapsed;
        removeButton.Content = b != null && b.Omitted ? "Restore ball" : "Remove ball";
        removeButton.IsEnabled = connectButton.IsEnabled = b != null;
        string size = "";
        if (b != null)
        {
            var rows = model.Lnz.Rows(b.Added ? "Add Ball" : "Ballz Info"); int r = b.Added ? b.Row : b.Index;
            if (r >= 0 && r < rows.Count)
            {
                var row = rows[r];
                size = (b.Added ? row[10] : row.Length > 5 ? row[5] : 0).ToString();
                if (b.Added) { Put(xBox, row[1].ToString()); Put(yBox, row[2].ToString()); Put(zBox, row[3].ToString()); }
            }
        }
        Put(sizeBox, size);
        FillTextures(b); FillLines(b);
        loading = false;
    }

    static void Put(TextBox box, string text)
    {
        if (box.Text == text) return;
        if (box.IsKeyboardFocusWithin && double.TryParse(box.Text, out double a) && double.TryParse(text, out double c) && a == c) return;
        box.Text = text;
    }

    /// <summary>Runs an edit, then refreshes everything; errors go to the status line.</summary>
    bool Edit(string message, Action action)
    {
        try { action(); }
        catch (Exception e) { status.Text = e.Message.Length > 0 ? char.ToUpper(e.Message[0]) + e.Message.Substring(1) + "." : "That did not work."; model.Pose(); RefreshAll(); return false; }
        Dirty = true;
        RefreshAll();
        status.Text = message + " Not saved yet.";
        return true;
    }
    // ---------- tricks ----------
    UIElement BuildTricksTab()
    {
        var sp = new StackPanel { Margin = new Thickness(8) };
        TextBlock T(string s, Brush b = null) => new() { Text = s, Foreground = b ?? Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        sp.Children.Add(T("Every breed has its own special tricks (the Honker turns into a blimp, the Zott zaps with its antennae...). " +
            "Pick a breed to give this one its tricks: its trick animations, sounds and costume props come along, and this breed reacts with them in the same situations. " +
            "Ordinary behaviour (eating, playing, sleeping) and the look of the body stay as they are."));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        row.Children.Add(new TextBlock { Text = "Tricks from:", Foreground = Fg, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        tricksBox.MinWidth = 200;
        foreach (var b in BreedStore.List().Where(b => b.Folder != breed.Folder))
            tricksBox.Items.Add(new ComboBoxItem { Content = b.Title, Tag = b });
        tricksBox.SelectionChanged += (_, _) => ShowTricksOf((tricksBox.SelectedItem as ComboBoxItem)?.Tag as Breed);
        row.Children.Add(tricksBox);
        var use = Btn("Use these tricks", (_, _) => { if (tricksBox.SelectedItem is ComboBoxItem it) UseTricks((Breed)it.Tag); });
        use.Margin = new Thickness(8, 0, 0, 0); row.Children.Add(use);
        sp.Children.Add(row);
        tricksList.Foreground = Fg; tricksList.TextWrapping = TextWrapping.Wrap; tricksList.Margin = new Thickness(0, 0, 0, 10);
        sp.Children.Add(tricksList);
        tricksNote.Foreground = Dim; tricksNote.TextWrapping = TextWrapping.Wrap;
        sp.Children.Add(tricksNote);
        sp.Children.Add(T("Tip: after taking another breed's tricks, its props are listed under \"Show prop\" in the Balls tab. " +
            "They are pinned to the same body parts as on the original breed; if one does not sit right on this body, select its balls and move or resize them there."));
        ShowTricksOf(null);
        return new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }
    /// <summary>A breed's signature tricks, as its notes template lists them (the lines that are not the common ones).</summary>
    static List<string> TrickLines(Breed b)
    {
        try
        {
            string odd = Directory.GetFiles(b.Folder, "*.odd").First(); var d = File.ReadAllBytes(odd); var res = NeFile.Resources(d);
            string code = res.Keys.First(k => k.type == "TAG").name;
            string def = BreedText.Read(d, res, "DEF", code) ?? "";
            var common = new[] { "favorite color", "poison color", "allergic color", "romantic interest", "other observations", "good scrolling" };
            return def.Replace("\r", "").Split('\n').Select(l => l.Trim().TrimEnd(':').Trim()).Where(l => l.Length > 0 && !common.Any(c => l.ToLowerInvariant().StartsWith(c))).ToList();
        }
        catch { return new List<string>(); }
    }
    void ShowTricksOf(Breed b)
    {
        var own = TrickLines(breed);
        if (b == null) { tricksList.Text = own.Count > 0 ? $"{breed.Title}'s tricks now: " + string.Join("; ", own) : ""; return; }
        var t = TrickLines(b);
        tricksList.Text = $"{b.Title}'s tricks: " + (t.Count > 0 ? string.Join("; ", t) : "(not listed)");
    }
    public string UseTricks(Breed donor)
    {
        try
        {
            var plan = Tricks.Make(model.Path, model.Lnz.Text, Directory.GetFiles(donor.Folder, "*.odd").First(), donor.Title);
            if (!Edit($"This breed now has {donor.Title}'s tricks.", () =>
            {
                var fresh = Lnz.Parse(plan.Lnz);
                model.Lnz.Text = fresh.Text; model.Lnz.Sections.Clear(); model.Lnz.Sections.AddRange(fresh.Sections); model.Pose();
            })) return null;
            pendingTricks = plan;
            tricksNote.Text = $"Using {donor.Title}'s tricks: {string.Join(", ", plan.Report)}. They are written into the breed when you save" +
                (BreedFiles.PetSave(breed.Folder, model.Code) != null ? "; the hatched pet learns them too (its training for these reactions starts over)." : ".");
            return tricksNote.Text;
        }
        catch (Exception e) { status.Text = "Could not take those tricks: " + e.Message; return null; }
    }
    string WriteTricks(string odd, bool updatePet)
    {
        if (pendingTricks == null) return "";
        Tricks.Write(pendingTricks, odd, model.Code);
        string s = $", {pendingTricks.DonorTitle}'s tricks";
        if (updatePet && Tricks.UpdatePet(breed.Folder, model.Code, pendingTricks)) s += " (the hatched pet too)";
        return s;
    }

    void RefreshAll()
    {
        loading = true; lnzBox.Text = Crlf(model.Lnz.Text); loading = false;
        FillProps(); FillBalls(); view.InvalidateVisual();
    }

    void ApplyFields()
    {
        if (loading || view.Selected < 0 || view.Selected >= model.Balls.Count) return;
        var b = model.Balls[view.Selected];
        string sec = b.Added ? "Add Ball" : "Ballz Info"; int row = b.Added ? b.Row : b.Index;
        var cur = model.Lnz.Rows(sec); if (row < 0 || row >= cur.Count) return;
        var changes = new List<(int col, double v)>();
        void Want(TextBox box, int col, double min, double max)
        {
            if (!double.TryParse(box.Text, out double v)) return;
            v = Math.Clamp(Math.Round(v), min, max);
            if (col >= cur[row].Length || cur[row][col] != v) changes.Add((col, v));
        }
        if (b.Added) { Want(colorBox, 4, 0, 255); Want(sizeBox, 10, 1, 400); Want(outlineBox, 9, -1, 20); Want(xBox, 1, -999, 999); Want(yBox, 2, -999, 999); Want(zBox, 3, -999, 999); }
        else { Want(colorBox, 0, 0, 255); Want(sizeBox, 5, -200, 400); Want(outlineBox, 4, -1, 20); }
        if (changes.Count == 0) return;
        Edit($"Changed {BallName(b.Index)}.", () => { foreach (var (c, v) in changes) model.Lnz.SetValue(sec, row, c, v); model.Pose(); });
    }

    void ApplyLine()
    {
        if (loading || (lineList.SelectedItem as ListBoxItem)?.Tag is not Line l) return;
        if (!int.TryParse(lineColorBox.Text, out int c) || !int.TryParse(lineStartBox.Text, out int s) || !int.TryParse(lineEndBox.Text, out int e)) return;
        c = Math.Clamp(c, -1, 255); s = Math.Clamp(s, 1, 400); e = Math.Clamp(e, 1, 400);
        if (c == l.Color && s == (int)l.StartPct && e == (int)l.EndPct) return;
        Edit("Changed the line.", () => BreedEdits.SetLine(model, l, c, s, e));
    }

    void ApplyText()
    {
        var fresh = Lnz.Parse(lnzBox.Text.Replace("\r\n", "\n"));
        Edit("Applied the text.", () => { model.Lnz.Text = fresh.Text; model.Lnz.Sections.Clear(); model.Lnz.Sections.AddRange(fresh.Sections); model.Pose(); });
    }

    void PickColour(TextBox target, Border sw, Action apply)
    {
        if (view.Selected < 0) return;
        var pop = new Popup { PlacementTarget = sw, Placement = PlacementMode.Bottom, StaysOpen = false };
        var grid = new UniformGrid { Columns = 16, Rows = 16, Width = 16 * 20, Height = 16 * 20, Background = Brushes.Black };
        for (int i = 0; i < 256; i++)
        {
            int idx = i;
            var cell = new Border { Background = new SolidColorBrush(skel.Palette[i]), Margin = new Thickness(1), ToolTip = "Colour " + i, Cursor = Cursors.Hand };
            cell.MouseLeftButtonDown += (_, _) => { target.Text = idx.ToString(); pop.IsOpen = false; apply(); };
            grid.Children.Add(cell);
        }
        pop.Child = grid; pop.IsOpen = true;
    }

    // ---------- adding, removing, connecting ----------
    /// <summary>Adds a ball attached to the selected ball, a little above it, in the selected ball's colour.</summary>
    public int AddBallToSelected(int x = 0, int y = -30, int z = 0, int size = 30, int color = -1)
    {
        if (view.Selected < 0) { status.Text = "Select the ball the new ball should hang off first."; return -1; }
        var b = model.Balls[view.Selected];
        int idx = -1;
        if (Edit($"Added a ball to {BallName(b.Index)}. Drag it in the preview or type offsets to place it.",
            () => idx = BreedEdits.AddBall(model, b.Index, x, y, z, color >= 0 ? color : b.Color, size, color >= 0 ? -1 : b.Texture)))
            SelectBall(idx, true);
        return idx;
    }

    public void RemoveOrRestore()
    {
        if (view.Selected < 0) return;
        var b = model.Balls[view.Selected]; string name = BallName(b.Index);
        if (b.Omitted) { Edit($"Restored {name}.", () => BreedEdits.RestoreBall(model, b.Index)); return; }
        int sel = b.Index, attached = BreedEdits.AttachedTo(model, sel).Count;
        string also = attached > 0 ? $" and the {attached} ball{(attached == 1 ? "" : "s")} attached to it" : "";
        int bands = model.Lines.Count(l => l.A == sel || l.B == sel);
        if (!b.Added && bands > 0) also += $" (and its {bands} band{(bands == 1 ? "" : "s")})";
        if (Edit(b.Added ? $"Removed {name}{also}." : $"Removed {name}{also}. {char.ToUpper(name[0]) + name.Substring(1)} is part of the skeleton, so it is hidden rather than deleted; tick \"Show removed balls\" to bring it back.",
            () => BreedEdits.RemoveBall(model, sel)))
            SelectBall(b.Added ? -1 : sel, true);
    }

    void StartConnect()
    {
        if (view.Selected < 0) return;
        connecting = true;
        status.Text = $"Click the ball to connect {BallName(view.Selected)} to (Esc to cancel).";
    }
    public void ConnectSelectedTo(int other)
    {
        int a = view.Selected;
        if (Edit($"Connected {BallName(a)} to {BallName(other)}.", () => BreedEdits.Connect(model, a, other))) SelectBall(a, true);
    }
    void RemoveSelectedLine()
    {
        if ((lineList.SelectedItem as ListBoxItem)?.Tag is not Line l) return;
        int sel = view.Selected;
        if (Edit("Removed the line.", () => BreedEdits.Disconnect(model, l))) SelectBall(sel, true);
    }

    // ---------- textures ----------
    public void SetSelectedTexture(int texture) => SetSelectedTexture(texture, allLikeIt.IsChecked == true);
    public void SetSelectedTexture(int texture, bool everyBallLikeIt)
    {
        if (view.Selected < 0) return;
        var b = model.Balls[view.Selected]; int sel = b.Index;
        if (b.Texture == texture) return;
        var targets = everyBallLikeIt
            ? model.Balls.Where(x => x.Visible && x.Texture == b.Texture && x.Color == b.Color).Select(x => x.Index).ToList()
            : new List<int> { sel };
        string what = targets.Count > 1 ? $"{targets.Count} balls" : BallName(sel);
        if (Edit(texture < 0 ? $"{what}: plain colour now." : $"Textured {what}.", () =>
        {
            foreach (int i in targets) BreedEdits.SetTexture(model, model.Balls[i], texture);
        })) SelectBall(sel, true);
    }
    public int AddTexture(string gamePath, bool single)
    {
        int i = -1;
        Edit($"Added {Path.GetFileNameWithoutExtension(gamePath)} to this breed's textures.", () => i = BreedEdits.AddTexture(model, gamePath, single));
        return i;
    }

    void ChooseTexture()
    {
        if (view.Selected < 0) { status.Text = "Select a ball first."; return; }
        var dlg = new TextureDialog(skel) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Chosen == null) return;
        int i = AddTexture(dlg.Chosen, dlg.Single);
        if (i >= 0) SetSelectedTexture(i);
    }

    // ---------- saving ----------
    public bool Save()
    {
        if (stock) { status.Text = "The original breeds are kept as they are: use Save as new breed."; return false; }
        try
        {
            BreedFiles.Write(model.Path, model.Code, model.Lnz.Text, nameBox.Text);
            // the breed carries its own textures, so it still works when shared or imported elsewhere
            int packed = BreedTextures.EmbedUsed(model.Path, model.Lnz.TextureList().Select(t => t.path));
            string extra = infoTab.Write(model.Path, model.Code); infoTab.Saved(model.Path);
            if (packed > 0) extra += $" (with {packed} texture{(packed == 1 ? "" : "s")} packed into the breed file)";
            extra += WriteTricks(model.Path, true); pendingTricks = null;
            Dirty = false;
            status.Text = $"Saved {nameBox.Text.Trim()}{extra}. Press Play in the launcher to see it in the game.";
            if (BreedFiles.PetSave(breed.Folder, model.Code) != null)
            {
                string who = string.IsNullOrEmpty(breed.PetName) ? "the hatched " + nameBox.Text.Trim() : breed.PetName;
                var r = AutoAnswerPetUpdate ?? MessageBox.Show(this,
                    $"{who} has already hatched. The game keeps the colours and textures a pet had when it hatched, so it will not show these changes (and changes to the ball list can put its old colours on the wrong balls).\n\nUpdate {who} to the new look? It keeps everything it has learned.",
                    "Update the hatched pet?", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes);
                if (r == MessageBoxResult.Yes && BreedFiles.UpdatePetLook(breed.Folder, model))
                    status.Text = $"Saved {nameBox.Text.Trim()} and updated {who} to the new look.";
            }
            return true;
        }
        catch (Exception e) { status.Text = "Could not save: " + e.Message; return false; }
    }
    public string SaveAsNew()
    {
        try
        {
            string dest = BreedFiles.Duplicate(breed.Folder, fileBox.Text, string.IsNullOrWhiteSpace(nameBox.Text) ? fileBox.Text : nameBox.Text, model.Code, model.Lnz.Text);
            infoTab.Write(Path.Combine(dest, Path.GetFileName(dest) + ".ODD"), model.Code);
            WriteTricks(Path.Combine(dest, Path.GetFileName(dest) + ".ODD"), false);
            Dirty = false;
            status.Text = $"Saved {nameBox.Text.Trim()} as {Path.GetFileName(dest)}. It is in the egg carton now.";
            fileBox.Text = BreedFiles.SuggestFile(Path.GetFileName(dest));
            return dest;
        }
        catch (Exception e) { status.Text = "Could not save: " + e.Message; return null; }
    }

    // ---------- used by the scripted sample ----------
    public BreedModel Model => model;
    public MessageBoxResult? AutoAnswerPetUpdate;      // set by scripted tests instead of asking
    public void SetName(string name) => nameBox.Text = name;
    public void SetView(double yaw, double tilt, double zoomMul = 1) { view.Yaw = yaw; view.Tilt = tilt; view.ZoomMul = zoomMul; view.InvalidateVisual(); }
    public void SetSelectedColour(int c) { colorBox.Text = c.ToString(); ApplyFields(); }
    public void SetSelectedSize(int s) { sizeBox.Text = s.ToString(); ApplyFields(); }
    public void ShowRemoved(bool on) => showRemoved.IsChecked = on;
    public string TestPickGameTexture(string name)
    {
        var it = textureBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag is string p && Path.GetFileNameWithoutExtension(p).Equals(name, StringComparison.OrdinalIgnoreCase));
        if (it == null) return "not in the list";
        textureBox.SelectedItem = it;
        return $"{textureBox.Items.Count} entries";
    }
    public int TextureEntries => textureBox.Items.Count;
    public string TestTricks(string donorFile, string shot)
    {
        tabs.SelectedIndex = 2;
        var item = tricksBox.Items.Cast<ComboBoxItem>().First(i => ((Breed)i.Tag).FileName == donorFile);
        tricksBox.SelectedItem = item;
        string r = UseTricks((Breed)item.Tag);
        UpdateLayout(); Snapshot(shot);
        return r;
    }
    public void TestShowProp(int group, string shot)
    {
        tabs.SelectedIndex = 0;
        propBox.SelectedItem = propBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == group);
        UpdateLayout(); Snapshot(shot);
    }
    public void TestEggPicture(string file) { infoTab.UsePicture(file); tabs.SelectedIndex = 1; UpdateLayout(); (infoTab.Root as ScrollViewer)?.ScrollToEnd(); }
    public void TestInfo(string info, string notes, string hints, string eggBreed) { infoTab.Test(info, notes, hints, eggBreed); tabs.SelectedIndex = 1; }
    /// <summary>Types into a property box like a person would (no Enter, focus stays in the box).</summary>
    public void Type(string field, string text)
    {
        var box = field switch { "size" => sizeBox, "outline" => outlineBox, "colour" => colorBox, "x" => xBox, "y" => yBox, "z" => zBox, _ => throw new ArgumentException(field) };
        box.Focus(); box.Text = text;
    }
    public string Status => status.Text;
    public void Snapshot(string png)
    {
        UpdateLayout();
        var root = (FrameworkElement)Content;
        var bmp = new RenderTargetBitmap((int)root.ActualWidth + 28, (int)root.ActualHeight + 28, 96, 96, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Background, null, new Rect(0, 0, bmp.PixelWidth, bmp.PixelHeight));
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(14, 14, root.ActualWidth, root.ActualHeight));
        }
        bmp.Render(dv);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(png); enc.Save(f);
    }
}

/// <summary>Pick a texture from art\textures, or import any picture as a new one.</summary>
public sealed class TextureDialog : Window
{
    public string Chosen; public bool Single;
    readonly ListBox list = new(); readonly CheckBox tint = new() { Content = "Tint it with the ball's colour (single-colour texture)" };
    readonly Skeleton skel;

    public TextureDialog(Skeleton s)
    {
        skel = s;
        Title = "Add a texture"; Width = 560; Height = 560; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x1B, 0x4D)); FontFamily = new FontFamily("Segoe UI");
        var dock = new DockPanel { Margin = new Thickness(12) };
        var top = new TextBlock { Text = "Textures in the game's art\\textures folder. Import adds any picture (PNG, JPG, BMP) to that folder, converted to the game's colours.", Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(top, Dock.Top); dock.Children.Add(top);
        var bottom = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) }; DockPanel.SetDock(bottom, Dock.Bottom);
        tint.Foreground = Brushes.White; tint.VerticalAlignment = VerticalAlignment.Center; tint.Margin = new Thickness(0, 0, 12, 0);
        var import = new Button { Content = "Import picture...", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
        import.Click += (_, _) => Import();
        var ok = new Button { Content = "Use this texture", Padding = new Thickness(10, 4, 10, 4), IsDefault = true };
        ok.Click += (_, _) => { if (list.SelectedItem is ListBoxItem it) { Chosen = (string)it.Tag; Single = tint.IsChecked == true; DialogResult = true; } };
        bottom.Children.Add(import); bottom.Children.Add(tint); bottom.Children.Add(ok);
        dock.Children.Add(bottom);
        list.Background = new SolidColorBrush(Color.FromRgb(0x3A, 0x27, 0x66));
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        list.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel)));
        list.MouseDoubleClick += (_, _) => { if (list.SelectedItem is ListBoxItem it) { Chosen = (string)it.Tag; Single = tint.IsChecked == true; DialogResult = true; } };
        dock.Children.Add(list);
        Content = dock;
        Fill(null);
    }

    void Fill(string select)
    {
        list.Items.Clear();
        string dir = Path.Combine(BreedStore.GameDir, "ART", "TEXTURES");
        if (!Directory.Exists(dir)) return;
        foreach (var f in Directory.GetFiles(dir, "*.bmp").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            BitmapSource img = null;
            try { img = BitmapFrame.Create(new Uri(f), BitmapCreateOptions.None, BitmapCacheOption.OnLoad); } catch { }
            var sp = new StackPanel { Width = 92, Margin = new Thickness(4) };
            sp.Children.Add(new Border { Width = 80, Height = 80, Background = img != null ? new ImageBrush(img) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 0.5, 0.5) } : Brushes.Gray });
            sp.Children.Add(new TextBlock { Text = Path.GetFileNameWithoutExtension(f), Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center });
            string gamePath = @"\art\textures\" + Path.GetFileName(f).ToLowerInvariant();
            var it = new ListBoxItem { Content = sp, Tag = gamePath };
            list.Items.Add(it);
            if (select != null && gamePath.Equals(select, StringComparison.OrdinalIgnoreCase)) { list.SelectedItem = it; list.ScrollIntoView(it); }
        }
    }

    void Import()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Import a picture as a texture", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All files|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        try { Fill(BreedEdits.ImportTexture(dlg.FileName, skel)); }
        catch (Exception e) { MessageBox.Show(this, "Could not import that picture: " + e.Message, "Add a texture"); }
    }
}
