using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace CatCursor.Setup;

internal static class AppSession
{
    internal static void Close(string root)
    {
        var running = new HashSet<int>();
        foreach (string name in new[] { Locations.App, Locations.Preview })
        {
            foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(name)))
            {
                using (process)
                {
                    try
                    {
                        if (Locations.Same(process.MainModule.FileName, Path.Combine(root, name)))
                            running.Add(process.Id);
                    }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                }
            }
        }
        if (running.Count == 0)
            return;

        // Only ask the tray host belonging to this copy to exit. It restores the user's cursor.
        IntPtr tray = IntPtr.Zero;
        while ((tray = FindWindowEx(IntPtr.Zero, tray, "Static", "Cat Cursor Tray Host")) != IntPtr.Zero)
        {
            GetWindowThreadProcessId(tray, out int id);
            if (running.Contains(id))
                PostMessage(tray, 0x8003, IntPtr.Zero, IntPtr.Zero);
        }

        var clock = Stopwatch.StartNew();
        while (running.Count > 0 && clock.ElapsedMilliseconds < 7000)
        {
            running.RemoveWhere(Exited);
            Thread.Sleep(75);
        }
        if (running.Count > 0)
            throw new IOException("Закройте Cat Cursor через меню в трее и повторите попытку.");
    }

    private static bool Exited(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return process.HasExited;
        }
        catch (ArgumentException) { return true; }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr last, string name, string title);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr handle, out int processId);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr handle, uint message, IntPtr w, IntPtr l);
}
