using System;
using System.IO;
using System.Threading;
using System.Windows;

namespace CatCursor.Setup;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
#if REMOVE_ONLY
        const bool remove = true;
#else
        const bool remove = false;
#endif
        using var mutex = new Mutex(true, @"Local\" + Locations.RegistryKey.Replace('\\', '.'), out bool first);
        try
        {
            if (!first)
                throw new InvalidOperationException("Уже открыто окно установки или удаления Cat Cursor.");
            Environment.CurrentDirectory = Path.GetTempPath();
            var app = new Application();
            return app.Run(new Wizard(InstallTarget.Detect(), remove));
        }
        catch (Exception error)
        {
            MessageBox.Show(error.GetBaseException().Message, "Cat Cursor", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }
}
