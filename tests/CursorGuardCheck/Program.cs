using System.Diagnostics;
using CatCursor.WinUI;

if (CursorGuard.RunGuard(args))
    return;
if (args.Length != 0)
{
    using var guard = new CursorGuard();
    if (!SpinWait.SpinUntil(() => guard.Ready, TimeSpan.FromSeconds(6)))
        throw new Exception("Guard handshake");
    guard.SetMarker(0, 123);
    guard.SetMarker(1, 456);
    if (args[0] == "abrupt")
        Environment.Exit(23);
    return;
}

foreach (var mode in new[] { "normal", "abrupt" })
{
    string prefix = @"Local\CatCursor.Test." + Guid.NewGuid().ToString("N");
    using var pending = new EventWaitHandle(true, EventResetMode.ManualReset, prefix + ".pending");
    var start = new ProcessStartInfo(Environment.ProcessPath!, mode) { UseShellExecute = false, CreateNoWindow = true };
    start.Environment["GUARD_TEST_PREFIX"] = prefix;
    using var parent = Process.Start(start)!;
    if (!parent.WaitForExit(10000) || parent.ExitCode != (mode == "normal" ? 0 : 23))
        throw new Exception("Test parent exit");
    if (!SpinWait.SpinUntil(() => !pending.WaitOne(0), TimeSpan.FromSeconds(5)))
        throw new Exception("Guard did not restore both test cursors");
}
Console.WriteLine("Guard handshake, normal exit and abrupt process exit passed with simulated cursor handles.");

namespace CatCursor.WinUI
{
    // Do not install a cursor or interact with the real desktop during crash tests.
    internal static class CursorPlatform
    {
        private static string Prefix => Environment.GetEnvironmentVariable("GUARD_TEST_PREFIX")
            ?? throw new InvalidOperationException();
        internal static string PendingRecovery => Prefix + ".pending";
        internal static string OwnershipMutex => Prefix + ".mutex";
        internal static readonly uint[] CursorIds = [1, 2];
        internal static nint Snapshot(uint id, out long hash)
        {
            hash = id;
            return (nint)id;
        }
        internal static bool RestoreRole(uint id, nint backup, long marker) =>
            backup == (nint)id && marker == (id == 1 ? 123 : 456);
        internal static void DestroyCursor(nint backup) { }
    }
}
