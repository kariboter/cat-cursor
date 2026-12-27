using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Skin = global::Style;

namespace CatCursor.WinUI;

/// <summary>Interactive view of the original three-dimensional pet rig.</summary>
internal sealed class PetPreview : UserControl, IDisposable
{
    private const float DefaultHeading = -2.3f;
    private const int IdleFrames = 30;
    private const int LongIdleFrames = 18;
    private const int InteractionMilliseconds = 320;
    private const double LongIdleSeconds = 3;
    private const int AutoMotionFrames = 120;
    private const int MaximumPreviewFrames = 240;
    private const int MaximumRasterWidth = 480;
    private const int MaximumGpuWidth = 720;
    private const double InitialMotionQuality = 1;

    private readonly Animator animator = new();
    private readonly Grid gpuAnchor = new() { IsHitTestVisible = false };
    private readonly Image image = new() { Stretch = Stretch.Uniform, IsHitTestVisible = false };
    private readonly ScaleTransform zoom = new();
    private readonly InputSystemCursor turnCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
    private readonly DispatcherQueueTimer timer;
    private readonly PreviewMetrics? metrics = PreviewMetrics.Open();
    private Skin style = Skin.Builtins[0].Copy();
    private readonly PreviewGestures gestures;
    private XamlRoot? hostRoot;
    private CompositionPetSurface? gpu;
    private PetRaster? raster;
    private WriteableBitmap? bitmap;
    private Stream? pixels;
    private long lastFrame;
    private long lastInteraction;
    private long idleSince;
    private long lastQualityChange;
    private double nextCompositorFrame;
    private TimeSpan lastCompositorTime = TimeSpan.MinValue;
    private double motionQuality = InitialMotionQuality;
    private int frames;
    private int batchFrames;
    private int batchBusy;
    private int renderWidth;
    private int renderHeight;
    private string? shownStickerPath;
    private bool loaded;
    private bool active = true;
    private bool rendering;
    private bool resetting;
    private bool showBones;
    private bool rendererStarted;
    private bool rendererReady;
    private bool gpuUnavailable = Environment.GetEnvironmentVariable("CAT_CURSOR_WINUI_PREVIEW_GPU") == "0";
    private bool modelUnavailable;
    private bool stickerUnavailable;
    private bool disposed;

    private readonly Palette palette;

