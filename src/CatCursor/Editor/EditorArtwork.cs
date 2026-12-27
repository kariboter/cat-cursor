using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace CatCursor.WinUI;

internal static class EditorArtwork
{
    internal static readonly Color Raspberry = Hex("C23A54");
    internal static readonly Color RaspberryDarkTheme = Hex("E47791");

    internal static Canvas Yarn(Color fill, bool plain = false, bool highContrast = false, Color? contrastInk = null)
    {
        var art = new Canvas { Width = 24, Height = 24, IsHitTestVisible = false };
        Color ink = contrastInk ?? Colors.White;
        Color rim = highContrast ? ink : Color.FromArgb(72, 0, 0, 0);
        Ellipse(art, 12, 12, 11, 11, fill, rim, 1);
        if (!plain)
        {
            Color shadow = highContrast ? ink : Color.FromArgb(64, 0, 0, 0);
            Color light = highContrast ? ink : Color.FromArgb(145, 255, 255, 255);
            Path(art, "M 8,2.4 Q 4.5,10 9.2,21.8 M 15.9,3.2 Q 10.1,10.5 14.8,22", null, shadow, 1.15);
            Path(art, "M 3.2,8.5 Q 11.9,3.5 20.1,7.8 M 2.3,12.7 Q 12.1,7.3 21.6,12.2 M 4,17.1 Q 12.4,11.8 20.5,16.9", null, light, 1.2);
        }
        return art;
    }

    internal static Ellipse Ellipse(Canvas canvas, double x, double y, double radiusX, double radiusY,
        Color fill, Color? stroke = null, double thickness = 0)
    {
        var art = new Ellipse { Width = radiusX * 2, Height = radiusY * 2, Fill = new SolidColorBrush(fill) };
        if (stroke is Color outline)
        {
            art.Stroke = new SolidColorBrush(outline);
            art.StrokeThickness = thickness;
        }
        Canvas.SetLeft(art, x - radiusX);
        Canvas.SetTop(art, y - radiusY);
        canvas.Children.Add(art);
        return art;
    }

    internal static void Path(Canvas canvas, string data, Color? fill, Color? stroke = null, double thickness = 0)
    {
        var path = new Path { Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), data) };
        if (fill is Color area)
            path.Fill = new SolidColorBrush(area);
        if (stroke is Color line)
        {
            path.Stroke = new SolidColorBrush(line);
            path.StrokeThickness = thickness;
            path.StrokeStartLineCap = PenLineCap.Round;
            path.StrokeEndLineCap = PenLineCap.Round;
            path.StrokeLineJoin = PenLineJoin.Round;
        }
        canvas.Children.Add(path);
    }

    internal static Color Hex(string hex) => TryHex(hex, out Color color) ? color : Colors.Black;

    internal static bool TryHex(string? hex, out Color color)
    {
        ReadOnlySpan<char> digits = hex.AsSpan().Trim();
        if (digits.Length == 7 && digits[0] == '#')
            digits = digits[1..];
        if (digits.Length == 6 && uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint value))
        {
            color = Color.FromArgb(255, (byte)(value >> 16), (byte)(value >> 8), (byte)value);
            return true;
        }
        color = Colors.Black;
        return false;
    }

    internal static string Hex(Color color) => $"{color.R:X2}{color.G:X2}{color.B:X2}";
}
