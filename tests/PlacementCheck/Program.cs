using CatCursor.WinUI;

var planner = new DesktopFramePlanner();
var start = new FrameInput(Act.run, 350, 0, .1, 0, 1, 1, true,
    true, false, false, false, true, false, 60, 120, 45, 15);
var first = planner.Plan(0, start);
if (!first.FastRun || !first.Draw || !first.Move || first.AnimationRate != 45)
    throw new Exception("Run plan");
var monitor = start with { Zoom = 1.5, Speed = 290 };
var changed = planner.Plan(.01, monitor);
if (!changed.FastRun || !changed.Draw || !changed.Move || changed.Zoom != 1.5)
    throw new Exception("DPI transition");
var typing = monitor with { LayoutChanged = false, Speed = 0, Fading = true, FadeStarted = true };
if (!planner.Plan(.02, typing).Draw)
    throw new Exception("Typing fade");
planner.Hide(.3, 60);
var quiet = typing with { Action = Act.idle, Mouse = false, IdleTime = 3, Fading = false, FadeStarted = false, ActionTime = 2 };
var visible = planner.Plan(1, quiet with { FadeFinished = true });
if (!visible.Draw || visible.ReusePose || visible.AnimationRate != 15)
    throw new Exception("Reappearance");
var sleeping = planner.Plan(42, quiet with { Action = Act.sleep });
if (!sleeping.Resting || !sleeping.Draw || sleeping.AnimationRate != 6)
    throw new Exception("Sleep transition");
Console.WriteLine("Frame planner, quality hysteresis, DPI, typing, visibility and idle limits passed.");

foreach (int movement in new[] { 30, 60, 120 })
foreach (int requested in new[] { 30, 45, 60, 120 })
{
    int sampling = Math.Max(60, movement), animation = Math.Min(movement, requested);
    DesktopPetCadence input = default, position = default, pose = default;
    int moves = 0, draws = 0;
    for (int tick = 0; tick < sampling * 20; tick++)
    {
        double now = tick == 0 ? 0 : input.Deadline + (tick % 7) * .00015;
        if (!input.Take(now, sampling)) throw new Exception("Missed input tick");
        if (position.Take(now, movement) || movement == sampling) moves++;
        if (pose.Take(now, animation) || animation == sampling) draws++;
    }
    if (moves != 20 * movement || draws != 20 * animation)
        throw new Exception($"Cadence mismatch {movement}/{requested} after 20 s, got {moves}/{draws}");
    double due = pose.Deadline;
    if (!pose.Take(due - .001, animation, true) || pose.Deadline != due)
        throw new Exception("An early action shifted the animation clock");
    if (!pose.Take(due + .503, animation) || pose.Take(due + .503, animation))
        throw new Exception("The animation caught up in a burst after a stall");
    if (!pose.Take(due + .504, 6)) throw new Exception("Sleep transition delayed");
}
Console.WriteLine("Desktop cadence, forced action, stall and sleep transition passed.");

var animated = new Animator { held = true, turnRate = .5f, push = .1f };
animated.seek(.25f);
var picture = new Style { animal = Animal.picture, imageFile = "profile.png" };
if (Style.FromJson(picture.ToJson()).imageFile != picture.imageFile)
    throw new Exception("Picture metadata did not survive a round trip");

double biggestChange = 0;
foreach (Style style in Style.Builtins)
foreach (double dpi in new[] { 1, 1.5, 2 })
foreach (double size in new[] { .36, 1, 1.5 })
foreach (var bounds in new DesktopPetPlacement.Area[] { new(48, 0, 1920, 1040), new(-2560, -1400, 0, -40) })
foreach (double x in new[] { bounds.Left, bounds.Left + 1, bounds.Left + 400, (bounds.Left + bounds.Right) / 2, bounds.Right - 401, bounds.Right - 1 })
foreach (double heading in new[] { -2.35, -.8 })
{
    double zoom = size * dpi;
    var model = DesktopPetPlacement.ModelArea(style);
    double margin = Math.Max(2, 4 * dpi);
    double gap = Math.Max(4 * dpi, 5 * zoom);
    int direction = 0;
    (double Left, double Bottom)? previous = null;
    for (int step = 0; step < 1000; step++)
    {
        int offset = Math.Abs(500 - step);
        double y = bounds.Top + offset;
        double left = x - (Rig.OriginX + Math.Cos(heading) * 47) * zoom;
        double bottom = y + (Rig.OriginY + .42 * Math.Sin(heading) * 47) * zoom - Math.Max(6 * dpi, 12 * zoom) - dpi;
        var result = DesktopPetPlacement.Place(left, bottom, zoom, dpi, model, bounds, x, y, ref direction);
        double realTop = result.Bottom - Rig.CanvasH * zoom;
        Check(result.Left + model.Left * zoom >= bounds.Left, "left");
        Check(result.Left + model.Right * zoom <= bounds.Right, "right");
        Check(realTop + model.Top * zoom >= bounds.Top, "top");
        Check(realTop + model.Bottom * zoom <= bounds.Bottom, "bottom");
        if (offset <= 40)
            Check(result.Left + Math.Min(Rig.CanvasW, model.Right + 7) * zoom <= x - gap + .000001 ||
                result.Left + Math.Max(0, model.Left - 7) * zoom >= x + gap - .000001 ||
                realTop + model.Top * zoom >= y + gap - .000001, "cursor clearance");
        if (left + model.Left * zoom >= bounds.Left + margin && left + model.Right * zoom <= bounds.Right - margin &&
            bottom - (Rig.CanvasH - model.Top) * zoom >= bounds.Top + margin + Math.Max(20 * dpi, 30 * zoom) &&
            bottom - (Rig.CanvasH - model.Bottom) * zoom <= bounds.Bottom - margin)
            Check(result == (left, bottom), "unchanged interior");
        if (previous is { } p)
        {
            double change = Math.Max(Math.Abs(p.Left - result.Left), Math.Abs(p.Bottom - result.Bottom));
            biggestChange = Math.Max(biggestChange, change);
            Check(change < 10, $"smoothness: {change:F2} px per pointer pixel");
        }
        previous = result;

        void Check(bool success, string reason)
        {
            if (!success) throw new Exception($"{reason}: {style.id}, {size:P0} size at {dpi:P0} dpi, heading {heading}, cursor {x},{y}, step {step}, bounds {bounds}");
        }
    }
}

