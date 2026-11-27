using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LapTab;

internal enum ClipKind { File, Image, Link, Note }

internal sealed record Clip(Guid Id, ClipKind Kind, string Title, string Value, bool Pinned = false, bool Managed = false);

internal sealed class ShelfStore
{
    private readonly string assets = Path.Combine(LocalSettings.Root, "Shelf");
    public List<Clip> Items { get; } = LocalSettings.Read<List<Clip>>("pins.json") ?? [];

    public void Save() => LocalSettings.Write("pins.json", Items.Where(x => x.Pinned).ToArray());

    public Clip Store(BitmapSource image)
    {
        Directory.CreateDirectory(assets);
        var id = Guid.NewGuid();
        var path = Path.Combine(assets, id.ToString("N") + ".png");
        using var stream = File.Open(path, FileMode.CreateNew);
        ConversionService.Encode(image, new PngBitmapEncoder(), stream);
        return new Clip(id, ClipKind.Image, "Image", path, Managed: true);
    }

    public void DeleteManaged(Clip clip)
    {
        if (!clip.Managed) return;
        var expected = Path.Combine(assets, clip.Id.ToString("N") + ".png");
        if (!string.Equals(clip.Value, expected, StringComparison.OrdinalIgnoreCase)) return;
        try { File.Delete(expected); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

internal sealed class Shelf : Window
{
    private const int Gap = 3;
    private const double CollapsedWidth = 112, CollapsedHeight = 26, ExpandedWidth = 860, ExpandedHeight = 113, EditHeight = 195;
    private readonly ShelfStore store;
    private readonly Border glass;
    private readonly TextBlock status = Ui.Text(string.Empty, 11, Ui.Faded);
    private readonly StackPanel clips = new() { Orientation = Orientation.Horizontal };
    private readonly Dictionary<Guid, BitmapSource?> previews = [];
    private readonly TextBox editor = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 54, Padding = new Thickness(6), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Button clear;
    private readonly DockPanel expanded;
    private readonly StackPanel editPanel;
    private readonly Button handle;
    private Native.Display monitor;
    private DateTimeOffset lastNear;
    private DateTimeOffset suppressUntil;
    private bool movingClip, editing, manual, receiving;

    public bool IsExpanded { get; private set; }

    public Shelf(ShelfStore store)
    {
        this.store = store;
        Title = "LapTab Shelf";
        Width = CollapsedWidth;
        Height = CollapsedHeight;
        Topmost = true;
        ShowActivated = false;
        ShowInTaskbar = false;
        AllowsTransparency = true;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Background = Brushes.Transparent;
        AllowDrop = true;
        UseLayoutRounding = true;
        handle = Ui.Button("Shelf", () => Expand(Native.At(Native.Cursor()), true), true);
        handle.Background = Brushes.Transparent;
        handle.FontSize = 11;
        handle.MinHeight = 22;
        handle.Padding = new Thickness(8, 1, 8, 1);
        handle.ToolTip = "Expand LapTab Shelf";
        glass = Ui.Glass(handle, 13);
        Content = glass;

        expanded = new DockPanel { Margin = new Thickness(12, 8, 12, 8) };
        var bottom = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var collapse = Ui.Button("Collapse shelf", Collapse, true, "\uE70E");
        collapse.MinHeight = 22;
        collapse.Padding = new Thickness(6, 1, 6, 1);
        DockPanel.SetDock(collapse, Dock.Right);
        bottom.Children.Add(collapse);
        bottom.Children.Add(status);
        DockPanel.SetDock(bottom, Dock.Bottom);
        expanded.Children.Add(bottom);

        editPanel = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 7, 0, 0) };
        Ui.SetAccessibleName(editor, "Quick note");
        var noteRow = new DockPanel();
        var buttons = Ui.Row(Ui.Button("Save note", SaveNote, true, primary: true), Ui.Button("Cancel", EndEdit, true));
        buttons.VerticalAlignment = VerticalAlignment.Center;
        buttons.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(buttons, Dock.Right);
        noteRow.Children.Add(buttons);
        noteRow.Children.Add(editor);
        editPanel.Children.Add(noteRow);
        DockPanel.SetDock(editPanel, Dock.Bottom);
        expanded.Children.Add(editPanel);

        clear = Ui.Button("Clear unpinned", ClearUnpinned, true);
        var actions = Ui.Row(Ui.Button("+ Note", StartEdit, true, primary: true), Ui.Button("Paste", Paste, true), clear);
        actions.VerticalAlignment = VerticalAlignment.Center;
        actions.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(actions, Dock.Right);
        expanded.Children.Add(actions);
        var scroller = new ScrollViewer { Content = clips, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, CanContentScroll = false };
        scroller.PreviewMouseWheel += (_, e) =>
        {
            if (scroller.ScrollableWidth > 0) { scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset - e.Delta); e.Handled = true; }
        };
        expanded.Children.Add(scroller);

        DragEnter += ShowDrop;
        DragOver += ShowDrop;
        DragLeave += (_, _) => { receiving = false; glass.BorderBrush = Ui.GlassEdge; };
        Drop += (_, e) =>
        {
            receiving = false;
            glass.BorderBrush = Ui.GlassEdge;
            if (movingClip) { e.Effects = DragDropEffects.None; return; }
            try { e.Effects = Add(e.Data) ? DragDropEffects.Copy : DragDropEffects.None; }
            catch (Exception error) { status.Text = "Could not add to shelf. " + error.Message; e.Effects = DragDropEffects.None; }
            e.Handled = true;
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (editing) EndEdit(); else Collapse();
            e.Handled = true;
        };
        Closed += (_, _) => { foreach (var item in store.Items.Where(x => !x.Pinned)) store.DeleteManaged(item); };
    }

