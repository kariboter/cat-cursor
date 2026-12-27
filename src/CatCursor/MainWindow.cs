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

internal sealed class MainWindow : Window
{
    private enum Page { Pets, Editor, Settings }

    private readonly StudioUi ui;
    private readonly Palette ink = new();
    private readonly Grid host = new();
    private readonly Canvas scene = new() { Width = 1056, Height = 700, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly Canvas body = new() { Width = 960, Height = 616 };
    private readonly Canvas contentColumn = new() { Width = 438, Height = 520 };
    private readonly PetGallery gallery;
    private IdleOptions? behavior;
    private readonly ProfileWriter profiles = new();
    private readonly InfoBar saveWarning = new()
    {
        Title = "Изменения не сохранены",
        Message = "Проверьте доступ к файлу настроек и повторите сохранение.",
        Severity = InfoBarSeverity.Warning, Width = 480,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(0, 0, 0, 36),
    };
    private SettingsPage? preferences;
    private readonly Dictionary<string, BitmapImage> imageCache = [];
    private readonly PetPreview previewArt;
    private readonly TextBlock previewName;
    private readonly TextBlock previewKind;
    private readonly TextBlock previewHint;
    private readonly EditorToggle desktopToggle;
    private readonly TextBlock desktopError;
    private readonly Button petsPage;
    private readonly Button editorPage;
    private readonly Button settingsPage;
    private readonly Border petsIndicator;
    private readonly Border editorIndicator;
    private readonly Border settingsIndicator;
    private EditorPage? editor;
    private readonly DispatcherQueueTimer saveTimer;
    private readonly DispatcherQueueTimer desktopUpdateTimer;
    private readonly EditorConnection connection;
    private readonly AccessibilitySettings accessibility = new();
    private readonly AnimalFrame frame;
    private readonly nint hwnd;
    private readonly SubclassProc observeMinimize;
    private readonly bool hasMinimizeObserver;

    private PreviewSettings state = PreviewSettings.Load();
    private Pet selectedPet;
    private global::Style selectedStyle;
    private bool desktopShown;
    private bool desktopSettingsPending;
    private bool closing;
    private bool closeReady;
    private Page currentPage;

    internal MainWindow(string session)
    {
        ui = new StudioUi(ink);
        Title = "Cat Cursor";
        selectedPet = Pet.Catalog.First(pet => pet.Id == state.PetId);
        selectedStyle = state.GetStyle(selectedPet.Id);
        host.Children.Add(scene);
        Content = host;
        ApplyTheme();
        host.ActualThemeChanged += (_, _) => UpdateTheme();
        Activated += (_, _) => UpdateTheme();

        var panel = new Border { Width = 960, Height = 616, CornerRadius = new CornerRadius(22), Background = ink.Surface, Child = body };
        Place(scene, panel, 0, 84);
        (petsPage, petsIndicator, editorPage, editorIndicator, settingsPage, settingsIndicator) = BuildRail();
        (desktopToggle, desktopError) = BuildHeader();
        previewArt = new PetPreview(ink);
        (previewName, previewKind, previewHint) = BuildPreview();

        gallery = new PetGallery(ink, ui, GetImage, SelectPet);
        contentColumn.Children.Add(gallery);
        Place(body, contentColumn, 498, 72);
        previewArt.RendererReady += PreviewRendererReady;
        ShowPage(Page.Pets);

        frame = new AnimalFrame(this, scene);

        saveTimer = DispatcherQueue.CreateTimer();
        saveTimer.IsRepeating = false;
        saveTimer.Interval = TimeSpan.FromMilliseconds(350);
        var retry = new Button { Content = "Повторить" };
        retry.Click += async (_, _) => await SaveAsync();
        saveWarning.ActionButton = retry;
        host.Children.Add(saveWarning);
        saveTimer.Tick += async (_, _) => await SaveAsync();
        desktopUpdateTimer = DispatcherQueue.CreateTimer();
        desktopUpdateTimer.IsRepeating = false;
        desktopUpdateTimer.Interval = TimeSpan.FromMilliseconds(45);
        desktopUpdateTimer.Tick += (_, _) => FlushDesktopSettings();

        var dispatcher = DispatcherQueue;
        connection = new EditorConnection(session, message => dispatcher.TryEnqueue(() => ReceiveDesktopMessage(message)));

        ApplySelection();
        ApplyPreferences();
        AppWindow.Changed += (_, args) =>
        {
            if ((AppWindow.Presenter as OverlappedPresenter)?.State == OverlappedPresenterState.Minimized)
            {
                RequestClose();
                return;
            }
            if (args.DidVisibilityChange || args.DidPresenterChange || args.DidSizeChange)
                UpdateAnimationState();
        };
        AppWindow.Closing += (_, args) =>
        {
            if (closeReady)
                return;

            args.Cancel = true;
            RequestClose();
        };
        hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        observeMinimize = OnWindowMessage;
        hasMinimizeObserver = SetWindowSubclass(hwnd, observeMinimize, 1, 0);
        Closed += (_, _) =>
        {
            if (!closing)
            {
                closing = true;
                desktopUpdateTimer.Stop();
                saveTimer.Stop();
                profiles.FlushAsync().GetAwaiter().GetResult();
                connection.Abort();
            }
            if (hasMinimizeObserver)
                RemoveWindowSubclass(hwnd, observeMinimize, 1);
            previewArt.RendererReady -= PreviewRendererReady;
            previewArt.Dispose();
            frame.Dispose();
        };
        host.Loaded += (_, _) => UpdateAnimationState();
    }

    private (Button, Border, Button, Border, Button, Border) BuildRail()
    {
        var rail = new Border { Width = 76, Height = 616, Background = ink.Rail, CornerRadius = new CornerRadius(22, 0, 0, 22) };
        Place(body, rail, 0, 0);
        Place(body, new Rectangle { Width = 1, Height = 616, Fill = ink.Stroke }, 75, 0);
        var mark = new Image { Width = 37, Height = 37, Source = GetImage(Pet.Catalog[0], tile: true) };
        AutomationProperties.SetAccessibilityView(mark, AccessibilityView.Raw);
        Place(body, mark, 19.5, 10);

        var pets = NavigationButton("Питомцы", "\uE80A", () => ShowPage(Page.Pets));
        var edit = NavigationButton("Редактор", "\uE70F", () => ShowPage(Page.Editor));
        var settings = NavigationButton("Настройки", "\uE713", () => ShowPage(Page.Settings));
        Place(body, pets, 14, 76);
        Place(body, edit, 14, 134);
        Place(body, settings, 14, 192);
        var petsMark = NavigationIndicator();
        var editMark = NavigationIndicator();
        var settingsMark = NavigationIndicator();
        Place(body, petsMark, 14, 90);
        Place(body, editMark, 14, 148);
        Place(body, settingsMark, 14, 206);
        return (pets, petsMark, edit, editMark, settings, settingsMark);
    }

    private Button NavigationButton(string name, string glyph, Action action)
    {
        var button = MakeButton(name, 48, 48, 13, TransparentBrush, TransparentBrush, ink.Muted, ink.Hover, ink.Active);
        button.Content = Glyph(glyph, 19);
        button.Click += (_, _) => action();
        ToolTipService.SetToolTip(button, name);
        return button;
    }

    private Border NavigationIndicator() => new()
    {
        Width = 3,
        Height = 20,
        CornerRadius = new CornerRadius(2),
        Background = ink.Accent,
        IsHitTestVisible = false,
    };

    private (EditorToggle, TextBlock) BuildHeader()
    {
        var title = ui.Text("Cat Cursor", 14, Semibold);
        Place(body, title, 100, 19);

        var failure = ui.Text("Не удалось показать питомца", 12, Medium, ink.Muted);
        failure.Width = 358;
        failure.TextAlignment = TextAlignment.Right;
        failure.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(failure, AutomationLiveSetting.Polite);
        Place(body, failure, 342, 20);

        var toggle = new EditorToggle("На экране", "Показывать питомца рядом с указателем") { IsEnabled = false };
        toggle.Toggled += (_, _) => ToggleDesktopPet();
        Place(body, ui.ToggleRow("На экране", toggle, 129), 725, 11);

        var minimize = CaptionButton("Свернуть", "\uE921", RequestClose);
        ToolTipService.SetToolTip(minimize, "Свернуть в трей");
        var close = CaptionButton("Закрыть", "\uE8BB", RequestClose, close: true);
        ToolTipService.SetToolTip(close, "Закрыть редактор. Для выхода откройте меню в трее");
        Place(body, minimize, 859, 10);
        Place(body, close, 905, 10);
        return (toggle, failure);
    }

    private Button CaptionButton(string name, string glyph, Action action, bool close = false)
    {
        var button = MakeButton(name, 45, 37, 8, TransparentBrush, TransparentBrush, ink.Text,
            close ? ink.Danger : ink.Hover, close ? ink.DangerPressed : ink.Active);
        if (close)
        {
            button.Resources["ButtonForegroundPointerOver"] = ink.OnDanger;
            button.Resources["ButtonForegroundPressed"] = ink.OnDanger;
        }
        button.Content = Glyph(glyph, 12);
        button.Click += (_, _) => action();
        ToolTipService.SetToolTip(button, name);
        return button;
    }

    private (TextBlock, TextBlock, TextBlock) BuildPreview()
    {
        var card = new Canvas { Width = 374, Height = 520, Clip = new RectangleGeometry { Rect = new Rect(0, 0, 374, 520) } };
        var background = new Border { Width = 374, Height = 520, CornerRadius = new CornerRadius(20), Background = ink.Preview };
        Place(card, background, 0, 0);

        var halo = new Ellipse { Width = 266, Height = 266, Fill = ink.Halo, IsHitTestVisible = false };
        Place(card, halo, 54, 132);
        AddStar(card, 78, 179, 25, ink.Sparkle);
        AddStar(card, 93, 157, 11, ink.Shine);
        AddStar(card, 275, 128, 16, ink.Shine);
        AddStar(card, 318, 295, 23, ink.Sparkle);
        AddStar(card, 301, 314, 13, ink.Shine);
        AddDot(card, 45, 281, 5, ink.Sparkle);
        AddDot(card, 308, 212, 6, ink.Shine);
        AddDot(card, 94, 368, 8, ink.Shine);

        previewArt.Width = 480;
        previewArt.Height = 440;
        Place(card, previewArt, -53, 40);

        var name = ui.Text(selectedPet.Name, 26, Semibold);
        name.Width = 374;
        name.TextAlignment = TextAlignment.Center;
        AutomationProperties.SetHeadingLevel(name, AutomationHeadingLevel.Level2);
        Place(card, name, 0, 34);

        var type = ui.Text(selectedPet.Kind, 14, Regular, ink.Muted);
        type.Width = 374;
        type.TextAlignment = TextAlignment.Center;
        Place(card, type, 0, 72);

        var hint = ui.Text("Перетащите, чтобы повернуть", 12, Regular, ink.Muted);
        hint.Width = 374;
        hint.TextAlignment = TextAlignment.Center;
        Place(card, hint, 0, 418);

        const string randomLabel = "Случайный питомец";
        var random = MakeButton(randomLabel, 234, 42, 11, ink.AccentAction, TransparentBrush, ink.OnAccent,
            ink.AccentHover, ink.AccentPressed);
        random.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 9,
            Children = { Glyph("\uE8B1", 16), ui.Text(randomLabel, 14, Semibold, ink.OnAccent) },
        };
        random.Click += (_, _) =>
        {
            int current = Array.IndexOf(Pet.Catalog, selectedPet);
            int index = Random.Shared.Next(Pet.Catalog.Length - 1);
            SelectPet(Pet.Catalog[index >= current ? index + 1 : index]);
        };
        Place(card, random, 70, 446);
        Place(body, card, 100, 72);
        return (name, type, hint);
    }

