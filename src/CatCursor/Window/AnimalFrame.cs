#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;
using Windows.UI;
using Gdi = System.Drawing;
using Gdi2D = System.Drawing.Drawing2D;
using Path = Microsoft.UI.Xaml.Shapes.Path;

using static CatCursor.WinUI.FrameNative;
using static CatCursor.WinUI.FrameContours;

namespace CatCursor.WinUI;

internal sealed class AnimalFrame : IDisposable
{
    private const int CanvasWidth = 1056;
    private const int CanvasHeight = 700;
    private const int BodyTop = 84;
    private const int BodyWidth = 960;
    private const int BodyRadius = 22;

    private readonly Window window;
    private readonly Canvas root;
    private readonly Canvas artwork = new() { Width = CanvasWidth, Height = CanvasHeight, IsHitTestVisible = false };
    private readonly ScaleTransform scale = new();
    private readonly Transform? originalTransform;
    private readonly OverlappedPresenter presenter;
    private readonly InputNonClientPointerSource nonClientInput;
    private readonly SubclassProc subclass;
    private readonly nint hwnd;
    private readonly bool originalTitleBar;
    private readonly bool originalBorder;
    private readonly bool originalResizable;
    private readonly bool originalMaximizable;
    private readonly bool originalExtended;
    private readonly nint originalWindowStyle;
    private readonly nint originalExStyle;
    private readonly uint originalBorderColor;
    private readonly uint originalCornerPreference;
    private readonly uint originalRenderingPolicy;
    private readonly RectInt32[] originalCaption;
    private readonly List<Contour> silhouette = new();
    private readonly List<InkPath> smoothArtwork = new();
    private FrameArtworkLayer? artworkLayer;
    private int artworkRevision;
    private bool artworkLayerUnavailable;
    private double pixelScale = 1;
    private PointI clientOffset;
    private nint currentMonitor;
    private Appearance? currentAppearance;
    private bool moving;
    private bool updateQueued;
    private bool fitAfterRestore;
    private bool disposed;
    private bool suppressNativeFrame;

