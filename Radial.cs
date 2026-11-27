using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using ShapePath = System.Windows.Shapes.Path;

namespace LapTab;

internal sealed class Radial : Window
{
    private const double Size = 344, Outer = 146, Inner = 54;
    private static readonly Point Center = new(172, 164);
    private readonly ConversionService converter;
    private readonly LocalSettings settings;
    private readonly Action<string, string?> report;
    private readonly Canvas canvas = new() { Width = Size, Height = Size, Background = Ui.Brush("#01000000") };
    private readonly List<(Operation Operation, ShapePath Shape, TextBlock Label, TextBlock Icon)> slices = [];
    private string[] inputs = [];
    private BitmapSource? image;
    private Uri? url;
    private bool secondary;
    private Operation? hovered;
    private DateTimeOffset hoveredSince;

    public bool IsManual { get; private set; }

    public Radial(ConversionService converter, LocalSettings settings, Action<string, string?> report)
    {
        this.converter = converter;
        this.settings = settings;
        this.report = report;
        Title = "LapTab Convert";
        Width = Height = Size;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        AllowDrop = true;
        Content = canvas;
        DragEnter += ReadPayload;
        DragOver += UpdateDropTarget;
        DragLeave += (_, _) => Highlight(null);
        Drop += OnDrop;
        MouseWheel += (_, _) => ChangeBank();
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Dismiss(); };
    }

    public void Open(Native.PixelPoint cursor, bool manual)
    {
        Reset();
        IsManual = manual;
        Render();
        var display = Native.At(cursor);
        Native.Place(this, display, Size, Size, cursor);
        Show();
        Native.Place(this, display, Size, Size, cursor);
    }

    public void Dismiss()
    {
        Hide();
        Reset();
    }

    public void ChangeBank()
    {
        if (!IsVisible || inputs.Length == 0) return;
        secondary = !secondary;
        Render();
    }

    private void Reset()
    {
        inputs = [];
        image = null;
        url = null;
        secondary = false;
        hovered = null;
    }

    private void ReadPayload(object sender, DragEventArgs e)
    {
        Reset();
        try
        {
            inputs = DropContent.Files(e.Data);
            if (inputs.Length == 0)
            {
                image = DropContent.Image(e.Data);
                if (image != null) inputs = ["Dragged image.png"];
                else if ((url = DropContent.WebImage(e.Data)) != null) inputs = ["Web image" + System.IO.Path.GetExtension(url.AbsolutePath)];
            }
        }
        catch (System.Runtime.InteropServices.COMException) { }
        Render();
        UpdateDropTarget(sender, e);
    }

    private void UpdateDropTarget(object sender, DragEventArgs e)
    {
        var operation = At(e.GetPosition(canvas));
        if (operation == Operation.More && hovered == Operation.More && DateTimeOffset.UtcNow - hoveredSince > TimeSpan.FromMilliseconds(470))
        {
            ChangeBank();
            operation = null;
        }
        Highlight(operation);
        e.Effects = operation is null or Operation.More ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        var operation = At(e.GetPosition(canvas));
        if (operation == Operation.More)
        {
            Dismiss();
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }
        if (operation == null || inputs.Length == 0) { Dismiss(); e.Effects = DragDropEffects.None; return; }
        var files = inputs;
        var bitmap = image;
        var remote = url;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
        Dismiss();
        report("Processing " + operation.Value.Label() + ".", null);
        string? temporary = null;
        try
        {
            var folder = settings.OutputFolder;
            if (bitmap != null || remote != null)
            {
                temporary = Directory.CreateTempSubdirectory("LapTab-").FullName;
                var sourcePath = System.IO.Path.Combine(temporary, files[0]);
                if (bitmap != null)
                {
                    using var stream = File.Create(sourcePath);
                    ConversionService.Encode(bitmap, new PngBitmapEncoder(), stream);
                }
                else await DropContent.FetchImage(remote!, sourcePath);
                files = [sourcePath];
                folder ??= KnownFolders.PathFor(new Guid("374DE290-123F-4565-9164-39C4925E467B"));
                folder ??= Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                folder = Directory.CreateDirectory(folder).FullName;
            }
            var outputs = await converter.Run(files, operation.Value, folder);
            report(ConversionService.Success(outputs), outputs[0]);
        }
        catch (Exception error) { report(ConversionService.Failure(error), null); }
        finally
        {
            if (temporary != null)
                try { Directory.Delete(temporary, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private Operation? At(Point point)
    {
        var offset = point - Center;
        if (slices.Count == 0 || offset.Length < Inner + 3 || offset.Length > Outer) return null;
        var step = 360.0 / slices.Count;
        var angle = (Math.Atan2(offset.Y, offset.X) * 180 / Math.PI + 450 + step / 2) % 360;
        var index = (int)(angle / step);
        return angle % step is < 1.8 || angle % step > step - 1.8 ? null : slices[index].Operation;
    }

    private void Render()
    {
        canvas.Children.Clear();
        slices.Clear();
        hovered = null;
        var operations = converter.Options(inputs, secondary).ToList();
        if (inputs.Length > 0 && !secondary && operations.Count == 0) operations.Add(Operation.Zip);
        if (operations.Count > 0 && (secondary || operations.Count != 1 || operations[0] != Operation.Zip)) operations.Add(Operation.More);
        var count = operations.Count;
        if (count == 0)
        {
            Add(new Ellipse { Width = Outer * 2, Height = Outer * 2, Fill = Ui.Brush("#DDE8EBF8"), Stroke = Ui.White, StrokeThickness = 2 }, Center.X, Center.Y);
        }
        for (var i = 0; i < count; i++)
        {
            var operation = operations[i];
            var step = 360.0 / count;
            var angle = -90 + i * step;
            var half = Math.Min(step / 2 - 1.8, 178.0);
            var shape = new ShapePath { Data = Slice(angle - half, angle + half), Stroke = Ui.White, StrokeThickness = 1.3 };
            canvas.Children.Add(shape);
            var anchor = Polar((Inner + Outer) / 2 + 4, angle);
            var name = operation.Label().Replace("Merge PDF", "Merge\nPDF").Replace("Remove solid BG", "Remove\nsolid BG");
            var text = Ui.Text(name, count >= 6 ? 12 : 14, Ui.Ink, true);
            text.TextAlignment = TextAlignment.Center;
            var icon = Ui.Icon(operation.Icon(), 17);
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            icon.Margin = new Thickness(0, 0, 0, 4);
            var panel = new StackPanel { IsHitTestVisible = false };
            panel.Children.Add(icon);
            panel.Children.Add(text);
            Add(panel, anchor.X, anchor.Y);
            slices.Add((operation, shape, text, icon));
        }
        var hub = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var hubText = Ui.Text(inputs.Length > 0 ? inputs.Length.ToString() : "Convert", inputs.Length > 0 ? 26 : 16, Ui.Ink, true);
        hubText.TextAlignment = TextAlignment.Center;
        hub.Children.Add(hubText);
        var hint = inputs.Length == 0 ? "Drop files here" : inputs.All(ConversionService.IsImage) ? (inputs.Length == 1 ? "image" : "images") : (inputs.Length == 1 ? "file" : "files");
        var sub = Ui.Text(hint, inputs.Length > 0 ? 13 : 11, Ui.Muted);
        sub.TextAlignment = TextAlignment.Center;
        hub.Children.Add(sub);
        Add(new Border { Width = Inner * 2, Height = Inner * 2, CornerRadius = new CornerRadius(Inner), Background = Ui.Frost, BorderBrush = Ui.White, BorderThickness = new Thickness(2), Child = hub }, Center.X, Center.Y);
        var instructions = secondary ? "Tab for formats" : inputs.Length > 0 ? "Tab for tools" : $"{settings.ModifierLabel} + drag  �  Esc to close";
        Add(new Border { Background = Ui.Frost, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 4, 10, 4), Child = Ui.Text(instructions, 11, Ui.Muted, true) }, Center.X, 327);
        Highlight(null, true);
    }

    private void Highlight(Operation? operation, bool force = false)
    {
        if (hovered == operation && !force) return;
        hovered = operation;
        hoveredSince = DateTimeOffset.UtcNow;
        foreach (var item in slices)
        {
            var active = item.Operation == operation;
            item.Shape.Fill = active ? Ui.Brush("#5A55D9") : Ui.Brush("#EEF0F7FE");
            item.Label.Foreground = active ? Ui.White : Ui.Ink;
            item.Icon.Foreground = active ? Ui.White : Ui.Muted;
        }
    }

    private void Add(FrameworkElement element, double x, double y)
    {
        element.Measure(new Size(Size, Size));
        Canvas.SetLeft(element, x - element.DesiredSize.Width / 2);
        Canvas.SetTop(element, y - element.DesiredSize.Height / 2);
        canvas.Children.Add(element);
    }

    private static Point Polar(double radius, double degrees)
    {
        var angle = degrees * Math.PI / 180;
        return new Point(Center.X + radius * Math.Cos(angle), Center.Y + radius * Math.Sin(angle));
    }

    private static StreamGeometry Slice(double start, double end)
    {
        var geometry = new StreamGeometry();
        using var path = geometry.Open();
        var large = end - start > 180;
        path.BeginFigure(Polar(Outer, start), true, true);
        path.ArcTo(Polar(Outer, end), new Size(Outer, Outer), 0, large, SweepDirection.Clockwise, true, false);
        path.LineTo(Polar(Inner, end), true, false);
        path.ArcTo(Polar(Inner, start), new Size(Inner, Inner), 0, large, SweepDirection.Counterclockwise, true, false);
        return geometry;
    }
}

internal static class KnownFolders
{
    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(in Guid id, uint flags, IntPtr token, out IntPtr path);

    public static string? PathFor(Guid id)
    {
        if (SHGetKnownFolderPath(id, 0, IntPtr.Zero, out var path) != 0) return null;
        try { return System.Runtime.InteropServices.Marshal.PtrToStringUni(path); }
        finally { System.Runtime.InteropServices.Marshal.FreeCoTaskMem(path); }
    }
}

internal sealed class Toast : Window
{
    public Toast(string message, string? output)
    {
        Title = "LapTab result";
        Width = 390;
        Height = 58;
        Topmost = true;
        ShowActivated = false;
        ShowInTaskbar = false;
        AllowsTransparency = true;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Background = Brushes.Transparent;
        var line = new DockPanel { Margin = new Thickness(12, 7, 10, 7) };
        var icon = Ui.Icon(output != null ? "\uE73E" : "\uE946", 17, output != null ? Ui.Brush("#91F3BC") : Ui.Accent);
        icon.Margin = new Thickness(0, 0, 9, 0);
        if (output != null)
        {
            var open = Ui.Button("Show file", () => { Workspace.Reveal(output); Close(); }, true, primary: true);
            DockPanel.SetDock(open, Dock.Right);
            line.Children.Add(open);
        }
        line.Children.Add(icon);
        var text = Ui.Text(message, 12, Ui.White, true);
        text.TextWrapping = TextWrapping.Wrap;
        line.Children.Add(text);
        Content = Ui.Glass(line, 12);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(output == null ? 2 : 5) };
        timer.Tick += (_, _) => Close();
        Closed += (_, _) => timer.Stop();
        Loaded += (_, _) => timer.Start();
    }

    public void Open(Native.Display display)
    {
        var top = display.Work.Height / display.Scale - 77;
        Native.Place(this, display, Width, Height, top: top);
        Show();
        Native.Place(this, display, Width, Height, top: top);
    }
}
