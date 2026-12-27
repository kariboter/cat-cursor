using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace CatCursor.WinUI;

// The owned window contributes color without extending the main window's hit region.
internal sealed class FrameArtworkLayer : IDisposable
{
    private readonly nint owner;
    private readonly nint handle;
    private int[]? opaqueData;
    private int artworkWidth, artworkHeight;
    private int revision = -1;
    private double artworkScale;
    private NativePoint position;
    private bool shown;

    private FrameArtworkLayer(nint owner, nint handle)
    {
        this.owner = owner;
        this.handle = handle;
    }

    internal static FrameArtworkLayer? Create(nint owner)
    {
        const uint style = 0x080800A0; // NoActivate, Layered, ToolWindow, Transparent.
        nint handle = CreateWindowEx(style, "STATIC", "Cat Cursor â€” ÐºÐ¾Ð½Ñ‚ÑƒÑ€", 0x80000000,
            0, 0, 0, 0, owner, 0, 0, 0);
        if (handle == 0)
            return null;

        const uint noBorder = 0xFFFFFFFE;
        const uint disabled = 1;
        DwmSetWindowAttribute(handle, 2, disabled, sizeof(uint));
        DwmSetWindowAttribute(handle, 33, disabled, sizeof(uint));
        DwmSetWindowAttribute(handle, 34, noBorder, sizeof(uint));
        return new FrameArtworkLayer(owner, handle);
    }

    internal bool Update(int width, int height, int version, double scale, int bodyTop, int bodyWidth,
        Action<Graphics> draw)
    {
        var target = new NativePoint();
        if (!ClientToScreen(owner, ref target))
            return false;

        if (opaqueData != null && artworkWidth == width && artworkHeight == height && artworkScale == scale && revision == version)
        {
            Synchronize();
            return true;
        }

        // USER32 keeps the image after UpdateLayeredWindow. Only the hit region is needed again.
        using var replacement = new Surface(width, height);
        Render(replacement, scale, bodyTop, bodyWidth, draw);
        var size = new NativePoint(width, height);
        var origin = new NativePoint();
        var blend = new BlendFunction { Opacity = 255, AlphaFormat = 1 };
        if (!UpdateLayeredWindow(handle, 0, ref target, ref size, replacement.dc, ref origin, 0, ref blend, 2))
            return false;

        opaqueData = ReadOpaquePixels(replacement);
        artworkWidth = width;
        artworkHeight = height;
        artworkScale = scale;
        revision = version;
        position = target;
        Synchronize();
        return true;
    }

    internal static unsafe void Render(Surface surface, double scale, int bodyTop, int bodyWidth, Action<Graphics> draw)
    {
        surface.Clear();
        using (var graphics = Graphics.FromImage(surface.bmp))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.ScaleTransform((float)scale, (float)scale);
            draw(graphics);
        }
        Native.GdiFlush();
        // Clear in device pixels, independent of GDI+'s transform or clip rounding.
        int width = Math.Min(bodyWidth, surface.w);
        var pixels = (uint*)surface.bits;
        for (int y = bodyTop; y < surface.h; y++)
            new Span<uint>(pixels + y * surface.w, width).Clear();
    }

    internal unsafe nint CreateOpaqueRegion(int offsetX, int offsetY)
    {
        if (opaqueData is not { Length: > 0 } data)
            return CreateRectRgn(0, 0, 0, 0);

        fixed (int* bytes = data)
        {
            nint region = ExtCreateRegion(0, (uint)(data.Length * sizeof(int)), (nint)bytes);
            if (region != 0 && OffsetRgn(region, offsetX, offsetY) == 0)
            {
                Native.DeleteObject(region);
                return 0;
            }
            return region;
        }
    }

    private static unsafe int[] ReadOpaquePixels(Surface surface)
    {
        // Pixels with partial alpha belong only to the layered window. Otherwise the binary
        // main HWND would replace the desktop background beneath those antialiased pixels.
        var rectangles = new List<(int Left, int Top, int Right, int Bottom)>();
        int left = surface.w, top = surface.h, right = 0, bottom = 0;
        var pixels = (uint*)surface.bits;
        for (int y = 0; y < surface.h; y++)
        {
            uint* row = pixels + y * surface.w;
            int x = 0;
            while (x < surface.w)
            {
                while (x < surface.w && (row[x] >> 24) != 255)
                    x++;
                int start = x;
                while (x < surface.w && (row[x] >> 24) == 255)
                    x++;
                if (start == x)
                    break;

                rectangles.Add((start, y, x, y + 1));
                left = Math.Min(left, start);
                top = Math.Min(top, y);
                right = Math.Max(right, x);
                bottom = y + 1;
            }
        }
        if (rectangles.Count == 0)
            return [];

        const int headerWords = 8;
        var data = new int[headerWords + rectangles.Count * 4];
        data[0] = headerWords * sizeof(int);
        data[1] = 1; // RDH_RECTANGLES.
        data[2] = rectangles.Count;
        data[3] = rectangles.Count * 4 * sizeof(int);
        data[4] = left;
        data[5] = top;
        data[6] = right;
        data[7] = bottom;
        int word = headerWords;
        foreach (var rect in rectangles)
        {
            data[word++] = rect.Left;
            data[word++] = rect.Top;
            data[word++] = rect.Right;
            data[word++] = rect.Bottom;
        }
        return data;
    }

    internal void Synchronize()
    {
        bool visible = opaqueData != null && IsWindowVisible(owner) && !IsIconic(owner);
        if (visible)
        {
            var target = new NativePoint();
            if (ClientToScreen(owner, ref target) && (target.X != position.X || target.Y != position.Y) &&
                SetWindowPos(handle, 0, target.X, target.Y, 0, 0, 0x0015)) // NoActivate, NoZOrder, NoSize.
                position = target;
        }
        if (visible != shown)
        {
            ShowWindow(handle, visible ? 4 : 0); // SW_SHOWNOACTIVATE / SW_HIDE.
            shown = visible;
        }
    }

    public void Dispose()
    {
        DestroyWindow(handle);
        opaqueData = null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint(int x, int y)
    {
        internal int X = x;
        internal int Y = y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlendFunction
    {
        internal byte Operation;
        internal byte Flags;
        internal byte Opacity;
        internal byte AlphaFormat;
    }

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint CreateWindowEx(uint exStyle, string className, string title, uint style, int x, int y,
        int width, int height, nint owner, nint menu, nint module, nint parameter);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateLayeredWindow(nint hwnd, nint destination, ref NativePoint point, ref NativePoint size,
        nint source, ref NativePoint sourcePoint, uint colorKey, ref BlendFunction blend, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClientToScreen(nint hwnd, ref NativePoint point);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint hwnd, int command);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint hwnd);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(nint hwnd, uint attribute, in uint value, uint length);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int OffsetRgn(nint region, int x, int y);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern nint ExtCreateRegion(nint transform, uint length, nint data);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
}