    public AnimalFrame(Window window, Canvas root)
    {
        this.window = window;
        this.root = root;
        hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        presenter = (OverlappedPresenter)window.AppWindow.Presenter;
        originalTitleBar = presenter.HasTitleBar;
        originalBorder = presenter.HasBorder;
        originalResizable = presenter.IsResizable;
        originalMaximizable = presenter.IsMaximizable;
        originalExtended = window.ExtendsContentIntoTitleBar;
        originalWindowStyle = GetWindowLongPtr(hwnd, WindowStyle);
        originalExStyle = GetWindowLongPtr(hwnd, ExtendedStyle);
        originalBorderColor = GetDwmAttribute(DwmBorderColor, DwmDefaultColor);
        originalCornerPreference = GetDwmAttribute(DwmCornerPreference, 0);
        originalRenderingPolicy = GetDwmAttribute(DwmRenderingPolicy, 0);
        originalTransform = root.RenderTransform;
        nonClientInput = InputNonClientPointerSource.GetForWindowId(window.AppWindow.Id);
        originalCaption = nonClientInput.GetRegionRects(NonClientRegionKind.Caption);
        subclass = WindowMessage;

        if (!SetWindowSubclass(hwnd, subclass, 0, 0))
            throw new InvalidOperationException("Unable to monitor the pet window's DPI and display changes.");

        try
        {
            window.ExtendsContentIntoTitleBar = true;
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.SetBorderAndTitleBar(false, false);
            suppressNativeFrame = true;
            ApplyNativeFrame(restore: false);

            root.RenderTransform = scale;
            root.Children.Insert(0, artwork);
            root.Loaded += RootLoaded;
            window.Closed += WindowClosed;
            var initial = Appearance.From(global::Style.Builtins[0]);
            RenderPet(initial);
            FitWindow(center: true);
            currentAppearance = initial;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Apply(string id)
    {
        Apply(Array.Find(global::Style.Builtins, pet => pet.id == id) ?? global::Style.Builtins[0]);
    }

    public void Apply(global::Style style)
    {
        if (disposed)
            return;

        var appearance = Appearance.From(style);
        if (currentAppearance == appearance)
            return;

        RenderPet(appearance);
        UpdateWindowRegion();
        currentAppearance = appearance;
    }

    private void RootLoaded(object sender, RoutedEventArgs args) => QueueFit();

    private void WindowClosed(object sender, WindowEventArgs args) => Release(closing: true);

    public void Dispose() => Release(closing: false);

    private void Release(bool closing)
    {
        if (disposed)
            return;

        disposed = true;
        suppressNativeFrame = false;
        root.Loaded -= RootLoaded;
        window.Closed -= WindowClosed;
        RemoveWindowSubclass(hwnd, subclass, 0);
        artworkLayer?.Dispose();
        artworkLayer = null;
        if (closing || !IsWindow(hwnd))
            return;

        root.Children.Remove(artwork);
        root.RenderTransform = originalTransform;
        SetWindowRgn(hwnd, 0, true);
        presenter.SetBorderAndTitleBar(originalBorder, originalTitleBar);
        presenter.IsResizable = originalResizable;
        presenter.IsMaximizable = originalMaximizable;
        window.ExtendsContentIntoTitleBar = originalExtended;
        ApplyNativeFrame(restore: true);
        if (originalCaption.Length == 0)
            nonClientInput.ClearRegionRects(NonClientRegionKind.Caption);
        else
            nonClientInput.SetRegionRects(NonClientRegionKind.Caption, originalCaption);
    }

    private nint WindowMessage(nint handle, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == WmEnterSizeMove)
            moving = true;
        if (message == WmExitSizeMove)
            moving = false;
        if (message == WmNcDestroy)
            RemoveWindowSubclass(handle, subclass, id);

        nint result = DefSubclassProc(handle, message, wParam, lParam);
        if (message is WmMove or WmSize or WmShowWindow or WmWindowPosChanged)
            artworkLayer?.Synchronize();
        int styleIndex = unchecked((int)wParam);
        if (suppressNativeFrame && message == WmStyleChanging && lParam != 0 && styleIndex is WindowStyle or ExtendedStyle)
        {
            // USER32 derives the extended edge from WS_DLGFRAME, so keep both style words consistent.
            var change = Marshal.PtrToStructure<StyleChange>(lParam);
            uint mask = styleIndex == WindowStyle ? (uint)FrameStyle : (uint)WindowEdge;
            if ((change.New & mask) != 0)
            {
                change.New &= ~mask;
                Marshal.StructureToPtr(change, lParam, false);
            }
        }
        if (message is WmDpiChanged or WmDisplayChange or WmExitSizeMove ||
            (suppressNativeFrame && message == WmStyleChanged && styleIndex is WindowStyle or ExtendedStyle) ||
            (suppressNativeFrame && message == WmShowWindow && wParam != 0) ||
            (suppressNativeFrame && message == WmActivate && (wParam & 0xFFFF) != 0) ||
            (suppressNativeFrame && message == WmThemeChanged) ||
            (message == WmSettingChange && wParam == SpiSetWorkArea) ||
            (message == WmSize && wParam == SizeRestored && fitAfterRestore) ||
            (message == WmMove && !moving && MonitorFromWindow(hwnd, MonitorNearest) != currentMonitor))
            QueueFit();

        return result;
    }

    private void QueueFit()
    {
        if (disposed || updateQueued)
            return;

        updateQueued = window.DispatcherQueue.TryEnqueue(() =>
        {
            updateQueued = false;
            if (disposed)
                return;

            fitAfterRestore = IsIconic(hwnd);
            if (!fitAfterRestore)
                FitWindow(center: false);
        });
    }

    private void FitWindow(bool center)
    {
        ApplyNativeFrame(restore: false);
        nint monitor = MonitorFromWindow(hwnd, MonitorNearest);
        var monitorInfo = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref monitorInfo) || !GetWindowRect(hwnd, out RectI bounds) ||
            !GetClientRect(hwnd, out RectI client))
            return;

        currentMonitor = monitor;
        double dpiScale = GetDpiForWindow(hwnd) / 96.0;
        int frameWidth = bounds.Width - client.Width;
        int frameHeight = bounds.Height - client.Height;
        RectI work = monitorInfo.Work;
        int padding = (int)Math.Round(16 * dpiScale);
        pixelScale = Math.Min(dpiScale, Math.Min(
            Math.Max(1, work.Width - frameWidth - 2 * padding) / (double)CanvasWidth,
            Math.Max(1, work.Height - frameHeight - 2 * padding) / (double)CanvasHeight));

