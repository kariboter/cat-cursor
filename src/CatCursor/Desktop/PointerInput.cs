using System.Runtime.InteropServices;

namespace CatCursor.WinUI;

internal struct TypingPause
{
    private double until;

    internal bool Update(double now, bool enabled, bool mouse, bool typed)
    {
        if (!enabled || mouse)
            until = 0;
        else if (typed)
            until = now + 2;

        return now < until;
    }
}

internal struct DesktopPetFade
{
    internal double Amount { get; private set; }

    internal bool IsVisible => Amount > .01;

    internal bool IsSettled(bool visible) => visible ? Amount >= .99 : !IsVisible;

    internal void Advance(double elapsed, bool visible)
    {
        double target = visible ? 1 : 0;
        Amount += (target - Amount) * (1 - Math.Exp(-10 * elapsed));
    }
}

internal enum PointerVisibility { Unknown, Shown, Hidden }

internal readonly record struct CaretArea(int Left, int Top, int Right, int Bottom);

internal readonly record struct TypingObservation(nint Focus, nint Caret, CaretArea Bounds, PointerVisibility Pointer);

internal sealed class TypingEvidence
{
    private const double ConfirmDelay = .025;
    private const double EvidenceWindow = .09;
    private TypingObservation previous;
    private double lastMouse = double.NegativeInfinity;
    private double? candidate;
    private double lastEvidence = double.NegativeInfinity;
    private bool confirmed;
    private double hiddenTypingUntil = double.NegativeInfinity;

    internal bool Pending => candidate.HasValue;

    internal bool Observe(double now, bool mouse, bool activity, TypingObservation observation)
    {
        bool stableFocus = previous.Focus != 0 && previous.Focus == observation.Focus;
        bool hidden = observation.Pointer == PointerVisibility.Hidden;
        bool pointerVanished = stableFocus && previous.Pointer == PointerVisibility.Shown && hidden;
        bool caretMoved = stableFocus && previous.Caret != 0 && previous.Caret == observation.Caret &&
            previous.Bounds != observation.Bounds;
        previous = observation;

        if (mouse || !stableFocus || !hidden)
            hiddenTypingUntil = double.NegativeInfinity;

        if (mouse)
            lastMouse = now;

        if (mouse || !stableFocus)
            lastEvidence = double.NegativeInfinity;
        else if (now - lastMouse >= ConfirmDelay && (pointerVanished || caretMoved))
            lastEvidence = now;

        if (mouse || !stableFocus || now - candidate > EvidenceWindow)
        {
            candidate = null;
            confirmed = false;
        }

        if (!mouse && stableFocus && activity && now - lastMouse >= ConfirmDelay)
            candidate ??= now;

        if (candidate is not double started)
            return false;

        // Some editors hide the OS pointer once for the whole typing session.
        // Further input can renew an established pause while it stays hidden.
        confirmed |= now - lastEvidence <= EvidenceWindow || (activity && now < hiddenTypingUntil);

        if (!confirmed || now - started < ConfirmDelay)
            return false;

        hiddenTypingUntil = hidden ? now + 2 : double.NegativeInfinity;
        lastEvidence = double.NegativeInfinity;
        candidate = null;
        confirmed = false;
        return true;
    }
}

internal sealed class PointerInput
{
    private const uint CursorShowing = 0x0001;
    private const uint CursorSuppressed = 0x0002;
    private const uint MenuOrMoveSize = 0x001E;
    private const double IdleSampleInterval = .075;
    private readonly TypingEvidence evidence = new();
    private uint inputTime;
    private bool inputKnown;
    private double nextObservation;

    internal bool Typed(double now, bool mouse)
    {
        var state = new LastInput { Length = (uint)Marshal.SizeOf<LastInput>() };
        bool known = GetLastInputInfo(ref state);
        // LASTINPUTINFO supplies a timestamp, not a key code or text.
        bool activity = known && inputKnown && state.Time != inputTime;
        inputTime = state.Time;
        inputKnown = known;

        if (!mouse && !activity && !evidence.Pending && now < nextObservation)
            return false;

        nextObservation = now + IdleSampleInterval;
        return evidence.Observe(now, mouse, activity, ObserveFocus());
    }

    private static TypingObservation ObserveFocus()
    {
        var focus = new GuiThreadInfo { Length = (uint)Marshal.SizeOf<GuiThreadInfo>() };
        if (!GetGUIThreadInfo(0, ref focus) || (focus.Flags & MenuOrMoveSize) != 0)
            return default;

        var cursor = new CursorInfo { Length = (uint)Marshal.SizeOf<CursorInfo>() };
        PointerVisibility visibility = PointerVisibility.Unknown;
        if (GetCursorInfo(ref cursor) && (cursor.Flags & CursorSuppressed) == 0)
            visibility = (cursor.Flags & CursorShowing) != 0 ? PointerVisibility.Shown : PointerVisibility.Hidden;

        var bounds = new CaretArea(focus.CaretBounds.Left, focus.CaretBounds.Top,
            focus.CaretBounds.Right, focus.CaretBounds.Bottom);
        return new TypingObservation(focus.Focus, focus.Caret, bounds, visibility);
    }

    internal static bool MayReplaceArrow()
    {
        var cursor = new CursorInfo { Length = (uint)Marshal.SizeOf<CursorInfo>() };
        if (!GetCursorInfo(ref cursor) || (cursor.Flags & (CursorShowing | CursorSuppressed)) != CursorShowing)
            return false;

        nint caret = LoadCursor(0, 32513);
        return caret != 0 && cursor.Cursor != caret;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        internal uint Length;
        internal uint Flags;
        internal nint Active;
        internal nint Focus;
        internal nint Capture;
        internal nint MenuOwner;
        internal nint MoveSize;
        internal nint Caret;
        internal NativeRect CaretBounds;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        internal int Left;
        internal int Top;
        internal int Right;
        internal int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput
    {
        internal uint Length;
        internal uint Time;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo
    {
        internal uint Length;
        internal uint Flags;
        internal nint Cursor;
        internal int X;
        internal int Y;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInput input);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorInfo(ref CursorInfo cursor);

    [DllImport("user32.dll", EntryPoint = "LoadCursorW", ExactSpelling = true)]
    private static extern nint LoadCursor(nint instance, nint name);
}