    public void TrackEdge(Native.PixelPoint cursor, Native.Display display)
    {
        var now = DateTimeOffset.UtcNow;
        if (IsExpanded)
        {
            if (Native.Bounds(this).Contains(cursor) || movingClip || receiving || editing) lastNear = now;
            if (!manual && now - lastNear > TimeSpan.FromMilliseconds(670)) Collapse();
            return;
        }

        if (!IsVisible || display.Handle != monitor.Handle || !display.Work.Equals(monitor.Work) || display.Scale != monitor.Scale)
        {
            monitor = display;
            Place();
            if (!IsVisible) { Show(); Place(); }
        }
        var center = (display.Work.Left + display.Work.Right) / 2;
        if (now >= suppressUntil && cursor.Y >= display.Work.Top && cursor.Y <= display.Work.Top + 27 * display.Scale && Math.Abs(cursor.X - center) < CollapsedWidth * display.Scale / 2)
            Expand(display, false);
    }

    public void Expand(Native.Display display, bool keepOpen)
    {
        monitor = display;
        lastNear = DateTimeOffset.UtcNow;
        IsExpanded = true;
        manual = keepOpen;
        glass.Child = expanded;
        Refresh();
        Place();
        if (!IsVisible) { Show(); Place(); }
    }

    public void Collapse()
    {
        editing = false;
        editor.Clear();
        editPanel.Visibility = Visibility.Collapsed;
        IsExpanded = false;
        manual = false;
        receiving = false;
        suppressUntil = DateTimeOffset.UtcNow.AddMilliseconds(850);
        glass.Child = handle;
        Place();
    }

    public void HideForPrompter() { Collapse(); Hide(); }

    private void Place()
    {
        if (monitor.Handle == IntPtr.Zero) monitor = Native.At(Native.Cursor());
        var width = IsExpanded ? Math.Min(ExpandedWidth, Math.Max(320, monitor.Work.Width / monitor.Scale - 20)) : CollapsedWidth;
        Native.Place(this, monitor, width, IsExpanded ? editing ? EditHeight : ExpandedHeight : CollapsedHeight, top: Gap);
    }

