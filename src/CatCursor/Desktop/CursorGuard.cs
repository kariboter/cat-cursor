using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

using static CatCursor.WinUI.CursorPlatform;

namespace CatCursor.WinUI;

internal sealed class CursorGuard : IDisposable
{
    internal static bool RunGuard(string[] args)
    {
        if (args.Length == 0 || args[0] != "--cursor-guard")
            return false;
        if (args.Length == 3 && int.TryParse(args[1], out int parentId) && parentId > 0 && Guid.TryParseExact(args[2], "N", out var session))
            CursorGuard.Watch(parentId, session);
        return true;
    }

    private static readonly int MarkerOffset = CursorIds.Length * sizeof(long);
    private static readonly int StateSize = MarkerOffset * 2;
    private readonly MemoryMappedFile mapping;
    private readonly MemoryMappedViewAccessor state;
    private readonly EventWaitHandle ready;
    private readonly EventWaitHandle finished;
    private readonly Process process;
    private readonly long started = Stopwatch.GetTimestamp();

    internal CursorGuard()
    {
        var session = Guid.NewGuid();
        string name = Name(session);
        mapping = MemoryMappedFile.CreateNew(name + ".State", StateSize);
        state = mapping.CreateViewAccessor();
        ready = new EventWaitHandle(false, EventResetMode.ManualReset, name + ".Ready");
        finished = new EventWaitHandle(false, EventResetMode.ManualReset, name + ".Finished");
        try
        {
            string path = Environment.ProcessPath ?? throw new InvalidOperationException("The cursor recovery process is unavailable.");
            var startup = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true };
            startup.ArgumentList.Add("--cursor-guard");
            startup.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            startup.ArgumentList.Add(session.ToString("N"));
            process = Process.Start(startup) ?? throw new InvalidOperationException("The cursor recovery process did not start.");
        }
        catch
        {
            finished.Dispose();
            ready.Dispose();
            state.Dispose();
            mapping.Dispose();
            throw;
        }
    }

    internal bool Exited => process.HasExited;
    internal bool Ready => !Exited && ready.WaitOne(0);
    internal bool TimedOut => !Ready && Stopwatch.GetElapsedTime(started).TotalSeconds > 5;

    internal long BackupFingerprint(int index) => state.ReadInt64(index * sizeof(long));
    internal void SetMarker(int index, long fingerprint) => state.Write(MarkerOffset + index * sizeof(long), fingerprint);

    public void Dispose()
    {
        finished.Set();
        process.Dispose();
        finished.Dispose();
        ready.Dispose();
        state.Dispose();
        mapping.Dispose();
    }

    internal static void Watch(int parentId, Guid session)
    {
        try
        {
            string name = Name(session);
            using var mapping = MemoryMappedFile.OpenExisting(name + ".State", MemoryMappedFileRights.ReadWrite);
            using var state = mapping.CreateViewAccessor(0, StateSize, MemoryMappedFileAccess.ReadWrite);
            using var ready = EventWaitHandle.OpenExisting(name + ".Ready");
            using var finished = EventWaitHandle.OpenExisting(name + ".Finished");
            using var pending = EventWaitHandle.OpenExisting(PendingRecovery);
            using var parent = Process.GetProcessById(parentId);
            if (parent.HasExited)
                return;
            var backups = new nint[CursorIds.Length];
            try
            {
                for (int index = 0; index < CursorIds.Length; index++)
                {
                    backups[index] = Snapshot(CursorIds[index], out long hash);
                    state.Write(index * sizeof(long), hash);
                }
                ready.Set();
                while (!finished.WaitOne(100) && !parent.HasExited) { }

                var recovery = new long[CursorIds.Length];
                for (int index = 0; index < CursorIds.Length; index++)
                    recovery[index] = state.ReadInt64(MarkerOffset + index * sizeof(long));
                if (recovery.All(marker => marker == 0))
                    return;

                using var lease = new Mutex(false, OwnershipMutex);
                bool held;
                try { held = lease.WaitOne(TimeSpan.FromSeconds(5)); }
                catch (AbandonedMutexException) { held = true; }
                if (!held)
                    return;

                try
                {
                    for (int attempt = 0; attempt < 240; attempt++)
                    {
                        for (int index = 0; index < CursorIds.Length; index++)
                        {
                            if (recovery[index] != 0 && RestoreRole(CursorIds[index], backups[index], recovery[index]))
                                recovery[index] = 0;
                        }
                        if (recovery.All(marker => marker == 0))
                        {
                            pending.Reset();
                            return;
                        }
                        Thread.Sleep(125);
                    }
                }
                finally
                {
                    lease.ReleaseMutex();
                }
            }
            finally
            {
                foreach (nint backup in backups)
                    if (backup != 0)
                        DestroyCursor(backup);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException or ArgumentException or WaitHandleCannotBeOpenedException)
        {
            Debug.WriteLine(error);
        }
    }

    private static string Name(Guid session) => $@"Local\CatCursor.WinUI.Arrow.{session:N}";
}
