#nullable enable

using System.Runtime.InteropServices;
using System.Text.Json;

// The linked renderer uses these native layouts and GDI entry points for its BGRA surface.
internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct BITMAPINFO
    {
        public int size, w, h;
        public short planes, bpp;
        public int compression, image, xppm, yppm, used, important, color;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT { public int x, y; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT { public int l, t, r, b; }

    [DllImport("gdi32.dll", ExactSpelling = true)]
    internal static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    internal static extern nint CreateDIBSection(nint dc, ref BITMAPINFO info, uint usage, out nint bits, nint section, uint offset);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    internal static extern nint SelectObject(nint dc, nint handle);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DeleteObject(nint handle);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DeleteDC(nint dc);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GdiFlush();
}

// Original effects and stickers share the preview accent and its own image folder.
internal static class Model
{
    internal static bool Red => true;
    internal const string Accent = "6852CB";
}

internal static class Store
{
    internal static string Folder => CatCursor.WinUI.PreviewSettings.ProfileFolder;
}

// Rendered speech and original style labels use the bundled English strings as their defaults.
internal static class Lang
{
    internal sealed record RenderLanguage(string code, Dictionary<string, string> Texts);

    internal static RenderLanguage Now { get; } = Load();

    internal static string L(string key) => Now.Texts.TryGetValue(key, out string? text) ? text : key;

    private static RenderLanguage Load()
    {
        using Stream source = typeof(Lang).Assembly.GetManifestResourceStream("lang.en.json")
            ?? throw new InvalidOperationException("The pet renderer's language resource is missing.");
        using JsonDocument document = JsonDocument.Parse(source);
        var strings = document.RootElement.GetProperty("texts").Deserialize<Dictionary<string, string>>() ?? new();
        return new RenderLanguage("en", strings);
    }
}