    private void ShowPage(Page page)
    {
        currentPage = page;
        gallery.Visibility = page == Page.Pets ? Visibility.Visible : Visibility.Collapsed;
        if (page == Page.Editor && editor is null)
        {
            behavior = new IdleOptions(ink, ui, () => state, ChangePreferences, previewArt.ShowToy);
            editor = new EditorPage(ink, () => selectedStyle, EditPet, previewArt.Play,
                value => previewArt.ShowBones = value, previewArt.ResetView, ResetStyle, behavior);
            editor.Refresh(selectedStyle, state.DetailedSliders);
            contentColumn.Children.Add(editor);
        }
        if (editor is not null)
            editor.Visibility = page == Page.Editor ? Visibility.Visible : Visibility.Collapsed;
        if (page == Page.Settings && preferences is null)
        {
            preferences = new SettingsPage(ink, ui, () => state, ChangePreferences);
            contentColumn.Children.Add(preferences.View);
        }
        if (preferences != null)
            preferences.View.Visibility = page == Page.Settings ? Visibility.Visible : Visibility.Collapsed;
        SetNavigationActive(petsPage, petsIndicator, page == Page.Pets);
        SetNavigationActive(editorPage, editorIndicator, page == Page.Editor);
        SetNavigationActive(settingsPage, settingsIndicator, page == Page.Settings);
        ApplyPreviewDisplay();
        if (page == Page.Pets)
            gallery.UpdateArtwork(state, previewArt);
    }

