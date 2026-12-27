namespace CatCursor.WinUI;

internal sealed class RestingPose
{
    private readonly List<Prim> parts = new(56);
    private CompanionWindow.Placement origin;
    private Uniforms uniforms;
    private double last;

    internal void Reset() => parts.Clear();

    internal void Remember(RigFrame frame, CompanionWindow.Placement placement, double now)
    {
        parts.Clear();
        parts.AddRange(frame.prims);
        uniforms = frame.u;
        origin = placement;
        last = now;
    }

    internal bool CanHold(RigFrame frame, CompanionWindow.Placement placement, float scale, double now)
    {
        // Don't decimate blinks, face changes, or the start of a new animation.
        if (now - last >= .2 || parts.Count != frame.prims.Count ||
            frame.u.p1.z != uniforms.p1.z || MathF.Abs(frame.u.p1.w - uniforms.p1.w) > .015f ||
            MathF.Abs(frame.u.p2.x - uniforms.p2.x) > .015f ||
            MathF.Abs(frame.u.headF.x - uniforms.headF.x) * frame.u.headC.w * scale > .2f ||
            MathF.Abs(frame.u.headF.y - uniforms.headF.y) * frame.u.headC.w * scale > .2f)
            return false;

        float dx = placement.CropX - origin.CropX, dy = placement.CropY - origin.CropY;
        for (int i = 0; i < parts.Count; i++)
        {
            var a = parts[i];
            var b = frame.prims[i];
            float threshold = ((Part)b.info.x == Part.tail ? .75f : .28f) / scale;
            if (Moved(a.a, b.a, threshold) || Moved(a.b, b.b, threshold))
                return false;
        }
        return true;

        bool Moved(V4 a, V4 b, float threshold)
        {
            float x = b.x - a.x - dx, y = b.y - a.y - dy;
            return x*x + y*y > threshold*threshold || MathF.Abs(a.w - b.w) > threshold ||
                MathF.Abs(a.z - b.z) > 2 * threshold;
        }
    }
}
