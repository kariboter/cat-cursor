using CatCursor.WinUI;

static void Check(bool success, string scenario)
{
    if (!success)
        throw new InvalidOperationException(scenario);
}

static TypingObservation Caret(int x = 20, int y = 10) =>
    new(1, 2, new CaretArea(x, y, x + 1, y + 14), PointerVisibility.Shown);

var evidence = new TypingEvidence();
evidence.Observe(0, true, true, Caret());
Check(!evidence.Observe(.080, false, true, Caret(27)), "First letter must allow time for delayed mouse input");
Check(evidence.Observe(.110, false, false, Caret(27)), "Caret movement confirms a letter 80 ms after mouse input");

Check(!evidence.Observe(.200, false, true, Caret(27)), "An input stamp alone is not typing");
Check(!evidence.Observe(.230, false, false, Caret(27)), "A modifier or function key without changes must be ignored");
Check(!evidence.Observe(.300, false, false, Caret(27)), "Unconfirmed activity expires");
Check(!evidence.Observe(.400, false, true, Caret(27)), "Wait for a delayed caret");
Check(evidence.Observe(.450, false, false, Caret(2, 24)), "A new line confirms typing");

evidence.Observe(.500, false, false, Caret(9, 24));
Check(!evidence.Observe(.520, false, true, Caret(9, 24)), "Wait after a late input stamp");
Check(evidence.Observe(.550, false, false, Caret(9, 24)), "Caret can move before the timestamp arrives");

Check(!evidence.Observe(.600, false, true, Caret(18, 24)), "Wait before reporting possible typing");
Check(!evidence.Observe(.620, true, false, Caret(18, 24)), "A delayed pointer event cancels the candidate");
Check(!evidence.Observe(.660, false, false, Caret(18, 24)), "A canceled candidate cannot reappear");

var shown = new TypingObservation(3, 0, default, PointerVisibility.Shown);
var hidden = shown with { Pointer = PointerVisibility.Hidden };
evidence.Observe(1, false, false, shown);
Check(!evidence.Observe(1.050, false, true, shown), "Pointer must actually disappear");
Check(evidence.Observe(1.085, false, false, hidden), "Disappearance confirms typing without a native caret");
Check(!evidence.Observe(2.900, false, true, hidden), "Existing hidden session still waits for late mouse input");
Check(evidence.Observe(2.930, false, false, hidden), "Ongoing input renews the hidden-pointer typing session");
Check(!evidence.Observe(5, false, true, hidden), "An expired pause needs new evidence");
Check(!evidence.Observe(5.035, false, false, hidden), "A stale hidden pointer does not confirm new activity");
Check(!evidence.Observe(5.100, true, false, shown), "Moving the mouse clears hidden-pointer confirmation");

Check(!evidence.Observe(5.200, false, true, shown with { Pointer = PointerVisibility.Unknown }),
    "A suppressed or unavailable cursor is not evidence");
Check(!evidence.Observe(5.240, false, false, shown with { Pointer = PointerVisibility.Unknown }),
    "A suppressed pointer cannot trigger a pause");
Check(!evidence.Observe(5.260, false, true, hidden with { Focus = 4 }),
    "Changing focus cannot trigger typing");

var pause = new TypingPause();
Check(pause.Update(10, true, false, true), "Confirmed typing hides the pet");
Check(pause.Update(11.9, true, false, true), "Repeat typing resets the timer");
Check(pause.Update(13.89, true, false, false), "Pause lasts two seconds after the last confirmation");
Check(!pause.Update(13.9, true, false, false), "Pause expires after two seconds");
Check(pause.Update(14, true, false, true), "A new pause can start");
Check(!pause.Update(14.1, true, true, false), "Mouse movement wakes the pet immediately");

foreach (int rate in new[] { 30, 60, 120 })
{
    var fade = new DesktopPetFade();
    double dt = 1.0 / rate;
    for (int i = 0; i < rate / 10; i++)
        fade.Advance(dt, true);
    Check(Math.Abs(fade.Amount - (1 - Math.Exp(-1))) < 1e-8, "Time-based fade in");
    for (int i = 0; i < rate / 10; i++)
        fade.Advance(dt, false);
    double partial = fade.Amount;
    Check(Math.Abs(partial - (1 - Math.Exp(-1)) * Math.Exp(-1)) < 1e-8, "Reverse without a jump");
    fade.Advance(dt, true);
    Check(fade.IsVisible && fade.Amount > partial && fade.Amount < 1, "Resume before disappearing");
    for (int i = 0; i < rate; i++)
        fade.Advance(dt, true);
    Check(fade.IsSettled(true), "Idle rate resumes after fading in");
    int ticks = 0;
    while (fade.IsVisible && ticks < rate)
    {
        fade.Advance(dt, false);
        ticks++;
    }
    Check(fade.IsSettled(false) && ticks * dt is >= .46 and <= .495, "Hide at one percent");
}

Console.WriteLine("Typing evidence and fade scenarios passed.");
