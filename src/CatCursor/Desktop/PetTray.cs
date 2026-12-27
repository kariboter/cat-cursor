using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.ExceptionServices;

namespace CatCursor.WinUI;

internal sealed class PetTray : IDisposable
{
    internal const string WindowName = "Cat Cursor Tray Host";
    private const uint Dispatch = 0x8001, TrayEvent = 0x8002, Stop = 0x8003;
    private const uint MouseLeftUp = 0x202, MouseRightUp = 0x205;
    private const uint OpenCommand = 1, ToggleCommand = 2, ExitCommand = 3;
    private readonly ConcurrentQueue<Action> pending = new();
    private readonly Action openEditor, toggle, exit;
    private readonly SubclassProc callback;
    private readonly uint taskbarCreated;
    private readonly nint icon;
    private nint window;
    private bool enabled, installed, exiting;
    private ExceptionDispatchInfo? callbackFailure;
    private string petName = "";

    internal PetTray(Action openEditor, Action toggle, Action exit)
    {
        this.openEditor = openEditor;
        this.toggle = toggle;
        this.exit = exit;
        callback = OnMessage;
        taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        window = CreateWindowEx(0x80, "STATIC", WindowName, 0x80000000,
            0, 0, 0, 0, 0, 0, 0, 0);
        if (window == 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            if (!SetWindowSubclass(window, callback, 1, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            icon = ExtractIcon(0, Environment.ProcessPath!, 0);
            if (icon == 0 || icon == 1)
                icon = LoadIcon(0, 32512);
            Install();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Run()
    {
        int result;
        while ((result = GetMessage(out var message, 0, 0, 0)) > 0)
        {
            TranslateMessage(in message);
            DispatchMessage(in message);
        }
        callbackFailure?.Throw();
        if (result < 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    internal void Post(Action action)
    {
        nint hwnd = Volatile.Read(ref window);
        if (hwnd == 0)
            return;
        pending.Enqueue(action);
        PostMessage(hwnd, Dispatch, 0, 0);
    }

    internal void Update(bool enabled, string petName) => Post(() =>
    {
        this.enabled = enabled;
        this.petName = petName;
        if (!installed || !Notify(1))
            Install();
    });

    internal void Quit()
    {
        nint hwnd = Volatile.Read(ref window);
        if (hwnd != 0)
            PostMessage(hwnd, Stop, 0, 0);
    }

    private void Install() => installed = Notify(0);

    private bool Notify(uint command)
    {
        string tip = string.IsNullOrWhiteSpace(petName) ? "Cat Cursor" : $"Cat Cursor · {petName}";
        var data = new NotifyIconData
        {
            Size = (uint)Marshal.SizeOf<NotifyIconData>(), Window = window, Id = 1,
            Flags = 7, Callback = TrayEvent, Icon = icon,
            Tip = tip[..Math.Min(tip.Length, 127)], Info = "", InfoTitle = "",
        };
        return ShellNotifyIcon(command, ref data);
    }

    private nint OnMessage(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        try
        {
            return HandleMessage(hwnd, message, wParam, lParam);
        }
        catch (Exception error)
        {
            callbackFailure ??= ExceptionDispatchInfo.Capture(error);
            PostQuitMessage(0);
            return 0;
        }
    }

    private nint HandleMessage(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        if (message == taskbarCreated && taskbarCreated != 0)
            Install();
        else if (message == Dispatch)
        {
            while (pending.TryDequeue(out var action))
                action();
            return 0;
        }
        else if (message == Stop)
        {
            PostQuitMessage(0);
            return 0;
        }
        else if (message == TrayEvent && wParam == 1)
        {
            if ((uint)lParam == MouseLeftUp)
                openEditor();
            else if ((uint)lParam == MouseRightUp)
                ShowMenu();
            return 0;
        }
        else if (message == 0x0011) // WM_QUERYENDSESSION
            return 1;
        else if (message == 0x0016 && wParam != 0) // WM_ENDSESSION
        {
            RequestExit();
            PostQuitMessage(0);
            return 0;
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private void RequestExit()
    {
        if (exiting)
            return;
        exiting = true;
        exit();
    }

    private void ShowMenu()
    {
        if (!GetCursorPos(out var point))
            return;
        nint menu = CreatePopupMenu();
        if (menu == 0)
            return;
        try
        {
            AppendMenu(menu, 0, OpenCommand, "Открыть редактор");
            AppendMenu(menu, enabled ? 8u : 0u, ToggleCommand, "Показывать питомца");
            AppendMenu(menu, 0x800, 0, null);
            AppendMenu(menu, 0, ExitCommand, "Выход");
            SetForegroundWindow(window);
            uint command = TrackPopupMenu(menu, 0x0102, point.X, point.Y, 0, window, 0);
            PostMessage(window, 0, 0, 0);
            switch (command)
            {
                case OpenCommand: openEditor(); break;
                case ToggleCommand: toggle(); break;
                case ExitCommand: RequestExit(); break;
            }
        }
        finally { DestroyMenu(menu); }
    }

    public void Dispose()
    {
        nint hwnd = window;
        if (hwnd == 0)
            return;
        if (installed)
            Notify(2);
        Interlocked.Exchange(ref window, 0);
        RemoveWindowSubclass(hwnd, callback, 1);
        DestroyWindow(hwnd);
        if (icon != 0 && icon != LoadIcon(0, 32512))
            DestroyIcon(icon);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { internal int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        internal nint Window;
        internal uint Id;
        internal nuint WParam;
        internal nint LParam;
        internal uint Time;
        internal Point Point;
        internal uint Private;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        internal uint Size;
        internal nint Window;
        internal uint Id, Flags, Callback;
        internal nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Tip;
        internal uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] internal string Info;
        internal uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] internal string InfoTitle;
        internal uint InfoFlags;
        internal Guid Guid;
        internal nint BalloonIcon;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint SubclassProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data);

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(uint ex, string cls, string name, uint style, int x, int y, int w, int h,
        nint parent, nint menu, nint instance, nint parameter);
    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll", EntryPoint = "GetMessageW", SetLastError = true)]
    private static extern int GetMessage(out Message message, nint hwnd, uint minimum, uint maximum);
    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(in Message message);
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static extern nint DispatchMessage(in Message message);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(nint hwnd, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int exitCode);
    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll", EntryPoint = "LoadIconW")]
    private static extern nint LoadIcon(nint instance, nint name);
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")]
    private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", EntryPoint = "AppendMenuW", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(nint menu, uint flags, nuint item, string? text);
    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint hwnd, nint rectangle);
    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(nint menu);
    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint data);
    [DllImport("comctl32.dll")]
    private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);
    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint hwnd, uint message, nuint wParam, nint lParam);
    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    private static extern bool ShellNotifyIcon(uint command, ref NotifyIconData data);
    [DllImport("shell32.dll", EntryPoint = "ExtractIconW", CharSet = CharSet.Unicode)]
    private static extern nint ExtractIcon(nint instance, string path, uint index);
}
