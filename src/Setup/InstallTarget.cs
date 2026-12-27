using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

namespace CatCursor.Setup;

internal static class Locations
{
    internal const string App = "Cat Cursor.exe";
    internal const string Remover = "Uninstall Cat Cursor.exe";
    internal const string Preview = "CatCursor.WinUI.exe";
    internal static readonly string CurrentExe = Assembly.GetExecutingAssembly().Location;
    internal static readonly Version Version = Assembly.GetExecutingAssembly().GetName().Version;
    internal static string Release => Version.ToString(3);

#if TEST_EDITION
    internal static readonly string Root = Path.Combine(Path.GetTempPath(), "CatCursor-Setup-Validation");
    internal const string RegistryKey = @"Software\CatCursor-Setup-Validation\Uninstall";
    internal static string Local => Path.Combine(Root, "Local");
    internal static string Downloads => Path.Combine(Root, "Downloads");
    internal static string Folder(Environment.SpecialFolder type) => Path.Combine(Root, type.ToString());
#else
    internal const string RegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\CatCursor.WinUI";
    internal static string Local => Folder(Environment.SpecialFolder.LocalApplicationData);
    internal static string Folder(Environment.SpecialFolder type) => Environment.GetFolderPath(type);
    internal static string Downloads
    {
        get
        {
            var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
            if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var value) != 0)
                return Path.Combine(Folder(Environment.SpecialFolder.UserProfile), "Downloads");
            try { return Marshal.PtrToStringUni(value); }
            finally { Marshal.FreeCoTaskMem(value); }
        }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
#endif
    internal static string Default => Path.Combine(Local, "Programs", "Cat Cursor");
    internal static string Profile => Path.Combine(Local, "Cat Cursor", "WinUI Preview", "settings.json");
    internal static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    internal static string? Registered => Registry.GetValue(@"HKEY_CURRENT_USER\" + RegistryKey, "InstallLocation", null) as string;
}

internal sealed class InstallTarget
{
    internal string Root => Locations.Default;
    internal string Source { get; }
    internal bool Relocating => !Locations.Same(Source, Root);
    internal bool Migrate => Relocating && Registered && Existing;
    internal bool Registered { get; }
    internal bool Existing { get; }
    internal string Executable => Path.Combine(Root, Locations.App);
    internal string Uninstaller => Path.Combine(Root, Locations.Remover);
    internal Version? Previous { get; }

    internal InstallTarget(string source)
    {
        Source = Path.GetFullPath(source).TrimEnd('\\');
        Registered = Locations.Same(Source, Locations.Registered);
        Existing = Recognized(Source);
        var dll = Path.Combine(Source, "CatCursor.WinUI.dll");
        if (Existing)
        {
            try { Previous = AssemblyName.GetAssemblyName(dll).Version; }
            catch (BadImageFormatException) { }
        }
    }

    internal static bool Recognized(string path)
    {
        string dll = Path.Combine(path, "CatCursor.WinUI.dll");
        return File.Exists(dll) && File.Exists(Path.Combine(path, "CatCursor.WinUI.runtimeconfig.json"))
            && (File.Exists(Path.Combine(path, Locations.App)) || File.Exists(Path.Combine(path, Locations.Preview)))
            && FileVersionInfo.GetVersionInfo(dll).ProductName == "CatCursor.WinUI";
    }

    internal static InstallTarget Detect()
    {
        if (Locations.Registered is { Length: > 0 } previous)
            return new InstallTarget(previous);
        if (Recognized(Locations.Default))
            return new InstallTarget(Locations.Default);
#if !TEST_EDITION
        var here = Path.GetDirectoryName(Locations.CurrentExe);
        if (Recognized(here))
            return new InstallTarget(here);
#endif
        string[] paths = { Path.Combine(Locations.Downloads, "Cat-Cursor-Windows"),
            Path.Combine(Locations.Downloads, "Cat-Cursor-WinUI-Preview") };
        return new InstallTarget(paths.FirstOrDefault(Recognized) ?? Locations.Default);
    }

    private static void ValidateFolder(string folder)
    {
        if (folder.Length <= 3 || folder.StartsWith(@"\\") || Path.GetDirectoryName(folder) == null)
            throw new IOException("Выберите отдельную локальную папку приложения.");
        if (Directory.Exists(folder) && (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Папка приложения не должна быть ссылкой.");
    }

    internal void Validate(bool remove)
    {
        ValidateFolder(Root);
        if (remove)
        {
            if (!Registered || Relocating || !Locations.Same(Locations.CurrentExe, Uninstaller))
                throw new IOException("Откройте удаление через раздел Windows «Установленные приложения».");
            return;
        }
        if (Environment.OSVersion.Version.Build < 26100)
            throw new PlatformNotSupportedException("Для Cat Cursor нужна Windows 11 24H2 или новее.");
        if (Previous != null && Previous > Locations.Version)
            throw new IOException("Уже установлена более новая версия Cat Cursor.");
        if (Relocating && Directory.Exists(Root) && Directory.EnumerateFileSystemEntries(Root).Any())
            throw new IOException("Папка назначения уже занята. Проверьте её содержимое перед переносом.\n" + Root);
        if (Migrate)
        {
            ValidateFolder(Source);
            string remover = Path.Combine(Source, Locations.Remover);
            if (Root.StartsWith(Source + "\\", StringComparison.OrdinalIgnoreCase) ||
                Source.StartsWith(Root + "\\", StringComparison.OrdinalIgnoreCase) ||
                !Locations.Same(Source, Locations.Registered) || !Recognized(Source) ||
                !File.Exists(remover) || FileVersionInfo.GetVersionInfo(remover).ProductName != "Cat Cursor" ||
                !Locations.Same(Registry.GetValue(@"HKEY_CURRENT_USER\" + Locations.RegistryKey,
                    "UninstallString", null) as string, "\"" + remover + "\""))
                throw new IOException("Не удалось подтвердить предыдущую установку. Проверьте её папку.\n" + Source);
        }
        if (!Registered && File.Exists(Uninstaller))
            throw new IOException("В папке уже есть другой деинсталлятор. Проверьте выбранное приложение.");
        if (Directory.Exists(Root) && !Recognized(Root) && Directory.EnumerateFileSystemEntries(Root).Any()
            && !(Registered && File.Exists(Uninstaller)))
            throw new IOException("Папка занята другими файлами. Выберите папку с установленным Cat Cursor.");
        if (Locations.Same(Locations.CurrentExe, Executable) || Locations.Same(Locations.CurrentExe, Uninstaller))
            throw new IOException("Переместите установщик из папки приложения и запустите снова.");
    }
}
