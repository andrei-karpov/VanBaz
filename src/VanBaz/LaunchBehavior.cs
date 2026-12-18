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

public sealed class LaunchBatch
{
    private readonly List<LaunchRecord> started = new();
    private readonly List<string> errors = new();
    public IReadOnlyList<LaunchRecord> Started => started;
    public string Errors => string.Join(Environment.NewLine, errors);

    // A favorite and the corresponding catalog row represent the same registration.
    public static BaseEntry[] Selection(IEnumerable<BaseEntry?> entries) =>
        entries.OfType<BaseEntry>().DistinctBy(b => b.Id, StringComparer.OrdinalIgnoreCase).ToArray();

    public static async Task<LaunchBatch> RunAsync(BaseEntry[] entries, bool designer, Func<BaseEntry, Task<Process?>> start)
    {
        var result = new LaunchBatch();
        foreach (var entry in entries)
        {
            try
            {
                using var process = await start(entry);
                if (process == null) continue;
                DateTime? startedAt = null;
                try { startedAt = process.StartTime; }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                result.started.Add(new LaunchRecord
                {
                    BaseId = entry.Id, Name = entry.Name, Mode = designer ? "Конфигуратор" : "Предприятие",
                    Time = DateTime.Now, ProcessId = process.Id, ProcessStarted = startedAt
                });
            }
            catch (Exception ex) when (entries.Length > 1)
            {
                result.errors.Add(entry.Name + " — " + ex.Message);
            }
        }
        return result;
    }

    public void Record(Catalog catalog)
    {
        foreach (var record in started)
        {
            var entry = catalog.Bases.FirstOrDefault(b => b.Id == record.BaseId);
            if (entry != null) entry.LastLaunch = record.Time;
            catalog.History.Insert(0, record);
        }
        catalog.History = catalog.History.Take(200).ToList();
    }
}
