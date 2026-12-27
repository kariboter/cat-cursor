using Microsoft.Win32;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace CatCursor.Setup;

public partial class Wizard : Window
{
    private InstallTarget target;
    private readonly bool remove;
    private bool busy;
    private bool finished;

    internal Wizard(InstallTarget target, bool remove)
    {
        this.target = target;
        this.remove = remove;
        InitializeComponent();
        ApplyTheme();
        VersionTag.Text = "v" + Locations.Release;
        Refresh();
    }

    private void ApplyTheme()
    {
        bool light = (int)Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "AppsUseLightTheme", 1) == 1;
        try
        {
            if (File.Exists(Locations.Profile))
            {
                var theme = Regex.Match(File.ReadAllText(Locations.Profile), "\"Theme\"\\s*:\\s*([12])");
                if (theme.Success)
                    light = theme.Groups[1].Value == "1";
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        if (!light)
            return;

        void Set(string key, string hex) => Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        Set("Ink", "#242333");
        Set("Surface", "#F7F7FB");
        Set("Card", "#FFFFFF");
        Set("Line", "#DEDCE8");
        Set("Muted", "#646377");
        Set("Accent", "#6852CB");
        Set("Panel", "#EAE6FF");
        Set("Halo", "#D7CFFA");
    }

    private void Refresh()
    {
        var shell = new ShellIntegration(target);
        Location.ToolTip = Location.Text = target.Root;
        Desktop.IsChecked = shell.OnDesktop;
        Login.IsChecked = shell.StartsAtLogin;
        Browse.Visibility = remove || target.Registered ? Visibility.Collapsed : Visibility.Visible;
        if (remove)
        {
            Heading.Text = "Удалить Cat Cursor?";
            Info.Text = "Питомец закроется. Программа, её ярлыки и автозапуск будут удалены. Настройки можно оставить для следующей установки.";
            Proceed.Content = "Удалить";
            Proceed.Background = new SolidColorBrush(Color.FromRgb(182, 49, 85));
            Launch.Visibility = Desktop.Visibility = Login.Visibility = Visibility.Collapsed;
            Forget.Visibility = Visibility.Visible;
        }
        else if (target.Existing || target.Registered)
        {
            if (target.Previous > Locations.Version)
            {
                Heading.Text = "Установлена новая версия";
                Info.Text = $"На компьютере уже есть Cat Cursor {target.Previous.ToString(3)}. Для восстановления нужен установщик этой версии или новее.";
                Options.Visibility = Visibility.Collapsed;
                Back.Visibility = Visibility.Collapsed;
                Proceed.Content = "Закрыть";
                finished = true;
                return;
            }
            bool update = target.Previous != null && target.Previous < Locations.Version;
            if (target.Relocating)
            {
                Heading.Text = target.Migrate ? "Перенос Cat Cursor" : "Установка Cat Cursor";
                Info.Text = target.Migrate
                    ? "Перенесём Cat Cursor в папку программ и обновим ярлыки. Ваши настройки и облики сохранятся."
                    : "Установим Cat Cursor в папку программ. Существующая переносная копия останется на месте.";
                Info.ToolTip = target.Source;
                Proceed.Content = target.Migrate ? "Перенести" : "Установить";
                return;
            }
            Heading.Text = update ? "Обновление Cat Cursor" : "Восстановление Cat Cursor";
            Info.Text = update
                ? $"Найдена версия {target.Previous!.ToString(3)}. Обновим её до {Locations.Release}. Все настройки и облики сохранятся."
                : "Заменим файлы приложения и обновим ярлыки. Ваши настройки и облики сохранятся.";
            Proceed.Content = update ? "Обновить" : "Восстановить";
        }
        else
        {
            Heading.Text = "Установка Cat Cursor";
            Info.Text = "Установим питомца для вашей учётной записи. Открыть приложение можно будет из меню «Пуск».";
            Proceed.Content = "Установить";
        }
    }

    private void Locate(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Cat Cursor|Cat Cursor.exe;CatCursor.WinUI.exe", Title = "Найти Cat Cursor" };
        if (dialog.ShowDialog(this) != true)
            return;
        var found = new InstallTarget(Path.GetDirectoryName(dialog.FileName));
        if (!found.Existing)
        {
            MessageBox.Show(this, "В этой папке не найдена версия Cat Cursor для WinUI.", Title);
            return;
        }
        target = found;
        Refresh();
    }

    private async void Execute(object sender, RoutedEventArgs e)
    {
        if (busy)
            return;
        if (finished)
        {
            Close();
            return;
        }
        bool desktop = Desktop.IsChecked == true;
        bool login = Login.IsChecked == true;
        bool forget = Forget.IsChecked == true;
        busy = true;
        Back.IsEnabled = Proceed.IsEnabled = CloseButton.IsEnabled = false;
        Options.Visibility = Visibility.Collapsed;
        Status.Visibility = Progress.Visibility = Visibility.Visible;
        Progress.Value = 0;
        Message.Text = remove ? "Удаляем приложение…" : "Распаковываем и проверяем файлы…";
        try
        {
            var progress = new Progress<int>(value =>
            {
                if (!busy)
                    return;
                Progress.Value = value;
                if (!remove && value >= 75)
                    Message.Text = "Обновляем файлы и ярлыки…";
            });
            var deployment = new Deployment(target);
            await Task.Run(() => deployment.Run(remove, login, desktop, forget, progress));
            finished = true;
            Heading.Text = remove ? "Cat Cursor удалён" : "Всё готово!";
            Info.Text = remove ? (forget ? "Настройки удалены." : "Настройки и облики сохранены.") :
                "Cat Cursor установлен. Изменить параметры можно через значок питомца в трее.";
            Status.Visibility = Back.Visibility = Visibility.Collapsed;
            Proceed.Content = "Закрыть";
            if (deployment.Preserved.Length > 0)
            {
                Status.Visibility = Visibility.Visible;
                Progress.Visibility = Visibility.Collapsed;
                Message.Text = $"Сохранены дополнительные файлы в папке {target.Source}\\\n" +
                    string.Join(", ", deployment.Preserved);
                Message.ToolTip = Message.Text;
            }
            else if (!remove && Launch.IsChecked == true)
            {
                Process.Start(new ProcessStartInfo(target.Executable) { WorkingDirectory = target.Root });
                busy = false;
                Close();
            }
        }
        catch (Exception error)
        {
            Status.Visibility = Visibility.Visible;
            Progress.Visibility = Visibility.Collapsed;
            Message.Text = error is IOException && (error.HResult & 0xFFFF) is 32 or 33
                ? "Один из файлов занят. Закройте программы, использующие файлы Cat Cursor, и повторите попытку."
                : (finished ? "Не удалось открыть приложение. " : "") + error.Message;
            if (!finished)
                Proceed.Content = "Повторить";
        }
        finally
        {
            busy = false;
            Back.IsEnabled = Proceed.IsEnabled = CloseButton.IsEnabled = true;
        }
    }

    private void Cancel(object sender, RoutedEventArgs e) => Close();
    private void DragTitle(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            DragMove();
    }

    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        e.Cancel = busy;
    }
}
