using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace CatCursor.WinUI;

internal sealed class EditorSectionIcons
{
    private readonly string section;
    private readonly Canvas icon = CreateCanvas();
    private Swatch? previous;

    private readonly record struct Swatch(Color Primary, Color Secondary, Color Card, Color Text, bool Contrast);
    internal FrameworkElement View => icon;
    internal SolidColorBrush SelectedBackground { get; } = new();
    internal SolidColorBrush SelectedBorder { get; } = new();
    internal SolidColorBrush SelectedText { get; } = new();

    internal EditorSectionIcons(string section) => this.section = section;

    private static Canvas CreateCanvas()
    {
        var canvas = new Canvas { Width = 29, Height = 29, IsHitTestVisible = false };
        AutomationProperties.SetAccessibilityView(canvas, AccessibilityView.Raw);
        return canvas;
    }

    private static Color Blend(Color a, Color b, double amount)
    {
        byte Channel(byte x, byte y) => (byte)Math.Round(x + (y - x) * amount);
        return Color.FromArgb(255, Channel(a.R, b.R), Channel(a.G, b.G), Channel(a.B, b.B));
    }

    private static double Brightness(Color c) => (.2126 * c.R + .7152 * c.G + .0722 * c.B) / 255;

    private static Color Edge(Color fill, Color background)
    {
        double difference = Math.Abs(Brightness(fill) - Brightness(background));
        return difference < .34 ? Blend(fill, Brightness(background) > .5 ? Colors.Black : Colors.White, .58)
            : Blend(fill, background, .20);
    }

    internal void Update(global::Style style, Palette palette)
    {
        var (baseHex, detailHex) = section switch
        {
            "coat" => (style.fur, style.fur2),
            "face" => (style.eye, style.pupil),
            "shape" => (style.fur, style.inner),
            "accessories" => (style.accessory == global::Accessory.none ? style.fur : style.accessoryColor, style.fur),
            "outline" => (style.outline, style.fur),
            "actions" => (style.accent, style.fur),
            _ => throw new ArgumentOutOfRangeException(nameof(section)),
        };
        bool contrast = palette.HighContrast;
        var card = palette.Card.Color;
        var text = palette.Text.Color;
        var primary = contrast ? text : EditorArtwork.Hex(baseHex);
        var secondary = contrast ? card : EditorArtwork.Hex(detailHex);
        var current = new Swatch(primary, secondary, card, text, contrast);
        if (previous == current)
            return;
        previous = current;

        var accent = section == "shape" ? secondary : primary;
        var border = Math.Abs(Brightness(accent) - Brightness(card)) < .42 ? Blend(accent, text, .55) : accent;
        SelectedBorder.Color = contrast ? text : border;
        SelectedBackground.Color = contrast ? card : Blend(card, accent, .18);
        SelectedText.Color = contrast ? text : Blend(text, border, .35);

        var edge = contrast ? text : Edge(primary, card);
        var divider = contrast ? card : Edge(primary, secondary);
        var toeEdge = contrast ? text : Edge(secondary, card);
        if (contrast && section == "actions")
            secondary = text;
        icon.Children.Clear();
        switch (section)
        {
            case "coat":
                EditorArtwork.Path(icon, "M 3,14 C 3,8.2 6.8,5.5 12,5.5 L 17,5.5 C 22.2,5.5 26,8.2 26,14 L 26,16.3 C 26,21 23,23.5 17.6,23.5 L 11.4,23.5 C 6,23.5 3,21 3,16.3 Z", primary, edge, 1.05);
                const string stripes = "M 8.6,8.7 C 6.5,12 7,15.2 8.5,18.1 M 15.1,8.4 C 13.1,11.1 13.2,14.4 14.8,17.4 M 21,9 C 19.3,11.7 19.4,14.9 20.6,17.7";
                if (!contrast && Math.Abs(Brightness(primary) - Brightness(secondary)) < .14)
                    EditorArtwork.Path(icon, stripes, null, divider, 3.2);
                EditorArtwork.Path(icon, stripes, null, secondary, 2);
                break;
            case "face":
                EditorArtwork.Ellipse(icon, 14.5, 14.5, 12.1, 12.1, primary, edge, 1);
                EditorArtwork.Ellipse(icon, 14.5, 14.5, 6.1, 8.5, secondary, divider, .8);
                EditorArtwork.Ellipse(icon, 17.3, 10.1, 2, 2.2, contrast ? primary : Colors.White);
                break;
            case "shape":
                EditorArtwork.Path(icon, "M 2.6,23 C 2,22.3 2.6,21 3.2,19.5 L 7.7,7 C 8.4,5.1 9.7,5.2 10.4,7 L 15,21 C 15.6,22.5 15,23.5 13.3,23.5 L 4.4,23.5 C 3.5,23.5 3,23.4 2.6,23 Z M 15,23 C 14.5,22.3 15,21 15.6,19.5 L 20.2,7 C 20.9,5.2 22,5.2 22.7,7 L 27.1,21 C 27.7,22.5 27.1,23.5 25.5,23.5 L 16.8,23.5 C 15.9,23.5 15.4,23.4 15,23 Z", primary, edge, 1.05);
                EditorArtwork.Path(icon, "M 6.3,21 L 9,11.6 L 12.1,21 Z M 18.7,21 L 21.4,11.6 L 24.5,21 Z", secondary, divider, .7);
                break;
            case "accessories":
                EditorArtwork.Path(icon, "M 13.8,14.5 L 4.2,8.2 C 3.1,7.4 2.3,8 2.3,9.3 L 2.3,19.9 C 2.3,21.2 3.3,21.7 4.4,21 L 13.8,14.5 Z M 15.2,14.5 L 24.8,8.2 C 25.9,7.4 26.7,8 26.7,9.3 L 26.7,19.9 C 26.7,21.2 25.7,21.7 24.6,21 L 15.2,14.5 Z", primary, edge, 1);
                EditorArtwork.Ellipse(icon, 14.5, 14.5, 3.7, 3.7, primary, divider, 1);
                break;
            case "outline":
                EditorArtwork.Ellipse(icon, 14.5, 14.5, 11.7, 11.7, primary, edge, 1);
                EditorArtwork.Ellipse(icon, 14.5, 14.5, 7.7, 7.7, secondary, divider, 1);
                break;
            case "actions":
                EditorArtwork.Ellipse(icon, 14.5, 18.3, 6.5, 5.3, primary, edge, 1);
                EditorArtwork.Ellipse(icon, 5.4, 12.2, 2.5, 3.2, secondary, toeEdge, .8);
                EditorArtwork.Ellipse(icon, 11.1, 8.9, 2.5, 3.25, secondary, toeEdge, .8);
                EditorArtwork.Ellipse(icon, 17.6, 8.9, 2.5, 3.25, secondary, toeEdge, .8);
                EditorArtwork.Ellipse(icon, 23.3, 12.2, 2.5, 3.2, secondary, toeEdge, .8);
                break;
        }
    }

