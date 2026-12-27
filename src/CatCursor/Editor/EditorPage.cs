using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Globalization.NumberFormatting;
using Windows.System;
using Skin = global::Style;

namespace CatCursor.WinUI;

internal sealed class EditorPage : Canvas
{
    private enum Section { Coat, Face, Shape, Accessories, Outline, Actions }

    private static readonly (Section Section, string Name, string Icon, double Width)[] Sections =
    [
        (Section.Coat, "Окрас", "coat", 56),
        (Section.Face, "Мордочка", "face", 76),
        (Section.Shape, "Форма", "shape", 57),
        (Section.Accessories, "Аксессуары", "accessories", 84),
        (Section.Outline, "Обводка", "outline", 66),
        (Section.Actions, "Действия", "actions", 69),
    ];

    private static readonly string[] Patterns = ["Однотонный", "Полосатый", "Смокинг", "Пятна шерсти", "Тёмные отметины", "Крапинки"];
    private static readonly string[] Accessories = ["Без аксессуара", "Ошейник", "Бант", "Шапка Санты"];
    private static readonly string[] Animals = ["Кот", "Лиса", "Кролик", "Медведь", "Собака", "Эмодзи"];
    private static readonly (global::Act Action, string Name)[] Actions =
    [
        (global::Act.idle, "Покой"), (global::Act.walk, "Шаг"), (global::Act.run, "Бег"),
        (global::Act.sit, "Сесть"), (global::Act.loading, "Ожидание"), (global::Act.sleep, "Сон"),
        (global::Act.wake, "Проснуться"), (global::Act.leftPaw, "Левая лапа"), (global::Act.rightPaw, "Правая лапа"),
        (global::Act.bothPaws, "Обе лапы"), (global::Act.drag, "Скольжение"), (global::Act.fall, "Падение"),
        (global::Act.purr, "Мурлыкание"), (global::Act.stretch, "Потянуться"), (global::Act.meow, "Подать голос"),
        (global::Act.roll, "Перекат"), (global::Act.play, "Игра"),
    ];

    private readonly Palette ink;
    private readonly Action<Action<Skin>> edit;
    private sealed record Tab(Button Button, StackPanel Body, TextBlock Caption, EditorSectionIcons Icon);
    private readonly Dictionary<Section, Tab> tabs = [];
    private readonly List<Action<Skin>> readStyle = [];
    private readonly List<PrecisionSlider> sliders = [];
    private readonly List<EditorColorPalette> palettes = [];
    private readonly ScrollViewer scroll;
    private readonly Dictionary<Section, Action> pendingForms = [];
    private EditorToggle? nose;
    private EditorToggle? skeleton;
    private readonly Func<Skin> currentStyle;
    private Section preferredSection = Section.Face;
    private Section? activeSection;
    private bool detailMode;
    private bool syncing;

