using System.Diagnostics;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace CatCursor.WinUI;

internal sealed class PrecisionSlider : Slider
{
    private const int ThumbSize = 26;
    private const int ArtSize = 24;
    private static ControlTemplate? thumbTemplate;
    private readonly AccessibilitySettings accessibility = new();
    private readonly UISettings uiSettings = new();
    private readonly DispatcherQueueTimer strandTimer;
    private Thumb? horizontal;
    private Thumb? vertical;
    private StrandTrack? horizontalTrack;
    private StrandTrack? verticalTrack;
    private Action<double>? updateHorizontal;
    private Action<double>? updateVertical;
    private long motionStarted;
    private double impulse;
    private bool details;
    private string part = "size";

    public PrecisionSlider()
    {
        DefaultStyleKey = typeof(Slider);
        strandTimer = DispatcherQueue.CreateTimer();
        strandTimer.Interval = TimeSpan.FromSeconds(1d / 30);
        strandTimer.Tick += StrandTick;
        ActualThemeChanged += (_, _) => RefreshArtwork();
        ValueChanged += SliderValueChanged;
        IsEnabledChanged += (_, _) => UpdateArtwork();
        Unloaded += (_, _) => StopStrand();
        RegisterPropertyChangedCallback(IsDirectionReversedProperty, (_, _) => UpdateArtwork());
        RefreshArtwork();
    }

    public bool ShowDetails
    {
        get => details;
        set
        {
            if (details == value)
                return;
            details = value;
            if (details)
                StopStrand();
            RefreshArtwork();
        }
    }

    public string Part
    {
        get => part;
        set
        {
            if (part == value)
                return;
            part = value;
            RefreshArtwork();
        }
    }

    protected override void OnApplyTemplate()
    {
        horizontalTrack?.SetArt(null);
        verticalTrack?.SetArt(null);
        base.OnApplyTemplate();
        horizontal = GetTemplateChild("HorizontalThumb") as Thumb;
        vertical = GetTemplateChild("VerticalThumb") as Thumb;
        horizontalTrack = AttachTrack("Horizontal", horizontal, isVertical: false);
        verticalTrack = AttachTrack("Vertical", vertical, isVertical: true);
        RefreshArtwork();
    }

    private StrandTrack? AttachTrack(string name, Thumb? thumb, bool isVertical)
    {
        if (thumb is null || VisualTreeHelper.GetParent(thumb) is not Grid grid)
            return null;

        if (GetTemplateChild(name + "TrackRect") is Shape background)
            background.Opacity = 0;
        if (GetTemplateChild(name + "DecreaseRect") is Shape filled)
            filled.Opacity = 0;

        var strand = new StrandTrack(isVertical, UpdateArtwork);
        Grid.SetRowSpan(strand, Math.Max(1, grid.RowDefinitions.Count));
        Grid.SetColumnSpan(strand, Math.Max(1, grid.ColumnDefinitions.Count));
        grid.Children.Insert(grid.Children.IndexOf(thumb), strand);
        return strand;
    }

    private void RefreshArtwork()
    {
        bool dark = ActualTheme == ElementTheme.Dark;
        bool highContrast = accessibility.HighContrast;
        Color accent = highContrast ? uiSettings.GetColorValue(UIColorType.Accent)
            : details ? (dark ? Color.FromArgb(255, 247, 210, 115) : Color.FromArgb(255, 156, 99, 14))
            : (dark ? EditorArtwork.RaspberryDarkTheme : EditorArtwork.Raspberry);

        Color foreground = highContrast ? uiSettings.GetColorValue(UIColorType.Foreground)
            : dark ? Color.FromArgb(255, 247, 235, 219) : Color.FromArgb(255, 64, 46, 31);
        Color background = highContrast ? uiSettings.GetColorValue(UIColorType.Background)
            : dark ? Color.FromArgb(255, 59, 49, 39) : Color.FromArgb(255, 255, 249, 235);

        Color rest = highContrast ? foreground
            : details ? EditorArtwork.Hex(dark ? "6C6382" : "B3A8C9")
            : EditorArtwork.Hex(dark ? "856C73" : "D9C6B1");
        horizontalTrack?.SetColors(accent, rest, highContrast ? background : Colors.White);
        verticalTrack?.SetColors(accent, rest, highContrast ? background : Colors.White);
        updateHorizontal = Decorate(horizontal, horizontalTrack, accent, foreground, background, highContrast);
        updateVertical = Decorate(vertical, verticalTrack, accent, foreground, background, highContrast);
        UpdateArtwork();
    }

