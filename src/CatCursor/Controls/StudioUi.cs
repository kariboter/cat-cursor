using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Text;

namespace CatCursor.WinUI;

internal sealed class StudioUi(Palette ink)
{
    internal static readonly FontFamily InterfaceFont = new("Segoe UI Variable");
    internal static readonly SolidColorBrush TransparentBrush = new(Colors.Transparent);
    internal static readonly FontWeight Regular = new() { Weight = 400 };
    internal static readonly FontWeight Medium = new() { Weight = 500 };
    internal static readonly FontWeight Semibold = new() { Weight = 600 };

    internal TextBlock Text(string text, double size, FontWeight weight, Brush? foreground = null) => new()
    {
        Text = text,
        FontFamily = InterfaceFont,
        FontSize = size,
        FontWeight = weight,
        Foreground = foreground ?? ink.Text,
    };

    internal static FontIcon Glyph(string glyph, double size, Brush? foreground = null)
    {
        var result = new FontIcon { Glyph = glyph, FontSize = size, FontFamily = new FontFamily("Segoe Fluent Icons") };
        if (foreground != null)
            result.Foreground = foreground;
        return result;
    }

    internal static Button MakeButton(string name, double width, double height, double radius, Brush background,
        Brush border, Brush foreground, Brush hover, Brush pressed)
    {
        var button = new Button
        {
            Width = width, Height = height, Padding = new Thickness(0), CornerRadius = new CornerRadius(radius),
            BorderThickness = new Thickness(border == TransparentBrush ? 0 : 1),
            Background = background, BorderBrush = border, Foreground = foreground,
            FontFamily = InterfaceFont, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        };
        button.Resources["ButtonBackgroundPointerOver"] = hover;
        button.Resources["ButtonBackgroundPressed"] = pressed;
        button.Resources["ButtonBorderBrushPointerOver"] = border;
        button.Resources["ButtonBorderBrushPressed"] = border;
        AutomationProperties.SetName(button, name);
        return button;
    }

    internal static void Place(Canvas owner, FrameworkElement element, double x, double y)
    {
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
        owner.Children.Add(element);
    }
    internal void AddHeading(Canvas layout, string heading)
    {
        var label = Text(heading, 24, Semibold);
        AutomationProperties.SetHeadingLevel(label, AutomationHeadingLevel.Level1);
        Place(layout, label, 0, 5);
    }

    internal Grid ToggleRow(string title, EditorToggle toggle, double width, string? explanation = null, string? advice = null)
    {
        var row = new Grid { Width = width, MinHeight = 34 };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = Text(title, 13, Regular);
        label.VerticalAlignment = VerticalAlignment.Center;
        toggle.Height = 34;
        toggle.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(explanation != null && advice != null ? WithHelp(label, explanation, advice) : label);
        Grid.SetColumn(toggle, 1);
        row.Children.Add(toggle);
        return row;
    }

    internal Grid WithHelp(TextBlock label, string explanation, string advice)
    {
        var help = MakeButton($"Справка — {label.Text}", 24, 24, 12, ink.Active, ink.Stroke,
            ink.Accent, ink.Hover, ink.NavigationActive);
        // The default WinUI button minimum is taller than this circular icon.
        help.MinWidth = help.MinHeight = 24;
        help.Content = Text("?", 14, Semibold, ink.Accent);
        AutomationProperties.SetHelpText(help, $"{explanation} {advice}");
        ToolTipService.SetToolTip(help, new ToolTip
        {
            Content = new TextBlock { Text = $"{explanation}\n\n{advice}", MaxWidth = 290, TextWrapping = TextWrapping.Wrap },
        });

        // A click or keyboard activation keeps the explanation open for reading.
        help.Click += (_, _) =>
        {
            var panel = new StackPanel { Width = 274, Spacing = 8 };
            var heading = Text(label.Text, 15, Semibold);
            var bodyText = Text(explanation, 14, Regular);
            var tip = Text(advice, 14, Medium, ink.Accent);
            heading.TextWrapping = bodyText.TextWrapping = tip.TextWrapping = TextWrapping.Wrap;
            panel.Children.Add(heading);
            panel.Children.Add(bodyText);
            panel.Children.Add(tip);
            var popup = new Flyout
            {
                Content = panel,
                Placement = FlyoutPlacementMode.Left,
                FlyoutPresenterStyle = new Microsoft.UI.Xaml.Style(typeof(FlyoutPresenter))
                {
                    BasedOn = (Microsoft.UI.Xaml.Style)Application.Current.Resources["StudioColorFlyoutStyle"],
                    Setters =
                    {
                        new Setter(Control.BackgroundProperty, ink.Card),
                        new Setter(Control.BorderBrushProperty, ink.Stroke),
                    },
                },
            };
            popup.ShowAt(help);
        };
        label.VerticalAlignment = VerticalAlignment.Center;
        label.TextWrapping = TextWrapping.Wrap;
        var row = new Grid { ColumnSpacing = 7, HorizontalAlignment = HorizontalAlignment.Left };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(help, 1);
        row.Children.Add(label);
        row.Children.Add(help);
        return row;
    }
}
