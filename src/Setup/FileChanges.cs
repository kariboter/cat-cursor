using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CatCursor.Setup;

// Only touch individual package files. Never recursively remove an installation folder.
internal sealed class FileChanges
{
    private readonly Stack<Action> undo = new();
    private readonly List<string> backups = new();
    private readonly HashSet<string> directories = new(StringComparer.OrdinalIgnoreCase);
    private readonly string suffix = "." + Guid.NewGuid().ToString("N") + ".bak";

    internal static string Inside(string root, string name)
    {
        if (Path.IsPathRooted(name) || name.Contains(":") || name.Split('\\', '/').Any(part => part is "" or "." or ".."))
            throw new InvalidDataException("Недопустимый путь в пакете.");
        var path = Path.GetFullPath(Path.Combine(root, name));
        if (!path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Путь выходит за пределы пакета.");
        for (string dir = Path.GetDirectoryName(path); !Locations.Same(dir, root); dir = Path.GetDirectoryName(dir))
        {
            if (Directory.Exists(dir) && (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("В папке программы обнаружена ссылка. Проверьте " + dir);
        }
        return path;
    }

    internal bool IsBackup(string path) => path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);

    internal void Remember(Action restore) => undo.Push(restore);

    internal void Save(string path)
    {
        if (!File.Exists(path))
            return;
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Файл является ссылкой. Проверьте " + path);
        var backup = path + suffix;
        File.Move(path, backup);
        backups.Add(backup);
        directories.Add(Path.GetDirectoryName(path));
        Remember(() => File.Move(backup, path));
    }

    internal void Prepare(string path)
    {
        Save(path);
        string dir = Path.GetDirectoryName(path);
        directories.Add(dir);
        if (!Directory.Exists(dir))
        {
            var missing = new List<string>();
            for (string? parent = dir; parent != null && !Directory.Exists(parent); parent = Path.GetDirectoryName(parent))
                missing.Add(parent);
            Directory.CreateDirectory(dir);
            Remember(() => missing.ForEach(RemoveEmpty));
        }
        Remember(() => File.Delete(path));
    }

    internal void Rollback()
    {
        var errors = new List<Exception>();
        while (undo.Count > 0)
        {
            try { undo.Pop()(); }
            catch (Exception error) { errors.Add(error); }
        }
        if (errors.Count != 0)
            throw new AggregateException("Не все файлы удалось вернуть. Резервные копии оставлены рядом с ними.", errors);
    }

    internal static void RemoveEmpty(string path)
    {
        try
        {
            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
                Directory.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal void Commit(string root, string? oldRoot)
    {
        undo.Clear();
        foreach (var backup in backups)
        {
            try { File.Delete(backup); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        CleanDirectories(root);
        if (oldRoot != null)
            CleanDirectories(oldRoot);
    }

    private void CleanDirectories(string root)
    {
        foreach (string dir in directories.OrderByDescending(x => x.Length))
        {
            for (string current = dir; current.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
                 current = Path.GetDirectoryName(current))
                RemoveEmpty(current);
        }
        RemoveEmpty(root);
    }
}
