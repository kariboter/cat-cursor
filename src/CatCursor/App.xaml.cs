using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using System.Runtime.InteropServices;

namespace CatCursor.WinUI;

internal static class Startup
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(nint window, string text, string title, uint flags);

    [STAThread]
    private static void Main(string[] args)
    {
        if (CursorGuard.RunGuard(args))
            return;

        try
        {
            if (args.Length == 0 || args is ["--background"])
            {
                PetHost.Run(background: args.Length != 0);
                return;
            }
            if (args.Length != 2 || args[0] != "--editor" || !Guid.TryParseExact(args[1], "N", out _))
                return;
            RunEditor(args[1]);
        }
        catch (Exception error) when (error is InvalidOperationException or ExternalException or IOException or UnauthorizedAccessException)
        {
            MessageBoxW(0, error.Message, "Cat Cursor", 0x10);
            Environment.ExitCode = 1;
        }
    }

    // Keep WinUI activation out of the resident process, including the initial JIT of Main.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void RunEditor(string session)
    {
        try
        {
            Renderer.CheckDesktopGraphics();
        }
        catch (Exception error) when (error is InvalidOperationException or ExternalException or DllNotFoundException
            or EntryPointNotFoundException or BadImageFormatException or IOException)
        {
            MessageBoxW(0, "Не удалось запустить 3D-графику. Для Cat Cursor нужны Windows 11 24H2 или новее, " +
                "Direct3D 12 и Shader Model 6.7. Проверьте драйвер видеокарты и распакуйте всю папку приложения.\n\n" +
                error.Message, "Cat Cursor", 0x10);
            Environment.ExitCode = 1;
            return;
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            new App { EditorSession = session };
        });
    }
}

public partial class App : Application
{
    private MainWindow? mainWindow;

    internal string EditorSession { get; init; } = "";

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        mainWindow = new MainWindow(EditorSession);
        mainWindow.Activate();
    }
}
