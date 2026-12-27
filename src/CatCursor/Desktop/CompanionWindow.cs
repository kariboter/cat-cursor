using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Skin = global::Style;

using static CatCursor.WinUI.OverlayNative;

namespace CatCursor.WinUI;

internal sealed class CompanionWindow : IDisposable
{
    private const string Caption = "Cat Cursor — питомец";
    private const uint Popup = 0x80000000;
    private const uint OverlayStyle = 0x080800A8; // NoActivate, Layered, ToolWindow, Transparent, Topmost.
    private const uint KeepSizeZOrderAndActivation = 0x0015;
    private const uint RaiseWithoutActivation = 0x0413; // NOSIZE | NOMOVE | NOACTIVATE | NOOWNERZORDER
    private const uint ShowWindowFlag = 0x0040;
    private const uint PreviousWindow = 3; // GW_HWNDPREV
    private static readonly nint HwndTopmost = -1;
    private const uint MouseButtonFlags = 0x03FF; // Press and release for buttons 1 through 5.
    private const uint WheelFlags = 0x0C00;
    private const ushort MouseMoveAbsolute = 0x0001;
    private const uint Input = 0x00FF;
    private const uint InputData = 0x10000003;
    private const uint ListenInBackground = 0x0100;
    private const uint Unregister = 0x0001;
    private const uint MonitorDefaultToNearest = 2;
    private const double RunCacheRetentionSeconds = 10;
    private readonly SubclassProc receiveInput;
    private readonly nint hwnd;
    private Renderer.Composition? composition;
    private Renderer.RunCache? runCache;
    private double lastRun;
    private readonly RestingPose rest = new();
    private Surface? surface;
    private NativePoint previousPosition;
    private double nextStackCheck;
    private int pointerClearanceSide;
    private bool compositionUnavailable;
    private bool rawRegistered;
    private bool shown;
    private bool composed;
    private int leftClicks;
    private int rightClicks;
    private int otherClicks;
    private double scroll;
    private bool wasLeft;
    private bool wasRight;
    private bool wasOther;
    private bool mouseInput;

    internal CompanionWindow()
    {
        hwnd = CreateWindowEx(OverlayStyle, "STATIC", Caption, Popup,
            0, 0, 0, 0, 0, 0, 0, 0);
        if (hwnd == 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());

        receiveInput = OnMessage;
        if (SetWindowSubclass(hwnd, receiveInput, 1, 0))
        {
            var device = new RawInputDevice { UsagePage = 1, Usage = 2, Flags = ListenInBackground, Target = hwnd };
            rawRegistered = RegisterRawInputDevices(ref device, 1, (uint)Marshal.SizeOf<RawInputDevice>());
        }
    }

    internal uint Dpi
    {
        get
        {
            uint dpi = GetDpiForWindow(hwnd);
            return dpi == 0 ? 96 : dpi;
        }
    }

    internal bool Visible => shown;

    internal bool HasRawInput => rawRegistered;

    internal void PumpMessages()
    {
        while (PeekMessage(out var message, 0, 0, 0, 1))
        {
            TranslateMessage(in message);
            DispatchMessage(in message);
        }
    }

    internal MouseSample ReadMouse(NativePoint cursor, double dpi, out bool mouseEvent)
    {
        bool swapped = GetSystemMetrics(23) != 0;
        bool left = Down(swapped ? 2 : 1);
        bool right = Down(swapped ? 1 : 2);
        bool other = Down(4);
        MouseSample sample = new()
        {
            p = new P2(cursor.X / dpi, -cursor.Y / dpi),
            left = left, right = right, other = other,
            leftClicks = rawRegistered ? (swapped ? rightClicks : leftClicks) : left && !wasLeft ? 1 : 0,
            rightClicks = rawRegistered ? (swapped ? leftClicks : rightClicks) : right && !wasRight ? 1 : 0,
            otherClicks = rawRegistered ? otherClicks : other && !wasOther ? 1 : 0,
            scroll = scroll,
        };
        bool buttonChanged = wasLeft != left || wasRight != right || wasOther != other;
        wasLeft = left;
        wasRight = right;
        wasOther = other;
        mouseEvent = mouseInput || buttonChanged;
        mouseInput = false;
        leftClicks = rightClicks = otherClicks = 0;
        scroll = 0;
        return sample;
    }

