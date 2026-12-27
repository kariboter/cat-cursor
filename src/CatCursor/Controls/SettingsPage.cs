using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static CatCursor.WinUI.StudioUi;

namespace CatCursor.WinUI;

internal sealed class SettingsPage
{
    private readonly Palette ink;
    private readonly StudioUi ui;
    private readonly Func<PreviewSettings> read;
    private readonly Action<PreviewSettings> change;
    private readonly StackPanel settingsOptions = new() { Width = 438, Spacing = 12 };
    private readonly Dictionary<int, Button> rateButtons = [];
    private readonly List<Action<PreviewSettings?>> refresh = [];
    private bool syncing;
    private PreviewSettings State => read();
    internal Grid View { get; } = new() { Width = 458, Height = 520 };

    internal SettingsPage(Palette palette, StudioUi controls, Func<PreviewSettings> settings,
        Action<PreviewSettings> changed)
    {
        ink = palette;
        ui = controls;
        read = settings;
        change = changed;
        View.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        View.RowDefinitions.Add(new RowDefinition());
        var heading = ui.Text("Настройки", 24, Semibold);
        AutomationProperties.SetHeadingLevel(heading, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        heading.Margin = new Thickness(0, 5, 0, 19);
        View.Children.Add(heading);
        var settingsScroll = new ScrollViewer
        {
            // Reserve the outer gutter for both the collapsed and expanded WinUI scroll bar.
            Content = settingsOptions,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Disabled,
        };
        Grid.SetRow(settingsScroll, 1);
        View.Children.Add(settingsScroll);
        BuildSliders();
        BuildMovementRate();
        BuildAnimationRate();
        BuildPointerOptions();
        BuildIdleRate();
        BuildAppearance();
        BuildReset();
        var version = typeof(SettingsPage).Assembly.GetName().Version!.ToString(3);
        var footer = ui.Text($"Cat Cursor · Версия {version}", 13, Regular, ink.Muted);
        footer.HorizontalAlignment = HorizontalAlignment.Center;
        footer.Margin = new Thickness(0, 3, 0, 14);
        AutomationProperties.SetAutomationId(footer, "ApplicationVersion");
        settingsOptions.Children.Add(footer);
        Refresh(null);
    }

    private void ChangePreferences(PreviewSettings value)
    {
        if (!syncing)
            change(value);
    }

    internal void Refresh(PreviewSettings? previous)
    {
        syncing = true;
        try
        {
            foreach (var update in refresh)
                update(previous);
        }
        finally { syncing = false; }
    }

    private void BuildSliders()
    {
        var (size, sizeReadout) = AddSlider("Размер", "size", PreviewSettings.MinimumSize, PreviewSettings.MaximumSize);
        var (opacity, opacityReadout) = AddSlider("Непрозрачность", "opacity", PreviewSettings.MinimumOpacity, PreviewSettings.MaximumOpacity);
        size.ValueChanged += (_, args) => ChangePreferences(State with { Size = (int)args.NewValue });
        opacity.ValueChanged += (_, args) => ChangePreferences(State with { Opacity = (int)args.NewValue });
        refresh.Add(previous =>
        {
            if (previous?.Size != State.Size)
            {
                size.Value = State.Size;
                sizeReadout.Text = $"{State.Size}%";
            }
            if (previous?.Opacity != State.Opacity)
            {
                opacity.Value = State.Opacity;
                opacityReadout.Text = $"{State.Opacity}%";
            }
            size.ShowDetails = opacity.ShowDetails = State.DetailedSliders;
        });
    }

    private void BuildMovementRate()
    {
        var rateCard = SettingCard();
        rateCard.Children.Add(ui.WithHelp(ui.Text("Частота перемещения на рабочем столе", 15, Semibold),
            "Как часто питомец меняет положение, следуя за мышью. Движение лап настраивается отдельно.",
            "Начните с 60 FPS. Попробуйте 120 для более плавного движения или 30 для экономии заряда."));
        var choices = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        rateCard.Children.Add(choices);
        for (int index = 0; index < PreviewSettings.FrameRates.Length; index++)
        {
            int rate = PreviewSettings.FrameRates[index];
            string label = $"{rate} FPS";
            var button = MakeButton(label, 126, 34, 9, ink.Surface, ink.Stroke, ink.Text, ink.Hover, ink.Active);
            button.Content = label;
            button.FontSize = 13;
            button.FontWeight = Medium;
            button.Click += (_, _) => ChangePreferences(State with { Frames = rate });
            rateButtons.Add(rate, button);
            choices.Children.Add(button);
        }
        refresh.Add(previous =>
        {
            if (previous?.Frames != State.Frames)
            {
                foreach (var (rate, button) in rateButtons)
                {
                    bool selected = rate == State.Frames;
                    button.Content = selected ? $"✓  {rate} FPS" : $"{rate} FPS";
                    button.Background = selected ? ink.Active : ink.Surface;
                    button.BorderBrush = selected ? ink.Accent : ink.Stroke;
                    button.Foreground = selected ? ink.Accent : ink.Text;
                    button.FontWeight = selected ? Semibold : Medium;
                    button.Resources["ButtonBorderBrushPointerOver"] = button.BorderBrush;
                    button.Resources["ButtonBorderBrushPressed"] = button.BorderBrush;
                    AutomationProperties.SetItemStatus(button, selected ? "Выбрано" : "");
                }
            }
        });
    }

    private void BuildAnimationRate()
    {
        const string animationTitle = "Частота анимации";
        const string animationHelp = "Ограничена частотой перемещения";
        var animationCard = SettingCard();
        var animationLabel = ui.Text(animationTitle, 15, Semibold);
        var title = ui.WithHelp(animationLabel,
            "Как часто меняется поза питомца при беге и других действиях. Предел задаёт частота перемещения.",
            "Для экономии оставьте 30 FPS. Для более плавного бега попробуйте 45 или 60 FPS.");
        var hint = ui.Text(animationHelp, 13, Regular, ink.Muted);
        hint.TextWrapping = TextWrapping.Wrap;
        var animationRate = new ComboBox
        {
            Width = 112,
            ItemsSource = PreviewSettings.AnimationFrameRates.Select(fps => $"{fps} FPS").ToArray(),
        };
        AutomationProperties.SetLabeledBy(animationRate, animationLabel);
        AutomationProperties.SetName(animationRate, animationTitle);
        AutomationProperties.SetHelpText(animationRate, animationHelp);
        animationRate.SelectionChanged += (_, _) =>
        {
            if (animationRate.SelectedIndex >= 0)
                ChangePreferences(State with { AnimationFrames = PreviewSettings.AnimationFrameRates[animationRate.SelectedIndex] });
        };
        animationCard.Children.Add(Row(new StackPanel { Spacing = 4, Children = { title, hint } }, animationRate));
        refresh.Add(previous =>
        {
            if (previous?.AnimationFrames != State.AnimationFrames)
                animationRate.SelectedIndex = Array.IndexOf(PreviewSettings.AnimationFrameRates, State.AnimationFrames);
        });
    }

    private void BuildIdleRate()
    {
        var rateLabel = ui.Text("Частота в покое", 13, Regular);
        var help = ui.WithHelp(rateLabel,
            "Предел частоты анимации, когда питомец спокойно стоит или сидит. Почти одинаковые кадры пропускаются. Для игры и сна действуют отдельные пределы.",
            "Начните с 15 FPS. Выберите 6 или 10 для экономии энергии, 30 для более плавных движений.");
        var rate = new ComboBox { Width = 112, ItemsSource = PreviewSettings.IdleFrameRates.Select(fps => $"{fps} FPS").ToArray() };
        AutomationProperties.SetLabeledBy(rate, rateLabel);
        AutomationProperties.SetName(rate, rateLabel.Text);
        rate.SelectionChanged += (_, _) =>
        {
            if (rate.SelectedIndex >= 0)
                ChangePreferences(State with { IdleFrames = PreviewSettings.IdleFrameRates[rate.SelectedIndex] });
        };
        SettingCard().Children.Add(Row(help, rate));
        refresh.Add(_ => rate.SelectedIndex = Array.IndexOf(PreviewSettings.IdleFrameRates, State.IdleFrames));
    }

    private void BuildPointerOptions()
    {
        var cursor = SettingCard();
        var laser = new EditorToggle("Лазерная точка", "Заменяет обычную стрелку на серую точку с белой обводкой, пока питомец на экране");
        var typing = new EditorToggle("Скрывать питомца при печати", "Питомец вернётся при движении мыши или через две секунды после набора");
        laser.Toggled += (_, _) => ChangePreferences(State with { LaserPointer = laser.IsOn });
        typing.Toggled += (_, _) => ChangePreferences(State with { HideWhenTyping = typing.IsOn });
        cursor.Children.Add(ui.ToggleRow("Лазерная точка", laser, double.NaN,
            "Пока питомец на экране, обычная стрелка Windows превращается в точку. Текстовый курсор сохраняет свою форму.",
            "Включите, чтобы питомец гонялся за точкой. Если цель трудно заметить, оставьте стрелку."));
        cursor.Children.Add(ui.ToggleRow("Скрывать питомца при печати", typing, double.NaN,
            "При наборе текста питомец плавно исчезает. Он возвращается при движении мыши или через две секунды после набора.",
            "Включите, если питомец закрывает текст или отвлекает при письме."));

        const string cacheRunTitle = "Кешировать бег";
        const string adaptiveAaTitle = "Адаптивное сглаживание";
        var cacheRun = new EditorToggle(cacheRunTitle, "Повторно использует кадры цикла бега");
        var adaptiveAa = new EditorToggle(adaptiveAaTitle, "Подбирает качество сглаживания для движения питомца");
        cacheRun.Toggled += (_, _) => ChangePreferences(State with { CacheRun = cacheRun.IsOn });
        adaptiveAa.Toggled += (_, _) => ChangePreferences(State with { AdaptiveAA = adaptiveAa.IsOn });
        cursor.Children.Add(ui.ToggleRow(cacheRunTitle, cacheRun, double.NaN,
            "При ровном беге видеокарта повторно использует кадры с похожей позой. Кеш занимает до 12 МиБ и очищается через 10 секунд без бега.",
            "Оставьте включённым для снижения нагрузки на видеокарту. Отключите, если важнее сэкономить видеопамять."));
        cursor.Children.Add(ui.ToggleRow(adaptiveAaTitle, adaptiveAa, double.NaN,
            "При быстром беге видеокарта упрощает сглаживание контуров, сохраняя чёткость деталей мордочки. В покое качество не меняется.",
            "Оставьте включённым для экономии энергии. Если на бегу заметны ступеньки по краям, отключите."));
        refresh.Add(previous =>
        {
            if (previous?.DetailedSliders != State.DetailedSliders)
                laser.ShowDetails = typing.ShowDetails = cacheRun.ShowDetails = adaptiveAa.ShowDetails = State.DetailedSliders;
            laser.IsOn = State.LaserPointer;
            typing.IsOn = State.HideWhenTyping;
            cacheRun.IsOn = State.CacheRun;
            adaptiveAa.IsOn = State.AdaptiveAA;
        });
    }

    private void BuildAppearance()
    {
        var appearance = SettingCard();
        var theme = AddAppearancePicker(appearance, "Тема", ["Системная", "Светлая", "Тёмная"]);
        var sliderLook = AddAppearancePicker(appearance, "Вид ползунков", ["Клубок", "Детали"]);
        var previewRateLabel = ui.Text("Частота 3D-превью", 14, Semibold);
        var help = ui.WithHelp(previewRateLabel,
            "Влияет только на модель в редакторе. В режиме «Авто» частота повышается при вращении и снижается в покое.",
            "Выберите «Авто» для плавного вращения и экономии энергии.");
        var previewRate = new ComboBox
        {
            ItemsSource = PreviewSettings.PreviewFrameRates.Select(fps => fps == 0 ? "Авто" : $"{fps} FPS").ToArray(),
            Width = 194,
        };
        AutomationProperties.SetLabeledBy(previewRate, previewRateLabel);
        AutomationProperties.SetName(previewRate, "Частота кадров 3D-превью");
        ToolTipService.SetToolTip(previewRate, "Авто повышает частоту при вращении и действиях");
        appearance.Children.Add(Row(help, previewRate));
        theme.SelectionChanged += (_, _) =>
        {
            if (theme.SelectedIndex >= 0)
                ChangePreferences(State with { Theme = (PreviewTheme)theme.SelectedIndex });
        };
        sliderLook.SelectionChanged += (_, _) =>
        {
            if (sliderLook.SelectedIndex >= 0)
                ChangePreferences(State with { DetailedSliders = sliderLook.SelectedIndex == 1 });
        };
        previewRate.SelectionChanged += (_, _) =>
        {
            if (previewRate.SelectedIndex >= 0)
                ChangePreferences(State with { PreviewFrames = PreviewSettings.PreviewFrameRates[previewRate.SelectedIndex] });
        };
        refresh.Add(previous =>
        {
            theme.SelectedIndex = (int)State.Theme;
            sliderLook.SelectedIndex = State.DetailedSliders ? 1 : 0;
            previewRate.SelectedIndex = Array.IndexOf(PreviewSettings.PreviewFrameRates, State.PreviewFrames);
        });
    }

    private void BuildReset()
    {
        const string resetLabel = "Восстановить по умолчанию";
        var reset = MakeButton(resetLabel, 226, 36, 10, TransparentBrush, TransparentBrush, ink.Accent, ink.Hover, ink.Active);
        reset.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            Children = { Glyph("\uE777", 15), ui.Text(resetLabel, 13, Medium, ink.Accent) },
        };
        reset.Click += (_, _) => ChangePreferences(State.ResetPreferences());
        settingsOptions.Children.Add(reset);
    }

