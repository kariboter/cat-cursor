using System.Diagnostics;
using System.Runtime.InteropServices;

sealed unsafe partial class Renderer
{
    /// <summary>Owns the dedicated renderer behind the editor swap chain.</summary>
    internal sealed class PreviewDevice : IDisposable
    {
        private readonly Renderer renderer = new();
        private bool disposed;

        internal bool CanSubmit()
        {
            lock (renderer)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                return renderer.CanSubmit12();
            }
        }

        internal nint CreateSurface(int width, int height, out nint swapChain)
        {
            lock (renderer)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                nint surface = renderer.CreateSurface12(width, height, out swapChain);
                if (surface != 0 && swapChain != 0)
                    return surface;

                if (surface != 0)
                    renderer.DestroySurface12(surface);
                throw new InvalidOperationException("Direct3D 12 did not create a preview swap chain.");
            }
        }

        internal void DestroySurface(nint surface)
        {
            lock (renderer)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                renderer.DestroySurface12(surface);
            }
        }

        internal bool TrySubmit(RigFrame frame, Surface canvas, float scale, nint surface, in PreviewCard card)
        {
            lock (renderer)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                return renderer.DrawTarget(frame, canvas, scale, 0, 0, surface, DirectVariant.Preview, card: card).w > 0;
            }
        }

        public void Dispose()
        {
            lock (renderer)
            {
                if (disposed)
                    return;

                disposed = true;
                renderer.ReleaseGraphics();
            }
        }
    }
}
