using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

namespace CatCursor.WinUI;

internal static class CursorPlatform
{
    internal static readonly uint[] CursorIds = [32512, 32650];
    internal const string OwnershipMutex = @"Local\CatCursor.WinUI.Arrow";
    internal const string PendingRecovery = @"Local\CatCursor.WinUI.Arrow.Pending";
    internal static bool RestoreRole(uint id, nint original, long marker)
    {
        if (SystemFingerprint(id) is not long current)
            return false;
        if (current != marker)
            return true;

        nint copy = original == 0 ? 0 : CopyImage(original, 2, 0, 0, 0);
        return copy != 0 && SetSystemCursor(copy, id);
    }

    internal static nint Snapshot(uint id, out long hash)
    {
        hash = 0;
        nint current = LoadCursor(0, (nint)id);
        if (Fingerprint(current) is not long currentHash)
            return 0;

        nint saved = CopyImage(current, 2, 0, 0, 0);
        if (Fingerprint(saved) == currentHash)
        {
            hash = currentHash;
            return saved;
        }
        if (saved != 0)
            DestroyCursor(saved);
        return 0;
    }

    internal static nint CreateDot(double scale)
    {
        scale = double.IsFinite(scale) ? Math.Clamp(scale, .5, 5) : 1;
        int size = Math.Max(Math.Max(32, GetSystemMetrics(13)), (int)Math.Ceiling(9 * scale) + 2);
        using var surface = new Surface(size, size);
        surface.Clear();
        using (var graphics = Graphics.FromImage(surface.bmp))
        {
            float center = size / 2f;
            float radius = 4.5f * (float)scale;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.FillEllipse(Brushes.White, center - radius, center - radius, radius * 2, radius * 2);
            radius -= 1.5f * (float)scale;
            using var gray = new SolidBrush(Color.FromArgb(64, 64, 64));
            graphics.FillEllipse(gray, center - radius, center - radius, radius * 2, radius * 2);
        }
        Native.GdiFlush();

        var pixels = new byte[size * size * 4];
        Marshal.Copy(surface.bits, pixels, 0, pixels.Length);
        int maskStride = (size + 15) / 16 * 2;
        var mask = new byte[maskStride * size];
        Array.Fill(mask, (byte)255);
        var icon = new IconInfo
        {
            X = (uint)(size / 2), Y = (uint)(size / 2),
            Mask = CreateBitmap(size, size, 1, 1, mask),
            Color = CreateBitmap(size, size, 1, 32, pixels),
        };
        try { return icon.Mask == 0 || icon.Color == 0 ? 0 : CreateIconIndirect(ref icon); }
        finally
        {
            if (icon.Mask != 0) Native.DeleteObject(icon.Mask);
            if (icon.Color != 0) Native.DeleteObject(icon.Color);
        }
    }

    internal static long? SystemFingerprint(uint id) => Fingerprint(LoadCursor(0, (nint)id));

    internal static unsafe long? Fingerprint(nint cursor)
    {
        if (cursor == 0)
            return null;

        const int size = 64;
        using var image = new Surface(size, size);
        long hash = 17;
        var pixels = (uint*)image.bits;
        for (uint frame = 0; frame < 3; frame++)
        {
            image.Clear();
            if (!DrawIconEx(image.dc, 0, 0, cursor, size, size, frame, 0, 3))
            {
                if (frame == 0)
                    return null;
                break;
            }
            Native.GdiFlush();
            for (int i = 0; i < size * size; i++)
                hash = unchecked(hash * 31 + pixels[i]);
        }
        return hash == 0 ? 1 : hash;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct IconInfo
    {
        [MarshalAs(UnmanagedType.Bool)] internal bool IsIcon;
        internal uint X;
        internal uint Y;
        internal nint Mask;
        internal nint Color;
    }

    [DllImport("user32.dll", EntryPoint = "LoadCursorW", ExactSpelling = true)]
    internal static extern nint LoadCursor(nint instance, nint name);

    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern nint CopyImage(nint image, uint type, int width, int height, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern nint CreateIconIndirect(ref IconInfo icon);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DestroyCursor(nint cursor);

    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DrawIconEx(nint dc, int x, int y, nint icon, int width, int height, uint step, nint brush, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetSystemCursor(nint cursor, uint id);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    internal static extern nint CreateBitmap(int width, int height, uint planes, uint bitsPerPixel, byte[] pixels);
}
