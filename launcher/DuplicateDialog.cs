// Asks for the new breed name and file name when duplicating a breed.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace OddLauncher;

public sealed class DuplicateDialog : Window
{
    readonly TextBox name = new() { Width = 240 }, file = new() { Width = 140, MaxLength = 8 };
    readonly TextBlock error = new() { Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xB0, 0xB0)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    public string BreedName => name.Text.Trim();
    public string FileName => BreedFiles.CleanFileName(file.Text);

    public DuplicateDialog(Breed from)
    {
        Title = "Duplicate " + from.Title; SizeToContent = SizeToContent.WidthAndHeight; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x1B, 0x4D)); FontFamily = new FontFamily("Segoe UI"); FontSize = 13;
        var sp = new StackPanel { Margin = new Thickness(16) };
        TextBlock L(string s) => new() { Text = s, Foreground = Brushes.White, Margin = new Thickness(0, 8, 0, 3) };
        sp.Children.Add(new TextBlock { Text = $"Makes a copy of {from.Title} that you can change freely. The original stays as it is.", Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xB8, 0xF0)), TextWrapping = TextWrapping.Wrap, MaxWidth = 380 });
        sp.Children.Add(L("Name of the new breed")); sp.Children.Add(name);
        sp.Children.Add(L("File name (up to 8 letters or digits)")); sp.Children.Add(file);
        sp.Children.Add(error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var ok = new Button { Content = "Duplicate and edit", Padding = new Thickness(12, 5, 12, 5), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(12, 5, 12, 5), IsCancel = true };
        ok.Click += (_, _) =>
        {
            if (BreedName.Length == 0) { error.Text = "Give the new breed a name."; return; }
            if (FileName.Length == 0 || FileName.Length > 8) { error.Text = "The file name must be 1 to 8 letters or digits."; return; }
            if (BreedFiles.Exists(FileName)) { error.Text = $"A breed called {FileName} already exists."; return; }
            DialogResult = true;
        };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        sp.Children.Add(buttons);
        Content = sp;
        name.Text = "My " + from.Title;
        file.Text = BreedFiles.SuggestFile(from.FileName);
        name.TextChanged += (_, _) =>
        {
            string f = BreedFiles.CleanFileName(name.Text.Replace("My ", ""));
            if (f.Length > 8) f = f.Substring(0, 8);
            if (f.Length > 0 && !BreedFiles.Exists(f)) file.Text = f;
        };
        Loaded += (_, _) => { name.Focus(); name.SelectAll(); };
    }
}