foreach (Style style in Style.Builtins)
foreach (double dpi in new[] { 1, 1.5, 2 })
foreach (double size in new[] { .36, 1, 1.5 })
foreach (double offset in new[] { 0, 10, 25, 40 })
foreach (int headingDirection in new[] { -1, 1 })
{
    double heading = headingDirection < 0 ? -2.35 : -.8;
    double zoom = size * dpi;
    var model = DesktopPetPlacement.ModelArea(style);
    var bounds = new DesktopPetPlacement.Area(-1920, -1040, 0, 0);
    double y = bounds.Top + offset;
    double gap = Math.Max(4 * dpi, 5 * zoom);
    int direction = 0;
    (double Left, double Bottom)? previous = null;
    for (int step = 0; step < 1920; step++)
    {
        int distance = Math.Abs(960 - step);
        double x = headingDirection < 0 ? bounds.Right - 1 - distance : bounds.Left + distance;
        double left = x - (Rig.OriginX + Math.Cos(heading) * 47) * zoom;
        double bottom = y + (Rig.OriginY + .42 * Math.Sin(heading) * 47) * zoom - Math.Max(6 * dpi, 12 * zoom) - dpi;
        var result = DesktopPetPlacement.Place(left, bottom, zoom, dpi, model, bounds, x, y, ref direction);
        double realTop = result.Bottom - Rig.CanvasH * zoom;
        Check(result.Left + model.Left * zoom >= bounds.Left, "left");
        Check(result.Left + model.Right * zoom <= bounds.Right, "right");
        Check(realTop + model.Top * zoom >= bounds.Top, "top");
        Check(result.Left + Math.Min(Rig.CanvasW, model.Right + 7) * zoom <= x - gap + .000001 ||
            result.Left + Math.Max(0, model.Left - 7) * zoom >= x + gap - .000001 ||
            realTop + model.Top * zoom >= y + gap - .000001, "cursor clearance");
        if (previous is { } p)
        {
            double change = Math.Max(Math.Abs(p.Left - result.Left), Math.Abs(p.Bottom - result.Bottom));
            biggestChange = Math.Max(biggestChange, change);
            Check(change < 10, $"smoothness: {change:F2} px per pointer pixel");
        }
        previous = result;

        void Check(bool success, string reason)
        {
            if (!success) throw new Exception($"lateral {reason}: {style.id}, {size:P0} size at {dpi:P0} dpi, heading {heading}, cursor {x},{y}, step {step}, direction {direction}, bounds {bounds}");
        }
    }
}
// Cross the bottom taskbar on a primary and a vertically offset monitor. Placement
// must continue across the work-area boundary while the silhouette stays on screen.
foreach (Style style in Style.Builtins)
foreach (double dpi in new[] { 1, 1.5, 2 })
foreach (double size in new[] { .36, .41, 1, 1.5 })
foreach (var screen in new DesktopPetPlacement.Area[] { new(0, 0, 2560, 1600), new(-1920, -1080, 0, 0) })
{
    var model = DesktopPetPlacement.ModelArea(style);
    double zoom = size * dpi, x = (screen.Left + screen.Right) / 2;
    double taskbarTop = screen.Bottom - 48 * dpi;
    int direction = 0;
    double previous = double.NaN;
    for (double y = taskbarTop - 1; y < screen.Bottom; y++)
    {
        double bottom = y + (Rig.OriginY - 14) * zoom - Math.Max(6 * dpi, 12 * zoom) - dpi;
        var result = DesktopPetPlacement.Place(x - Rig.OriginX * zoom, bottom, zoom, dpi,
            model, screen, x, y, ref direction);
        double feet = result.Bottom - (Rig.CanvasH - model.Bottom) * zoom;
        if (feet > screen.Bottom || feet < previous || feet > previous + 1.00001 ||
            (y == screen.Bottom - 1 && feet <= taskbarTop))
            throw new Exception($"Bottom edge: {style.id}, {size:P0}, DPI {dpi:P0}, y={y}, feet={feet}");
        previous = feet;
    }
}
Console.WriteLine($"Placement and taskbar sweep passed: maximum horizontal/vertical movement {biggestChange:F2} pixels per cursor pixel.");

static class Lang { public static string L(string key) => key; }
enum Plaything { none, any, yarn, mouse, feather, fish }
static class Toys
{
    public static Plaything Pick(this Plaything toy) => toy;
    public static bool Happy(this Plaything toy, float time) => false;
    public static void Pose(this Plaything toy, ref Pose pose, float time) { }
}
