using Microsoft.Win32;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace LapTab;

internal sealed class Workspace : Window
{
    private readonly LocalSettings settings;
    private readonly ConversionService converter;
    private readonly TextBlock shelfShortcut = Ui.Text(string.Empty, 12, Ui.Muted);
    private readonly TextBlock prompterShortcut = Ui.Text(string.Empty, 12, Ui.Muted);
    private readonly TextBlock dragShortcut = Ui.Text(string.Empty, 12, Ui.Muted);
    private readonly TextBlock status = Ui.Text(string.Empty, 13, Ui.Muted);
    private readonly Button openOutput;
    private string? lastOutput;

    public Workspace(LocalSettings settings, ConversionService converter, Action openWheel, Action shelf, Action prompter, Action quit)
    {
        this.settings = settings;
        this.converter = converter;
        Title = "LapTab";
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/LapTab.ico"));
        Width = 730;
        Height = 490;
        MinWidth = 580;
        MinHeight = 490;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Ui.Frost;
        FontFamily = new FontFamily("Segoe UI");
        UseLayoutRounding = true;

        var body = new StackPanel { Margin = new Thickness(32, 24, 32, 20) };
        var brand = Ui.Row(Brand(), Ui.Text("LapTab", 30, Ui.Ink, true));
        brand.Margin = new Thickness(0, 0, 0, 8);
        body.Children.Add(brand);
        var sub = Ui.Text("Convert files, collect clippings and read scripts from your desktop.", 14, Ui.Muted);
        sub.Margin = new Thickness(0, 0, 0, 21);
        body.Children.Add(sub);

        var tools = new StackPanel();
        tools.Children.Add(Tool("\uE8A5", "Convert", "Choose an output format or merge files into one PDF.", dragShortcut,
            Ui.Button("Open wheel", openWheel), Ui.Button("Choose files", ChooseFiles)));
        tools.Children.Add(Divider());
        tools.Children.Add(Tool("\uE840", "Shelf", "Drop files, images, links and notes at the top edge.", shelfShortcut, Ui.Button("Toggle shelf", shelf)));
        tools.Children.Add(Divider());
        tools.Children.Add(Tool("\uE720", "Prompter", "Keep your script below the webcam and follow it as you speak.", prompterShortcut, Ui.Button("Toggle prompter", prompter)));
        body.Children.Add(new Border { Background = Ui.White, CornerRadius = new CornerRadius(15), BorderBrush = Ui.Brush("#E3E6F3"), BorderThickness = new Thickness(1), Child = tools });

        var chooser = new ComboBox { Width = 73, ItemsSource = new[] { "Ctrl", "Alt", "Shift" }, SelectedItem = settings.ModifierLabel };
        Ui.SetAccessibleName(chooser, "Conversion drag modifier");
        var enable = new CheckBox { Content = "Global drag wheel", IsChecked = settings.GlobalWheel, VerticalAlignment = VerticalAlignment.Center };
        chooser.SelectionChanged += (_, _) =>
        {
            settings.DragModifier = (chooser.SelectedItem as string) switch { "Alt" => 18, "Shift" => 16, _ => 17 };
            SaveSettings();
            UpdateShortcut();
        };
        enable.Checked += (_, _) => { settings.GlobalWheel = true; SaveSettings(); UpdateShortcut(); };
        enable.Unchecked += (_, _) => { settings.GlobalWheel = false; SaveSettings(); UpdateShortcut(); };

        var folder = Ui.Button("Output folder.", PickFolder);
        folder.ToolTip = settings.OutputFolder ?? "Outputs are saved beside the first source file";
        var settingsRow = Ui.Row(enable, chooser, folder, Ui.Button("Quit", quit));
        settingsRow.Margin = new Thickness(0, 15, 0, 9);
        body.Children.Add(settingsRow);

        openOutput = Ui.Button("Show output", () => Reveal(lastOutput));
        openOutput.Visibility = Visibility.Collapsed;
        status.TextWrapping = TextWrapping.Wrap;
        var result = new DockPanel();
        DockPanel.SetDock(openOutput, Dock.Right);
        result.Children.Add(openOutput);
        result.Children.Add(status);
        body.Children.Add(result);
        Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        UpdateShortcut();
    }

