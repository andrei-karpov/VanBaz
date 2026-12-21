using System.Diagnostics;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform;

namespace VanBaz.Desktop;

public sealed partial class MainWindow
{
    private bool temporarilyLocked;

    private Task ProjectLinks() => Popup(buttons["SystemMenu"],
        Item("ВанБаз на GitHub", () => Open("https://github.com/andrei-karpov/VanBaz")),
        Item("Сообщить об ошибке", () => Open("https://github.com/andrei-karpov/VanBaz/issues/new")),
        Item("StartManager на Инфостарт", () => Open("https://infostart.ru/1c/tools/274485/")),
        Item("Документация ВанБаз", Documentation));

    private Task NextMonitor()
    {
        var screens = Screens.All.ToList();
        if (screens.Count < 2) { status.Text = "Доступен только один монитор."; return Task.CompletedTask; }
        return MoveToMonitor(screens[(screens.FindIndex(s => s.Equals(Screens.ScreenFromVisual(this))) + 1) % screens.Count]);
    }

    private async Task MoveToMonitor(Screen screen)
    {
        if (!Screens.All.Contains(screen)) { status.Text = "Выбранный монитор недоступен."; return; }
        var state = WindowState;
        if (state != WindowState.Normal)
        {
            WindowState = WindowState.Normal;
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { }, Avalonia.Threading.DispatcherPriority.Background);
        }
        var area = screen.WorkingArea;
        Position = new PixelPoint(area.X + Math.Max(0, (area.Width - (int)(Bounds.Width * screen.Scaling)) / 2),
                                  area.Y + Math.Max(0, (area.Height - (int)(Bounds.Height * screen.Scaling)) / 2));
        if (state != WindowState.Normal) WindowState = state;
    }

    private async Task RestartApp()
    {
        var executable = Environment.ProcessPath ?? throw new IOException("Не удалось определить путь к программе.");
        if (!File.Exists(executable)) throw new IOException("Не найден файл для перезапуска ВанБаз.");
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
        if (Path.GetFileName(executable) == "dotnet") start.ArgumentList.Add(typeof(MainWindow).Assembly.Location);
        foreach (var arg in new[] { "--data-dir", State.Store.Folder, "--mode", State.Mode }) start.ArgumentList.Add(arg);
        if (Program.Startup.LockMode) start.ArgumentList.Add("--lock-mode");
        if (Program.ListFile != null) { start.ArgumentList.Add("--list-file"); start.ArgumentList.Add(Program.ListFile); }
        State.Change(_ => { });
        Program.Restart = start;
        await Exit();
    }

    private async Task LockWindow()
    {
        var setup = new Dialog("Временная блокировка ВанБаз", 430, 260, "Заблокировать");
        setup.Note("Задайте пароль на время этой блокировки. ВанБаз не сохраняет его на диске. Для защиты всего рабочего стола заблокируйте сеанс Linux.");
        var password = setup.Password("lock", "Пароль");
        setup.Opened += (_, _) => password.Focus();
        setup.Validate = () => Need(!string.IsNullOrEmpty(password.Text), "Введите пароль.");
        if (!await setup.ShowDialog<bool>(this)) { password.Text = ""; return; }
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] Derive(string text) => Rfc2898DeriveBytes.Pbkdf2(text, salt, 100000, HashAlgorithmName.SHA256, 32);
        byte[] hash = Derive(password.Text!);
        password.Text = "";
        var key = new TextBox { Name = "UnlockKey", PasswordChar = '●', MinHeight = 28 };
        var hint = new TextBlock { Text = "Введите пароль временной блокировки." };
        var ok = new Button { Name = "Unlock", Content = "Разблокировать", IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right };
        var unlock = new Window
        {
            Title = "ВанБаз заблокирован", Width = 430, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel { Margin = new Thickness(16), Spacing = 12, Children = { hint, key, ok } }
        };
        unlock.Opened += (_, _) => key.Focus();
        unlock.Closing += (_, e) => e.Cancel = temporarilyLocked;
        ok.Click += (_, _) =>
        {
            byte[] candidate = Derive(key.Text ?? "");
            key.Text = "";
            bool matches = CryptographicOperations.FixedTimeEquals(candidate, hash);
            CryptographicOperations.ZeroMemory(candidate);
            if (matches) { temporarilyLocked = false; unlock.Close(); }
            else { hint.Text = "Неверный пароль."; key.Focus(); }
        };
        temporarilyLocked = true;
        try { await unlock.ShowDialog(this); }
        finally
        {
            temporarilyLocked = false;
            CryptographicOperations.ZeroMemory(hash);
            CryptographicOperations.ZeroMemory(salt);
        }
    }
}
