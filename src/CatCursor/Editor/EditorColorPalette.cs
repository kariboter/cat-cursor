using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace CatCursor.WinUI;

internal sealed class EditorColorPalette : StackPanel
{
    internal static readonly string[] Presets = ["050505", "FFFFFF", "8A5A3C", "F08A2C", "F3CB57", "D8382E", "F2A0B5", "8E4FD0", "3E86D0"];

    private readonly string label;
    private readonly Button wheel;
    private readonly Border wheelSelection;
    private readonly SolidColorBrush currentColor = new(Colors.Black);
    private readonly SolidColorBrush selection = new();
    private readonly AccessibilitySettings accessibility = new();
    private readonly UISettings uiSettings = new();
    private readonly List<Swatch> swatches = [];
    private ColorPicker? picker;
    private Flyout? flyout;
    private string value = "050505";
    private bool details;

    internal EditorColorPalette(string title, string[] defaults)
    {
        label = title;
        Spacing = 4;
        Children.Add(new TextBlock { Text = title, FontSize = 14 });
        var row = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch };
        Children.Add(row);

        var wheelArt = BuildWheel();
        (wheel, wheelSelection, _) = AddOption(row, "Произвольный цвет", wheelArt);
        wheel.Click += (_, _) => ShowPicker();

        foreach (string preset in defaults.Length == 0 ? Presets : defaults)
        {
            if (!EditorArtwork.TryHex(preset, out Color color))
                continue;

            string hex = EditorArtwork.Hex(color);
            if (swatches.Count == 9 || swatches.Any(item => item.Hex == hex))
                continue;

            var (button, marker, icon) = AddOption(row, $"Цвет #{hex}", EditorArtwork.Yarn(color));
            swatches.Add(new Swatch(button, marker, icon, hex));
            button.Click += (_, _) => Choose(color);
        }

        ActualThemeChanged += (_, _) => RefreshSwatches();
        RefreshSwatches();
        UpdateSelection();
    }

    internal string Value
    {
        get => value;
        set
        {
            if (!EditorArtwork.TryHex(value, out Color color))
                return;

            string formatted = EditorArtwork.Hex(color);
            if (this.value == formatted)
                return;
            this.value = formatted;
            currentColor.Color = color;
            UpdateSelection();
        }
    }

    internal bool ShowDetails
    {
        get => details;
        set
        {
            if (details == value)
                return;
            details = value;
            RefreshSwatches();
        }
    }

    internal event EventHandler<string>? ValueChanged;

    private void Choose(Color color)
    {
        string before = Value;
        Value = EditorArtwork.Hex(color);
        if (before != Value)
            ValueChanged?.Invoke(this, Value);
    }

    private (Button Button, Border Selection, ContentPresenter Icon) AddOption(Grid row, string name, UIElement art)
    {
        var icon = new ContentPresenter { Content = art, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var outline = new Border
        {
            Width = 30, Height = 30, BorderThickness = new Thickness(2), BorderBrush = selection,
            CornerRadius = new CornerRadius(15), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Visibility = Visibility.Collapsed,
        };
        var face = new Grid { Width = 32, Height = 32, IsHitTestVisible = false };
        face.Children.Add(icon);
        face.Children.Add(outline);
        AutomationProperties.SetAccessibilityView(face, AccessibilityView.Raw);

        var button = new Button
        {
            Width = 34, Height = 34, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(17), Content = face, HorizontalAlignment = HorizontalAlignment.Center,
        };
        AutomationProperties.SetName(button, $"{label}, {name}");
        ToolTipService.SetToolTip(button, name);
        Grid.SetColumn(button, row.ColumnDefinitions.Count);
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(button);
        return (button, outline, icon);
    }

    private void RefreshSwatches()
    {
        bool highContrast = accessibility.HighContrast;
        selection.Color = highContrast ? uiSettings.GetColorValue(UIColorType.Foreground)
            : ActualTheme == ElementTheme.Dark ? EditorArtwork.Hex("FAF4FF") : EditorArtwork.Hex("23202A");
        foreach (var swatch in swatches)
            swatch.Icon.Content = EditorArtwork.Yarn(EditorArtwork.Hex(swatch.Hex), details, highContrast, selection.Color);
    }

    private void UpdateSelection()
    {
        bool presetSelected = false;
        foreach (var swatch in swatches)
        {
            bool selected = swatch.Hex == value;
            presetSelected |= selected;
            swatch.Selection.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetItemStatus(swatch.Button, selected ? "Выбран" : "");
        }

        wheelSelection.Visibility = presetSelected ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetItemStatus(wheel, presetSelected ? $"Текущий цвет #{value}" : $"Выбран цвет #{value}");
    }

    private void ShowPicker()
    {
        if (picker is null)
        {
            picker = new ColorPicker { IsAlphaEnabled = false, IsHexInputVisible = true, IsColorPreviewVisible = true };
            AutomationProperties.SetName(picker, $"{label}, выбор цвета и HEX");
            var apply = new Button { Content = "Применить цвет", HorizontalAlignment = HorizontalAlignment.Right };
            apply.Click += (_, _) =>
            {
                Color chosen = picker.Color;
                flyout!.Hide();
                Choose(chosen);
            };
            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(picker);
            panel.Children.Add(apply);
            flyout = new Flyout
            {
                Content = panel,
                Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
                FlyoutPresenterStyle = (Microsoft.UI.Xaml.Style)Application.Current.Resources["StudioColorFlyoutStyle"],
            };
        }

        picker.Color = currentColor.Color;
        flyout!.ShowAt(wheel);
    }

    private Canvas BuildWheel()
    {
        const double radius = 13;
        const double center = 14;
        var art = new Canvas { Width = 28, Height = 28, IsHitTestVisible = false };
        Point Edge(double angle) => new(center + Math.Sin(angle) * radius, center - Math.Cos(angle) * radius);
        for (int slice = 0; slice < 24; slice++)
        {
            double start = slice * Math.Tau / 24;
            var figure = new PathFigure { StartPoint = new Point(center, center), IsClosed = true, IsFilled = true };
            figure.Segments.Add(new LineSegment { Point = Edge(start - .01) });
            figure.Segments.Add(new ArcSegment
            {
                Point = Edge(start + Math.Tau / 24 + .01), Size = new Size(radius, radius),
                SweepDirection = SweepDirection.Clockwise,
            });
            var geometry = new PathGeometry();
            geometry.Figures.Add(figure);
            art.Children.Add(new Path { Data = geometry, Fill = new SolidColorBrush(Hue(slice * 15)) });
        }

        var middle = EditorArtwork.Ellipse(art, center, center, 8.7, 8.7, Colors.Black, Colors.White, 1.7);
        middle.Fill = currentColor;
        return art;
    }

    private static Color Hue(int degrees)
    {
        int sector = degrees / 60;
        byte component = (byte)Math.Round(255 * (1 - Math.Abs(degrees / 60d % 2 - 1)));
        return sector switch
        {
            0 => Color.FromArgb(255, 255, component, 0),
            1 => Color.FromArgb(255, component, 255, 0),
            2 => Color.FromArgb(255, 0, 255, component),
            3 => Color.FromArgb(255, 0, component, 255),
            4 => Color.FromArgb(255, component, 0, 255),
            _ => Color.FromArgb(255, 255, 0, component),
        };
    }

    private readonly record struct Swatch(Button Button, Border Selection, ContentPresenter Icon, string Hex);
}