    private void SetNavigationActive(Button button, Border indicator, bool active)
    {
        button.Background = active ? ink.NavigationActive : TransparentBrush;
        button.Foreground = active ? ink.Accent : ink.Muted;
        indicator.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetItemStatus(button, active ? "Выбрано" : "");
    }

    private void SelectPet(Pet pet)
    {
        if (closing || pet == selectedPet)
            return;

        selectedPet = pet;
        state = state with { PetId = pet.Id };
        selectedStyle = state.GetStyle(pet.Id);
        ApplySelection();
        previewArt.ResetView();
        RefreshDesktopPet();
        ScheduleSave();
    }

    private void ApplySelection()
    {
        previewName.Text = selectedPet.Name;
        previewArt.Toy = state.Behavior.Toy;
        behavior?.Refresh();
        UpdateStylePreview();
        editor?.Refresh(selectedStyle, state.DetailedSliders, scrollToTop: true);

        gallery.Select(state);
    }

    private void PreviewRendererReady(object? sender, EventArgs args)
    {
        if (currentPage == Page.Pets)
            gallery.UpdateArtwork(state, previewArt);
    }

    private void EditPet(Action<global::Style> edit)
    {
        if (closing)
            return;

        var updated = selectedStyle.Copy();
        edit(updated);
        if (updated.Key == selectedStyle.Key)
            return;

        selectedStyle = updated;
        state = state.WithStyle(selectedStyle);
        UpdateStylePreview();
        RefreshDesktopPet();
        ScheduleSave();
    }

