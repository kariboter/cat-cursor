using System.Diagnostics;
using System.Runtime.InteropServices;
using Skin = global::Style;

using static CatCursor.WinUI.OverlayNative;

namespace CatCursor.WinUI;

internal sealed class DesktopPet : IDisposable
{
    private const int MinimumInputRate = 60;
    private readonly object lifecycle = new();
    private readonly AutoResetEvent changed = new(false);
    private readonly Thread worker;
    private readonly Action<DesktopPet> failed;
    private Preferences preferences;
    private volatile bool stopping;

    internal DesktopPet(Skin style, PreviewSettings settings, Action<DesktopPet> onFailure)
    {
        preferences = Snapshot(style, settings, true);
        failed = onFailure;
        worker = new Thread(Run) { IsBackground = true, Name = "Cat Cursor desktop" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }

    internal void Update(Skin style, PreviewSettings settings)
    {
        lock (lifecycle)
        {
            if (stopping)
                return;

            Volatile.Write(ref preferences, Snapshot(style, settings, preferences.Enabled));
            changed.Set();
        }
    }

    internal void SetEnabled(bool enabled)
    {
        lock (lifecycle)
        {
            if (stopping || preferences.Enabled == enabled)
                return;

            Volatile.Write(ref preferences, preferences with { Enabled = enabled });
            changed.Set();
        }
    }

    private static Preferences Snapshot(Skin style, PreviewSettings settings, bool enabled) =>
        new(style.Copy(), style.Key, settings.Size / 100.0, settings.Opacity / 100.0, settings.Frames,
            settings.AnimationFrames, settings.CacheRun, settings.AdaptiveAA, settings.LaserPointer, settings.HideWhenTyping,
            settings.Behavior.Toy, settings.Behavior.AllowSleep, settings.IdleFrames, enabled);

    private void Run()
    {
        while (!stopping)
        {
            if (Volatile.Read(ref preferences).Enabled)
                RunOverlay();
            else
                changed.WaitOne();
        }
    }

    private void RunOverlay()
    {
        try
        {
            using var window = new CompanionWindow();
            using var laser = new LaserPointer();
            using var wait = new DesktopPetWait(changed);
            var input = new PointerInput();
            var pause = new TypingPause();
            var fade = new DesktopPetFade();
            var follower = new Follower();
            var clock = Stopwatch.StartNew();
            var planner = new DesktopFramePlanner();
            Preferences? observed = null;
            CompanionWindow.Placement placement = default;
            double previous = 0;
            double scale = 1;
            double presentedFade = 0;
            bool initialized = false;
            bool wasShowingPet = false;
            NativePoint previousCursor = default;
            bool cursorKnown = false;
            int minimumInputRate = window.HasRawInput ? MinimumInputRate : 100;

            while (!stopping)
            {
                Preferences current = Volatile.Read(ref preferences);
                double now = clock.Elapsed.TotalSeconds;
                bool settingsChanged = !ReferenceEquals(observed, current);
                double due = planner.Deadline;
                if (!settingsChanged && now < due)
                {
                    wait.Wait(due - now);
                    continue;
                }

                window.PumpMessages();
                now = clock.Elapsed.TotalSeconds;
                double elapsed = Math.Clamp(now - previous, .0001, .05);
                previous = now;
                if (settingsChanged && observed is not null &&
                    (observed.StyleKey != current.StyleKey || (observed.CacheRun && !current.CacheRun) || (!current.CacheRun && !current.AdaptiveAA)))
                    window.ReleaseRunCache();
                observed = current;
                if (!GetCursorPos(out var cursor))
                {
                    if (!current.Enabled)
                        break;

                    window.Hide();
                    laser.Update(false, scale, now);
                    presentedFade = 0;
                    fade = new DesktopPetFade();
                    cursorKnown = false;
                    window.TrimRunCache(now, Act.idle);
                    planner.Hide(now, minimumInputRate);
                    continue;
                }

                double dpi = window.Dpi / 96.0;
                bool dpiChanged = scale != dpi;
                var sample = window.ReadMouse(cursor, dpi, out bool mouseInput);
                bool mouse = mouseInput || !cursorKnown || previousCursor.X != cursor.X || previousCursor.Y != cursor.Y;
                previousCursor = cursor;
                cursorKnown = true;
                sample.typed = input.Typed(now, mouse);
                bool typing = pause.Update(now, current.Laser || current.HideWhenTyping, mouse, sample.typed);
                bool showPet = current.Enabled && (!typing || !current.HideWhenTyping);
                bool fadeStarted = showPet != wasShowingPet;
                wasShowingPet = showPet;
                bool fading = !fade.IsSettled(showPet);
                fade.Advance(elapsed, showPet);
                bool fadeFinished = fading && fade.IsSettled(showPet);
                fading = !fade.IsSettled(showPet);
                bool showLaser = current.Enabled && current.Laser && !typing && window.Visible && presentedFade > .5 &&
                    PointerInput.MayReplaceArrow();
                // Restore the pointer on the input tick, even while the pet is fading out.
                laser.Update(showLaser, dpi, now);
                follower.size = current.Size;
                if (follower.toy != current.IdleToy && follower.anim.act == Act.play)
                    follower.anim.play(Act.sit);
                follower.toy = current.IdleToy;
                follower.allowSleep = current.AllowSleep;
                if (!initialized)
                {
                    follower.jump(new P2(sample.p.x + 60 * current.Size, sample.p.y + 30 * current.Size));
                    initialized = true;
                }
                else if (dpiChanged)
                {
                    follower.jump(new P2(follower.pos.x * scale / dpi, follower.pos.y * scale / dpi));
                }
                scale = dpi;
                P2 before = follower.pos;
                follower.step(elapsed, sample);
                Act action = follower.anim.act;
                window.TrimRunCache(now, action);

                double speed = M.hypot(follower.pos.x - before.x, follower.pos.y - before.y) / elapsed;
                if (!fade.IsVisible)
                {
                    window.Hide();
                    presentedFade = 0;
                    planner.Hide(now, minimumInputRate);
                    if (!current.Enabled)
                        break;
                    continue;
                }

                var plan = planner.Plan(now, new FrameInput(
                    action, speed, follower.idle, follower.anim.t, follower.anim.heading + follower.anim.spin,
                    scale * current.Size * follower.shrink, current.Size * follower.shrink, current.AdaptiveAA,
                    mouse, fading, fadeStarted, fadeFinished, !window.Visible || settingsChanged || dpiChanged,
                    follower.cue.HasValue || sample.leftClicks != 0 || sample.rightClicks != 0 ||
                    sample.otherClicks != 0 || sample.scroll != 0,
                    minimumInputRate, current.Frames, current.AnimationFrames, current.IdleFrames));
                double zoom = plan.Zoom;
                if (!plan.Draw && !plan.Move)
                    continue;
                if (stopping)
                    break;

                if (plan.Move)
                {
                    var (left, bottom) = CanvasOrigin(follower, scale, zoom);
                    placement = window.Place(current.Style, zoom, left, bottom, cursor, dpi);
                }
                if (plan.Draw)
                {
                    presentedFade = fading ? fade.Amount : 1;
                    window.Draw(current.Style, follower.anim, presentedFade * current.Opacity, zoom, placement,
                        current.CacheRun && !fading, plan.FastRun, plan.ReusePose, now);
                }
                else
                {
                    window.Move(placement.Position);
                }
                window.CheckStacking(now, plan.Resting);
            }
        }
        catch (Exception error) when (error is InvalidOperationException or ExternalException or DllNotFoundException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine(error);
            SetEnabled(false);
            if (!stopping)
                failed(this);
        }
    }

    internal static (double Left, double Bottom) CanvasOrigin(Follower follower, double dpiScale, double zoom)
    {
        float heading = follower.anim.heading;
        var separation = Rig.ProjectGround(MathF.Cos(heading) * 14, MathF.Sin(heading) * 14);
        // The soft shadow extends beyond the paws. Keep its edge above the pointer hotspot.
        double clearance = Math.Max(6 * dpiScale, 12 * zoom);
        return (follower.pos.x * dpiScale - (Rig.OriginX + separation.x) * zoom,
            -follower.pos.y * dpiScale + (Rig.OriginY + separation.y) * zoom - clearance);
    }

    public void Dispose()
    {
        lock (lifecycle)
        {
            if (stopping)
                return;

            stopping = true;
            changed.Set();
        }

        worker.Join();
        changed.Dispose();
    }

    private sealed record Preferences(Skin Style, string StyleKey, double Size, double Opacity, int Frames, int AnimationFrames,
        bool CacheRun, bool AdaptiveAA, bool Laser, bool HideWhenTyping, Plaything IdleToy, bool AllowSleep, int IdleFrames, bool Enabled);
}
