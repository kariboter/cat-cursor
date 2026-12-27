using System.Runtime.InteropServices;

namespace CatCursor.WinUI;

internal static class FrameNative
{
    internal const uint WmMove = 0x0003;
    internal const uint WmSize = 0x0005;
    internal const uint WmActivate = 0x0006;
    internal const uint WmShowWindow = 0x0018;
    internal const uint WmWindowPosChanged = 0x0047;
    internal const uint WmSettingChange = 0x001A;
    internal const uint WmStyleChanging = 0x007C;
    internal const uint WmStyleChanged = 0x007D;
    internal const uint WmDisplayChange = 0x007E;
    internal const uint WmNcDestroy = 0x0082;
    internal const uint WmEnterSizeMove = 0x0231;
    internal const uint WmExitSizeMove = 0x0232;
    internal const uint WmDpiChanged = 0x02E0;
    internal const uint WmThemeChanged = 0x031A;
    internal const uint SpiSetWorkArea = 0x002F;
    internal const uint SizeRestored = 0;
    internal const int WindowStyle = -16;
    internal const int ExtendedStyle = -20;
    internal const int FrameStyle = 0x00C00000; // WS_BORDER | WS_DLGFRAME
    internal const int WindowEdge = 0x00000100;
    internal const uint DwmRenderingPolicy = 2;
    internal const uint DwmRenderingDisabled = 1;
    internal const uint DwmCornerPreference = 33;
    internal const uint DwmDoNotRound = 1;
    internal const uint DwmBorderColor = 34;
    internal const uint DwmNoColor = 0xFFFFFFFE;
    internal const uint DwmDefaultColor = 0xFFFFFFFF;
    internal const uint SwpNoSize = 0x0001;
    internal const uint SwpNoMove = 0x0002;
    internal const uint SwpNoZOrder = 0x0004;
    internal const uint SwpNoActivate = 0x0010;
    internal const uint SwpFrameChanged = 0x0020;
    internal const uint MonitorNearest = 2;
    internal const int RgnOr = 2;
    internal const int Winding = 2;

    [StructLayout(LayoutKind.Sequential)]
    internal struct RectI
    {
        public int Left, Top, Right, Bottom;
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PointI(int x, int y)
    {
        public int X = x;
        public int Y = y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MonitorInfo
    {
        public uint Size;
        public RectI Monitor, Work;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct StyleChange
    {
        public uint Old;
        public uint New;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate nint SubclassProc(nint handle, uint message, nuint wParam, nint lParam, nuint id, nuint data);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetWindowSubclass(nint handle, SubclassProc callback, nuint id, nuint data);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool RemoveWindowSubclass(nint handle, SubclassProc callback, nuint id);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    internal static extern nint DefSubclassProc(nint handle, uint message, nuint wParam, nint lParam);

    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern uint GetDpiForWindow(nint handle);

    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern nint MonitorFromWindow(nint handle, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetWindowRect(nint handle, out RectI rect);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetClientRect(nint handle, out RectI rect);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool ClientToScreen(nint handle, ref PointI point);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool IsIconic(nint handle);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool IsWindow(nint handle);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetWindowPos(nint handle, nint insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", ExactSpelling = true)]
    internal static extern nint GetWindowLongPtr(nint handle, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", ExactSpelling = true, SetLastError = true)]
    internal static extern nint SetWindowLongPtr(nint handle, int index, nint value);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    internal static extern int DwmSetWindowAttribute(nint handle, uint attribute, in uint value, uint size);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    internal static extern int DwmGetWindowAttribute(nint handle, uint attribute, out uint value, uint size);

    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern int SetWindowRgn(nint handle, nint region, [MarshalAs(UnmanagedType.Bool)] bool redraw);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    internal static extern nint CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    internal static extern nint CreatePolygonRgn([In] PointI[] points, int count, int fillMode);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    internal static extern int CombineRgn(nint destination, nint first, nint second, int mode);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DeleteObject(nint handle);
}