    internal EditorPage(Palette palette, Func<Skin> currentStyle, Action<Action<Skin>> editStyle, Action<global::Act> play,
        Action<bool> showBones, Action resetView, Action resetStyle, IdleOptions behavior)
    {
        ink = palette;
        this.currentStyle = currentStyle;
        edit = editStyle;
        Width = 438;
        Height = 520;

        var heading = Label("Редактор", 24, 600);
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        SetTop(heading, 5);
        Children.Add(heading);

        var reset = new Button { Content = "Сбросить облик", FontSize = 13, Height = 34, Width = 145 };
        AutomationProperties.SetName(reset, "Восстановить облик питомца");
        ToolTipService.SetToolTip(reset, "Восстановить облик выбранного питомца");
        reset.Click += (_, _) => resetStyle();
        SetLeft(reset, 293);
        SetTop(reset, 5);
        Children.Add(reset);

        var toolbar = new Grid { Width = 438, Height = 58, ColumnSpacing = 6 };
        var booklet = new Grid { Width = 436, Margin = new Thickness(0, 0, 21, 0) };
        foreach (var (section, name, icon, width) in Sections)
        {
            toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
            var button = new Button
            {
                Background = ink.Card, BorderBrush = ink.Stroke, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12), HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(0),
            };
            var art = new EditorSectionIcons(icon);
            var symbol = new Viewbox { Width = 25, Height = 25, Child = art.View };
            var caption = Label(name, 12, 500);
            caption.HorizontalAlignment = HorizontalAlignment.Center;
            var content = new StackPanel { Spacing = 2, Children = { symbol, caption } };
            AutomationProperties.SetAccessibilityView(content, AccessibilityView.Raw);
            button.Content = content;
            button.FocusVisualPrimaryBrush = art.SelectedBorder;
            button.FocusVisualMargin = new Thickness(-2);
            button.Resources["ButtonBackgroundPointerOver"] = art.SelectedBackground;
            button.Resources["ButtonBackgroundPressed"] = art.SelectedBackground;
            button.Resources["ButtonBorderBrushPointerOver"] = art.SelectedBorder;
            button.Resources["ButtonBorderBrushPressed"] = art.SelectedBorder;
            AutomationProperties.SetName(button, name);
            ToolTipService.SetToolTip(button, name);
            button.Click += (_, _) => SelectSection(section);
            button.KeyDown += (_, args) => NavigateTabs(section, args);
            Grid.SetColumn(button, toolbar.ColumnDefinitions.Count - 1);
            toolbar.Children.Add(button);

            var form = new StackPanel { Spacing = 6, Margin = new Thickness(16, 13, 16, 14), Visibility = Visibility.Collapsed };
            var title = Label(name, 19, 600);
            AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level2);
            form.Children.Add(title);
            booklet.Children.Add(form);
            tabs.Add(section, new Tab(button, form, caption, art));
        }
        SetTop(toolbar, 54);
        Children.Add(toolbar);

        scroll = new ScrollViewer
        {
            Width = 457, Height = 394, Content = booklet, HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalScrollMode = ScrollMode.Disabled,
        };
        var card = new Border
        {
            Width = 438, Height = 396, Background = ink.Card, BorderBrush = ink.Stroke, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(15),
        };
        SetTop(card, 124);
        Children.Add(card);
        SetLeft(scroll, 1);
        SetTop(scroll, 125);
        Children.Add(scroll);

        pendingForms.Add(Section.Coat, () => BuildCoat(tabs[Section.Coat].Body));
        pendingForms.Add(Section.Face, () => nose = BuildFace(tabs[Section.Face].Body));
        pendingForms.Add(Section.Shape, () => BuildShape(tabs[Section.Shape].Body));
        pendingForms.Add(Section.Accessories, () => BuildAccessories(tabs[Section.Accessories].Body));
        pendingForms.Add(Section.Outline, () => BuildOutline(tabs[Section.Outline].Body));
        pendingForms.Add(Section.Actions, () =>
        {
            var page = tabs[Section.Actions].Body;
            behavior.Build(page);
            page.Children.Add(Label("Предпросмотр", 16, 600));
            skeleton = BuildActions(page, play, showBones, resetView);
        });
    }

    internal void UpdateIcons(Skin style)
    {
        foreach (var tab in tabs.Values)
            tab.Icon.Update(style, ink);
    }

    internal void Refresh(Skin style, bool detailedSliders, bool scrollToTop = false)
    {
        syncing = true;
        detailMode = detailedSliders;
        try
        {
            UpdateIcons(style);
            bool picture = style.animal == global::Animal.picture;
            tabs[Section.Face].Button.IsEnabled = !picture;
            tabs[Section.Shape].Button.IsEnabled = !picture;
            tabs[Section.Accessories].Button.IsEnabled = !picture;
            var target = tabs[preferredSection].Button.IsEnabled ? preferredSection : Section.Coat;
            if (pendingForms.Remove(target, out var build))
                build();

            foreach (var read in readStyle)
                read(style);
            foreach (var slider in sliders)
                slider.ShowDetails = detailedSliders;
            foreach (var palette in palettes)
                palette.ShowDetails = detailedSliders;
            if (nose is not null)
                nose.ShowDetails = detailedSliders;
            if (skeleton is not null)
                skeleton.ShowDetails = detailedSliders;
            ShowSection(target);
            if (scrollToTop)
                scroll.ChangeView(null, 0, null, disableAnimation: true);
        }
        finally { syncing = false; }
    }

    private void SelectSection(Section section)
    {
        preferredSection = section;
        // Each edit replaces the style, including edits that don't rebuild the current form.
        Refresh(currentStyle(), detailMode);
    }

    private void ShowSection(Section section)
    {
        if (section == activeSection)
            return;

        foreach (var (key, tab) in tabs)
        {
            bool selected = key == section;
            tab.Body.Visibility = Shown(selected);
            tab.Button.Background = selected ? tab.Icon.SelectedBackground : ink.Card;
            tab.Button.BorderBrush = selected ? tab.Icon.SelectedBorder : ink.Stroke;
            tab.Caption.Foreground = selected ? tab.Icon.SelectedText : ink.Text;
            tab.Button.BorderThickness = new Thickness(selected ? 2 : 1);
            AutomationProperties.SetItemStatus(tab.Button, selected ? "Выбрано" : "");
        }
        activeSection = section;
        scroll.ChangeView(null, 0, null, disableAnimation: true);
    }

    private void NavigateTabs(Section from, KeyRoutedEventArgs args)
    {
        if (args.Key is not (VirtualKey.Left or VirtualKey.Right or VirtualKey.Home or VirtualKey.End))
            return;

        var available = Sections.Select(item => item.Section).Where(key => tabs[key].Button.IsEnabled).ToArray();
        int current = Array.IndexOf(available, from);
        int index = args.Key switch
        {
            VirtualKey.Left => (current + available.Length - 1) % available.Length,
            VirtualKey.Right => (current + 1) % available.Length,
            VirtualKey.Home => 0,
            _ => available.Length - 1,
        };
        var target = available[index];
        SelectSection(target);
        tabs[target].Button.Focus(FocusState.Keyboard);
        args.Handled = true;
    }

    private void BuildCoat(StackPanel page)
    {
        AddWords(page, "Эмодзи", 16, s => s.emoji, (s, text) => s.emoji = text, s => s.animal == global::Animal.picture);
        AddPicker(page, "Узор", Patterns, s => (int)s.pattern, (s, i) => s.pattern = (global::Pattern)i, refresh: true);
        AddPalette(page, "Основной цвет шерсти", s => s.fur, (s, color) => s.fur = color);
        AddPalette(page, "Дополнительный цвет шерсти", s => s.fur2, (s, color) => s.fur2 = color,
            s => s.pattern != global::Pattern.solid || s.animal == global::Animal.bear);
        AddPalette(page, "Цвет внутри ушей", s => s.inner, (s, color) => s.inner = color);

        var advanced = new StackPanel { Margin = new Thickness(0, 3, 0, 0) };
        AddPicker(advanced, "Вид питомца", Animals, s => (int)s.animal, (s, i) =>
        {
            var species = (global::Animal)i;
            if (s.word == Skin.Word(s.animal))
                s.word = Skin.Word(species);
            s.fluff = species == global::Animal.fox ? 2.4f : s.animal == global::Animal.fox ? 1f : s.fluff;
            s.animal = species;
        }, hideForPicture: false, refresh: true);
        page.Children.Add(new Expander
        {
            Header = "Дополнительные параметры", Content = advanced, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        });
    }

    private EditorToggle BuildFace(StackPanel page)
    {
        AddSlider(page, "Размер глаз", "eyeSize", 0.6, 1.4, s => s.eyeSize, (s, v) => s.eyeSize = v);
        AddSlider(page, "Размер зрачков", "pupilSize", 0.3, 0.95, s => s.pupilSize, (s, v) => s.pupilSize = v);
        AddPalette(page, "Цвет глаз", s => s.eye, (s, color) => s.eye = color);
        AddPalette(page, "Цвет зрачков", s => s.pupil, (s, color) => s.pupil = color);

        var toggle = new EditorToggle("Нос") { HorizontalAlignment = HorizontalAlignment.Right };
        var row = AddRow(page, "Нос", toggle);
        toggle.Toggled += (_, _) =>
        {
            if (!syncing)
                edit(s => s.nose = toggle.IsOn);
        };
        readStyle.Add(s =>
        {
            toggle.IsOn = s.nose;
            row.Visibility = Shown(s.animal is global::Animal.cat or global::Animal.bunny or global::Animal.bear);
        });
        return toggle;
    }

    private void BuildShape(StackPanel page)
    {
        AddSlider(page, "Тело", "body", 0.8, 1.35, s => s.chub, (s, v) => s.chub = v);
        AddSlider(page, "Голова", "head", 0.8, 1.25, s => s.head, (s, v) => s.head = v);
        AddSlider(page, "Уши", "ears", 0.5, 1.5, s => s.ears, (s, v) => s.ears = v);
        AddSlider(page, "Хвост", "tail", 0.4, 1.3, s => s.tail, (s, v) => s.tail = v);
        AddSlider(page, "Пушистость", "fluff", 0.8, 3, s => s.fluff, (s, v) => s.fluff = v,
            s => s.animal is not (global::Animal.bunny or global::Animal.bear));
    }

    private void BuildAccessories(StackPanel page)
    {
        AddPicker(page, "Аксессуар", Accessories, s => (int)s.accessory, (s, i) => s.accessory = (global::Accessory)i, refresh: true);
        AddPalette(page, "Цвет аксессуара", s => s.accessoryColor, (s, color) => s.accessoryColor = color,
            s => s.accessory != global::Accessory.none);
    }

    private void BuildOutline(StackPanel page)
    {
        AddSlider(page, "Толщина обводки", "edge", 0, 2, s => s.outlineWidth, (s, v) => s.outlineWidth = v, allowPicture: true);
        AddPalette(page, "Цвет обводки", s => s.outline, (s, color) => s.outline = color, hideForPicture: false);
        AddWords(page, "Фраза питомца", 10, s => s.word, (s, value) => s.word = value);
        AddPalette(page, "Цвет сердечек", s => s.accent, (s, color) => s.accent = color, hideForPicture: false);
    }

    private EditorToggle BuildActions(StackPanel page, Action<global::Act> play, Action<bool> showBones, Action resetView)
    {
        var actions = new ComboBox { ItemsSource = Actions.Select(action => action.Name).ToArray(), SelectedIndex = 0, MinWidth = 164 };
        AutomationProperties.SetName(actions, "Действие питомца");
        var run = new Button { Content = "Запустить" };
        run.Click += (_, _) => play(Actions[actions.SelectedIndex].Action);
        page.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { actions, run } });

        var toggle = new EditorToggle("Показать скелет") { HorizontalAlignment = HorizontalAlignment.Right };
        toggle.Toggled += (_, _) => showBones(toggle.IsOn);
        readStyle.Add(s => toggle.IsEnabled = s.animal != global::Animal.picture);
        AddRow(page, "Показать скелет", toggle);

        var resetAngle = new Button { Content = "Сбросить ракурс" };
        resetAngle.Click += (_, _) => resetView();
        page.Children.Add(resetAngle);
        return toggle;
    }

    private void AddSlider(StackPanel page, string title, string part, double minimum, double maximum,
        Func<Skin, float> get, Action<Skin, float> set, Func<Skin, bool>? enabled = null, bool allowPicture = false)
    {
        const double step = 0.01;
        double coarse = Math.Round((maximum - minimum) / 10, 2);
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition());
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titleLabel = Label(title, 14);
        titleLabel.VerticalAlignment = VerticalAlignment.Center;
        layout.Children.Add(titleLabel);

        var entry = new NumberBox
        {
            Width = 85, Height = 32, Minimum = minimum, Maximum = maximum, SmallChange = step, LargeChange = coarse,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden,
            ValidationMode = NumberBoxValidationMode.InvalidInputOverwritten,
            NumberFormatter = new DecimalFormatter { IntegerDigits = 1, FractionDigits = 2 },
            HorizontalAlignment = HorizontalAlignment.Right, FontSize = 13,
        };
        AutomationProperties.SetName(entry, $"{title}, точное значение");
        Grid.SetColumn(entry, 1);
        layout.Children.Add(entry);

        var slider = new PrecisionSlider
        {
            Part = part, Height = 32, Minimum = minimum, Maximum = maximum, StepFrequency = step,
            SmallChange = step, LargeChange = coarse, HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetLabeledBy(slider, titleLabel);
        Grid.SetRow(slider, 1);
        Grid.SetColumnSpan(slider, 2);
        layout.Children.Add(slider);

        void SetValue(double raw)
        {
            if (syncing || !double.IsFinite(raw))
                return;

            double value = Math.Round(Math.Clamp(raw, minimum, maximum), 2);
            syncing = true;
            try
            {
                slider.Value = value;
                entry.Value = value;
            }
            finally { syncing = false; }
            edit(s => set(s, (float)value));
        }

        slider.ValueChanged += (_, args) => SetValue(args.NewValue);
        entry.ValueChanged += (_, args) => SetValue(args.NewValue);
        readStyle.Add(s =>
        {
            double value = Math.Round(get(s), 2);
            slider.Value = value;
            entry.Value = value;
            bool editable = (allowPicture || s.animal != global::Animal.picture) && (enabled == null || enabled(s));
            slider.IsEnabled = editable;
            entry.IsEnabled = editable;
        });
        sliders.Add(slider);
        page.Children.Add(layout);
    }

    private void AddPicker(StackPanel panel, string title, string[] choices, Func<Skin, int> get,
        Action<Skin, int> set, bool hideForPicture = true, bool refresh = false)
    {
        var picker = new ComboBox { ItemsSource = choices, MinWidth = 164, HorizontalAlignment = HorizontalAlignment.Right };
        picker.SelectionChanged += (_, _) =>
        {
            if (syncing || picker.SelectedIndex < 0)
                return;

            int index = picker.SelectedIndex;
            edit(s =>
            {
                set(s, index);
                if (refresh)
                    Refresh(s, detailMode);
            });
        };
        var row = AddRow(panel, title, picker);
        readStyle.Add(s =>
        {
            picker.SelectedIndex = get(s);
            row.Visibility = Shown(!hideForPicture || s.animal != global::Animal.picture);
        });
    }

    private void AddPalette(StackPanel page, string title, Func<Skin, string> get, Action<Skin, string> set,
        Func<Skin, bool>? show = null, bool hideForPicture = true)
    {
        var palette = new EditorColorPalette(title, EditorColorPalette.Presets);
        palette.ValueChanged += (_, value) =>
        {
            if (!syncing)
                edit(s => set(s, value));
        };
        readStyle.Add(s =>
        {
            palette.Value = get(s);
            palette.Visibility = Shown((!hideForPicture || s.animal != global::Animal.picture) && (show == null || show(s)));
        });
        palettes.Add(palette);
        page.Children.Add(palette);
    }

    private void AddWords(StackPanel panel, string title, int maxLength, Func<Skin, string> get,
        Action<Skin, string> set, Func<Skin, bool>? show = null)
    {
        var input = new TextBox { MaxLength = maxLength, Width = 164, HorizontalAlignment = HorizontalAlignment.Right };
        input.TextChanged += (_, _) =>
        {
            if (!syncing)
                edit(s => set(s, input.Text));
        };
        var row = AddRow(panel, title, input);
        readStyle.Add(s =>
        {
            input.Text = get(s);
            row.Visibility = Shown(show == null || show(s));
        });
    }

    private Grid AddRow(StackPanel owner, string title, Control control)
    {
        var row = new Grid { ColumnSpacing = 12 };
        control.VerticalAlignment = VerticalAlignment.Center;
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = Label(title, 14);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.TextWrapping = TextWrapping.Wrap;
        row.Children.Add(label);
        Grid.SetColumn(control, 1);
        row.Children.Add(control);
        AutomationProperties.SetLabeledBy(control, label);
        owner.Children.Add(row);
        return row;
    }

    private TextBlock Label(string value, double size, ushort weight = 400) => new()
    {
        Text = value, FontSize = size, FontWeight = new Windows.UI.Text.FontWeight { Weight = weight }, Foreground = ink.Text,
    };

    private static Visibility Shown(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
}
