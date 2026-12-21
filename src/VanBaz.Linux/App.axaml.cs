using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace VanBaz.Desktop;

public sealed partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                // Avalonia 12.1.2 rethrows cancellation from its async-void tray
                // watcher after Dispose. Handle only that expected shutdown path.
                if (desktop.MainWindow is MainWindow { IsShuttingDown: true } && e.Exception is OperationCanceledException && e.Exception.StackTrace?.Contains("Avalonia.FreeDesktop.DBusTrayIconImpl.WatchAsync()", StringComparison.Ordinal) == true) e.Handled = true;
            };
            DesktopState? state = null;
            try { state = new DesktopState(Program.DataFolder); desktop.MainWindow = new MainWindow(state); state = null; }
            catch (Exception ex)
            {
                state?.Dispose();
                desktop.MainWindow = new Window { Title = "ВанБаз — ошибка открытия", Width = 700, Height = 340,
                    Content = new TextBox { Text = ex.Message + "\n\nПапка данных: " + Program.DataFolder + "\nПроверьте копию catalog.json.bak или задайте другую папку --data-dir.", IsReadOnly = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(18) } };
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
public static class Program
{
    public static string[] Arguments { get; private set; } = Array.Empty<string>();
    public static string DataFolder { get; private set; } = "";
    public static string? ListFile { get; private set; }
    public static StartupOptions Startup { get; private set; } = new();
    internal static System.Diagnostics.ProcessStartInfo? Restart { get; set; }
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--pack-linux") { LinuxPackage.Pack(args[1], args[2]); return 0; }
        if (args.Length == 2 && args[0] == "--apply-linux-update") { try { return LinuxPackage.Install(args[1]).GetAwaiter().GetResult(); } catch (Exception ex) { Console.Error.WriteLine(ex); return 1; } }
        Arguments = args;
        string portable = Path.Combine(AppContext.BaseDirectory, "Data");
        string data = Directory.Exists(portable) ? portable : Path.Combine(Environment.GetEnvironmentVariable("XDG_DATA_HOME") ?? Path.Combine(RuntimePlatform.Home, ".local", "share"), "VanBaz");
        var startupArgs = new List<string>(); ListFile = null;
        for (int i = 0; i < args.Length; i++)
            if (args[i] == "--list-file") { if (++i == args.Length) throw new ArgumentException("Укажите --list-file ФАЙЛ.v8i."); ListFile = Path.GetFullPath(args[i]); }
            else if (args[i] == "--launch-id") { if (++i == args.Length) throw new ArgumentException("Укажите --launch-id ID."); }
            else if (args[i] != "--designer") startupArgs.Add(args[i]);
        Startup = StartupOptions.Parse(startupArgs.ToArray(), AppContext.BaseDirectory, Path.GetDirectoryName(data)!);
        DataFolder = Path.GetFullPath(Startup.DataFolder ?? data);
        if (InstanceChannel.SendExisting(DataFolder, args)) return 0;
        int result = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        // The old instance has now released both the catalogue and its activation channel.
        if (result == 0 && Restart != null)
        {
            using var next = System.Diagnostics.Process.Start(Restart);
        }
        return result;
    }
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
