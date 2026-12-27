using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;

namespace CatCursor.Setup;

internal static class Package
{
    private static Stream Resource(string name) =>
        Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
        ?? throw new InvalidDataException("Пакет установки неполный.");

    private static Dictionary<string, string> ReadFiles(Stream stream)
    {
        using var reader = new StreamReader(stream);
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (reader.ReadLine() is string line)
            result.Add(line.Substring(65), line.Substring(0, 64));
        return result;
    }

    private static readonly Dictionary<string, string> Files = ReadFiles(Resource("files.txt"));

    // Every release since 1.5 carries its installation manifest inside its uninstaller.
    // Read only the resource, without running any code from the previous installation.
    internal static IReadOnlyDictionary<string, string> PreviousFiles(string directory)
    {
        var path = FileChanges.Inside(directory, Locations.Remover);
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > 16 * 1024 * 1024 || (info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Не удалось проверить прежний деинсталлятор.");
        var previous = Assembly.ReflectionOnlyLoad(File.ReadAllBytes(path));
        if (previous.GetName().Name != Path.GetFileNameWithoutExtension(Locations.Remover))
            throw new InvalidDataException("Неизвестный деинсталлятор.");
        using var manifest = previous.GetManifestResourceStream("files.txt")
            ?? throw new InvalidDataException("Не найден список файлов предыдущей версии.");
        return ReadFiles(manifest);
    }
    internal static IEnumerable<string> Names => Files.Keys;

    internal static bool Matches(string path, string expectedHash)
    {
        if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            return false;
        using var hash = SHA256.Create();
        using var file = File.OpenRead(path);
        return Locations.Same(BitConverter.ToString(hash.ComputeHash(file)).Replace("-", ""), expectedHash);
    }

    internal static void Extract(string stage, IProgress<int> progress)
    {
        using var input = Resource("app.zip");
        using var archive = new ZipArchive(input, ZipArchiveMode.Read);
        using var hash = SHA256.Create();
        using var checksum = new StreamReader(Resource("remove.sha256"));
        string removerDigest = checksum.ReadToEnd().Trim();
        var expected = new HashSet<string>(Names, StringComparer.OrdinalIgnoreCase) { Locations.Remover };
        int remaining = expected.Count;
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string name = entry.FullName.Replace('/', '\\');
            if (!expected.Remove(name))
                throw new InvalidDataException("Неизвестный файл. Загрузите установщик заново.");
            string path = FileChanges.Inside(stage, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                using (var source = entry.Open())
                    source.CopyTo(output);
                output.Position = 0;
                string digest = Locations.Same(name, Locations.Remover) ? removerDigest : Files[name];
                if (!Locations.Same(BitConverter.ToString(hash.ComputeHash(output)).Replace("-", ""), digest))
                    throw new InvalidDataException("Ошибка проверки файла " + name);
            }
            progress.Report(75 - expected.Count * 75 / remaining);
        }
        if (expected.Count != 0)
            throw new InvalidDataException("В архиве отсутствуют файлы приложения.");
    }
}