    private static FrameworkElement Brand()
    {
        var canvas = new Canvas { Width = 48, Height = 32, Margin = new Thickness(0, 0, 2, 0) };
        var back = new Rectangle { Width = 31, Height = 23, RadiusX = 6, RadiusY = 6, Fill = Ui.Brush("#A7ABFF"), RenderTransform = new SkewTransform(-15, 0) };
        var front = new Rectangle { Width = 29, Height = 20, RadiusX = 5, RadiusY = 5, Fill = Ui.Frost, Stroke = Ui.Brush("#5257E8"), StrokeThickness = 3, RenderTransform = new SkewTransform(-15, 0) };
        Canvas.SetLeft(back, 6); Canvas.SetTop(back, 4);
        Canvas.SetLeft(front, 21); Canvas.SetTop(front, 10);
        canvas.Children.Add(back); canvas.Children.Add(front);
        return canvas;
    }

    private static Border Divider() => new() { Height = 1, Background = Ui.Brush("#ECEEF6"), Margin = new Thickness(18, 0, 18, 0) };

    private static UIElement Tool(string glyph, string title, string description, TextBlock shortcut, params Button[] buttons)
    {
        var row = new DockPanel { Margin = new Thickness(17, 13, 17, 13) };
        var icon = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(9), Background = Ui.Brush("#EEEFFF"), Margin = new Thickness(0, 0, 11, 0),
            VerticalAlignment = VerticalAlignment.Top, Child = Ui.Icon(glyph, 17, Ui.Brush("#484ACD")) };
        ((FrameworkElement)icon.Child).HorizontalAlignment = HorizontalAlignment.Center;
        var actions = Ui.Row(buttons);
        actions.Margin = new Thickness(12, 0, 0, 0);
        actions.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(actions, Dock.Right);
        row.Children.Add(actions);
        row.Children.Add(icon);
        var copy = new StackPanel();
        copy.Children.Add(Ui.Text(title, 16, Ui.Ink, true));
        var details = Ui.Text(description, 12, Ui.Muted);
        details.TextWrapping = TextWrapping.Wrap;
        copy.Children.Add(details);
        copy.Children.Add(shortcut);
        row.Children.Add(copy);
        return row;
    }

    public void SetHotkeys(bool shelf, bool prompter)
    {
        shelfShortcut.Text = shelf ? "Ctrl + Alt + S" : "Shortcut unavailable";
        prompterShortcut.Text = prompter ? "Ctrl + Alt + P" : "Shortcut unavailable";
    }

    public void SetStatus(string message, string? output)
    {
        lastOutput = output;
        status.Text = message;
        openOutput.Visibility = output == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateShortcut() => dragShortcut.Text = settings.GlobalWheel ? settings.ModifierLabel + " + drag in Explorer" : "Global gesture off";

    private void SaveSettings()
    {
        try { settings.Save(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { SetStatus("Could not save settings. " + error.Message, null); }
    }

    private void PickFolder()
    {
        var options = new ContextMenu();
        var select = new MenuItem { Header = "Choose a folder." };
        select.Click += (_, _) =>
        {
            var picker = new OpenFolderDialog { Title = "LapTab output folder", InitialDirectory = settings.OutputFolder ?? string.Empty };
            if (picker.ShowDialog(this) != true) return;
            settings.OutputFolder = picker.FolderName;
            SaveSettings();
            SetStatus("Output folder � " + picker.FolderName, null);
        };
        var useSource = new MenuItem { Header = "Save beside the source file", IsCheckable = true, IsChecked = settings.OutputFolder == null };
        useSource.Click += (_, _) => { settings.OutputFolder = null; SaveSettings(); SetStatus("Outputs will be saved beside the source file.", null); };
        options.Items.Add(select);
        options.Items.Add(useSource);
        options.PlacementTarget = this;
        options.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        options.IsOpen = true;
    }

    private void ChooseFiles()
    {
        var dialog = new OpenFileDialog { Title = "Choose files to convert", Multiselect = true, CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        var files = dialog.FileNames;
        var options = converter.Options(files).Concat(converter.Options(files, true)).Distinct().ToArray();
        if (options.Length == 0 || options.All(x => x == Operation.Zip)) { SetStatus("These files can be archived as ZIP. Choose ZIP from the wheel or below.", null); }
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        foreach (var option in options)
        {
            var item = new MenuItem { Header = option.Label() };
            item.Click += async (_, _) =>
            {
                SetStatus("Processing " + files.Length + (files.Length == 1 ? " file." : " files."), null);
                try
                {
                    var output = await converter.Run(files, option, settings.OutputFolder);
                    SetStatus(ConversionService.Success(output), output[0]);
                }
                catch (Exception error) { SetStatus(ConversionService.Failure(error), null); }
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    internal static void Reveal(string? path)
    {
        if (path != null && File.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
    }
}