    private void ShowDrop(object sender, DragEventArgs e)
    {
        var valid = !movingClip && (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText) ||
            e.Data.GetDataPresent(DataFormats.Bitmap) || e.Data.GetDataPresent("UniformResourceLocatorW") || e.Data.GetDataPresent("text/uri-list"));
        receiving = valid;
        if (valid && !IsExpanded) Expand(Native.At(Native.Cursor()), false);
        glass.BorderBrush = valid ? Ui.Accent : Ui.GlassEdge;
        e.Effects = valid ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private bool Add(IDataObject data)
    {
        var files = DropContent.Files(data);
        if (files.Length > 0)
        {
            store.Items.AddRange(files.Select(path => new Clip(Guid.NewGuid(), ConversionService.IsImage(path) ? ClipKind.Image : ClipKind.File, Path.GetFileName(path), path)));
        }
        else if (DropContent.Image(data) is { } image) store.Items.Add(store.Store(image));
        else if (DropContent.Text(data) is { } text && !string.IsNullOrWhiteSpace(text))
        {
            text = text.Trim();
            var isLink = Uri.TryCreate(text, UriKind.Absolute, out var url) && (url.Scheme == "http" || url.Scheme == "https");
            store.Items.Add(new Clip(Guid.NewGuid(), isLink ? ClipKind.Link : ClipKind.Note,
                isLink ? url!.Host : text.Split('\n')[0].Trim(), text));
        }
        else return false;
        Refresh();
        return true;
    }

    private void Paste()
    {
        try
        {
            if (Clipboard.GetDataObject() is not { } data || !Add(data)) status.Text = "Copy an image, file, link or text first.";
        }
        catch (Exception error) { status.Text = "Could not paste. " + error.Message; }
    }

    private void StartEdit()
    {
        editing = true;
        editPanel.Visibility = Visibility.Visible;
        Place();
        Activate();
        editor.Focus();
    }

    private void SaveNote()
    {
        var text = editor.Text.Trim();
        if (text.Length == 0) { status.Text = "Enter a note first."; editor.Focus(); return; }
        store.Items.Add(new Clip(Guid.NewGuid(), ClipKind.Note, text.Split('\n')[0].Trim(), text));
        EndEdit();
        Refresh();
    }

    private void EndEdit()
    {
        editing = false;
        editor.Clear();
        editPanel.Visibility = Visibility.Collapsed;
        Place();
    }

