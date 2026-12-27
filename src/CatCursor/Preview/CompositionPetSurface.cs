using System.Drawing;
using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using WinRT;

namespace CatCursor.WinUI;

/// <summary>Composes the preview swap chain under the XAML decorations.</summary>
internal sealed class CompositionPetSurface : IDisposable
{
    private static readonly Guid CompositorSwapChainInteropId = new("FC084699-67D8-40E1-ADE7-08901D84FFDA");
    private readonly FrameworkElement target;
    private readonly Renderer.PreviewDevice device;
    private readonly Compositor compositor;
    private SpriteVisual? visual;
    private CompositionSurfaceBrush? brush;
    private Surface? canvas;
    private nint surface;
    private bool attached;
    private bool disposed;

    internal CompositionPetSurface(FrameworkElement target)
    {
        this.target = target;
        compositor = ElementCompositionPreview.GetElementVisual(target).Compositor;
        device = new Renderer.PreviewDevice();
        try
        {
            visual = compositor.CreateSpriteVisual();
            visual.CompositeMode = CompositionCompositeMode.SourceOver;
            visual.IsVisible = false;
            ElementCompositionPreview.SetElementChildVisual(target, visual);
            attached = true;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal Surface Decorations => canvas!;

    internal bool TryDraw(global::Style style, Animator animation, int width, int height, bool skeleton,
        Palette palette, float zoom, out bool decorations)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        decorations = false;
        if (!device.CanSubmit())
            return false;

        Surface? replacement = null;
        CompositionSurfaceBrush? replacementBrush = null;
        nint replacementSurface = 0;
        try
        {
            if (canvas?.w != width || canvas.h != height)
            {
                replacement = new Surface(width, height);
                replacementSurface = device.CreateSurface(width, height, out nint swapChain);
                replacementBrush = CreateBrush(compositor, swapChain);
            }

            Surface current = replacement ?? canvas!;
            float scale = width / Rig.CanvasW;
            float progress = animation.act == Act.loading ? M.frac(animation.time * 1.1f) : -1f;
            RigFrame frame = Rig.Build(animation.pose, style, animation.heading + animation.spin, animation.eyes, progress, animation.time,
                scratch: current.LiveFrame, bones: skeleton);
            // The WinUI swap-chain brush can display the transparent area as black.
            // Composite the card behind the pet in the same pass, without a readback.
            static V4 Rgba(global::Windows.UI.Color c) => new(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f);
            var card = new Renderer.PreviewCard
            {
                top = Rgba(palette.Preview.GradientStops[0].Color),
                bottom = Rgba(palette.Preview.GradientStops[1].Color),
                halo = Rgba(palette.Halo.Color),
                sparkle = Rgba(palette.Sparkle.Color),
                shine = Rgba(palette.Shine.Color),
                transform = new V4(480f * zoom / width, 440f * zoom / height, width * .5f, height * .5f)
            };
            if (!device.TrySubmit(frame, current, scale, replacement is null ? surface : replacementSurface, in card))
                return false;

            if (replacement is not null)
            {
                // Keep displaying the old size until the new swap chain contains its first frame.
                visual!.Brush = replacementBrush;
                (brush, replacementBrush) = (replacementBrush, brush);
                (surface, replacementSurface) = (replacementSurface, surface);
                (canvas, replacement) = (replacement, canvas);
            }

            decorations = skeleton || Effects.Active(animation);
            if (decorations)
            {
                current.Clear();
                using (var context = Graphics.FromImage(current.bmp))
                {
                    Effects.Setup(context, current.h, scale);
                    Effects.Draw(context, animation, frame, style, skeleton);
                }
                Native.GdiFlush();
            }

            // Swap chain dimensions are physical pixels. XAML sizes are logical units.
            var visualSize = new Vector2(width, height);
            var visualScale = new Vector3((float)target.ActualWidth / width, (float)target.ActualHeight / height, 1);
            if (visual!.Scale != visualScale)
                visual.Scale = visualScale;
            if (visual!.Size != visualSize)
                visual.Size = visualSize;
            if (!visual.IsVisible)
                visual.IsVisible = true;
            return true;
        }
        finally
        {
            ReleaseFrame(replacementBrush, replacementSurface, replacement);
        }
    }

    private static unsafe CompositionSurfaceBrush CreateBrush(Compositor compositor, nint swapChain)
    {
        nint nativeCompositor = MarshalInspectable<Compositor>.FromManaged(compositor);
        nint interop = 0;
        nint result = 0;
        try
        {
            Guid interopId = CompositorSwapChainInteropId;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(nativeCompositor, in interopId, out interop));
            // ICompositorSwapChainInterop extends ICompositorInterop by two methods.
            var create = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)(*(void***)interop)[5];
            Marshal.ThrowExceptionForHR(create(interop, swapChain, &result));
            if (result == 0)
                throw new InvalidOperationException("The compositor did not create a surface for the preview swap chain.");

            ICompositionSurface source = MarshalInterface<ICompositionSurface>.FromAbi(result);
            var brush = compositor.CreateSurfaceBrush(source);
            try
            {
                brush.Stretch = CompositionStretch.None;
                brush.HorizontalAlignmentRatio = .5f;
                brush.VerticalAlignmentRatio = .5f;
                return brush;
            }
            catch
            {
                brush.Dispose();
                throw;
            }
        }
        finally
        {
            if (result != 0)
                Marshal.Release(result);
            if (interop != 0)
                Marshal.Release(interop);
            Marshal.Release(nativeCompositor);
        }
    }

    private void ReleaseFrame(CompositionSurfaceBrush? oldBrush, nint oldSurface, Surface? oldCanvas)
    {
        try { oldBrush?.Dispose(); }
        finally
        {
            try
            {
                if (oldSurface != 0)
                    device.DestroySurface(oldSurface);
            }
            finally { oldCanvas?.Dispose(); }
        }
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        try
        {
            if (attached)
                ElementCompositionPreview.SetElementChildVisual(target, null);
        }
        finally
        {
            try
            {
                visual?.Dispose();
            }
            finally
            {
                try { ReleaseFrame(brush, surface, canvas); }
                finally { device.Dispose(); }
            }
        }
    }
}
