namespace CatCursor.WinUI;

internal readonly record struct FrameInput(
    Act Action, double Speed, double IdleTime, double ActionTime, float Heading,
    double Zoom, double Size, bool AdaptiveAA, bool Mouse, bool Fading, bool FadeStarted,
    bool FadeFinished, bool LayoutChanged, bool Reacted, int MinimumRate, int Frames,
    int AnimationFrames, int IdleFrames);

internal readonly record struct FramePlan(bool Draw, bool Move, bool Resting, bool FastRun,
    bool ReusePose, double Zoom, int AnimationRate);

internal sealed class DesktopFramePlanner
{
    private DesktopPetCadence input, position, animation;
    private double renderedZoom;
    private float renderedHeading;
    private Act? renderedAction;
    private bool fastRun;

    internal double Deadline => input.Deadline;

    internal void Hide(double now, int minimumRate)
    {
        input.Take(now, minimumRate);
        position = animation = default;
        renderedAction = null;
    }

    internal FramePlan Plan(double now, in FrameInput frame)
    {
        bool quiet = frame.IdleTime > 1.5 && frame.Speed < 6 && !frame.Fading;
        bool resting = !frame.Mouse && quiet;
        int poll = resting ? frame.MinimumRate : Math.Max(frame.MinimumRate, frame.Frames);
        input.Take(now, poll);

        bool reduced = frame.AdaptiveAA && frame.Action == Act.run &&
            frame.Speed / frame.Size >= (fastRun ? 270 : 340);
        bool qualityChanged = reduced != fastRun;
        fastRun = reduced;
        int fps = Math.Min(frame.Frames, frame.AnimationFrames);
        if (quiet)
        {
            fps = Math.Min(fps, frame.Action switch
            {
                Act.sleep => 6,
                Act.idle or Act.sit => frame.IdleFrames,
                _ => 30,
            });
        }

        bool layout = frame.LayoutChanged || Math.Abs(renderedZoom - frame.Zoom) * Rig.CanvasW >= .5;
        bool turn = MathF.Abs(M.wrapAngle(frame.Heading - renderedHeading)) >= .5f;
        bool force = layout || frame.Action != renderedAction || frame.Reacted || turn ||
            qualityChanged || frame.FadeStarted || frame.FadeFinished;
        bool draw = animation.Take(now, fps, force) || fps == poll;
        int movement = resting ? Math.Min(15, frame.Frames) : frame.Frames;
        bool move = position.Take(now, movement, layout) || movement == poll;
        bool reuse = resting && !layout && !frame.Reacted && !frame.FadeFinished &&
            frame.Action == renderedAction && frame.Action is Act.idle or Act.sit && frame.ActionTime > .7;
        if (draw)
        {
            if (layout)
                renderedZoom = frame.Zoom;
            renderedHeading = frame.Heading;
            renderedAction = frame.Action;
        }
        return new(draw, move, resting, reduced && !frame.Fading, reuse, renderedZoom, fps);
    }
}
