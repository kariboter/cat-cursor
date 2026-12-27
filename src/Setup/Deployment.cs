using System;
using System.IO;
using System.Linq;

namespace CatCursor.Setup;

internal sealed class Deployment(InstallTarget target)
{
    internal string[] Preserved { get; private set; } = [];

    internal void Run(bool remove, bool startup, bool desktop, bool forget, IProgress<int> progress)
    {
        target.Validate(remove);
        var shell = new ShellIntegration(target);
        var changes = new FileChanges();
        string stage = target.Root + ".stage-" + Guid.NewGuid().ToString("N");
        string[] names = Package.Names.Append(Locations.Remover).ToArray();
        try
        {
            if (!remove)
            {
                Directory.CreateDirectory(stage);
                Package.Extract(stage, progress);
            }
            AppSession.Close(target.Source);
            if (!remove && target.Registered && target.Existing && File.Exists(Path.Combine(target.Source, Locations.Remover)))
                RetirePrevious(changes);
            int done = 0;
            foreach (string name in names)
            {
                if (remove && name == Locations.Remover)
                    continue;
                string path = FileChanges.Inside(target.Root, name);
                if (remove)
                    changes.Save(path);
                else
                {
                    changes.Prepare(path);
                    File.Move(FileChanges.Inside(stage, name), path);
                }
                progress.Report((remove ? 0 : 75) + ++done * (remove ? 95 : 20) / names.Length);
            }

            // The previous portable archive used the original apphost name.
            var preview = Path.Combine(target.Root, Locations.Preview);
            if (!remove && !target.Relocating && target.Existing && File.Exists(preview) &&
                System.Diagnostics.FileVersionInfo.GetVersionInfo(preview).ProductName == "CatCursor.WinUI")
                changes.Save(preview);

            shell.Update(changes, remove, startup, desktop);
            if (remove)
            {
                if (forget)
                    changes.Save(Locations.Profile);
                UninstallerCleanup.Relocate(target);
            }
        }
        catch
        {
            changes.Rollback();
            throw;
        }
        finally
        {
            if (!remove && Directory.Exists(stage))
            {
                foreach (string name in names)
                {
                    string path = FileChanges.Inside(stage, name);
                    if (File.Exists(path))
                        File.Delete(path);
                    for (string dir = Path.GetDirectoryName(path); !Locations.Same(dir, stage); dir = Path.GetDirectoryName(dir))
                        FileChanges.RemoveEmpty(dir);
                }
                FileChanges.RemoveEmpty(stage);
            }
        }
        changes.Commit(target.Root, target.Migrate ? target.Source : null);
        progress.Report(100);
    }

    private void RetirePrevious(FileChanges changes)
    {
        var previous = Package.PreviousFiles(target.Source);
        var replaced = new System.Collections.Generic.HashSet<string>(Package.Names, StringComparer.OrdinalIgnoreCase);
        var preserved = new System.Collections.Generic.List<string>();
        foreach (var item in previous)
        {
            if (!target.Migrate && replaced.Contains(item.Key))
                continue;
            string path = FileChanges.Inside(target.Source, item.Key);
            if (Package.Matches(path, item.Value))
                changes.Save(path);
            else if (File.Exists(path))
                preserved.Add(item.Key);
        }
        if (target.Migrate)
        {
            changes.Save(FileChanges.Inside(target.Source, Locations.Remover));
            foreach (var path in Directory.EnumerateFiles(target.Source))
            {
                if (!changes.IsBackup(path) && !previous.ContainsKey(Path.GetFileName(path)))
                    preserved.Add(Path.GetFileName(path));
            }
        }
        Preserved = preserved.ToArray();
    }
}
