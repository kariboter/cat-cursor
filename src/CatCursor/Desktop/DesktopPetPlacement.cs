namespace CatCursor.WinUI;

internal static class DesktopPetPlacement
{
    internal readonly record struct Area(double Left, double Top, double Right, double Bottom);

    internal static Area ModelArea(global::Style style)
    {
        // A stable envelope of the visible model in canvas units. Avoid moving the entire window
        // when the ears, tail, or breath change by a few pixels within an animation.
        if (style.animal == Animal.picture)
            return new(69, 61, 171, 183);

        var (halfWidth, top) = style.animal switch
        {
            Animal.fox => (96d, 39d),
            Animal.bunny => (85d, 37d),
            Animal.bear => (66d, 67d),
            _ => (94d, 43d),
        };
        halfWidth += 38 * Math.Max(0, style.tail - 1) + 18 * Math.Max(0, style.head - 1) + 4 * Math.Max(0, style.fluff - 1);
        top -= 26 * Math.Max(0, style.head - 1) + (style.animal == Animal.bunny ? 42 : 20) * Math.Max(0, style.ears - 1);
        if (style.accessory == Accessory.santa)
            top -= 8;

        double center = Rig.CanvasW / 2;
        return new(Math.Max(0, center - halfWidth), Math.Max(0, top), Math.Min(Rig.CanvasW, center + halfWidth), 205);
    }

    internal static (double Left, double Bottom) Place(double left, double bottom, double zoom, double dpi, Area model,
        Area work, double pointerX, double pointerY, ref int side)
    {
        double canvasHeight = Rig.CanvasH * zoom;
        double originalTop = bottom - canvasHeight;
        double margin = Math.Max(2, 4 * dpi);
        double minX = work.Left + margin - model.Left * zoom;
        double maxX = work.Right - margin - model.Right * zoom;
        double minY = work.Top + margin - model.Top * zoom;
        double maxY = work.Bottom - margin - model.Bottom * zoom;
        double x = Fit(left, minX, maxX);
        double y = Fit(originalTop, minY, maxY);

        // Begin moving sideways before the hotspot would reach the shadow. The transition
        // depends on the distance from the edge and remains stable while the pointer is stopped.
        double approach = Math.Max(20 * dpi, 30 * zoom);
        double gap = Math.Max(4 * dpi, 5 * zoom);
        double minPointerX = pointerX - gap - Math.Min(Rig.CanvasW, model.Right + 7) * zoom;
        double maxPointerX = pointerX + gap - Math.Max(0, model.Left - 7) * zoom;
        double safeBelow = pointerY + gap - model.Top * zoom;
        double shadowBottom = Math.Min(Rig.CanvasH, model.Bottom + 8) * zoom;
        double roomAbove = pointerY - gap - (y + shadowBottom);
        double roomBelow = y - safeBelow;
        double room = Math.Max(roomAbove, roomBelow);
        if (originalTop >= minY + approach || room >= approach || x <= minPointerX || x >= maxPointerX)
        {
            side = 0;
            return (x, y == originalTop ? bottom : y + canvasHeight);
        }

        bool fitsLeft = minX <= maxX && minX <= minPointerX;
        bool fitsRight = minX <= maxX && maxX >= maxPointerX;
        if (side == 0)
            side = fitsLeft != fitsRight ? (fitsLeft ? -1 : 1) : x - minPointerX < maxPointerX - x ? -1 : 1;

        double target = side < 0 ? minPointerX : maxPointerX;
        double spaceOnSide = side < 0 ? target - minX : maxX - target;
        double sideBlend = SmoothStep(1 - Math.Max(room, originalTop - minY) / approach);
        // Move below the pointer before the chosen side runs out of space at a corner.
        // Once below, return toward the follower's X instead of jumping to the opposite side.
        double belowBlend = SmoothStep(1 - spaceOnSide / approach);
        double returnBlend = SmoothStep(-spaceOnSide / approach);
        x += (Fit(target, minX, maxX) - x) * sideBlend * (1 - returnBlend);
        y += (Fit(Math.Max(y, safeBelow), minY, maxY) - y) * sideBlend * belowBlend;

        return (x, y == originalTop ? bottom : y + canvasHeight);
    }

    private static double Fit(double value, double minimum, double maximum) => minimum <= maximum
        ? Math.Clamp(value, minimum, maximum)
        : (minimum + maximum) / 2;

    private static double SmoothStep(double value)
    {
        double t = Math.Clamp(value, 0, 1);
        return t * t * (3 - 2 * t);
    }
}
