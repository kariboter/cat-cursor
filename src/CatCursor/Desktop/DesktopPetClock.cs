using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CatCursor.WinUI;

internal struct DesktopPetCadence
{
    private int rate;
    private double deadline;

    internal readonly double Deadline => rate == 0 ? double.PositiveInfinity : deadline;

    internal bool Take(double now, int frames, bool force = false)
    {
        if (rate != frames)
        {
            rate = frames;
            deadline = now;
        }
        if (now < deadline)
            return force;

        // Keep the cadence anchored to its previous deadline and skip overdue frames.
        deadline += (Math.Floor((now - deadline) * rate) + 1) / rate;
        return true;
    }
}

internal sealed class DesktopPetWait : WaitHandle
{
    private const uint HighResolution = 0x00000002;
    private const uint SynchronizeAndModify = 0x00100002;
    private readonly WaitHandle[] handles;

    internal DesktopPetWait(AutoResetEvent changed)
    {
        SafeWaitHandle = CreateWaitableTimerExW(0, 0, HighResolution, SynchronizeAndModify);
        handles = [changed, this];
    }

    internal void Wait(double seconds)
    {
        long due = -Math.Max(1L, (long)Math.Ceiling(seconds * TimeSpan.TicksPerSecond));
        if (!SafeWaitHandle.IsInvalid && SetWaitableTimer(SafeWaitHandle, in due, 0, 0, 0, false))
            WaitAny(handles);
        else
            handles[0].WaitOne(Math.Max(1, (int)Math.Ceiling(seconds * 1000)));
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern SafeWaitHandle CreateWaitableTimerExW(nint attributes, nint name, uint flags, uint access);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWaitableTimer(SafeWaitHandle timer, in long dueTime, int period, nint callback, nint argument,
        [MarshalAs(UnmanagedType.Bool)] bool resume);
}
