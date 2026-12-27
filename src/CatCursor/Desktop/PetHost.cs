using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CatCursor.WinUI;

internal sealed class PetHost
{
    private readonly PetTray tray;
    private PreviewSettings settings = PreviewSettings.Load();
    private DesktopPet? pet;
    private EditorServer? editor;
    private bool enabled, exiting, releasing, reopen;
    private int releaseVersion;

    private PetHost()
    {
        tray = new PetTray(OpenEditor, () => SetEnabled(!enabled), Exit);
        UpdateTray();
    }

    internal static void Run(bool background)
    {
        string profile = Path.TrimEndingDirectorySeparator(PreviewSettings.ProfileFolder).ToUpperInvariant();
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(profile)));
        using var launch = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\CatCursor.Open." + key);
        using var lease = new Mutex(true, @"Local\CatCursor.Host." + key, out bool first);
        if (!first)
        {
            if (!background)
                launch.Set();
            return;
        }

        try
        {
            var host = new PetHost();
            using (host.tray)
            {
                var registration = ThreadPool.RegisterWaitForSingleObject(launch,
                    (_, _) => host.tray.Post(host.OpenEditor), null, Timeout.Infinite, false);
                try
                {
                    if (background)
                        host.SetEnabled(true);
                    else
                        host.OpenEditor();
                    host.tray.Run();
                }
                finally
                {
                    registration.Unregister(null);
                    host.Shutdown();
                }
            }
        }
        finally { lease.ReleaseMutex(); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool AllowSetForegroundWindow(int processId);

    private void OpenEditor()
    {
        if (exiting)
            return;
        if (editor is { } current)
        {
            if (current.Closing)
                reopen = true;
            else
            {
                if (current.ProcessId > 0)
                    AllowSetForegroundWindow(current.ProcessId);
                current.Send("show");
            }
            return;
        }

        string token = Guid.NewGuid().ToString("N");
        EditorServer? connection = null;
        try
        {
            connection = new EditorServer(token);
            var start = new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            start.ArgumentList.Add("--editor");
            start.ArgumentList.Add(token);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("The editor could not start.");
            editor = connection;
            connection.Send(enabled ? "on" : "off");
            _ = connection.Run(
                line => tray.Post(() => Receive(connection, line)),
                () => tray.Post(() => Closed(connection)),
                process.Id);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Debug.WriteLine(error);
            connection?.Dispose();
            editor = null;
        }
    }

    private void Closed(EditorServer connection)
    {
        if (!ReferenceEquals(editor, connection))
            return;

        editor = null;
        connection.Dispose();
        if (reopen)
        {
            reopen = false;
            OpenEditor();
        }
    }

    private void Receive(EditorServer connection, string line)
    {
        if (exiting || !ReferenceEquals(editor, connection) || connection.Closing)
            return;
        switch (line)
        {
            case "on": SetEnabled(true); return;
            case "off": SetEnabled(false); return;
            case "closing": connection.Closing = true; return;
        }

        if (!line.StartsWith("settings ", StringComparison.Ordinal))
            return;

        try
        {
            if (JsonSerializer.Deserialize<PreviewSettings>(line[9..]) is not { } updated)
                return;
            if (!Pet.Catalog.Any(item => item.Id == updated.PetId))
                return;
            var style = updated.GetStyle(updated.PetId);
            bool changed = settings.PetId != updated.PetId;
            settings = updated;
            pet?.Update(style, settings);
            if (changed)
                UpdateTray();
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException)
        {
            Debug.WriteLine(error);
        }
    }

    private void SetEnabled(bool value)
    {
        if (exiting || enabled == value)
            return;

        enabled = value;
        int version = ++releaseVersion;
        if (value)
            EnsurePet();
        else
        {
            pet?.SetEnabled(false);
            _ = ReleaseLater(version);
        }

        UpdateTray();
        editor?.Send(enabled ? "on" : "off");
    }

    private void EnsurePet()
    {
        if (releasing || !enabled || exiting)
            return;
        pet ??= new DesktopPet(settings.GetStyle(settings.PetId), settings, failed =>
            tray.Post(() =>
            {
                if (!ReferenceEquals(pet, failed))
                    return;
                editor?.Send("error");
                SetEnabled(false);
            }));
        pet.SetEnabled(true);
    }

    private async Task ReleaseLater(int version)
    {
        await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        tray.Post(() =>
        {
            if (exiting || enabled || version != releaseVersion || pet is not { } retired)
                return;

            pet = null;
            releasing = true;
            release = Task.Run(() =>
            {
                try { Release(retired); }
                catch (Exception error) { Debug.WriteLine(error); }
                finally
                {
                    tray.Post(() =>
                    {
                        releasing = false;
                        EnsurePet();
                    });
                }
            });
        });
    }

    private Task? release;

    private static void Release(DesktopPet retired)
    {
        try { retired.Dispose(); }
        finally { Renderer.ReleaseDesktopGraphics(); }
    }

    private void UpdateTray() =>
        tray.Update(enabled, Pet.Catalog.First(item => item.Id == settings.PetId).Name);

    private void Exit()
    {
        if (exiting)
            return;

        exiting = true;
        editor?.Exit();
        tray.Quit();
    }

    private void Shutdown()
    {
        Exit();
        try
        {
            if (pet is { } active)
                Release(active);
            release?.GetAwaiter().GetResult();
        }
        finally
        {
            if (editor is { } connection)
            {
                connection.Finished.Wait(TimeSpan.FromMilliseconds(200));
                connection.Dispose();
            }
        }
    }
}
