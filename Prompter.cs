using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace LapTab;

internal sealed class Prompter : Window
{
    private const double DefaultWidth = 657, PanelHeight = 200;
    private readonly LocalSettings settings;
    private readonly OfflineSpeech speech = new();
    private readonly DispatcherTimer paced = new();
    private readonly TextBlock micStatus = Ui.Text("Microphone off", 11, Ui.Faded, true);
    private readonly TextBlock privacy = Ui.Text(string.Empty, 11, Ui.Faded, true);
    private readonly TextBlock current = Ui.Text(string.Empty, 25, Ui.White, true);
    private readonly TextBlock upcoming = Ui.Text(string.Empty, 22, Ui.Faded);
    private readonly DockPanel panel;
    private readonly Button capture, voice, play, import;
    private Native.Display display;
    private ScriptCursor cursor = new("");
    private string script = "";
    private int speechSession, wordsPerMinute = 156;
    private double fontSize = 25;
    private bool listening, captureOn;

    public Prompter(LocalSettings settings)
    {
        this.settings = settings;
        Title = "LapTab Prompter";
        Width = DefaultWidth;
        Height = PanelHeight;
        Topmost = true;
        ShowActivated = false;
        ShowInTaskbar = false;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Background = Ui.Brush("#191C2A");
        UseLayoutRounding = true;

        var root = new DockPanel();
        var alignment = new Border { Width = 34, Height = 4, Margin = new Thickness(0, 4, 0, 3), CornerRadius = new CornerRadius(4),
            HorizontalAlignment = HorizontalAlignment.Center, Background = Ui.Accent, ToolTip = "Align this marker with your camera" };
        DockPanel.SetDock(alignment, Dock.Top);
        root.Children.Add(alignment);

        panel = new DockPanel { Margin = new Thickness(15, 11, 15, 10) };
        var toolbar = new DockPanel();
        var close = Ui.Button("Close prompter", Dismiss, true, "\uE711");
        var options = Ui.Button("Reading settings", ShowOptions, true, "\uE713");
        DockPanel.SetDock(close, Dock.Right);
        DockPanel.SetDock(options, Dock.Right);
        options.Margin = new Thickness(0, 0, 8, 0);
        toolbar.Children.Add(close);
        toolbar.Children.Add(options);

        import = Ui.Button("Import.", Import, true);
        voice = Ui.Button("Start voice tracking", ToggleVoice, true, "\uE720");
        play = Ui.Button("Start auto-scroll", TogglePace, true, "\uE768", true);
        var previous = Ui.Button("Previous line", () => MoveLine(-1), true, "\uE72B");
        var next = Ui.Button("Next line", () => MoveLine(1), true, "\uE72A");
        toolbar.Children.Add(Ui.Row(import, Ui.Button("Edit script", Edit, true), voice, play, previous, next));
        DockPanel.SetDock(toolbar, Dock.Top);
        panel.Children.Add(toolbar);

        capture = Ui.Button("Change capture exclusion", ToggleCapture, true, "\uE72E");
        capture.MinHeight = 23;
        capture.Padding = new Thickness(5, 1, 5, 1);
        var footer = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var privacyGroup = Ui.Row(privacy, capture);
        DockPanel.SetDock(privacyGroup, Dock.Right);
        footer.Children.Add(privacyGroup);
        micStatus.TextTrimming = TextTrimming.CharacterEllipsis;
        footer.Children.Add(micStatus);
        DockPanel.SetDock(footer, Dock.Bottom);
        panel.Children.Add(footer);

        var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 3, 0) };
        current.TextTrimming = TextTrimming.CharacterEllipsis;
        upcoming.TextTrimming = TextTrimming.CharacterEllipsis;
        lines.Children.Add(current);
        lines.Children.Add(upcoming);
        panel.Children.Add(lines);
        root.Children.Add(Ui.Glass(panel));
        Content = root;

        paced.Tick += (_, _) => { cursor.Move(1); Render(); if (cursor.Position >= cursor.Length - 1) StopPace(); };
        PreviewKeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case System.Windows.Input.Key.Escape: Dismiss(); break;
                case System.Windows.Input.Key.Down: MoveLine(1); break;
                case System.Windows.Input.Key.Up: MoveLine(-1); break;
                default: return;
            }
            e.Handled = true;
        };
        MouseWheel += (_, e) => MoveLine(e.Delta < 0 ? 1 : -1);
        Closed += (_, _) => { paced.Stop(); speech.Dispose(); };
        Render();
    }

    public void Open(Native.Display monitor)
    {
        display = monitor;
        Native.Place(this, display, DefaultWidth, PanelHeight, top: 7);
        ApplyCapture(settings.ExcludePrompter);
        Show();
        Native.Place(this, display, DefaultWidth, PanelHeight, top: 7);
        Native.RoundWindow(this);
        ApplyCapture(settings.ExcludePrompter);
    }

    public void Dismiss()
    {
        StopVoice();
        StopPace();
        if (IsVisible) Hide();
    }

    private void ApplyCapture(bool desired)
    {
        var changed = Native.ExcludeCapture(this, desired);
        if (changed) captureOn = desired;
        privacy.Text = changed ? captureOn ? "Capture exclusion on" : "Capture exclusion off" : "Capture status unavailable";
        capture.ToolTip = changed ? (captureOn ? "Turn capture exclusion off" : "Turn capture exclusion on") : "Windows could not verify capture exclusion";
        Ui.SetAccessibleName(capture, capture.ToolTip.ToString()!);
    }

    private void ToggleCapture()
    {
        ApplyCapture(!captureOn);
        settings.ExcludePrompter = captureOn;
        try { settings.Save(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { micStatus.Text = "Could not save capture settings."; }
    }

    private async void Import()
    {
        var dialog = new OpenFileDialog { Title = "Import script", Filter = "Scripts (*.txt;*.docx;*.pdf)|*.txt;*.docx;*.pdf", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        import.IsEnabled = false;
        try
        {
            micStatus.Text = "Importing script.";
            SetScript(await ScriptImport.Read(dialog.FileName));
        }
        catch (Exception error) { micStatus.Text = "Could not import. " + error.Message; }
        finally { import.IsEnabled = true; }
    }

    private void Edit()
    {
        var field = new TextBox { Text = script, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontSize = 15, Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 12) };
        Ui.SetAccessibleName(field, "Script text");
        var editor = new Window { Title = "Edit LapTab script", Owner = this, Width = 555, Height = 375, MinWidth = 410, MinHeight = 280,
            Topmost = true, Background = Ui.Frost, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        var body = new DockPanel { Margin = new Thickness(17) };
        var buttons = Ui.Row(Ui.Button("Use script", () => editor.DialogResult = true), Ui.Button("Cancel", () => editor.DialogResult = false));
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        DockPanel.SetDock(buttons, Dock.Bottom);
        body.Children.Add(buttons);
        body.Children.Add(field);
        editor.Content = body;
        if (captureOn) Native.ExcludeCapture(editor, true);
        editor.Loaded += (_, _) => field.Focus();
        if (editor.ShowDialog() == true) SetScript(field.Text);
    }

    private void SetScript(string text)
    {
        StopVoice();
        StopPace();
        script = text.Trim();
        cursor = new ScriptCursor(script);
        micStatus.Text = cursor.Length > 0 ? "Script ready" : "No readable text found. Paste or import a script.";
        Render();
    }

    private void ShowOptions()
    {
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        MenuItem Item(string name, Action action)
        {
            var item = new MenuItem { Header = name };
            item.Click += (_, _) => action();
            return item;
        }
        menu.Items.Add(Item("Larger text", () => { fontSize = Math.Min(38, fontSize + 2); Render(); }));
        menu.Items.Add(Item("Smaller text", () => { fontSize = Math.Max(17, fontSize - 2); Render(); }));
        menu.Items.Add(Item("Brighten controls and script", () => panel.Opacity = Math.Min(1, panel.Opacity + 0.09)));
        menu.Items.Add(Item("Dim controls and script", () => panel.Opacity = Math.Max(0.60, panel.Opacity - 0.09)));
        menu.Items.Add(Item("Faster auto-scroll", () => Speed(24)));
        menu.Items.Add(Item("Slower auto-scroll", () => Speed(-24)));
        menu.Items.Add(Item("Restart script", () => { cursor.Move(-cursor.Length); Render(); }));
        menu.IsOpen = true;
    }

    private void Speed(int change)
    {
        wordsPerMinute = Math.Clamp(wordsPerMinute + change, 60, 348);
        paced.Interval = TimeSpan.FromMinutes(1d / wordsPerMinute);
        micStatus.Text = $"Auto-scroll speed � {wordsPerMinute} words/min";
    }

    private void TogglePace()
    {
        if (paced.IsEnabled) { StopPace(); micStatus.Text = "Auto-scroll paused"; return; }
        if (cursor.Length == 0) { micStatus.Text = "Add a script first"; return; }
        if (cursor.Position >= cursor.Length - 1) cursor.Move(-cursor.Length);
        StopVoice();
        Speed(0);
        SetButton(play, "Pause auto-scroll", "\uE769", true);
        paced.Start();
    }

    private void StopPace()
    {
        paced.Stop();
        SetButton(play, "Start auto-scroll", "\uE768", true);
    }

    private void ToggleVoice()
    {
        if (listening) { StopVoice(); Render(); return; }
        if (cursor.Length == 0) { micStatus.Text = "Add a script first"; return; }
        StopPace();
        var run = ++speechSession;
        listening = true;
        SetButton(voice, "Stop voice tracking", "\uE720", true);
        micStatus.Text = "Starting microphone.";
        try { speech.Start((kind, text) => Dispatcher.InvokeAsync(() => { if (run == speechSession) OnVoice(kind, text); })); }
        catch (Exception error) { StopVoice(); micStatus.Text = error.Message; }
    }

    private void StopVoice()
    {
        speechSession++;
        speech.Stop();
        listening = false;
        cursor.ResetPreview();
        SetButton(voice, "Start voice tracking", "\uE720", false);
        micStatus.Text = "Microphone off";
    }

    private void OnVoice(string kind, string text)
    {
        switch (kind)
        {
            case "Ready": micStatus.Text = "Listening locally � " + text; break;
            case "Partial": cursor.Follow(text, false); Render(); break;
            case "Final": cursor.Follow(text, true); Render(); break;
            case "Reset": cursor.ResetPreview(); Render(); break;
            case "Error": StopVoice(); micStatus.Text = text; break;
            case "Stopped": StopVoice(); micStatus.Text = text; break;
        }
    }

    private static void SetButton(Button button, string label, string glyph, bool active)
    {
        button.Content = Ui.Icon(glyph, 15, active ? Ui.OnAccent : Ui.LightText);
        button.Background = active ? Ui.Accent : Ui.GlassButton;
        button.ToolTip = label;
        Ui.SetAccessibleName(button, label);
    }

    private int EndOfLine(int start)
    {
        var capacity = Math.Max(20, (int)((DefaultWidth - 65) / (fontSize * 0.55)));
        var end = start;
        var used = 0;
        while (end < cursor.Length && (end == start || used + cursor[end].Length <= capacity))
        {
            used += cursor[end].Length + 1;
            end++;
        }
        return end;
    }

    private void MoveLine(int direction)
    {
        if (direction == 1) cursor.Move(EndOfLine(cursor.VisiblePosition) - cursor.Position);
        else cursor.Move(-Math.Min(cursor.Position, 8));
        Render();
    }

    private void Render()
    {
        current.FontSize = fontSize;
        upcoming.FontSize = Math.Max(15, fontSize - 3);
        current.Inlines.Clear();
        if (cursor.Length == 0)
        {
            current.Inlines.Add(new Run("Paste or import a script"));
            upcoming.Text = string.Empty;
            return;
        }
        var start = cursor.VisiblePosition;
        var end = EndOfLine(start);
        for (var i = start; i < end; i++)
        {
            var word = new Run(cursor[i] + (i + 1 < end ? " " : ""));
            if (i - start < 3)
            {
                word.Background = Ui.Brush("#625ADF");
                word.Foreground = Ui.White;
            }
            current.Inlines.Add(word);
        }
        upcoming.Text = string.Join(' ', Enumerable.Range(end, EndOfLine(end) - end).Select(i => cursor[i]));
    }
}