    private void SavePins(string success)
    {
        try { store.Save(); status.Text = success; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { status.Text = "Could not save pinned items. " + error.Message; }
    }

    private void ClearUnpinned()
    {
        foreach (var item in store.Items.Where(x => !x.Pinned).ToArray())
        {
            store.DeleteManaged(item);
            store.Items.Remove(item);
            previews.Remove(item.Id);
        }
        Refresh();
    }

    private void Refresh()
    {
        clips.Children.Clear();
        clear.IsEnabled = store.Items.Any(x => !x.Pinned);
        foreach (var clip in store.Items.OrderByDescending(x => x.Pinned)) clips.Children.Add(Card(clip));
        if (store.Items.Count == 0)
        {
            var empty = Ui.Text("Drop files, images, links or text", 14, Ui.Faded, true);
            empty.Margin = new Thickness(9, 0, 0, 0);
            clips.Children.Add(empty);
        }
        status.Text = store.Items.Count == 0 ? "Pin items to keep them between sessions" : $"{store.Items.Count(x => x.Pinned)} pinned  �  Drag a clipping into another app";
    }

    private FrameworkElement Card(Clip clip)
    {
        var pinLabel = clip.Pinned ? "Unpin " + clip.Title : "Pin " + clip.Title;
        var image = Preview(clip);
        var card = new Grid { Width = image != null ? 118 : 141, Height = 60, Margin = new Thickness(0, 0, 8, 0) };
        var border = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Background = Ui.GlassButton,
            BorderBrush = clip.Pinned ? Ui.Accent : Ui.Brush("#737B97"), Cursor = Cursors.Hand };
        if (image != null)
        {
            border.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        }
        else
        {
            var copy = new StackPanel { Margin = new Thickness(8, 8, 29, 4) };
            var title = Ui.Text(clip.Title, 12, Ui.White, true);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            copy.Children.Add(title);
            var detail = Ui.Text(clip.Kind switch { ClipKind.File => Path.GetExtension(clip.Value).TrimStart('.').ToUpperInvariant(), ClipKind.Link => clip.Value, ClipKind.Image => "Image", _ => "Text note" }, 10, Ui.Faded);
            detail.TextTrimming = TextTrimming.CharacterEllipsis;
            copy.Children.Add(detail);
            border.Child = copy;
        }
        card.Children.Add(border);
        var pin = Ui.Button(pinLabel, () => TogglePin(clip), true, "\uE718", primary: clip.Pinned);
        pin.HorizontalAlignment = HorizontalAlignment.Right;
        pin.VerticalAlignment = VerticalAlignment.Top;
        pin.Margin = new Thickness(0, 3, 3, 0);
        pin.Padding = new Thickness(4, 1, 4, 1);
        pin.MinHeight = 21;
        pin.MinWidth = 21;
        ((TextBlock)pin.Content).FontSize = 10;
        card.Children.Add(pin);
        Ui.SetAccessibleName(border, clip.Title);
        border.ToolTip = clip.Value.Length > 400 ? clip.Value[..400] + "." : clip.Value;
        var start = new Point();
        var armed = false;
        border.PreviewMouseLeftButtonDown += (_, e) => { start = e.GetPosition(border); armed = true; };
        border.PreviewMouseLeftButtonUp += (_, _) => armed = false;
        border.PreviewMouseMove += (_, e) =>
        {
            if (!armed || movingClip || e.LeftButton != MouseButtonState.Pressed) return;
            var distance = e.GetPosition(border) - start;
            if (Math.Abs(distance.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(distance.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            armed = false;
            try { movingClip = true; DragDrop.DoDragDrop(border, Package(clip, image), DragDropEffects.Copy); }
            catch (Exception error) { status.Text = "Could not drag item. " + error.Message; }
            finally { movingClip = false; lastNear = DateTimeOffset.UtcNow; }
        };
        var menu = new ContextMenu();
        var copyClip = new MenuItem { Header = "Copy" };
        copyClip.Click += (_, _) =>
        {
            try { Clipboard.SetDataObject(Package(clip, image), true); status.Text = "Copied " + clip.Title; }
            catch (Exception error) { status.Text = "Could not copy item. " + error.Message; }
        };
        var remove = new MenuItem { Header = "Remove from shelf" };
        remove.Click += (_, _) => Remove(clip);
        menu.Items.Add(copyClip); menu.Items.Add(remove);
        border.ContextMenu = menu;
        return card;
    }

    private BitmapSource? Preview(Clip clip)
    {
        if (clip.Kind != ClipKind.Image) return null;
        if (previews.TryGetValue(clip.Id, out var cached)) return cached;
        BitmapSource? image = null;
        try
        {
            using var stream = File.OpenRead(clip.Value);
            var preview = new BitmapImage();
            preview.BeginInit();
            preview.CacheOption = BitmapCacheOption.OnLoad;
            preview.DecodePixelWidth = 220;
            preview.StreamSource = stream;
            preview.EndInit();
            preview.Freeze();
            image = preview;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or COMException) { }
        previews[clip.Id] = image;
        return image;
    }

    private static DataObject Package(Clip clip, BitmapSource? preview)
    {
        var data = new DataObject();
        if (clip.Kind is ClipKind.File or ClipKind.Image)
        {
            if (!File.Exists(clip.Value)) throw new FileNotFoundException("The original file is unavailable.");
            data.SetData(DataFormats.FileDrop, new[] { clip.Value });
            if (preview != null)
            {
                using var stream = File.OpenRead(clip.Value);
                data.SetImage(ConversionService.Decode(stream));
            }
            return data;
        }
        data.SetText(clip.Value);
        if (clip.Kind == ClipKind.Link) data.SetData("UniformResourceLocatorW", new MemoryStream(Encoding.Unicode.GetBytes(clip.Value + "\0")));
        return data;
    }

    private void TogglePin(Clip clip)
    {
        var index = store.Items.IndexOf(clip);
        store.Items[index] = clip with { Pinned = !clip.Pinned };
        Refresh();
        SavePins(clip.Pinned ? "Unpinned " + clip.Title : "Pinned " + clip.Title);
    }

    private void Remove(Clip clip)
    {
        store.Items.Remove(clip);
        previews.Remove(clip.Id);
        Refresh();
        SavePins("Removed " + clip.Title);
        store.DeleteManaged(clip);
    }
}
