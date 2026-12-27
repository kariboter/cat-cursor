namespace CatCursor.WinUI;

/// <summary>Renders original Cat Cursor poses into a premultiplied BGRA bitmap.</summary>
internal sealed class PetRaster(int width, int height) : IDisposable
{
    private readonly Surface surface = new(width, height);
    private bool disposed;

    internal int Width => surface.w;
    internal int Height => surface.h;
    internal nint Pixels => surface.bits;
    internal nint DeviceContext => surface.dc;

    internal void Draw(global::Style style, Animator animation, float scale, float cropX = 0, float cropY = 0, bool skeleton = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        Still.Live(surface, animation, style, scale, cropX, cropY, skeleton);
        Native.GdiFlush();
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        surface.Dispose();
    }
}