    private ComboBox AddAppearancePicker(StackPanel appearance, string title, string[] options)
    {
        var label = ui.Text(title, 14, Semibold);
        var picker = new ComboBox { ItemsSource = options, Width = 194 };
        AutomationProperties.SetLabeledBy(picker, label);
        appearance.Children.Add(Row(label, picker));
        return picker;
    }

    private (PrecisionSlider, TextBlock) AddSlider(string title, string part, int minimum, int maximum)
    {
        var card = SettingCard();
        var label = ui.Text(title, 15, Semibold);
        var readout = ui.Text("", 14, Semibold, ink.Accent);
        readout.Width = 90;
        readout.TextAlignment = TextAlignment.Right;
        card.Children.Add(Row(label, readout));

        var slider = new PrecisionSlider
        {
            Part = part, Width = 403, Height = 38, Minimum = minimum, Maximum = maximum,
            StepFrequency = 1, SmallChange = 1, LargeChange = 10,
        };
        AutomationProperties.SetLabeledBy(slider, label);
        AutomationProperties.SetHelpText(slider, $"От {minimum} до {maximum} процентов");
        if (part == "opacity")
        {
            const string opacityHelp = "Применяется к питомцу рядом с указателем";
            ToolTipService.SetToolTip(slider, opacityHelp);
            AutomationProperties.SetHelpText(slider, $"От {minimum} до {maximum} процентов. {opacityHelp}.");
        }
        card.Children.Add(slider);
        var min = ui.Text($"{minimum}%", 12, Regular, ink.Muted);
        var max = ui.Text($"{maximum}%", 12, Regular, ink.Muted);
        max.Width = 70;
        max.TextAlignment = TextAlignment.Right;
        card.Children.Add(Row(min, max));
        return (slider, readout);
    }

    private static Grid Row(FrameworkElement left, FrameworkElement right)
    {
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        left.VerticalAlignment = right.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(right, 1);
        row.Children.Add(left);
        row.Children.Add(right);
        return row;
    }

    private StackPanel SettingCard()
    {
        var layout = new StackPanel { Spacing = 6 };
        settingsOptions.Children.Add(new Border
        {
            Padding = new Thickness(16, 11, 16, 12), CornerRadius = new CornerRadius(14),
            Background = ink.Card, BorderBrush = ink.Stroke, BorderThickness = new Thickness(1), Child = layout,
        });
        return layout;
    }
}