    internal readonly record struct Placement(NativePoint Position, int Width, int Height, float CropX, float CropY);

    internal Placement Place(Skin style, double zoom, double left, double bottom, NativePoint pointer, double dpi)
    {
        // Use the pointer's monitor even if the offset pet is beyond its upper edge.
        nint monitor = MonitorFromPoint(pointer, MonitorDefaultToNearest);
        var monitorInfo = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor != 0 && GetMonitorInfo(monitor, ref monitorInfo))
        {
            // The click-through overlay can follow the pointer onto the taskbar.
            var bounds = monitorInfo.Monitor;
            (left, bottom) = DesktopPetPlacement.Place(left, bottom, zoom, dpi, DesktopPetPlacement.ModelArea(style),
                new(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom), pointer.X, pointer.Y, ref pointerClearanceSide);
        }
        int width = (int)Math.Ceiling(Rig.CanvasW * zoom) + 1;
        int height = (int)Math.Ceiling(Rig.CanvasH * zoom) + 1;
        int roundedLeft = (int)Math.Floor(left);
        int roundedBottom = (int)Math.Ceiling(bottom);
        NativePoint position = new(roundedLeft, roundedBottom - height);
        float cropX = (float)((roundedLeft - left) / zoom);
        float cropY = (float)((bottom - roundedBottom) / zoom);
        return new(position, width, height, cropX, cropY);
    }

    internal void Move(NativePoint position)
    {
        if (previousPosition.X == position.X && previousPosition.Y == position.Y)
            return;
        if (!SetWindowPos(hwnd, 0, position.X, position.Y, 0, 0, KeepSizeZOrderAndActivation))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        previousPosition = position;
    }

    internal void Draw(Skin style, Animator animation, double opacity, double zoom, Placement placement, bool cacheRun, bool adaptiveAA, bool resting, double now)
    {
        if (surface == null || surface.w != placement.Width || surface.h != placement.Height)
        {
            var replacement = new Surface(placement.Width, placement.Height);
            surface?.Dispose();
            surface = replacement;
        }

        if (!compositionUnavailable && style.animal != Animal.picture)
        {
            try
            {
                composition ??= new Renderer.Composition(hwnd);
                if (composition.Resizing(surface))
                {
                    surface.Clear();
                    Present(placement.Position, 1);
                }
                if (!resting || Effects.Active(animation))
                    rest.Reset();
                else
                {
                    // Compare against the last *presented* pose so small movements accumulate.
                    var frame = Rig.Build(animation.pose, style, animation.heading + animation.spin,
                        animation.eyes, -1, animation.time, scratch: surface.LiveFrame, bones: false);
                    if (rest.CanHold(frame, placement, (float)zoom, now))
                    {
                        Move(placement.Position);
                        return;
                    }
                    var renderer = Renderer.Shared;
                    lock (renderer)
                    {
                        nint target = composition.GetSurface(renderer, surface);
                        if (renderer.Present12(frame, surface, (float)zoom, placement.CropX, placement.CropY, target))
                        {
                            composition.Commit(surface, false, (float)opacity);
                            rest.Remember(frame, placement, now);
                        }
                    }
                    Move(placement.Position);
                    return;
                }
                bool submitted = false;
                if ((cacheRun || adaptiveAA) && animation.act == Act.run && !Effects.Active(animation))
                {
                    runCache ??= new Renderer.RunCache();
                    submitted = runCache.TryDraw(surface, animation, style, (float)zoom, placement.CropX, placement.CropY,
                        composition, (float)opacity, cacheRun, adaptiveAA);
                }
                if (!submitted)
                    Still.Live(surface, animation, style, (float)zoom, placement.CropX, placement.CropY, output: composition, opacity: (float)opacity);
                if (!composed)
                {
                    SetWindowText(hwnd, Caption + " (DirectComposition)");
                    composed = true;
                }
                Move(placement.Position);
                Show();
                return;
            }
            catch (Exception error) when (error is InvalidOperationException or ExternalException or DllNotFoundException or EntryPointNotFoundException)
            {
                Debug.WriteLine(error);
                compositionUnavailable = true;
            }
        }

        ReleaseRunCache();
        composition?.Dispose();
        composition = null;
        if (composed)
        {
            SetWindowText(hwnd, Caption);
            composed = false;
        }
        Still.Live(surface, animation, style, (float)zoom, placement.CropX, placement.CropY);
        Native.GdiFlush();
        Present(placement.Position, opacity);
        Show();
    }

    internal void ReleaseRunCache()
    {
        runCache?.Dispose();
        runCache = null;
    }

    internal void TrimRunCache(double now, Act action)
    {
        if (action == Act.run)
            lastRun = now;
        else if (runCache is not null && now - lastRun >= RunCacheRetentionSeconds)
            ReleaseRunCache();
    }

    private void Present(NativePoint position, double opacity)
    {
        var dimensions = new NativeSize(surface!.w, surface.h);
        var origin = new NativePoint();
        var blend = new BlendFunction { Opacity = (byte)Math.Round(opacity * 255), AlphaFormat = 1 };
        if (!UpdateLayeredWindow(hwnd, 0, ref position, ref dimensions, surface.dc, ref origin, 0, ref blend, 2))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        previousPosition = position;
    }

    private void Show()
    {
        if (shown)
            return;
        // Explicitly restore the topmost position on every show, including after typing.
        if (!SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0, RaiseWithoutActivation | ShowWindowFlag))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        shown = true;
    }

    internal void CheckStacking(double now, bool resting)
    {
        if (!shown || now < nextStackCheck)
            return;

        // Explorer and other topmost windows can move in front while we stay visible.
        // Reuse the movement clock and leave the z-order alone when nothing overlaps.
        nextStackCheck = now + (resting ? .2 : .1);
        if (!GetWindowRect(hwnd, out var pet))
            return;
        nint above = hwnd;
        for (int i = 0; i < 64; i++)
        {
            above = GetWindow(above, PreviousWindow);
            if (above == 0 || above == hwnd)
                return;
            if (!IsWindowVisible(above) || !GetWindowRect(above, out var bounds) ||
                bounds.Right <= pet.Left || bounds.Left >= pet.Right ||
                bounds.Bottom <= pet.Top || bounds.Top >= pet.Bottom)
                continue;

            // A failed raise during a desktop switch is transient. Retry on the next check.
            SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0, RaiseWithoutActivation);
            return;
        }
    }

    internal void Hide()
    {
        rest.Reset();
        if (shown)
            ShowWindow(hwnd, 0);
        shown = false;
    }

    private nint OnMessage(nint handle, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == Input)
        {
            uint bytes = (uint)Marshal.SizeOf<MouseInput>();
            if (GetRawInputData(lParam, InputData, out var input, ref bytes, (uint)Marshal.SizeOf<RawInputHeader>()) != uint.MaxValue &&
                input.Header.Type == 0)
            {
                uint flags = input.Mouse.Buttons & 0xFFFF;
                short wheelDelta = (flags & WheelFlags) != 0 ? (short)(input.Mouse.Buttons >> 16) : (short)0;
                // Absolute reports can repeat the same coordinates. GetCursorPos detects actual
                // position changes; relative deltas also catch movement at a screen edge.
                bool moved = (input.Mouse.Flags & MouseMoveAbsolute) == 0 &&
                    (input.Mouse.DeltaX != 0 || input.Mouse.DeltaY != 0);
                mouseInput |= moved || (flags & MouseButtonFlags) != 0 || wheelDelta != 0;
                if ((flags & 0x0001) != 0) leftClicks++;
                if ((flags & 0x0004) != 0) rightClicks++;
                if ((flags & 0x0010) != 0) otherClicks++;
                scroll += wheelDelta / 20.0;
            }
        }
        return DefSubclassProc(handle, message, wParam, lParam);
    }

    public void Dispose()
    {
        if (rawRegistered)
        {
            var device = new RawInputDevice { UsagePage = 1, Usage = 2, Flags = Unregister };
            RegisterRawInputDevices(ref device, 1, (uint)Marshal.SizeOf<RawInputDevice>());
        }
        RemoveWindowSubclass(hwnd, receiveInput, 1);
        try { ReleaseRunCache(); }
        finally
        {
            try { composition?.Dispose(); }
            finally
            {
                try { surface?.Dispose(); }
                finally { DestroyWindow(hwnd); }
            }
        }
    }

    private static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
}
