using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.ViewManagement;

using static CatCursor.WinUI.StudioUi;

namespace CatCursor.WinUI;

internal sealed class PetGallery : Canvas
{
    private readonly Palette ink;
    private readonly Dictionary<string, (Button Button, Border Check, TextBlock Label, Image Art)> tiles = [];
    private readonly Dictionary<string, (string StyleKey, WriteableBitmap Image)> customizedTiles = [];

    internal PetGallery(Palette palette, StudioUi ui, Func<Pet, bool, BitmapImage> image, Action<Pet> select)
    {
        ink = palette;
        Width = 438;
        Height = 520;
        this.image = image;
        ui.AddHeading(this, "Питомцы");
        for (int index = 0; index < Pet.Catalog.Length; index++)
        {
            var pet = Pet.Catalog[index];
            var button = MakeButton(pet.Name, 138, 107, 14, ink.Card, ink.Stroke, ink.Text, ink.Hover, ink.Active);
            var art = new Image { Width = 78, Height = 78, Source = image(pet, true) };
            var tile = new Grid { Width = 134, Height = 103 };
            art.HorizontalAlignment = HorizontalAlignment.Center;
            art.VerticalAlignment = VerticalAlignment.Top;
            art.Margin = new Thickness(0, 1, 0, 0);
            AutomationProperties.SetAccessibilityView(art, AccessibilityView.Raw);
            tile.Children.Add(art);

            var label = ui.Text(pet.Name, 13, Regular);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Bottom;
            label.Margin = new Thickness(0, 0, 0, 6);
            tile.Children.Add(label);

            var check = new Border
            {
                Width = 18, Height = 18, Margin = new Thickness(0, 7, 7, 0), CornerRadius = new CornerRadius(9),
                Background = ink.AccentAction, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Child = Glyph("\uE73E", 9, ink.OnAccent), Visibility = Visibility.Collapsed,
            };
            tile.Children.Add(check);
            button.Content = tile;
            button.Click += (_, _) => select(pet);
            tiles.Add(pet.Id, (button, check, label, art));
            Place(this, button, index % 3 * 150, 56 + index / 3 * 119);
        }
    }

    private readonly Func<Pet, bool, BitmapImage> image;

    internal void Select(PreviewSettings state)
    {
        foreach (var (id, tile) in tiles)
        {
            bool selected = id == state.PetId;
            tile.Button.Background = selected ? ink.Active : ink.Card;
            tile.Button.BorderBrush = selected ? ink.Accent : ink.Stroke;
            tile.Button.BorderThickness = new Thickness(selected ? 2 : 1);
            tile.Button.Resources["ButtonBorderBrushPointerOver"] = tile.Button.BorderBrush;
            tile.Button.Resources["ButtonBorderBrushPressed"] = tile.Button.BorderBrush;
            tile.Check.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
            tile.Label.Foreground = selected ? ink.Accent : ink.Text;
            tile.Label.FontWeight = selected ? Semibold : Regular;
            bool edited = state.Styles?.ContainsKey(id) == true;
            AutomationProperties.SetItemStatus(tile.Button, (selected, edited) switch
            {
                (true, true) => "Выбрано, облик изменён",
                (true, false) => "Выбрано",
                (false, true) => "Облик изменён",
                _ => "",
            });
            ToolTipService.SetToolTip(tile.Button, edited ? $"{tile.Label.Text} · облик изменён" : null);
        }
    }

    internal void UpdateArtwork(PreviewSettings state, PetPreview previewArt)
    {
        if (!previewArt.IsRendererReady)
        {
            if (state.Styles is { Count: > 0 })
                previewArt.WarmRenderer();
            return;
        }

        foreach (var pet in Pet.Catalog)
        {
            var tile = tiles[pet.Id];
            if (state.Styles?.ContainsKey(pet.Id) != true)
            {
                if (customizedTiles.Remove(pet.Id))
                    tile.Art.Source = image(pet, true);
                continue;
            }

            global::Style style = state.GetStyle(pet.Id);
            string key = style.Key;
            if (customizedTiles.TryGetValue(pet.Id, out var cached) && cached.StyleKey == key)
                continue;

            try
            {
                const int size = 156;
                bool picture = style.animal == global::Animal.picture;
                using var raster = new PetRaster(size, size);
                var animation = new Animator { heading = -2.2f };
                animation.seek(0);
                raster.Draw(style, animation, size / (picture ? 136f : 142f), 52, picture ? 40 : 38);
                var bitmap = new WriteableBitmap(size, size);
                CopyThumbnail(raster, bitmap);
                customizedTiles[pet.Id] = (key, bitmap);
                tile.Art.Source = bitmap;
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.ExternalException)
            {
                System.Diagnostics.Debug.WriteLine(error);
            }
        }
    }

    private static unsafe void CopyThumbnail(PetRaster raster, WriteableBitmap bitmap)
    {
        using Stream buffer = bitmap.PixelBuffer.AsStream();
        buffer.Write(new ReadOnlySpan<byte>((void*)raster.Pixels, raster.Width * raster.Height * 4));
        bitmap.Invalidate();
    }
}
