using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace CatCursor.WinUI;

internal sealed class PreviewGestures
{
    private readonly UIElement view;
    private readonly Func<bool> canTurn;
    private readonly Action<float> turn;
    private readonly Action motion;
    private readonly Action reset;
    private Pointer? capturedPointer;
    private double lastX;

    internal PreviewGestures(PetPreview view, Func<bool> canTurn, Action<float> turn, Action motion, Action reset)
    {
        this.view = view;
        this.canTurn = canTurn;
        this.turn = turn;
        this.motion = motion;
        this.reset = reset;
        view.PointerPressed += PointerDown;
        view.PointerMoved += PointerMove;
        view.PointerReleased += PointerUp;
        view.PointerCanceled += PointerUp;
        view.PointerCaptureLost += (_, args) =>
        {
            if (capturedPointer?.PointerId == args.Pointer.PointerId)
            {
                capturedPointer = null;
            }
        };
        view.KeyDown += TurnWithKeyboard;
    }

    private void PointerDown(object sender, PointerRoutedEventArgs args)
    {
        if (!canTurn() || capturedPointer is not null)
            return;

        var point = args.GetCurrentPoint(view);
        if (point.PointerDeviceType == PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed)
            return;

        if (view.CapturePointer(args.Pointer))
        {
            view.Focus(FocusState.Pointer);
            capturedPointer = args.Pointer;
            lastX = point.Position.X;
            motion();
            args.Handled = true;
        }
    }

    private void PointerMove(object sender, PointerRoutedEventArgs args)
    {
        if (capturedPointer?.PointerId != args.Pointer.PointerId)
            return;

        double x = args.GetCurrentPoint(view).Position.X;
        turn((float)(x - lastX) * .014f);
        lastX = x;
        args.Handled = true;
    }

    private void PointerUp(object sender, PointerRoutedEventArgs args)
    {
        if (capturedPointer?.PointerId == args.Pointer.PointerId)
        {
            EndDrag();
            args.Handled = true;
        }
    }

    internal void EndDrag()
    {
        if (capturedPointer is not { } pointer)
            return;

        capturedPointer = null;
        view.ReleasePointerCapture(pointer);
    }

    private void TurnWithKeyboard(object sender, KeyRoutedEventArgs args)
    {
        if (!canTurn())
            return;

        switch (args.Key)
        {
            case VirtualKey.Left:
            case VirtualKey.Right:
                turn(args.Key == VirtualKey.Left ? -.16f : .16f);
                break;
            case VirtualKey.Home:
                reset();
                break;
            default:
                return;
        }

        args.Handled = true;
    }
}