        scale.ScaleX = scale.ScaleY = pixelScale / dpiScale;
        int width = Pixels(CanvasWidth) + frameWidth;
        int height = Pixels(CanvasHeight) + frameHeight;
        int x = bounds.Left;
        int y = bounds.Top;
        if (center)
        {
            x = work.Left + (work.Width - width) / 2;
            y = work.Top + (work.Height - height) / 2;
        }
        else if (!moving)
        {
            x = Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - width));
            y = Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - height));
        }

        if (width != bounds.Width || height != bounds.Height || x != bounds.Left || y != bounds.Top)
            SetWindowPos(hwnd, 0, x, y, width, height, SwpNoActivate | SwpNoZOrder);

        var origin = new PointI();
        if (ClientToScreen(hwnd, ref origin) && GetWindowRect(hwnd, out bounds))
            clientOffset = new PointI(origin.X - bounds.Left, origin.Y - bounds.Top);

        UpdateWindowRegion();

        // The switch and caption buttons occupy the remaining client area on the right.
        nonClientInput.SetRegionRects(NonClientRegionKind.Caption, new[] {
            new RectInt32(Pixels(80), Pixels(86), Pixels(756) - Pixels(80), Pixels(138) - Pixels(86))
        });
    }

    private void ApplyNativeFrame(bool restore)
    {
        bool styleChanged = ChangeStyleBits(WindowStyle, FrameStyle, restore ? originalWindowStyle : 0);
        bool edgeChanged = ChangeStyleBits(ExtendedStyle, WindowEdge, restore ? originalExStyle : 0);
        if (styleChanged || edgeChanged)
        {
            if (!SetWindowPos(hwnd, 0, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged))
                System.Diagnostics.Trace.WriteLine($"Cat Cursor: recalculating the window frame failed ({Marshal.GetLastPInvokeError()}).");
        }

        SetDwmAttribute(DwmRenderingPolicy, restore ? originalRenderingPolicy : DwmRenderingDisabled);
        SetDwmAttribute(DwmCornerPreference, restore ? originalCornerPreference : DwmDoNotRound);
        SetDwmAttribute(DwmBorderColor, restore ? originalBorderColor : DwmNoColor);
    }

    private bool ChangeStyleBits(int index, nint mask, nint requested)
    {
        nint style = GetWindowLongPtr(hwnd, index);
        nint updated = (style & ~mask) | (requested & mask);
        if (style == updated)
            return false;

        if (SetWindowLongPtr(hwnd, index, updated) == 0 && Marshal.GetLastPInvokeError() != 0)
        {
            System.Diagnostics.Trace.WriteLine($"Cat Cursor: changing window style {index} failed ({Marshal.GetLastPInvokeError()}).");
            return false;
        }
        return true;
    }

    private uint GetDwmAttribute(uint attribute, uint fallback) =>
        DwmGetWindowAttribute(hwnd, attribute, out uint value, sizeof(uint)) >= 0 ? value : fallback;

    private void SetDwmAttribute(uint attribute, uint value)
    {
        int result = DwmSetWindowAttribute(hwnd, attribute, in value, sizeof(uint));
        if (result < 0 && result != unchecked((int)0x80070057))
            System.Diagnostics.Trace.WriteLine($"Cat Cursor: changing DWM attribute {attribute} failed (0x{result:X8}).");
    }

    private int Pixels(double coordinate) => (int)Math.Round(coordinate * pixelScale);

    private void UpdateWindowRegion()
    {
        RefreshArtworkLayer();
        int diameter = Pixels(2 * BodyRadius);
        nint region = CreateRoundRectRgn(clientOffset.X, clientOffset.Y + Pixels(BodyTop),
            clientOffset.X + Pixels(BodyWidth), clientOffset.Y + Pixels(CanvasHeight), diameter, diameter);
        if (region == 0)
            throw new InvalidOperationException("Unable to create the pet window region.");

        try
        {
            if (artworkLayer != null)
            {
                nint opaque = artworkLayer.CreateOpaqueRegion(clientOffset.X, clientOffset.Y);
                if (opaque != 0)
                {
                    try
                    {
                        if (CombineRgn(region, region, opaque, RgnOr) == 0)
                            DisableArtworkLayer();
                    }
                    finally { DeleteObject(opaque); }
                }
                else
                {
                    DisableArtworkLayer();
                }
            }

            if (artworkLayer == null)
                AddFallbackSilhouette(region);

            if (SetWindowRgn(hwnd, region, true) == 0)
                throw new InvalidOperationException("Unable to apply the pet window region.");

            // USER32 owns the region after a successful SetWindowRgn call.
            region = 0;
        }
        finally
        {
            if (region != 0)
                DeleteObject(region);
        }
    }

    private void AddFallbackSilhouette(nint region)
    {
        foreach (Contour contour in silhouette)
        {
            PointI[] points = contour.Flatten(pixelScale, clientOffset);
            nint piece = CreatePolygonRgn(points, points.Length, Winding);
            if (piece == 0)
                throw new InvalidOperationException("Unable to create part of the pet window region.");
            try
            {
                if (CombineRgn(region, region, piece, RgnOr) == 0)
                    throw new InvalidOperationException("Unable to combine the pet window regions.");
            }
            finally { DeleteObject(piece); }
        }
    }

    private void RefreshArtworkLayer()
    {
        if (artworkLayerUnavailable)
            return;
        try
        {
            artworkLayer ??= FrameArtworkLayer.Create(hwnd);
            if (artworkLayer == null || !artworkLayer.Update(Pixels(CanvasWidth), Pixels(CanvasHeight), artworkRevision,
                pixelScale, Pixels(BodyTop), Pixels(BodyWidth), DrawSmoothArtwork))
                DisableArtworkLayer();
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or ExternalException)
        {
            System.Diagnostics.Trace.WriteLine(error);
            DisableArtworkLayer();
        }
    }

    private void DisableArtworkLayer()
    {
        artworkLayer?.Dispose();
        artworkLayer = null;
        artworkLayerUnavailable = true;
    }

    private void RenderPet(Appearance appearance)
    {
        artwork.Children.Clear();
        silhouette.Clear();
        smoothArtwork.Clear();
        artworkRevision++;

        DrawTail(appearance);
        DrawEar(appearance, right: false);
        DrawEar(appearance, right: true);
    }

    private void DrawEar(Appearance appearance, bool right)
    {
        string id = appearance.Shape;
        Palette palette = appearance.Colors;
        Contour outer = id switch
        {
            "marmalade" => MarmaladeEar,
            "tuxedo" => TuxedoEar,
            "calico" => right ? CatEar : MarmaladeEar,
            "siamese" => SiameseEar,
            "smoke" => SmokeEar,
            "santa" => right ? CatEar : SantaEar,
            "fox" => FoxEar,
            "bunny" => right ? BunnyEar.Transform(.96, 1, 145, 84) : BunnyEar,
            "bear" => BearEar,
            "puppy" => right ? PuppyEar.Transform(.88, .92, 210, 84) : PuppyEar,
            "frog" => FrogEye,
            _ => CatEar
        };

        string fur = id switch
        {
            "calico" => right ? "352727" : palette.Secondary,
            "siamese" or "puppy" => palette.Secondary,
            "santa" when !right => palette.Accessory,
            _ => palette.Fur
        };

        double width = 1 + .26 * (appearance.EarScale - 1);
        double height = Math.Min(appearance.EarScale, BodyTop / (BodyTop - outer.MinimumY));
        Contour Side(Contour part)
        {
            Contour fitted = part.Transform(width, height, 143, BodyTop);
            return right ? fitted.Transform(-1, 1, BodyWidth / 2, 0) : fitted;
        }
        void Detail(Contour part, string color) => Paint(Side(part), color);

        AddSilhouette(Side(outer), fur);
        switch (id)
        {
            case "bunny":
                Detail(BunnyInner, palette.Inner);
                Detail(BunnyHighlight, "FDE0DD");
                break;
            case "bear":
                Detail(BearInner, palette.Inner);
                break;
            case "puppy":
                Detail(PuppyInner, right ? "8B5230" : "CD9667");
                break;
            case "frog":
                Detail(Oval(135, 57, 34, 30), "F9F5D1");
                Detail(Oval(135, 59, 15, 20), "253E29");
                Detail(Oval(130, 50, 5, 6), "FFFFFF");
                break;
            case "fox":
                Detail(FoxTip, palette.Inner);
                Detail(FoxInner, palette.Secondary);
                break;
            case "santa" when !right:
                Detail(SantaShadow, "AE292A");
                Detail(SantaTrim, "FFF6EE");
                Detail(Oval(109, 20, 13, 14), "FFF6EE");
                break;
            default:
                Detail(CatInner, palette.Inner);
                Detail(CatEarSheen, Mix(palette.Inner, 0xFFFFFF, .17));
                if (id is "marmalade" or "smoke")
                    Detail(CatStripe, palette.Secondary);
                if (id == "calico")
                    Detail(CalicoPatch, right ? palette.Secondary : palette.Fur);
                break;
        }
    }

    private void DrawTail(Appearance appearance)
    {
        string id = appearance.Shape;
        Palette palette = appearance.Colors;
        double stretchX = id switch { "siamese" => .82, "santa" => .89, _ => 1 };
        double stretchY = id switch { "tuxedo" => 1.07, "calico" => .90, "santa" => .87, _ => 1 };
        double size = appearance.TailScale;
        double maximumWidth = id switch { "bunny" or "bear" or "frog" => 1.20, "puppy" => 1.10, _ => 1 };
        double maximumHeight = id switch { "fox" => 1, "tuxedo" => 1.08, "bunny" or "bear" or "puppy" or "frog" => 1.22, _ => 1.06 };
        double width = Math.Min(stretchX * size, maximumWidth);
        double height = Math.Min(stretchY * size, maximumHeight);
        Contour Fit(Contour part) => part.Transform(width, height, 948, 596);
        void Detail(Contour part, string color) => Paint(Fit(part), color);

        switch (id)
        {
            case "fox":
                AddSilhouette(Fit(FoxTail), palette.Fur);
                Detail(FoxTailTip, palette.Secondary);
                break;
            case "bunny":
                AddSilhouette(Fit(BunnyTail), palette.Fur);
                Detail(BunnyTailShade, palette.Secondary);
                break;
            case "bear":
                AddSilhouette(Fit(Oval(964, 556, 36, 34)), palette.Fur);
                Detail(Oval(977, 546, 11, 6), "A97750");
                break;
            case "puppy":
                AddSilhouette(Fit(PuppyTail), palette.Secondary);
                Detail(PuppyTailTip, palette.Fur);
                break;
            case "frog":
                AddSilhouette(Fit(FrogFoot), palette.Fur);
                Detail(Oval(982, 570, 6, 8), "96C976");
                Detail(Oval(996, 581, 5, 7), "96C976");
                Detail(Oval(1007, 594, 5, 6), "96C976");
                break;
            default:
                string fur = id == "siamese" ? palette.Secondary : palette.Fur;
                bool fluffy = id is "marmalade" or "smoke";
                AddSilhouette(Fit(fluffy ? FluffyTail : CatTail), fur);
                if (fluffy)
                {
                    Detail(TailStripeHigh, palette.Secondary);
                    Detail(TailStripeMiddle, palette.Secondary);
                    Detail(TailStripeLow, palette.Secondary);
                }
                else if (id is "tuxedo" or "santa" or "calico")
                {
                    Detail(CatTailTip, id == "santa" ? "FFF6EE" : palette.Secondary);
                    if (id == "calico")
                        Detail(CalicoTailPatch, "352727");
                    if (id == "santa")
                        Detail(SantaTailRibbon, palette.Accessory);
                }
                else
                {
                    Detail(CatTailHighlight, id == "siamese" ? palette.Inner : palette.Secondary);
                }
                break;
        }
    }

    private void AddSilhouette(Contour contour, string color)
    {
        silhouette.Add(contour);
        Paint(contour, color, outline: true);
    }

    private void Paint(Contour contour, string color, bool outline = false)
    {
        Color fill = ColorFromHex(color);
        smoothArtwork.Add(new InkPath(contour, Gdi.Color.FromArgb(fill.R, fill.G, fill.B), outline));
        var path = new Path { Data = contour.Geometry(), Fill = new SolidColorBrush(fill), IsHitTestVisible = false };
        if (outline)
        {
            byte Shade(byte channel) => (byte)(channel * .74);
            path.Stroke = new SolidColorBrush(Color.FromArgb(255, Shade(fill.R), Shade(fill.G), Shade(fill.B)));
            path.StrokeThickness = 2;
        }
        artwork.Children.Add(path);
    }

    private void DrawSmoothArtwork(Gdi.Graphics graphics)
    {
        Gdi2D.GraphicsState? partClip = null;
        foreach (var ink in smoothArtwork)
        {
            using var path = ink.Contour.DrawingGeometry();
            if (ink.Outline)
            {
                if (partClip != null)
                    graphics.Restore(partClip);

                var bounds = path.GetBounds();
                var light = Tint(ink.Color, Gdi.Color.White, .12);
                var shade = Tint(ink.Color, Gdi.Color.Black, .19);
                using var fur = new Gdi2D.LinearGradientBrush(bounds, light, shade, Gdi2D.LinearGradientMode.ForwardDiagonal);
                using var edge = new Gdi.Pen(Tint(ink.Color, Gdi.Color.Black, .28), 1.25f) { LineJoin = Gdi2D.LineJoin.Round };
                graphics.FillPath(fur, path);
                graphics.DrawPath(edge, path);

                partClip = graphics.Save();
                graphics.SetClip(path, Gdi2D.CombineMode.Intersect);
            }
            else
            {
                var bounds = path.GetBounds();
                var shade = Tint(ink.Color, Gdi.Color.Black, .12);
                using var detail = new Gdi2D.LinearGradientBrush(bounds, ink.Color, shade, Gdi2D.LinearGradientMode.Vertical);
                graphics.FillPath(detail, path);
            }
        }
        if (partClip != null)
            graphics.Restore(partClip);
    }

    private static Gdi.Color Tint(Gdi.Color from, Gdi.Color to, double amount) => Gdi.Color.FromArgb(
        (int)Math.Round(from.R + (to.R - from.R) * amount),
        (int)Math.Round(from.G + (to.G - from.G) * amount),
        (int)Math.Round(from.B + (to.B - from.B) * amount));

    private static string Mix(string hex, int rgb, double amount)
    {
        var a = ColorFromHex(hex);
        var b = Tint(Gdi.Color.FromArgb(a.R, a.G, a.B), Gdi.Color.FromArgb(rgb | unchecked((int)0xFF000000)), amount);
        return $"{b.R:X2}{b.G:X2}{b.B:X2}";
    }

    private readonly record struct InkPath(Contour Contour, Gdi.Color Color, bool Outline);

    private static Color ColorFromHex(string hex)
    {
        uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb);
        return Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }

    private readonly record struct Palette(string Fur, string Secondary, string Inner, string Accessory);

    private readonly record struct Appearance(string Shape, Palette Colors, double EarScale, double TailScale)
    {
        public static Appearance From(global::Style style)
        {
            string shape = style.animal switch
            {
                Animal.fox => "fox",
                Animal.bunny => "bunny",
                Animal.bear => "bear",
                Animal.dog => "puppy",
                Animal.picture => "frog",
                _ when style.accessory == Accessory.santa => "santa",
                _ => style.pattern switch
                {
                    Pattern.tabby => style.id == "smoke" ? "smoke" : "marmalade",
                    Pattern.tuxedo => "tuxedo",
                    Pattern.patches => "calico",
                    Pattern.points => "siamese",
                    _ => "midnight"
                }
            };
            Palette colors = style.animal == Animal.picture
                ? new Palette("6BA951", "F9F5D1", "253E29", style.accessoryColor)
                : new Palette(style.fur, style.fur2, style.inner, style.accessoryColor);
            double ears = float.IsFinite(style.ears) ? Math.Clamp(style.ears, .65, 1.35) : 1;
            double tail = float.IsFinite(style.tail) ? Math.Clamp(style.tail, .7, 1.22) : 1;
            return new Appearance(shape, colors, ears, tail);
        }
    }
}
