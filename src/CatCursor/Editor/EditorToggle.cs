using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace CatCursor.WinUI;

internal sealed class EditorToggle : UserControl
{
    private readonly DispatcherQueue dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly AccessibilitySettings accessibility = new();
    private readonly UISettings uiSettings = new();
    private readonly ToggleSwitch toggle;
    private readonly SolidColorBrush strand = new();
    private readonly Viewbox artwork = new() { Width = 26, Height = 26, IsHitTestVisible = false };
    private bool details;

    internal EditorToggle(string label, string? description = null)
    {
        Width = 64;
        Height = 34;
        IsTabStop = false;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        toggle = new ToggleSwitch
        {
            Style = (Microsoft.UI.Xaml.Style)Application.Current.Resources["StudioSwitchStyle"],
            Background = strand,
            Tag = artwork,
            OffContent = null,
            OnContent = null,
        };
        AutomationProperties.SetName(toggle, label);
        if (description is not null)
        {
            AutomationProperties.SetHelpText(toggle, description);
            ToolTipService.SetToolTip(toggle, description);
        }

        Content = toggle;
        ActualThemeChanged += (_, _) => RefreshArtwork();
        Loaded += (_, _) =>
        {
            uiSettings.ColorValuesChanged += HandleColorValuesChanged;
            RefreshArtwork();
        };
        Unloaded += (_, _) => uiSettings.ColorValuesChanged -= HandleColorValuesChanged;
        toggle.Toggled += (_, args) =>
        {
            RefreshArtwork();
            Toggled?.Invoke(this, args);
        };
        RefreshArtwork();
    }

    internal bool IsOn
    {
        get => toggle.IsOn;
        set => toggle.IsOn = value;
    }

    internal event RoutedEventHandler? Toggled;

    internal bool ShowDetails
    {
        get => details;
        set
        {
            if (details == value)
                return;
            details = value;
            RefreshArtwork();
        }
    }

    private void HandleColorValuesChanged(UISettings sender, object args)
    {
        dispatcher.TryEnqueue(RefreshArtwork);
    }

    private void RefreshArtwork()
    {
        bool dark = ActualTheme == ElementTheme.Dark;
        bool contrast = accessibility.HighContrast;
        Color ink = contrast ? uiSettings.GetColorValue(UIColorType.Foreground) : Colors.White;
        Color accent = contrast ? ink
            : details ? EditorArtwork.Hex(dark ? "F7D273" : "9C630E")
            : dark ? EditorArtwork.RaspberryDarkTheme : EditorArtwork.Raspberry;
        Color rest = contrast ? ink : EditorArtwork.Hex(dark ? "928077" : "C9B298");
        Color fill = contrast ? uiSettings.GetColorValue(UIColorType.Background) : IsOn ? accent : rest;
        strand.Color = IsOn ? accent : rest;

        var face = new Grid { Width = 26, Height = 26 };
        face.Children.Add(new Border
        {
            Background = new SolidColorBrush(fill),
            BorderBrush = new SolidColorBrush(ink),
            BorderThickness = new Thickness(contrast ? 1 : 0),
            CornerRadius = new CornerRadius(13),
        });
        if (details)
        {
            face.Children.Add(new Viewbox
            {
                Width = 26,
                Height = 26,
                Child = EditorSectionIcons.Create(IsOn ? "head-on" : "head-off"),
            });
        }
        else
        {
            face.Children.Add(new Viewbox
            {
                Width = 26,
                Height = 26,
                Child = EditorArtwork.Yarn(fill, highContrast: contrast, contrastInk: ink),
            });
        }

        artwork.Child = face;
    }
}