    private void UpdateArtwork()
    {
        double progress = Maximum > Minimum ? Math.Clamp((Value - Minimum) / (Maximum - Minimum), 0, 1) : 0;
        updateHorizontal?.Invoke(progress);
        updateVertical?.Invoke(progress);
        double wave = Wave(swing: true);
        horizontalTrack?.Update(progress, wave, details, IsDirectionReversed, IsEnabled);
        verticalTrack?.Update(progress, wave, details, IsDirectionReversed, IsEnabled);
    }

    private void SliderValueChanged(object sender, RangeBaseValueChangedEventArgs args)
    {
        bool hasInput = FocusState != FocusState.Unfocused || horizontal?.IsDragging == true || vertical?.IsDragging == true;
        if (!details && IsLoaded && Visibility == Visibility.Visible && hasInput &&
            Maximum > Minimum && uiSettings.AnimationsEnabled)
        {
            impulse = Math.Clamp(Wave(swing: false) + (args.NewValue - args.OldValue) / (Maximum - Minimum) * 5, -1, 1);
            motionStarted = Stopwatch.GetTimestamp();
            if (!strandTimer.IsRunning)
                strandTimer.Start();
        }
        UpdateArtwork();
    }

    private double Wave(bool swing)
    {
        if (motionStarted == 0)
            return 0;

        double time = Stopwatch.GetElapsedTime(motionStarted).TotalSeconds;
        return impulse * Math.Exp(-time * 3.6) * (swing ? Math.Cos(time * 26) : 1);
    }

    private void StrandTick(DispatcherQueueTimer sender, object args)
    {
        if (!IsLoaded || XamlRoot is not { IsHostVisible: true } || Stopwatch.GetElapsedTime(motionStarted).TotalSeconds >= 1.4)
            StopStrand();
        UpdateArtwork();
    }

    private void StopStrand()
    {
        strandTimer.Stop();
        motionStarted = 0;
    }

    private sealed class StrandTrack : Canvas
    {
        private readonly bool vertical;
        private readonly Action updateArtwork;
        private Canvas? art;
        private double? artCenter;
        private readonly SolidColorBrush accent = new();
        private readonly SolidColorBrush neutral = new();
        private readonly SolidColorBrush gleam = new();
        private readonly Path rest = new() { StrokeThickness = 2.8, StrokeDashCap = PenLineCap.Round,
            StrokeDashArray = new DoubleCollection { .1, 2.8 } };
        private readonly Path thread = new() { StrokeThickness = 4.8, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
        private readonly Path threadHighlight = new() { StrokeThickness = 1.2, Opacity = .52,
            StrokeDashArray = new DoubleCollection { 2.7, 4.1 } };
        private readonly Ellipse knot = new() { Width = 6, Height = 6 };
        private readonly Path restWedge = new();
        private readonly Path filledWedge = new();

        public StrandTrack(bool vertical, Action updateArtwork)
        {
            this.vertical = vertical;
            this.updateArtwork = updateArtwork;
            IsHitTestVisible = false;
            Loaded += (_, _) => Realign();
            SizeChanged += (_, _) => Realign();
            rest.Stroke = neutral;
            thread.Stroke = accent;
            threadHighlight.Stroke = gleam;
            knot.Fill = accent;
            restWedge.Fill = neutral;
            filledWedge.Fill = accent;
            Children.Add(rest);
            Children.Add(thread);
            Children.Add(threadHighlight);
            Children.Add(knot);
            Children.Add(restWedge);
            Children.Add(filledWedge);
        }

        public void SetArt(Canvas? next)
        {
            if (art is not null)
            {
                art.Loaded -= OnArtLoaded;
                art.SizeChanged -= OnArtSizeChanged;
            }

            art = next;
            artCenter = null;
            if (art is not null)
            {
                art.Loaded += OnArtLoaded;
                art.SizeChanged += OnArtSizeChanged;
            }
        }

        private void OnArtLoaded(object sender, RoutedEventArgs args) => Realign();

        private void OnArtSizeChanged(object sender, SizeChangedEventArgs args) => Realign();

        private void Realign()
        {
            if (art is { IsLoaded: true, ActualWidth: > 0, ActualHeight: > 0 } &&
                IsLoaded && ActualWidth > 0 && ActualHeight > 0 && art.XamlRoot == XamlRoot)
            {
                var point = art.TransformToVisual(this).TransformPoint(new Point(ArtSize / 2d, ArtSize / 2d));
                artCenter = vertical ? point.X : point.Y;
            }
            else
            {
                artCenter = null;
            }

            updateArtwork();
        }

        public void SetColors(Color strand, Color muted, Color highlight)
        {
            accent.Color = strand;
            neutral.Color = muted;
            gleam.Color = highlight;
        }

        public void Update(double fraction, double wave, bool details, bool reversed, bool enabled)
        {
            double length = vertical ? ActualHeight : ActualWidth;
            double depth = vertical ? ActualWidth : ActualHeight;
            if (length <= ThumbSize || depth <= 0)
                return;

            Opacity = enabled ? 1 : .45;
            rest.Visibility = thread.Visibility = threadHighlight.Visibility = knot.Visibility = details ? Visibility.Collapsed : Visibility.Visible;
            restWedge.Visibility = filledWedge.Visibility = details ? Visibility.Visible : Visibility.Collapsed;

            bool flip = vertical ^ reversed;
            Point At(double longitudinal, double crosswise)
            {
                double axis = flip ? length - longitudinal : longitudinal;
                return vertical ? new Point(crosswise, axis) : new Point(axis, crosswise);
            }

            double end = ThumbSize / 2d + fraction * (length - ThumbSize);
            double center = artCenter ?? depth / 2;
            if (details)
            {
                PathGeometry Wedge(double to)
                {
                    double expanded = 1.5 + 5.5 * to / length;
                    return StraightPath(At(0, center - 1.5), true, At(to, center - expanded),
                        At(to, center + expanded), At(0, center + 1.5));
                }
                restWedge.Data = Wedge(length);
                filledWedge.Data = Wedge(end);
                return;
            }

            const double start = 4;
            rest.Data = StraightPath(At(end, center), false, At(length - 3, center));

            int waves = Math.Max(1, (int)Math.Round((end - start) / 17));
            double step = (end - start) / waves;
            double amplitude = (5 + wave * 12) * (1 + (1 - fraction) * .5);
            Point first = At(start, center);
            PathGeometry ThreadPath()
            {
                var figure = new PathFigure { StartPoint = first, IsFilled = false };
                for (int index = 0; index < waves; index++)
                {
                    figure.Segments.Add(new QuadraticBezierSegment
                    {
                        Point1 = At(start + step * (index + .5), center + (index % 2 == 0 ? amplitude : -amplitude)),
                        Point2 = At(start + step * (index + 1), center)
                    });
                }
                var geometry = new PathGeometry();
                geometry.Figures.Add(figure);
                return geometry;
            }
            thread.Data = ThreadPath();
            threadHighlight.Data = ThreadPath();
            SetLeft(knot, first.X - knot.Width / 2);
            SetTop(knot, first.Y - knot.Height / 2);
        }

        private static PathGeometry StraightPath(Point first, bool closed, params Point[] points)
        {
            var figure = new PathFigure { StartPoint = first, IsClosed = closed, IsFilled = closed };
            foreach (Point point in points)
                figure.Segments.Add(new LineSegment { Point = point });
            var geometry = new PathGeometry();
            geometry.Figures.Add(figure);
            return geometry;
        }
    }

