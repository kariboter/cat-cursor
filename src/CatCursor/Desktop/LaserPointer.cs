using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using static CatCursor.WinUI.CursorPlatform;

namespace CatCursor.WinUI;

internal sealed class LaserPointer : IDisposable
{
    private readonly Mutex lease = new(false, OwnershipMutex);
    private readonly EventWaitHandle pending = new(false, EventResetMode.ManualReset, PendingRecovery);
    private CursorGuard? guard;
    private readonly nint[] originals = new nint[CursorIds.Length];
    private readonly long[] markers = new long[CursorIds.Length];
    private double activeScale;
    private double nextCheck;
    private double nextAttempt;
    private bool held;
    private bool recoveryPending;

    internal void Update(bool wanted, double dpiScale, double now)
    {
        if (!wanted)
        {
            if (Restore())
                ReleaseLease();
            return;
        }

        if (now >= nextCheck)
        {
            nextCheck = now + .25;
            for (int index = 0; index < CursorIds.Length; index++)
            {
                if (markers[index] != 0 && SystemFingerprint(CursorIds[index]) is long current && current != markers[index])
                {
                    if (!Restore())
                        return;
                    break;
                }
            }
        }

        if (markers[0] != 0 || markers[1] != 0)
        {
            if (guard is { Ready: true } && Math.Abs(activeScale - dpiScale) < .001)
                return;
            if (!Restore())
                return;
        }

        if (now < nextAttempt || pending.WaitOne(0) || !TakeLease())
            return;

        try
        {
            if (guard is { Exited: true } or { TimedOut: true })
            {
                guard.Dispose();
                guard = null;
            }
            guard ??= new CursorGuard();
            if (guard.Ready)
            {
                if (GuardBackupChanged(guard))
                {
                    nextAttempt = now + (guard.BackupFingerprint(0) == 0 ? 5 : .25);
                    guard.Dispose();
                    guard = null;
                    return;
                }
                Install(dpiScale);
                if (markers[0] == 0)
                {
                    Restore();
                    nextAttempt = now + .25;
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            Debug.WriteLine(error);
            Restore();
            nextAttempt = now + 2;
        }
    }

    private static bool GuardBackupChanged(CursorGuard guard)
    {
        for (int index = 0; index < CursorIds.Length; index++)
        {
            long saved = guard.BackupFingerprint(index);
            if ((saved != 0 || index == 0) && SystemFingerprint(CursorIds[index]) is long current && current != saved)
                return true;
        }
        return false;
    }

    private bool TakeLease()
    {
        if (!held)
        {
            try { held = lease.WaitOne(0); }
            catch (AbandonedMutexException) { held = true; }
        }
        return held;
    }

    private void Install(double dpiScale)
    {
        if (!InstallRole(0, dpiScale))
            return;
        InstallRole(1, dpiScale);
        activeScale = dpiScale;
    }

    private bool InstallRole(int index, double dpiScale)
    {
        uint id = CursorIds[index];
        long backupHash = guard!.BackupFingerprint(index);
        nint original = Snapshot(id, out long originalHash);
        if (original == 0 || originalHash != backupHash)
        {
            if (original != 0)
                DestroyCursor(original);
            return false;
        }

        nint dot = CreateDot(dpiScale);
        long? fingerprint = Fingerprint(dot);
        if (fingerprint is not long installed || installed == originalHash)
        {
            if (dot != 0)
                DestroyCursor(dot);
            DestroyCursor(original);
            return false;
        }

        originals[index] = original;
        markers[index] = installed;
        try
        {
            guard.SetMarker(index, installed);
            pending.Set();
            recoveryPending = true;
        }
        catch
        {
            DestroyCursor(dot);
            throw;
        }
        // USER32 takes ownership of the supplied cursor.
        if (SetSystemCursor(dot, id))
            return true;
        if (RestoreRole(id, original, installed))
            DisarmRole(index);
        return false;
    }

    private bool Restore()
    {
        bool restored = true;
        for (int index = 0; index < CursorIds.Length; index++)
        {
            if (markers[index] == 0)
                continue;
            if (!RestoreRole(CursorIds[index], originals[index], markers[index]))
            {
                restored = false;
                continue;
            }
            DisarmRole(index);
        }
        if (!restored)
            return false;

        if (recoveryPending)
        {
            pending.Reset();
            recoveryPending = false;
        }
        return true;
    }

    private void DisarmRole(int index)
    {
        DestroyCursor(originals[index]);
        originals[index] = 0;
        markers[index] = 0;
        guard?.SetMarker(index, 0);
    }

    private void ReleaseLease()
    {
        if (held)
            lease.ReleaseMutex();
        held = false;
    }

    public void Dispose()
    {
        Restore();
        foreach (nint original in originals)
            if (original != 0)
                DestroyCursor(original);
        guard?.Dispose();
        ReleaseLease();
        pending.Dispose();
        lease.Dispose();
    }
}
