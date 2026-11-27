using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace LapTab;

public partial class App : Application
{
    private Mutex? instance;
    private Forms.NotifyIcon? tray;
    private HwndSource? source;
    private DispatcherTimer? input;
    private Workspace? workspace;
    private Shelf? shelf;
    private Prompter? prompter;
    private Radial? radial;
    private bool shuttingDown, mouseWasDown, tabWasDown, escapeWasDown, canOpenWheel;
    private bool draggingFromSupportedApp;
    private Native.PixelPoint dragOrigin;
    private DateTimeOffset hideWheelAfter;
    private readonly LocalSettings settings = LocalSettings.Load();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        instance = new Mutex(true, "Local\\LapTab.EdgeGlass", out var isFirst);
        if (!isFirst)
        {
            MessageBox.Show("LapTab is already running. Open it from the Windows notification area.", "LapTab");
            Shutdown();
            return;
        }

        var converter = new ConversionService();
        shelf = new Shelf(new ShelfStore());
        prompter = new Prompter(settings);
        radial = new Radial(converter, settings, ShowResult);
        workspace = new Workspace(settings, converter, OpenWheel, ToggleShelf, TogglePrompter, Quit);
        MainWindow = workspace;
        workspace.Closing += (_, args) =>
        {
            if (shuttingDown) return;
            args.Cancel = true;
            workspace.Hide();
        };
        var hwnd = new WindowInteropHelper(workspace).EnsureHandle();
        source = HwndSource.FromHwnd(hwnd);
        source?.AddHook(HandleHotkey);
        var shelfKey = Native.RegisterHotKey(hwnd, 1, 0x4003, 'S');
        var prompterKey = Native.RegisterHotKey(hwnd, 2, 0x4003, 'P');
        workspace.SetHotkeys(shelfKey, prompterKey);
        input = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(26) };
        input.Tick += (_, _) => ReadInput();
        input.Start();
        CreateTray();
        workspace.Show();
    }

    private void CreateTray()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open LapTab", null, (_, _) => ShowWorkspace());
        menu.Items.Add("Open conversion wheel", null, (_, _) => OpenWheel());
        menu.Items.Add("Toggle shelf", null, (_, _) => ToggleShelf());
        menu.Items.Add("Toggle prompter", null, (_, _) => TogglePrompter());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quit LapTab", null, (_, _) => Quit());
        using var executableIcon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        tray = new Forms.NotifyIcon
        {
            Icon = executableIcon != null ? (System.Drawing.Icon)executableIcon.Clone() : System.Drawing.SystemIcons.Application,
            Text = "LapTab", ContextMenuStrip = menu, Visible = true
        };
        tray.DoubleClick += (_, _) => ShowWorkspace();
    }

    private void ShowWorkspace()
    {
        workspace!.Show();
        workspace.WindowState = WindowState.Normal;
        workspace.Activate();
    }

    private void ToggleShelf()
    {
        if (shelf!.IsExpanded) shelf.Collapse();
        else
        {
            prompter!.Dismiss();
            shelf.Expand(Native.At(Native.Cursor()), true);
        }
    }

    private void TogglePrompter()
    {
        if (prompter!.IsVisible) prompter.Dismiss();
        else
        {
            shelf!.HideForPrompter();
            prompter.Open(Native.At(Native.Cursor()));
        }
    }

    private void OpenWheel()
    {
        var cursor = Native.Cursor();
        radial!.Open(cursor, true);
        hideWheelAfter = DateTimeOffset.MaxValue;
    }

    private void ReadInput()
    {
        var cursor = Native.Cursor();
        var down = Native.Pressed(Native.LeftButton);
        var tab = Native.Pressed(Native.Tab);
        var escape = Native.Pressed(Native.Escape);
        var display = Native.At(cursor);

        if (!prompter!.IsVisible) shelf!.TrackEdge(cursor, display);

        if (down && !mouseWasDown)
        {
            canOpenWheel = settings.GlobalWheel;
            draggingFromSupportedApp = Native.IsDragSource();
            dragOrigin = cursor;
        }

        if (down && canOpenWheel && draggingFromSupportedApp && Native.Pressed(settings.DragModifier) &&
            (Math.Abs(cursor.X - dragOrigin.X) >= 10 || Math.Abs(cursor.Y - dragOrigin.Y) >= 10))
        {
            canOpenWheel = false;
            radial!.Open(cursor, false);
            hideWheelAfter = DateTimeOffset.MaxValue;
        }

        if (radial!.IsVisible)
        {
            if (tab && !tabWasDown) radial.ChangeBank();
            if (escape && !escapeWasDown) radial.Dismiss();
            if (!down && mouseWasDown && !radial.IsManual) hideWheelAfter = DateTimeOffset.UtcNow.AddMilliseconds(350);
            if (DateTimeOffset.UtcNow >= hideWheelAfter) radial.Dismiss();
        }

        mouseWasDown = down;
        tabWasDown = tab;
        escapeWasDown = escape;
    }

    private IntPtr HandleHotkey(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != 0x0312) return IntPtr.Zero;
        switch (wParam.ToInt32())
        {
            case 1: ToggleShelf(); break;
            case 2: TogglePrompter(); break;
            default: return IntPtr.Zero;
        }
        handled = true;
        return IntPtr.Zero;
    }

    private void ShowResult(string message, string? output)
    {
        workspace!.SetStatus(message, output);
        var notice = new Toast(message, output);
        notice.Open(Native.At(Native.Cursor()));
    }

    private void Quit()
    {
        shuttingDown = true;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        input?.Stop();
        prompter?.Dismiss();
        if (source != null)
        {
            Native.UnregisterHotKey(source.Handle, 1);
            Native.UnregisterHotKey(source.Handle, 2);
            source.RemoveHook(HandleHotkey);
        }
        if (tray != null)
        {
            tray.Visible = false;
            tray.ContextMenuStrip?.Dispose();
            tray.Dispose();
        }
        instance?.Dispose();
        base.OnExit(e);
    }
}