    private Action<double>? Decorate(Thumb? thumb, StrandTrack? track, Color accent, Color foreground, Color background, bool highContrast)
    {
        if (thumb is null)
            return null;

        (Canvas art, Action<double> update) = details
            ? PartArt(accent, foreground, background)
            : YarnArt(accent, foreground, background, highContrast);
        thumb.Width = thumb.Height = ThumbSize;
        thumb.Template = thumbTemplate ??= (ControlTemplate)XamlReader.Load("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                             TargetType="Thumb">
                <Grid Background="Transparent">
                    <VisualStateManager.VisualStateGroups>
                        <VisualStateGroup x:Name="CommonStates">
                            <VisualState x:Name="Normal" />
                            <VisualState x:Name="PointerOver">
                                <VisualState.Setters>
                                    <Setter Target="Art.Opacity" Value="0.88" />
                                </VisualState.Setters>
                            </VisualState>
                            <VisualState x:Name="Pressed">
                                <VisualState.Setters>
                                    <Setter Target="Art.Opacity" Value="0.76" />
                                </VisualState.Setters>
                            </VisualState>
                            <VisualState x:Name="Disabled">
                                <VisualState.Setters>
                                    <Setter Target="Art.Opacity" Value="0.40" />
                                </VisualState.Setters>
                            </VisualState>
                        </VisualStateGroup>
                    </VisualStateManager.VisualStateGroups>
                    <ContentPresenter x:Name="Art" Content="{TemplateBinding Tag}"
                                      IsHitTestVisible="False" HorizontalAlignment="Center"
                                      VerticalAlignment="Center" />
                </Grid>
            </ControlTemplate>
            """);
        track?.SetArt(art);
        thumb.Tag = art;
        return update;
    }

    private static (Canvas Art, Action<double> Update) YarnArt(Color accent, Color foreground, Color background, bool highContrast)
    {
        var art = EditorArtwork.Yarn(highContrast ? background : accent, highContrast: highContrast, contrastInk: foreground);
        var turn = new RotateTransform { CenterX = 12, CenterY = 12 };
        art.RenderTransform = turn;
        return (art, progress => turn.Angle = 18 + progress * 290);
    }

    private (Canvas Art, Action<double> Update) PartArt(Color accent, Color foreground, Color background)
    {
        var art = NewArt();
        Ellipse(art, 12, 12, 11, 11, background, accent, 1.2);
        var icon = NewArt();
        art.Children.Add(icon);
        var size = new ScaleTransform { CenterX = 12, CenterY = 12 };
        icon.RenderTransform = size;
        Action<double> update;

        switch (part)
        {
            case "eyeSize":
            case "pupilSize":
                Ellipse(icon, 12, 12, 6.4, 6.4, accent, foreground, 1);
                var pupil = Ellipse(icon, 12, 12, 3.4, 4.6, foreground);
                var pupilSize = new ScaleTransform { CenterX = 3.4, CenterY = 4.6 };
                pupil.RenderTransform = pupilSize;
                Ellipse(icon, 13.2, 10.2, 1.15, 1.15, background);
                update = part == "eyeSize"
                    ? progress => size.ScaleX = size.ScaleY = .7 + .45 * progress
                    : progress => pupilSize.ScaleX = .35 + .9 * progress;
                break;
            case "body":
                Ellipse(icon, 8, 16, 2.5, 2.2, foreground);
                Ellipse(icon, 16, 16, 2.5, 2.2, foreground);
                Ellipse(icon, 12, 11, 6.7, 5, accent, foreground, .9);
                update = progress => size.ScaleX = .72 + .43 * progress;
                break;
            case "head":
                Line(icon, "M 5.2,13 L 6,5 L 10,8 L 14,8 L 18,5 L 18.8,13 C 18.4,18 15,19 12,19 C 9,19 5.6,18 5.2,13 Z", foreground, .8, accent);
                Ellipse(icon, 9.4, 12.8, 1.1, 1.35, foreground);
                Ellipse(icon, 14.6, 12.8, 1.1, 1.35, foreground);
                update = progress => size.ScaleX = size.ScaleY = .72 + .42 * progress;
                break;
            case "ears":
                Line(icon, "M 4.8,17 L 7.3,6 L 11.6,16.9 Z M 12.4,16.9 L 16.7,6 L 19.2,17 Z", foreground, .9, accent);
                Line(icon, "M 6.7,15.2 L 7.9,10.6 L 9.9,15.2 Z M 14.1,15.2 L 16.1,10.6 L 17.3,15.2 Z", foreground, 0, background);
                update = progress => size.ScaleY = .62 + .5 * progress;
                break;
            case "tail":
            case "fluff":
                Path tail = Line(icon, "M 6.5,17 C 9,18 15.5,18.3 16.8,13 C 17.8,9 14.5,8 17.5,6.1", foreground, 3.4);
                update = part == "tail"
                    ? progress => size.ScaleY = .65 + .47 * progress
                    : progress => tail.StrokeThickness = 2.5 + 2.5 * progress;
                break;
            case "edge":
                var edge = Ellipse(icon, 12, 12, 6, 6, accent, foreground, 1);
                update = progress => edge.StrokeThickness = .7 + 2.8 * progress;
                break;
            default:
                Ellipse(icon, 12, 14.5, 4.1, 3.2, foreground);
                Ellipse(icon, 6.3, 10.3, 1.65, 2.2, foreground);
                Ellipse(icon, 10, 7.7, 1.6, 2.2, foreground);
                Ellipse(icon, 14, 7.7, 1.6, 2.2, foreground);
                Ellipse(icon, 17.7, 10.3, 1.65, 2.2, foreground);
                update = part == "opacity"
                    ? progress => icon.Opacity = .28 + .72 * progress
                    : progress => size.ScaleX = size.ScaleY = .62 + .5 * progress;
                break;
        }

        return (art, update);
    }

    private static Canvas NewArt() => new() { Width = ArtSize, Height = ArtSize, IsHitTestVisible = false };

    private static Ellipse Ellipse(Canvas art, double x, double y, double radiusX, double radiusY,
        Color fill, Color? stroke = null, double thickness = 0)
    {
        var shape = new Ellipse { Width = 2 * radiusX, Height = 2 * radiusY, Fill = new SolidColorBrush(fill) };
        if (stroke is Color color)
        {
            shape.Stroke = new SolidColorBrush(color);
            shape.StrokeThickness = thickness;
        }
        Canvas.SetLeft(shape, x - radiusX);
        Canvas.SetTop(shape, y - radiusY);
        art.Children.Add(shape);
        return shape;
    }

    private static Path Line(Canvas art, string data, Color stroke, double thickness, Color? fill = null)
    {
        var path = new Path
        {
            Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), data),
            Stroke = new SolidColorBrush(stroke),
            StrokeThickness = thickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };
        if (fill is Color color)
            path.Fill = new SolidColorBrush(color);
        art.Children.Add(path);
        return path;
    }
}