    private void ResetStyle()
    {
        if (closing)
            return;

        state = state.WithoutStyle(selectedPet.Id);
        selectedStyle = state.GetStyle(selectedPet.Id);
        UpdateStylePreview();
        editor?.Refresh(selectedStyle, state.DetailedSliders);
        RefreshDesktopPet();
        ScheduleSave();
    }

    private void UpdateStylePreview()
    {
        editor?.UpdateIcons(selectedStyle);
        previewArt.Apply(selectedStyle);
        frame.Apply(selectedStyle);
        previewHint.Visibility = selectedStyle.animal == global::Animal.picture ? Visibility.Collapsed : Visibility.Visible;
        var original = global::Style.Builtins.First(style => style.id == selectedPet.Id);
        previewKind.Text = selectedStyle.animal == original.animal ? selectedPet.Kind : selectedStyle.animal switch
        {
            global::Animal.cat => "Кот",
            global::Animal.fox => "Лиса",
            global::Animal.bunny => "Кролик",
            global::Animal.bear => "Медведь",
            global::Animal.dog => "Собака",
            _ => "Эмодзи",
        };
    }

    private void ChangePreferences(PreviewSettings value)
    {
        if (closing || value == state)
            return;

        var previous = state;
        bool updateDesktop = value.Size != previous.Size || value.Opacity != previous.Opacity || value.Frames != previous.Frames ||
            value.LaserPointer != previous.LaserPointer || value.HideWhenTyping != previous.HideWhenTyping ||
            value.AnimationFrames != previous.AnimationFrames || value.CacheRun != previous.CacheRun ||
            value.AdaptiveAA != previous.AdaptiveAA || value.Behavior != previous.Behavior || value.IdleFrames != previous.IdleFrames;
        state = value;
        ApplyPreferences(previous);
        if (value.DetailedSliders != previous.DetailedSliders)
            editor?.Refresh(selectedStyle, state.DetailedSliders);
        if (updateDesktop)
            RefreshDesktopPet();
        ScheduleSave();
    }

