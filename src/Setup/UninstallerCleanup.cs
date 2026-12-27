using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace CatCursor.Setup;

internal static class UninstallerCleanup
{
    // Windows keeps the executable mapped until the last window exits.
    // Wait outside the app folder. Only the single generated file is eligible for cleanup.
    private const string CleanupCommand = @"-NoProfile -NonInteractive -Command ""
        $file = $env:CAT_CURSOR_TEMP_IMAGE
        if ([IO.Path]::GetFileName($file) -notmatch '^CatCursor-[a-f0-9]{32}\.tmp$') { exit 1 }
        Wait-Process -Id ([int]$env:CAT_CURSOR_REMOVE_PID) -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath $file -ErrorAction SilentlyContinue
    """;

    internal static void Relocate(InstallTarget target)
    {
        string directory = Path.GetTempPath();
        if (!Locations.Same(Path.GetPathRoot(directory), Path.GetPathRoot(target.Root)))
            directory = Path.GetDirectoryName(target.Root);
        string temporary = Path.Combine(directory, "CatCursor-" + Guid.NewGuid().ToString("N") + ".tmp");
        File.Move(target.Uninstaller, temporary);

        try
        {
            var start = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                Arguments = CleanupCommand,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = directory
            };
            start.EnvironmentVariables["CAT_CURSOR_TEMP_IMAGE"] = temporary;
            using var self = Process.GetCurrentProcess();
            start.EnvironmentVariables["CAT_CURSOR_REMOVE_PID"] = self.Id.ToString();
            using var cleanup = Process.Start(start);
        }
        catch (Win32Exception)
        {
            // A restricted system can block PowerShell. The installation has already been removed.
        }
    }
}
