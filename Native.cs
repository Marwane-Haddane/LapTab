using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace LapTab;

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct PixelPoint { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PixelRect
    {
        public int Left, Top, Right, Bottom;
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
        public readonly bool Contains(PixelPoint p) => p.X >= Left && p.X < Right && p.Y >= Top && p.Y < Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public PixelRect Screen, Work; public uint Flags; }

    internal readonly record struct Display(IntPtr Handle, PixelRect Work, double Scale);

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out PixelPoint point);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(PixelPoint point, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out PixelRect rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int virtualKey);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder className, int limit);
    [DllImport("user32.dll", SetLastError = true)] internal static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint virtualKey);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetWindowDisplayAffinity(IntPtr window, out uint affinity);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    public const int LeftButton = 1, Tab = 9, Escape = 27;

    public static bool Pressed(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    public static PixelPoint Cursor()
    {
        GetCursorPos(out var cursor);
        return cursor;
    }

    public static Display At(PixelPoint point)
    {
        var monitor = MonitorFromPoint(point, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        GetMonitorInfo(monitor, ref info);
        var scale = GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1;
        return new Display(monitor, info.Work, scale);
    }

    public static void Place(Window window, Display display, double width, double height, PixelPoint? cursor = null, double top = 3)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        var w = Math.Min(display.Work.Width, (int)Math.Ceiling(width * display.Scale));
        var h = Math.Min(display.Work.Height, (int)Math.Ceiling(height * display.Scale));
        var x = (cursor?.X ?? (display.Work.Left + display.Work.Right) / 2) - w / 2;
        var y = cursor is { } point ? point.Y - h / 2 : display.Work.Top + (int)(top * display.Scale);
        SetWindowPos(handle, new IntPtr(-1), Math.Clamp(x, display.Work.Left, display.Work.Right - w),
            Math.Clamp(y, display.Work.Top, display.Work.Bottom - h), w, h, 0x0010 | 0x0200);
    }

    public static PixelRect Bounds(Window window)
    {
        GetWindowRect(new WindowInteropHelper(window).Handle, out var rect);
        return rect;
    }

    public static bool IsDragSource()
    {
        var handle = GetForegroundWindow();
        var name = new StringBuilder(256);
        GetClassName(handle, name, name.Capacity);
        if (name.ToString() is "CabinetWClass" or "ExploreWClass" or "WorkerW" or "Progman") return true;
        GetWindowThreadProcessId(handle, out var id);
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById((int)id);
            return process.ProcessName is "chrome" or "msedge" or "firefox" or "brave";
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    public static bool ExcludeCapture(Window window, bool exclude)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        var affinity = exclude ? 0x11u : 0u;
        if (!SetWindowDisplayAffinity(handle, affinity)) return false;
        // The getter is only available on layered windows. For a regular window, use the setter result.
        return !GetWindowDisplayAffinity(handle, out var current) || current == affinity;
    }

    public static void RoundWindow(Window window)
    {
        var preference = 2;
        DwmSetWindowAttribute(new WindowInteropHelper(window).EnsureHandle(), 33, ref preference, sizeof(int));
    }
}
