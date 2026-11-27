using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace LapTab;

internal static class Ui
{
    public static readonly Brush White = Brushes.White;
    public static readonly Brush Ink = Brush("#191D2A");
    public static readonly Brush Muted = Brush("#596177");
    public static readonly Brush Frost = Brush("#F6F7FD");
    public static readonly Brush Accent = Brush("#A8ADFF");
    public static readonly Brush OnAccent = Brush("#242354");
    public static readonly Brush LightText = Brush("#EFF1FF");
    public static readonly Brush Faded = Brush("#B4B9D1");
    public static readonly Brush GlassEdge = Brush("#7D88B1");
    public static readonly Brush GlassButton = Brush("#41465B");

    public static Brush Brush(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    public static TextBlock Text(string text, double size, Brush? foreground = null, bool strong = false) => new()
    {
        Text = text, FontSize = size, Foreground = foreground ?? Ink,
        FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center
    };

    public static TextBlock Icon(string glyph, double size, Brush? foreground = null)
    {
        var icon = Text(glyph, size, foreground);
        icon.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        return icon;
    }

    public static Button Button(string label, Action action, bool dark = false, string? glyph = null, bool primary = false)
    {
        var button = new Button { Style = (Style)Application.Current.FindResource("LapButton") };
        AutomationProperties.SetName(button, label);
        var foreground = dark ? primary ? OnAccent : LightText : Brush("#383AC7");
        button.Content = glyph == null ? Text(label, 13, foreground, true) : Icon(glyph, 15, foreground);
        if (glyph != null)
        {
            button.ToolTip = label;
            button.Padding = new Thickness(9, 6, 9, 6);
            button.MinWidth = 33;
        }
        if (dark)
        {
            button.Foreground = primary ? OnAccent : LightText;
            button.Background = primary ? Accent : GlassButton;
        }
        button.Click += (_, _) => action();
        return button;
    }

    public static Border Glass(UIElement child, int radius = 17) => new()
    {
        Child = child,
        Background = new LinearGradientBrush(Color.FromArgb(249, 49, 53, 72), Color.FromArgb(250, 25, 28, 42), 90),
        BorderBrush = GlassEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(radius),
        UseLayoutRounding = true
    };

    public static StackPanel Row(params UIElement[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var child in children)
        {
            if (child is FrameworkElement element && row.Children.Count > 0)
                element.Margin = new Thickness(8, element.Margin.Top, element.Margin.Right, element.Margin.Bottom);
            row.Children.Add(child);
        }
        return row;
    }

    public static void SetAccessibleName(DependencyObject element, string name) => AutomationProperties.SetName(element, name);
}