    internal static FrameworkElement CreateHead(bool awake)
    {
        var icon = CreateCanvas();
        var accessibility = new AccessibilitySettings();
        var settings = new UISettings();
        void Redraw()
        {
            bool dark = icon.ActualTheme == ElementTheme.Dark;
            bool contrast = accessibility.HighContrast;
            Color ink = settings.GetColorValue(UIColorType.Foreground);
            Color paper = settings.GetColorValue(UIColorType.Background);
            icon.Children.Clear();
            Color fur = contrast ? ink : EditorArtwork.Hex(awake ? "241C20" : dark ? "4B3E41" : "65554E");
            Color eyes = contrast ? paper : EditorArtwork.Hex(awake ? "FFE7A0" : "F2DDD0");
            EditorArtwork.Path(icon, "M 4.3,15 L 5.2,5.2 L 11.6,9.3 L 17.4,9.3 L 23.8,5.2 L 24.7,15 C 24.7,21.3 20.5,24.3 14.5,24.3 C 8.5,24.3 4.3,21.3 4.3,15 Z", fur);
            if (awake)
            {
                EditorArtwork.Ellipse(icon, 10.3, 15.7, 2.45, 2.65, eyes);
                EditorArtwork.Ellipse(icon, 18.7, 15.7, 2.45, 2.65, eyes);
                EditorArtwork.Ellipse(icon, 10.6, 15.7, .85, 1.65, fur);
                EditorArtwork.Ellipse(icon, 19, 15.7, .85, 1.65, fur);
            }
            else
            {
                EditorArtwork.Path(icon, "M 7.8,15.2 Q 10,18.3 12.5,15.2 M 16.3,15.2 Q 18.9,18.3 21.3,15.2", null, eyes, 1.15);
            }
            EditorArtwork.Path(icon, "M 12.8,19.1 Q 14.5,20.8 16.1,19.1", null, eyes, .85);
        }
        icon.ActualThemeChanged += (_, _) => Redraw();
        Redraw();
        return icon;
    }
}