    private void ApplyPreferences(PreviewSettings? previous = null)
    {
        if (previous?.Size != state.Size)
            ApplyPreviewDisplay();
        if (previous?.DetailedSliders != state.DetailedSliders)
            desktopToggle.ShowDetails = state.DetailedSliders;
        if (previous?.Theme != state.Theme)
            ApplyTheme();
        if (previous?.PreviewFrames != state.PreviewFrames)
            previewArt.Frames = state.PreviewFrames;
        if (previous?.Behavior.Toy != state.Behavior.Toy)
            previewArt.Toy = state.Behavior.Toy;
        behavior?.Refresh();
        preferences?.Refresh(previous);
        if (previous is null)
            UpdateAnimationState();
    }

    private void ApplyPreviewDisplay()
    {
        int size = currentPage == Page.Settings ? state.Size : 100;
        // Keep the model clear of the title and the action at the largest sizes.
        previewArt.PreviewScale = size <= 100 ? size / 100.0 : 1 + (size - 100) * 0.004;
    }

    private async Task SaveAsync()
    {
        bool saved = await profiles.FlushAsync();
        if (!closing)
            saveWarning.IsOpen = !saved;
    }

    private void ScheduleSave()
    {
        profiles.Update(state);
        saveTimer.Stop();
        saveTimer.Start();
    }

    private void ToggleDesktopPet()
    {
        bool enabled = desktopToggle.IsOn;
        if (closing || !desktopToggle.IsEnabled || desktopShown == enabled)
            return;

        desktopShown = enabled;
        if (enabled)
            desktopError.Visibility = Visibility.Collapsed;
        FlushDesktopSettings();
        connection.SetEnabled(enabled);
    }

    private void RefreshDesktopPet()
    {
        desktopSettingsPending = true;
        if (!desktopUpdateTimer.IsRunning)
            desktopUpdateTimer.Start();
    }

    private void FlushDesktopSettings()
    {
        if (!desktopSettingsPending)
            return;

        desktopSettingsPending = false;
        desktopUpdateTimer.Stop();
        connection.UpdateSettings(state);
    }

    private void ReceiveDesktopMessage(string message)
    {
        if (closing)
            return;

        switch (message)
        {
            case "on":
            case "off":
            case "error":
                desktopShown = message == "on";
                desktopToggle.IsOn = desktopShown;
                desktopToggle.IsEnabled = true;
                if (message == "error")
                    desktopError.Visibility = Visibility.Visible;
                else if (desktopShown)
                    desktopError.Visibility = Visibility.Collapsed;
                break;
            case "show":
                Activate();
                SetForegroundWindow(hwnd);
                break;
            case "exit":
                RequestClose();
                break;
        }
    }