    internal PetPreview(Palette palette)
    {
        this.palette = palette;
        UseSystemFocusVisuals = true;
        FocusVisualMargin = new Thickness(61, 56, 61, 56);
        IsTabStop = false;
        AutomationProperties.SetName(this, "Предпросмотр питомца");
        AutomationProperties.SetHelpText(this, "Перетащите питомца или используйте стрелки влево и вправо. Home возвращает исходный ракурс.");

        var artwork = new Grid { RenderTransform = zoom, RenderTransformOrigin = new Windows.Foundation.Point(.5, .5) };
        artwork.Children.Add(gpuAnchor);
        artwork.Children.Add(image);
        var viewport = new Grid { Background = new SolidColorBrush(Colors.Transparent) };
        viewport.Children.Add(artwork);
        Content = viewport;
        SizeChanged += (_, args) => viewport.Clip = new RectangleGeometry
        {
            Rect = new Windows.Foundation.Rect(0, 0, args.NewSize.Width, args.NewSize.Height)
        };

        timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(1d / IdleFrames);
        timer.Tick += Tick;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => ReconcileClock());
        gestures = new PreviewGestures(this, () => active && IsTabStop, delta =>
        {
            resetting = false;
            animator.heading = M.wrapAngle(animator.heading + delta);
            MarkMotion();
        }, MarkMotion, ResetView);
    }

    internal bool ShowBones
    {
        get => showBones;
        set
        {
            if (showBones == value)
                return;
            showBones = value;
            MarkMotion();
        }
    }

    internal bool IsRendererReady => rendererReady;

    internal event EventHandler? RendererReady;

    internal void WarmRenderer()
    {
        if (rendererStarted || disposed)
            return;

        rendererStarted = true;
        _ = WarmRendererAsync(DispatcherQueue);
    }

    private async Task WarmRendererAsync(DispatcherQueue dispatcher)
    {
        long start = Stopwatch.GetTimestamp();
        Exception? failure = null;
        try
        {
            await Task.Run(static () => Renderer.Shared).ConfigureAwait(false);
        }
        catch (Exception error) when (IsRendererError(error) || error is NotSupportedException)
        {
            failure = error;
        }

        double durationMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        dispatcher.TryEnqueue(() =>
        {
            if (disposed)
                return;

            metrics?.ReportPhase("renderer_warmup", durationMs);
            rendererReady = failure is null;
            if (failure is not null)
            {
                Debug.WriteLine(failure);
                metrics?.ReportFailure(failure);
                modelUnavailable = true;
            }
            UpdateRotationAvailability();
            ReconcileClock();
            if (rendererReady)
                RendererReady?.Invoke(this, EventArgs.Empty);
        });
    }

    private void UpdateRotationAvailability()
    {
        IsTabStop = rendererReady && style.animal != Animal.picture && !modelUnavailable;
        ProtectedCursor = IsTabStop ? turnCursor : null;
        if (!IsTabStop)
            gestures.EndDrag();
    }

    internal int Frames
    {
        get => frames;
        set
        {
            int next = value == 0 ? 0 : Math.Clamp(value, 1, MaximumPreviewFrames);
            if (next == frames)
                return;

            frames = next;
            idleSince = Stopwatch.GetTimestamp();
            nextCompositorFrame = 0;
            ReconcileClock();
        }
    }

    internal double PreviewScale
    {
        get => zoom.ScaleX;
        set
        {
            double next = Math.Clamp(value, .36, 1.5);
            if (Math.Abs(zoom.ScaleX - next) < .001)
                return;
            zoom.ScaleX = zoom.ScaleY = next;
            MarkMotion();
        }
    }

    internal void Apply(Skin updatedStyle)
    {
        if (disposed)
            return;

        bool wasPicture = style.animal == Animal.picture;
        style = updatedStyle.Copy();
        bool isPicture = style.animal == Animal.picture;
        if (isPicture && !wasPicture)
            ReleaseGpu();
        UpdateRotationAvailability();
        if (isPicture ? stickerUnavailable : modelUnavailable || !rendererReady)
        {
            ShowSticker();
        }
        else if (wasPicture != isPicture)
        {
            ReleaseRaster();
            ReleaseBitmap();
            image.Source = null;
            shownStickerPath = null;
        }
        MarkMotion();
    }

    private bool showingToy;

    internal Plaything Toy { set => animator.toys = value; }

    internal void ShowToy(Plaything toy)
    {
        animator.toys = toy;
        Play(toy == Plaything.none ? Act.idle : Act.play);
        showingToy = toy != Plaything.none;
    }

    internal void Play(Act action)
    {
        showingToy = false;
        animator.gait = action == Act.run ? 2.7f : 1.5f;
        animator.play(action, restart: true);
        MarkMotion();
    }

    internal void ResetView()
    {
        gestures.EndDrag();
        resetting = true;
        MarkMotion();
    }

    internal void SetActive(bool value)
    {
        if (active == value || disposed)
            return;

        active = value;
        if (!active)
            gestures.EndDrag();
        else
            idleSince = Stopwatch.GetTimestamp();
        ReconcileClock();
    }

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        loaded = true;
        idleSince = Stopwatch.GetTimestamp();
        hostRoot = XamlRoot;
        if (hostRoot is not null)
            hostRoot.Changed += HostChanged;
        ReconcileClock();
    }

    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        loaded = false;
        DetachRoot();
        gestures.EndDrag();
        ReconcileClock();
    }

    private void HostChanged(XamlRoot sender, XamlRootChangedEventArgs args) => ReconcileClock();

    private void DetachRoot()
    {
        if (hostRoot is not null)
            hostRoot.Changed -= HostChanged;
        hostRoot = null;
    }

    private void MarkMotion()
    {
        lastInteraction = idleSince = Stopwatch.GetTimestamp();
        ReconcileClock();
    }

    private bool IsPerforming => animator.act is not (Act.idle or Act.sit or Act.sleep);

    private int TargetFrames(long now)
    {
        bool interactive = resetting || (lastInteraction != 0 && Stopwatch.GetElapsedTime(lastInteraction, now).TotalMilliseconds < InteractionMilliseconds);
        bool longIdle = frames == 0 && idleSince != 0 && Stopwatch.GetElapsedTime(idleSince, now).TotalSeconds >= LongIdleSeconds;
        int limit = frames == 0 ? AutoMotionFrames : frames;
        int target = interactive || IsPerforming ? limit : Math.Min(limit, longIdle ? LongIdleFrames : IdleFrames);
        if (style.animal == Animal.picture || gpuUnavailable)
            target = Math.Min(target, IdleFrames);
        return target;
    }

    private void ReconcileClock()
    {
        bool visible = !disposed && loaded && active && Visibility == Visibility.Visible && hostRoot is { IsHostVisible: true };
        bool picture = style.animal == Animal.picture;
        if (visible && !picture && !rendererReady && !modelUnavailable)
            WarmRenderer();

        bool shouldRender = visible && (picture ? !stickerUnavailable : rendererReady && !modelUnavailable);
        if (!shouldRender)
        {
            timer.Stop();
            SetRendering(false);
            lastFrame = 0;
            ReleaseGpu();
            ReleaseRaster();
            ReleaseBitmap();
            metrics?.Pause();
            return;
        }

        int target = TargetFrames(Stopwatch.GetTimestamp());
        bool useCompositor = target > IdleFrames;
        SetRendering(useCompositor);
        if (useCompositor)
        {
            timer.Stop();
        }
        else
        {
            TimeSpan interval = TimeSpan.FromSeconds(1d / target);
            if (timer.Interval != interval)
                timer.Interval = interval;
            if (!timer.IsRunning)
                timer.Start();
        }
    }

    private void SetRendering(bool value)
    {
        if (rendering == value)
            return;

        rendering = value;
        nextCompositorFrame = 0;
        lastCompositorTime = TimeSpan.MinValue;
        if (value)
            CompositionTarget.Rendering += OnCompositorRendering;
        else
            CompositionTarget.Rendering -= OnCompositorRendering;
    }

    private void Tick(DispatcherQueueTimer sender, object args)
    {
        long now = Stopwatch.GetTimestamp();
        RenderFrame(now, TargetFrames(now));
    }

    private void OnCompositorRendering(object? sender, object args)
    {
        if (args is RenderingEventArgs renderingArgs)
        {
            if (renderingArgs.RenderingTime == lastCompositorTime)
                return;
            lastCompositorTime = renderingArgs.RenderingTime;
        }

        long now = Stopwatch.GetTimestamp();
        int target = TargetFrames(now);
        double period = Stopwatch.Frequency / (double)target;
        if (nextCompositorFrame == 0 || now - nextCompositorFrame > period)
            nextCompositorFrame = now;
        if (now + period * .10 < nextCompositorFrame)
        {
            metrics?.Record(now, PreviewFrameResult.Skipped, 0, target, renderWidth, renderHeight);
            return;
        }
        nextCompositorFrame += period;
        RenderFrame(now, target);
    }

    private void RenderFrame(long now, int target)
    {
        if (disposed || !active || hostRoot is not { IsHostVisible: true } root || ActualWidth <= 0 || ActualHeight <= 0)
            return;

        // Keep the animation clock in real time at the slower automatic rate. The pose spring clamps internally.
        float maxDelta = frames == 0 && target == LongIdleFrames ? .1f : .05f;
        float deltaTime = lastFrame == 0 ? 1f / target : Math.Clamp((float)Stopwatch.GetElapsedTime(lastFrame, now).TotalSeconds, .001f, maxDelta);
        lastFrame = now;
        animator.step(deltaTime);
        if (animator.finished || (showingToy && animator.t >= 6.5f))
            Play(Act.idle);

        if (resetting)
        {
            float delta = M.wrapAngle(DefaultHeading - animator.heading);
            resetting = MathF.Abs(delta) > .005f;
            animator.heading = resetting ? M.wrapAngle(animator.heading + delta * (1 - MathF.Exp(-15 * deltaTime))) : DefaultHeading;
        }

        double dipWidth = Math.Min(ActualWidth, ActualHeight * Rig.CanvasW / Rig.CanvasH);
        double nativeWidth = dipWidth * root.RasterizationScale;
        PreviewFrameResult result = DrawFrame(now, nativeWidth, target);
        if (metrics is not null)
            metrics.Record(now, result, Stopwatch.GetElapsedTime(now).TotalMilliseconds, target, renderWidth, renderHeight);
        ReconcileClock();
    }

    private PreviewFrameResult DrawFrame(long now, double nativeWidth, int target)
    {
        if (style.animal != Animal.picture && !gpuUnavailable)
        {
            try
            {
                if (gpu is null)
                {
                    long init = Stopwatch.GetTimestamp();
                    gpu = new CompositionPetSurface(gpuAnchor);
                    metrics?.ReportPhase("composition_init", Stopwatch.GetElapsedTime(init).TotalMilliseconds);
                }
                double quality = target > IdleFrames ? motionQuality : 1;
                renderWidth = TextureWidth(Math.Min(nativeWidth, MaximumGpuWidth) * quality, MaximumGpuWidth);
                renderHeight = TextureHeight(renderWidth);
                bool submitted = gpu.TryDraw(style, animator, renderWidth, renderHeight, ShowBones, palette, (float)PreviewScale, out bool decorations);
                AdjustQuality(now, target, submitted);
                if (!submitted)
                    return PreviewFrameResult.Busy;

                if (decorations)
                {
                    Surface surface = gpu.Decorations;
                    EnsureBitmap(surface.w, surface.h);
                    SendFrame(surface.bits, surface.w, surface.h, pixels!, bitmap!);
                }
                else if (image.Source is not null)
                {
                    image.Source = null;
                    shownStickerPath = null;
                }
                return PreviewFrameResult.GpuSubmitted;
            }
            catch (Exception error) when (IsRendererError(error) || error is NotSupportedException)
            {
                Debug.WriteLine(error);
                metrics?.ReportFailure(error);
                gpuUnavailable = true;
                ReleaseGpu();
            }
        }

        try
        {
            renderWidth = TextureWidth(nativeWidth, MaximumRasterWidth);
            renderHeight = TextureHeight(renderWidth);
            if (raster?.Width != renderWidth || raster.Height != renderHeight)
            {
                ReleaseRaster();
                raster = new PetRaster(renderWidth, renderHeight);
            }
            raster!.Draw(style, animator, renderWidth / Rig.CanvasW, skeleton: ShowBones);
            EnsureBitmap(renderWidth, renderHeight);
            SendFrame(raster.Pixels, renderWidth, renderHeight, pixels!, bitmap!);
            return PreviewFrameResult.BitmapUpdated;
        }
        catch (Exception error) when (IsRendererError(error))
        {
            Debug.WriteLine(error);
            metrics?.ReportFailure(error);
            if (style.animal == Animal.picture)
                stickerUnavailable = true;
            else
                modelUnavailable = true;
            gestures.EndDrag();
            ReleaseRaster();
            ReleaseBitmap();
            UpdateRotationAvailability();
            ShowSticker();
            return PreviewFrameResult.Skipped;
        }
    }

    private void AdjustQuality(long now, int target, bool submitted)
    {
        if (target <= IdleFrames)
        {
            batchFrames = batchBusy = 0;
            return;
        }

        batchFrames++;
        if (!submitted)
            batchBusy++;
        if (batchFrames < 20)
            return;

        double dropped = batchBusy / (double)batchFrames;
        batchFrames = batchBusy = 0;
        if (lastQualityChange != 0 && Stopwatch.GetElapsedTime(lastQualityChange, now).TotalMilliseconds < 350)
            return;

        double next = dropped > .20 ? Math.Max(.55, motionQuality - .12) : motionQuality;
        if (Math.Abs(next - motionQuality) > .001)
        {
            motionQuality = next;
            lastQualityChange = now;
        }
    }

    private static bool IsRendererError(Exception error) =>
        error is InvalidOperationException or ExternalException or ArgumentException or DllNotFoundException;

    private static int TextureWidth(double width, int maximum) => Math.Clamp((int)Math.Round(width), 1, maximum);

    private static int TextureHeight(int width) => Math.Max(1, (int)Math.Round(width * Rig.CanvasH / Rig.CanvasW));

    private static unsafe void SendFrame(nint sourcePixels, int width, int height, Stream pixelStream, WriteableBitmap destination)
    {
        var source = new ReadOnlySpan<byte>((void*)sourcePixels, width * height * 4);
        pixelStream.Position = 0;
        pixelStream.Write(source);
        destination.Invalidate();
    }

    private void EnsureBitmap(int width, int height)
    {
        if (bitmap?.PixelWidth != width || bitmap.PixelHeight != height)
        {
            ReleaseBitmap();
            bitmap = new WriteableBitmap(width, height);
            pixels = bitmap.PixelBuffer.AsStream();
        }
        if (image.Source != bitmap)
        {
            image.Source = bitmap;
            shownStickerPath = null;
        }
    }

    private void ShowSticker()
    {
        string id = style.animal == Animal.picture ? "frog" : Skin.Builtins.FirstOrDefault(pet => pet.animal == style.animal)?.id ?? "midnight";
        string asset = Path.Combine(AppContext.BaseDirectory, "Assets", "Pets", id + ".png");
        string chosen = Path.Combine(AppContext.BaseDirectory, "Assets", "Pets", Path.GetFileName(style.id) + ".png");
        string path = File.Exists(chosen) ? chosen : asset;
        if (shownStickerPath == path)
            return;
        image.Source = new BitmapImage(new Uri(path));
        shownStickerPath = path;
    }

    private void ReleaseRaster()
    {
        raster?.Dispose();
        raster = null;
    }

    private void ReleaseGpu()
    {
        gpu?.Dispose();
        gpu = null;
    }

    private void ReleaseBitmap()
    {
        pixels?.Dispose();
        pixels = null;
        if (image.Source == bitmap)
            image.Source = null;
        bitmap = null;
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        gestures.EndDrag();
        SetRendering(false);
        DetachRoot();
        timer.Stop();
        timer.Tick -= Tick;
        ProtectedCursor = null;
        turnCursor.Dispose();
        ReleaseGpu();
        ReleaseRaster();
        ReleaseBitmap();
        metrics?.Dispose();
    }
}
