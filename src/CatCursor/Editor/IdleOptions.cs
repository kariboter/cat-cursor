using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media.Imaging;

using static CatCursor.WinUI.StudioUi;

namespace CatCursor.WinUI;

internal sealed class IdleOptions(Palette ink, StudioUi ui, Func<PreviewSettings> read,
    Action<PreviewSettings> change, Action<Plaything> preview)
{
    private PreviewSettings State => read();
    private readonly Dictionary<Plaything, (Button Button, TextBlock Check)> toyTiles = [];
    private bool syncing;
    private EditorToggle? sleepToggle;

    internal void Build(StackPanel card)
    {
        card.Children.Add(ui.WithHelp(ui.Text("Чем заняться в покое", 15, Semibold),
            "После 11–14 секунд без движения мыши и печати питомец начнёт играть. Движение мыши или набор текста прервут игру.",
            "Выберите «Случайная» для разнообразия или «Без игрушки» для экономии энергии."));
        card.Children.Add(ui.Text("Выбор сохраняется для этого питомца", 13, Regular, ink.Muted));
        (Plaything Toy, string Title)[] options =
        [
            (Plaything.none, "Без игрушки"), (Plaything.any, "Случайная"), (Plaything.yarn, "Клубок"),
            (Plaything.mouse, "Мышка"), (Plaything.feather, "Перо"), (Plaything.fish, "Рыбка"),
        ];
        var grid = new Grid { ColumnSpacing = 8, RowSpacing = 8, Margin = new Thickness(0, 3, 0, 3) };
        for (int i = 0; i < 3; i++)
            grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < 2; i++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        card.Children.Add(grid);
        foreach (var (toy, title) in options)
        {
            var button = MakeButton(title, double.NaN, double.NaN, 12, ink.Surface, ink.Stroke, ink.Text, ink.Hover, ink.Active);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var tile = new Grid { Margin = new Thickness(3), MinHeight = 66 };
            FrameworkElement art = toy == Plaything.none
                ? NoToyIcon()
                : new Image { Width = 42, Height = 42, Source = ToyImage(toy) };
            var label = ui.Text(title, 13, Medium);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.TextWrapping = TextWrapping.Wrap;
            tile.Children.Add(new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center, Spacing = 2,
                Children = { art, label },
            });
            var check = ui.Text("✓", 14, Semibold, ink.Accent);
            check.HorizontalAlignment = HorizontalAlignment.Right;
            check.VerticalAlignment = VerticalAlignment.Top;
            check.Margin = new Thickness(0, 1, 5, 0);
            tile.Children.Add(check);
            button.Content = tile;
            button.Click += (_, _) =>
            {
                change(State.WithBehavior(State.Behavior with { Toy = toy }));
                preview(toy);
            };
            int index = toyTiles.Count;
            toyTiles.Add(toy, (button, check));
            Grid.SetColumn(button, index % 3);
            Grid.SetRow(button, index / 3);
            grid.Children.Add(button);
        }

        const string sleepTitle = "Разрешить питомцу спать";
        var sleep = new EditorToggle(sleepTitle, "Питомец может заснуть, если мышь долго не двигается");
        sleep.Toggled += (_, _) =>
        {
            if (!syncing)
                change(State.WithBehavior(State.Behavior with { AllowSleep = sleep.IsOn }));
        };
        sleepToggle = sleep;
        card.Children.Add(ui.ToggleRow(sleepTitle, sleep, double.NaN,
            "Без игрушки питомец засыпает примерно через 40 секунд покоя, с игрушкой — через 80. Движение мыши его разбудит.",
            "Оставьте включённым для экономии энергии. Во сне частота снижается до 6 кадров в секунду."));

        Refresh();
    }

    private Canvas NoToyIcon()
    {
        var icon = new Canvas { Width = 42, Height = 42 };
        Place(icon, new Microsoft.UI.Xaml.Shapes.Ellipse
        {
            Width = 24, Height = 24, StrokeThickness = 2, Stroke = ink.Muted,
        }, 9, 9);
        icon.Children.Add(new Microsoft.UI.Xaml.Shapes.Line
        {
            X1 = 13, Y1 = 29, X2 = 29, Y2 = 13, StrokeThickness = 2, Stroke = ink.Muted,
        });
        return icon;
    }

    private static unsafe WriteableBitmap ToyImage(Plaything toy)
    {
        const int size = 96;
        using var source = Toys.Picture(toy, size);
        var image = new WriteableBitmap(size, size);
        var pixels = source.LockBits(new System.Drawing.Rectangle(0, 0, size, size),
            System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        try
        {
            using var stream = image.PixelBuffer.AsStream();
            for (int row = 0; row < size; row++)
                stream.Write(new ReadOnlySpan<byte>((void*)(pixels.Scan0 + row * pixels.Stride), size * 4));
        }
        finally { source.UnlockBits(pixels); }
        image.Invalidate();
        return image;
    }

    internal void Refresh()
    {
        if (sleepToggle is null)
            return;
        var behavior = State.Behavior;
        syncing = true;
        try
        {
            sleepToggle.ShowDetails = State.DetailedSliders;
            sleepToggle.IsOn = behavior.AllowSleep;
        }
        finally { syncing = false; }

        foreach (var (toy, tile) in toyTiles)
        {
            bool selected = toy == behavior.Toy;
            tile.Button.Background = selected ? ink.Active : ink.Surface;
            tile.Button.BorderBrush = selected ? ink.Accent : ink.Stroke;
            tile.Button.Resources["ButtonBorderBrushPointerOver"] = tile.Button.BorderBrush;
            tile.Button.Resources["ButtonBorderBrushPressed"] = tile.Button.BorderBrush;
            tile.Check.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetItemStatus(tile.Button, selected ? "Выбрано" : "");
        }
    }
}