    private async void RequestClose()
    {
        if (closing)
            return;

        closing = true;
        desktopToggle.IsEnabled = false;
        previewArt.SetActive(false);
        FlushDesktopSettings();
        saveTimer.Stop();
        while (!await profiles.FlushAsync())
        {
            var dialog = new ContentDialog
            {
                XamlRoot = host.XamlRoot,
                Title = "Не удалось сохранить изменения",
                Content = "Файл настроек недоступен. Повторите запись или закройте редактор без сохранения.",
                PrimaryButtonText = "Повторить",
                SecondaryButtonText = "Без сохранения",
                CloseButtonText = "Отмена",
            };
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Secondary)
                break;
            if (result != ContentDialogResult.Primary)
            {
                closing = false;
                desktopToggle.IsEnabled = true;
                saveWarning.IsOpen = true;
                UpdateAnimationState();
                return;
            }
        }
        await connection.CloseAsync();
        closeReady = true;
        DispatcherQueue.TryEnqueue(Close);
    }

    private void UpdateAnimationState() => previewArt.SetActive(PreviewIsVisible);

    private bool PreviewIsVisible => !closing && AppWindow.IsVisible && (AppWindow.Presenter as OverlappedPresenter)?.State != OverlappedPresenterState.Minimized;

    private nint OnWindowMessage(nint handle, uint message, nuint wParam, nint lParam, nuint subclass, nuint data)
    {
        const uint Size = 0x0005, SystemCommand = 0x0112, Minimized = 1, SystemMinimize = 0xF020;
        if ((message == Size && wParam == Minimized) || (message == SystemCommand && (wParam & 0xFFF0) == SystemMinimize))
            DispatcherQueue.TryEnqueue(RequestClose);
        return DefSubclassProc(handle, message, wParam, lParam);
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint SubclassProc(nint handle, uint message, nuint wParam, nint lParam, nuint subclass, nuint data);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(nint handle, SubclassProc callback, nuint subclass, nuint data);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(nint handle, SubclassProc callback, nuint subclass);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern nint DefSubclassProc(nint handle, uint message, nuint wParam, nint lParam);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint handle);

    private BitmapImage GetImage(Pet pet, bool tile = false)
    {
        string path = pet.ImagePath(tile);
        if (!imageCache.TryGetValue(path, out var bitmap))
        {
            bitmap = new BitmapImage(new Uri(path));
            imageCache.Add(path, bitmap);
        }
        return bitmap;
    }

    private void UpdateTheme()
    {
        ink.Update(host.ActualTheme, accessibility.HighContrast);
        editor?.UpdateIcons(selectedStyle);
    }

    private void ApplyTheme()
    {
        host.RequestedTheme = state.Theme switch
        {
            PreviewTheme.Light => ElementTheme.Light,
            PreviewTheme.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        UpdateTheme();
    }

    private static void AddStar(Canvas owner, double x, double y, double size, Brush brush)
    {
        var star = new Polygon { Fill = brush, IsHitTestVisible = false };
        Point[] points = [new(0.5, 0), new(0.65, 0.35), new(1, 0.5), new(0.65, 0.65), new(0.5, 1), new(0.35, 0.65), new(0, 0.5), new(0.35, 0.35)];
        foreach (var point in points)
            star.Points.Add(new Point(point.X * size, point.Y * size));
        Place(owner, star, x - size / 2, y - size / 2);
    }

    private static void AddDot(Canvas owner, double x, double y, double size, Brush brush) =>
        Place(owner, new Ellipse { Width = size, Height = size, Fill = brush, IsHitTestVisible = false }, x - size / 2, y - size / 2);
}
