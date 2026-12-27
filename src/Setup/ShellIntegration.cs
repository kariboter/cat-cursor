using Microsoft.Win32;
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Folder = System.Environment.SpecialFolder;

namespace CatCursor.Setup;

internal sealed class ShellIntegration(InstallTarget target)
{
    internal bool StartsAtLogin => Owned(Link(Folder.Startup));
    internal bool OnDesktop => Owned(Link(Folder.DesktopDirectory));

    private static string Link(Folder folder)
    {
        string path = Locations.Folder(folder);
        if (string.IsNullOrEmpty(path))
            throw new IOException("Не удалось определить путь к ярлыкам Windows.");
        return Path.Combine(path, "Cat Cursor.lnk");
    }

    private static void WithLink(string path, Action<dynamic> use)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell", true);
        dynamic shell = Activator.CreateInstance(type);
        try
        {
            dynamic link = shell.CreateShortcut(path);
            try { use(link); }
            finally { Marshal.FinalReleaseComObject(link); }
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }

    private bool Owned(string path)
    {
        if (!File.Exists(path))
            return false;
        string? value = null;
        WithLink(path, link => value = link.TargetPath);
        return Locations.Same(value, target.Executable)
            || Locations.Same(value, Path.Combine(target.Source, Locations.App))
            || Locations.Same(value, Path.Combine(target.Source, Locations.Preview));
    }

    private void UpdateLink(FileChanges changes, Folder folder, bool enabled)
    {
        string path = Link(folder);
        if (File.Exists(path) && !Owned(path))
        {
            if (enabled)
                throw new IOException("Другой ярлык уже занимает это имя. Переместите его и повторите попытку.\n" + path);
            return;
        }
        if (!enabled)
        {
            changes.Save(path);
            return;
        }

        changes.Prepare(path);
        WithLink(path, link =>
        {
            link.TargetPath = target.Executable;
            link.Arguments = folder == Folder.Startup ? "--background" : "";
            link.WorkingDirectory = target.Root;
            link.Description = "Cat Cursor";
            link.IconLocation = target.Executable + ",0";
            link.Save();
        });
    }

    internal void Update(FileChanges changes, bool remove, bool startup, bool desktop)
    {
        UpdateLink(changes, Folder.Programs, !remove);
        UpdateLink(changes, Folder.DesktopDirectory, !remove && desktop);
        UpdateLink(changes, Folder.Startup, !remove && startup);

        const string key = Locations.RegistryKey;
        using var previous = Registry.CurrentUser.OpenSubKey(key);
        var values = previous?.GetValueNames().Select(name => (name, value: previous.GetValue(name), kind: previous.GetValueKind(name))).ToArray();
        previous?.Close();
        changes.Remember(() =>
        {
            Registry.CurrentUser.DeleteSubKey(key, false);
            if (values == null)
                return;
            using var restored = Registry.CurrentUser.CreateSubKey(key);
            foreach (var item in values)
                restored.SetValue(item.name, item.value, item.kind);
        });
        if (remove)
        {
            Registry.CurrentUser.DeleteSubKey(key, false);
            return;
        }

        using var entry = Registry.CurrentUser.CreateSubKey(key);
        entry.SetValue("DisplayName", "Cat Cursor");
        entry.SetValue("DisplayVersion", Locations.Release);
        entry.SetValue("DisplayIcon", target.Executable + ",0");
        entry.SetValue("InstallLocation", target.Root);
        entry.SetValue("UninstallString", "\"" + target.Uninstaller + "\"");
        entry.SetValue("NoModify", 1);
        entry.SetValue("NoRepair", 1);
        entry.SetValue("EstimatedSize", (int)(Package.Names.Sum(n => new FileInfo(Path.Combine(target.Root, n)).Length) / 1024));
    }
}
