using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace CatCursor.WinUI;

internal sealed class Palette
{
    internal readonly SolidColorBrush Surface = new();
    internal readonly SolidColorBrush Rail = new();
    internal readonly SolidColorBrush Card = new();
    internal readonly SolidColorBrush Stroke = new();
    internal readonly SolidColorBrush Text = new();
    internal readonly SolidColorBrush Muted = new();
    internal readonly SolidColorBrush Accent = new();
    internal readonly SolidColorBrush AccentAction = new();
    internal readonly SolidColorBrush AccentHover = new();
    internal readonly SolidColorBrush AccentPressed = new();
    internal readonly SolidColorBrush OnAccent = new();
    internal readonly SolidColorBrush Active = new();
    internal readonly SolidColorBrush NavigationActive = new();
    internal readonly SolidColorBrush Hover = new();
    internal readonly SolidColorBrush Halo = new();
    internal readonly SolidColorBrush Sparkle = new();
    internal readonly SolidColorBrush Shine = new();
    internal readonly SolidColorBrush Danger = new();
    internal readonly SolidColorBrush DangerPressed = new();
    internal readonly SolidColorBrush OnDanger = new();
    internal readonly LinearGradientBrush Preview = new() { StartPoint = new Point(0.35, 0), EndPoint = new Point(0.65, 1) };

    private readonly UISettings ui = new();

    internal Palette()
    {
        Preview.GradientStops.Add(new GradientStop { Offset = 0 });
        Preview.GradientStops.Add(new GradientStop { Offset = 1 });
    }

    internal bool HighContrast { get; private set; }

    internal void Update(ElementTheme theme, bool highContrast)
    {
        HighContrast = highContrast;
        bool dark = theme == ElementTheme.Dark;
        Surface.Color = Scheme(dark, 0xF7F7FB, 0x211F2A);
        Rail.Color = Scheme(dark, 0xEFEEF6, 0x2A2736);
        Card.Color = Scheme(dark, 0xFFFFFF, 0x302C3D);
        Stroke.Color = Scheme(dark, 0xE5E4ED, 0x4C455E);
        Text.Color = Scheme(dark, 0x242333, 0xF5F0FA);
        Muted.Color = Scheme(dark, 0x646377, 0xC4BACF);
        Accent.Color = Scheme(dark, 0x6852CB, 0xC2B2FF);
        AccentAction.Color = Scheme(dark, 0x6852CB, 0x825DE0);
        AccentHover.Color = Scheme(dark, 0x5E46BE, 0x7653CE);
        AccentPressed.Color = Scheme(dark, 0x5338AE, 0x6844BF);
        OnAccent.Color = Colors.White;
        Active.Color = Scheme(dark, 0xECE8FF, 0x42355D);
        NavigationActive.Color = Scheme(dark, 0xDDD8F5, 0x43365A);
        Hover.Color = Scheme(dark, 0xF0ECFB, 0x383345);
        Halo.Color = dark ? Color.FromArgb(21, 255, 255, 255) : Color.FromArgb(102, 255, 255, 255);
        Sparkle.Color = Scheme(dark, 0xAB99EA, 0xA58ADB);
        Shine.Color = Scheme(dark, 0xFFFFFF, 0xDFD5F6);
        Danger.Color = Rgb(0xC42B1C);
        DangerPressed.Color = Rgb(0xA5261A);
        OnDanger.Color = Colors.White;
        Preview.GradientStops[0].Color = Scheme(dark, 0xEAE6FF, 0x3A2E50);
        Preview.GradientStops[1].Color = Scheme(dark, 0xF5F1FF, 0x2E263E);

        if (!highContrast)
            return;

        var foreground = ui.GetColorValue(UIColorType.Foreground);
        var background = ui.GetColorValue(UIColorType.Background);
        foreach (var brush in new[] { Surface, Rail, Card, Active, NavigationActive, Hover, AccentAction, AccentHover, AccentPressed, Danger, DangerPressed })
            brush.Color = background;
        foreach (var brush in new[] { Stroke, Text, Muted, Accent, OnAccent, OnDanger })
            brush.Color = foreground;
        Halo.Color = Colors.Transparent;
        Sparkle.Color = Colors.Transparent;
        Shine.Color = Colors.Transparent;
        Preview.GradientStops[0].Color = background;
        Preview.GradientStops[1].Color = background;
    }

    private static Color Scheme(bool dark, uint light, uint night) => Rgb(dark ? night : light);

    private static Color Rgb(uint value) => Color.FromArgb(255, (byte)(value >> 16), (byte)(value >> 8), (byte)value);
}
