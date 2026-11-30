// Sound and display options (saved by Settings, handed to the game when it starts).
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace OddLauncher;

public sealed class OptionsDialog : Window
{
    readonly bool running;
    public OptionsDialog(bool gameRunning = false)
    {
        running = gameRunning;
        Title = "Options"; SizeToContent = SizeToContent.WidthAndHeight; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x1B, 0x4D)); FontFamily = new FontFamily("Segoe UI"); FontSize = 13;
        var soft = new SolidColorBrush(Color.FromRgb(0xC9, 0xB8, 0xF0));
        var sp = new StackPanel { Margin = new Thickness(18), Width = 400 };
        TextBlock Head(string s) => new() { Text = s, Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xD2, 0x7A)), FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 6) };
        CheckBox Box(string text, string tip, bool on) => new()
        {
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White },
            ToolTip = tip, IsChecked = on, Margin = new Thickness(0, 4, 0, 4), Foreground = Brushes.White
        };

        sp.Children.Add(Head("Sound"));
        var sound = Box("Play sounds", "Switch off for a silent game.", Settings.Sound);
        sp.Children.Add(sound);
        var volRow = new DockPanel { Margin = new Thickness(22, 4, 0, 4) };
        var volText = new TextBlock { Width = 44, Foreground = soft, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
        var vol = new Slider { Minimum = 0, Maximum = 100, Value = Settings.Volume, SmallChange = 5, LargeChange = 10, IsSnapToTickEnabled = true, TickFrequency = 5, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(volText, Dock.Right);
        volRow.Children.Add(new TextBlock { Text = "Volume", Foreground = Brushes.White, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        volRow.Children.Add(volText); volRow.Children.Add(vol);
        void ShowVol() => volText.Text = $"{(int)vol.Value}%";
        vol.ValueChanged += (_, _) => ShowVol(); ShowVol();
        sp.Children.Add(volRow);
        var background = Box("Keep playing sounds when Oddballz is in the background",
            "In desktop mode the game is usually in the background while you use other programs. Untick to hear it only while one of its windows is active, as the original did.",
            Settings.BackgroundSound);
        background.Margin = new Thickness(22, 4, 0, 4);
        sp.Children.Add(background);
        void Enable() { volRow.IsEnabled = background.IsEnabled = sound.IsChecked == true; volRow.Opacity = background.Opacity = volRow.IsEnabled ? 1 : 0.5; }
        sound.Checked += (_, _) => Enable(); sound.Unchecked += (_, _) => Enable(); Enable();

        sp.Children.Add(Head("Display"));
        var start = Box("Start in desktop mode",
            "Opens straight into desktop (Fullscreen) mode, with your Oddballz roaming over your desktop, a few seconds after the game starts. The toy box's Playpen button goes back.",
            Settings.StartFullscreen);
        sp.Children.Add(start);
        var logo = Box("Hide the www.oddballz.com logo in desktop mode",
            "The game puts its web address logo in the top-right corner of the screen in desktop mode, over other programs' close buttons.",
            Settings.HideLogo);
        sp.Children.Add(logo);
        var tips = Box("Show tips in the bar at the bottom",
            "The hints like \"Drop Oddballz in the funnel to put them away\" along the bottom of the playpen and of the screen in desktop mode. This is the game's own \"context sensitive help\" setting.",
            Settings.ShowTips);
        sp.Children.Add(tips);
        if (running) { tips.IsEnabled = false; tips.ToolTip = "Close Oddballz to change this: the game keeps it in its own settings."; tips.Opacity = 0.5; }

        sp.Children.Add(Head("Desktop mode"));
        var icons = Box("Oddballz play with desktop icons",
            "Now and then an Oddball that runs into a desktop icon pounces on it, carries it off and drops it somewhere else. Your icons end up moved around.",
            Settings.PlayWithIcons);
        sp.Children.Add(icons);
        var ride = Box("Oddballz ride on windows",
            "An Oddball standing on a window's title bar hangs on and rides along when you drag that window, and hops when a window closes under it.",
            Settings.RideWindows);
        sp.Children.Add(ride);
        var react = Box("Oddballz watch the cursor and windows",
            "They follow your mouse pointer all over the desktop, not only over themselves, and look up when a window opens or closes.",
            Settings.Reactions);
        sp.Children.Add(react);
        sp.Children.Add(new TextBlock { Text = "The screen the game opens on is chosen in the main window (Play on).", Foreground = soft, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var ok = new Button { Content = "Save", Padding = new Thickness(14, 5, 14, 5), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(12, 5, 12, 5), IsCancel = true };
        ok.Click += (_, _) =>
        {
            Settings.Sound = sound.IsChecked == true;
            Settings.Volume = (int)vol.Value;
            Settings.BackgroundSound = background.IsChecked == true;
            Settings.StartFullscreen = start.IsChecked == true;
            Settings.HideLogo = logo.IsChecked == true;
            if (!running) Settings.ShowTips = tips.IsChecked == true;
            Settings.PlayWithIcons = icons.IsChecked == true;
            Settings.RideWindows = ride.IsChecked == true;
            Settings.Reactions = react.IsChecked == true;
            DialogResult = true;
        };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        sp.Children.Add(buttons);
        Content = sp;
        string snap = System.Environment.GetEnvironmentVariable("ODDLAUNCHER_SNAPOPTIONS");    // research: render to a PNG and close
        if (snap != null)
            ContentRendered += (_, _) =>
            {
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(this);
                using (var fs = System.IO.File.Create(snap)) { var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb)); enc.Save(fs); }
                Close();
            };
    }
}
