using System.Diagnostics;
using System.Reflection;
using System.Text;

namespace VanBaz.Desktop;

public static class LinuxIntegration
{
    public static string? FindCommand(string name) => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Select(p => Path.Combine(p, name)).FirstOrDefault(File.Exists);
    public static void Open(string target)
    {
        if (OperatingSystem.IsWindows()) { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); return; }
        if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            if (!Path.IsPathFullyQualified(target) || !Directory.Exists(target) && !File.Exists(target)) throw new IOException("Каталог или файл не найден: " + target);
        }
        string? command = FindCommand("xdg-open") ?? FindCommand("gio");
        if (command == null) throw new IOException("Установите xdg-utils или gio для открытия файлов и ссылок через рабочий стол.");
        var plan = new ProcessStartInfo(command) { UseShellExecute = false };
        if (Path.GetFileName(command) == "gio") plan.ArgumentList.Add("open"); plan.ArgumentList.Add(target); Process.Start(plan);
    }
    public static async Task<string> Capture(ProcessStartInfo plan, TimeSpan? timeout = null)
    {
        plan.UseShellExecute = false; plan.RedirectStandardOutput = plan.RedirectStandardError = true;
        using var process = Process.Start(plan) ?? throw new IOException("Не удалось создать процесс.");
        using var cancel = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(60));
        async Task<string> Read(StreamReader reader)
        {
            var output = new StringBuilder(); var buffer = new char[4096]; int read;
            while ((read = await reader.ReadAsync(buffer, cancel.Token)) > 0) { if (output.Length + read > 2 * 1024 * 1024) throw new IOException("Вывод команды превышает 2 МБ."); output.Append(buffer, 0, read); }
            return output.ToString();
        }
        try
        {
            Task<string> stdout = Read(process.StandardOutput), stderr = Read(process.StandardError);
            await process.WaitForExitAsync(cancel.Token); string text = await stdout + "\n" + await stderr;
            if (process.ExitCode != 0) throw new IOException("Код завершения " + process.ExitCode + "\n" + text);
            return text.Trim();
        }
        catch { try { if (!process.HasExited) process.Kill(true); } catch { } throw; }
    }
    public static string DesktopQuote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("$", "\\$").Replace("`", "\\`").Replace("%", "%%") + "\"";
    public static void Shortcut(string destination, string name, string data, string? id = null, bool designer = false, bool minimized = false)
    {
        if (!destination.EndsWith(".desktop", StringComparison.Ordinal)) throw new IOException("Имя ярлыка должно заканчиваться на .desktop.");
        string executable = Environment.ProcessPath ?? throw new IOException("Не найден путь программы.");
        var arguments = new List<string> { executable };
        if (Path.GetFileNameWithoutExtension(executable) == "dotnet") arguments.Add(Assembly.GetEntryAssembly()!.Location);
        arguments.AddRange(new[] { "--data-dir", data }); if (id != null) arguments.AddRange(new[] { "--launch-id", id }); if (designer) arguments.Add("--designer"); if (minimized) arguments.Add("--minimized");
        string contents = "[Desktop Entry]\nType=Application\nName=" + name.Replace('\n', ' ').Replace('\r', ' ') + "\nExec=" + string.Join(" ", arguments.Select(DesktopQuote)) + "\nTerminal=false\nCategories=Office;Development;\nX-VanBaz-Owned=true\n";
        CacheService.EnsureOrdinaryPath(destination); Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!); File.WriteAllText(destination, contents, new UTF8Encoding(false));
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(destination, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }
    public static string AutostartPath => Path.Combine(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") ?? Path.Combine(RuntimePlatform.Home, ".config"), "autostart", "vanbaz.desktop");
    public static bool AutostartEnabled => File.Exists(AutostartPath) && File.ReadAllText(AutostartPath).Contains("X-VanBaz-Owned=true", StringComparison.Ordinal);
    public static void SetAutostart(bool enabled, string data)
    {
        if (enabled) Shortcut(AutostartPath, "ВанБаз", data);
        else if (AutostartEnabled) File.Delete(AutostartPath);
    }
}
