using System.Diagnostics;
using System.Runtime.InteropServices;

namespace VanBaz;

public static class LaunchBehavior
{
    public static readonly string[] ConnectionModes = { "Авто", "/IBName", "/IBConnectionString", "/F /S /WS" };
    public static LaunchRecord? Running(IEnumerable<LaunchRecord> history, string id, string mode, Func<int, DateTime?>? started = null)
    {
        started ??= Started;
        return history.Where(h => h.BaseId == id && h.Mode == mode && h.ProcessId > 0 && h.ProcessStarted.HasValue).FirstOrDefault(h => started(h.ProcessId)?.ToUniversalTime() == h.ProcessStarted!.Value.ToUniversalTime());
    }
    private static DateTime? Started(int id)
    { try { using var process = Process.GetProcessById(id); return !process.HasExited && (OperatingSystem.IsLinux() ? RuntimePlatform.IsCurrentUserProcess(id) : process.SessionId == Process.GetCurrentProcess().SessionId) ? process.StartTime : null; } catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; } }
    public static bool Activate(LaunchRecord record)
    {
        if (!OperatingSystem.IsWindows()) return false;
        if (Started(record.ProcessId)?.ToUniversalTime() != record.ProcessStarted?.ToUniversalTime()) return false;
        using var process = Process.GetProcessById(record.ProcessId); var handle = process.MainWindowHandle; if (handle == IntPtr.Zero) return false; ShowWindowAsync(handle, 9); return SetForegroundWindow(handle);
    }
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr handle, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr handle);
}
