using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace VanBaz.Desktop;

public sealed class LinuxPackageManifest
{
    public int Schema { get; set; } = 1;
    public string Product { get; set; } = "VanBaz.Linux";
    public string Runtime { get; set; } = "linux-x64";
    public string Version { get; set; } = "";
    public Dictionary<string, string> Files { get; set; } = new(StringComparer.Ordinal);
}
public sealed class LinuxInstallPlan
{
    public string Application { get; set; } = "";
    public string Data { get; set; } = "";
    public string Stage { get; set; } = "";
    public int ParentId { get; set; }
    public long ParentStartedUtc { get; set; }
}
public static class LinuxPackage
{
    public const string ManifestName = "vanbaz-linux-package.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private const long MaximumExpanded = 512L * 1024 * 1024;
    private static string Hash(string path) { using var stream = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant(); }
    private static string Full(string folder, string name)
    {
        if (string.IsNullOrEmpty(name) || name.Any(char.IsControl) || name.Contains('\\') || name.Contains(':') || Path.IsPathRooted(name) || name.Split('/').Any(p => p is "" or "." or "..") || new[] { "Data", "Updates", "Snapshots", "Logs" }.Contains(name.Split('/')[0], StringComparer.OrdinalIgnoreCase)) throw new InvalidDataException("Недопустимый путь пакета: " + name);
        string path = Path.GetFullPath(Path.Combine(folder, name)); CacheService.EnsureOrdinaryPath(path); return path;
    }
    public static LinuxPackageManifest Validate(string folder)
    {
        folder = Path.GetFullPath(folder); string manifestPath = Full(folder, ManifestName);
        if (new FileInfo(manifestPath).Length > 1024 * 1024) throw new InvalidDataException("Манифест пакета слишком большой.");
        var m = JsonSerializer.Deserialize<LinuxPackageManifest>(File.ReadAllText(manifestPath)) ?? throw new InvalidDataException("Пустой манифест.");
        if (m.Schema != 1 || m.Product != "VanBaz.Linux" || m.Runtime != "linux-x64" || !System.Version.TryParse(m.Version, out _) || m.Files == null || m.Files.Count is < 4 or > 2000 || new[] { "VanBaz", "VanBaz.dll", "VanBaz.deps.json", "VanBaz.runtimeconfig.json" }.Any(n => !m.Files.ContainsKey(n)) || m.Files.ContainsKey(ManifestName)) throw new InvalidDataException("Это не пакет ВанБаз Linux x64.");
        if (RuntimePlatform.ElfArchitecture(Full(folder, "VanBaz")) != "x64") throw new InvalidDataException("Нужен исполняемый файл Linux x64.");
        long total = 0;
        foreach (var file in m.Files)
        {
            string path = Full(folder, file.Key); var info = new FileInfo(path);
            if (!info.Exists || info.Length > 256L * 1024 * 1024 || (total += info.Length) > MaximumExpanded || file.Value.Length != 64 || !file.Value.All(Uri.IsHexDigit) || !Hash(path).Equals(file.Value, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Файл пакета отсутствует или изменён: " + file.Key);
        }
        var assembly = AssemblyName.GetAssemblyName(Full(folder, "VanBaz.dll"));
        if (assembly.Name != "VanBaz" || assembly.Version?.ToString(3) != m.Version) throw new InvalidDataException("Версия сборки не совпадает с манифестом.");
        return m;
    }
    public static void Pack(string folder, string archive)
    {
        folder = Path.GetFullPath(folder); archive = Path.GetFullPath(archive);
        var m = new LinuxPackageManifest { Version = AssemblyName.GetAssemblyName(Path.Combine(folder, "VanBaz.dll")).Version!.ToString(3) };
        foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(folder, file).Replace(Path.DirectorySeparatorChar, '/');
            if (relative == ManifestName || relative.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)) continue;
            _ = Full(folder, relative); m.Files.Add(relative, Hash(file));
        }
        File.WriteAllText(Path.Combine(folder, ManifestName), JsonSerializer.Serialize(m, Json)); Validate(folder);
        Directory.CreateDirectory(Path.GetDirectoryName(archive)!);
        using (var output = new FileStream(archive, FileMode.CreateNew, FileAccess.Write))
        using (var gzip = new GZipStream(output, CompressionLevel.SmallestSize))
        using (var tar = new TarWriter(gzip, leaveOpen: false))
            foreach (string name in m.Files.Keys.Append(ManifestName).OrderBy(n => n, StringComparer.Ordinal))
            {
                using var data = File.OpenRead(Full(folder, name));
                var entry = new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = data, Mode = name == "VanBaz" ? (UnixFileMode)0x1ed : (UnixFileMode)0x1a4, Uid = 0, Gid = 0, UserName = "", GroupName = "" }; tar.WriteEntry(entry);
            }
        File.WriteAllText(archive + ".sha256", Hash(archive) + "  " + Path.GetFileName(archive) + "\n");
    }
    public static string Prepare(string archive, string dataFolder)
    {
        if (new FileInfo(archive).Length > 256L * 1024 * 1024) throw new InvalidDataException("Архив больше 256 МБ.");
        string stage = Path.Combine(Path.GetFullPath(dataFolder), "Updates", "linux-" + Guid.NewGuid().ToString("N")); CacheService.EnsureOrdinaryPath(stage); Directory.CreateDirectory(stage);
        using var input = File.OpenRead(archive); using var gzip = new GZipStream(input, CompressionMode.Decompress); using var bounded = new ExpandedLimitStream(gzip, MaximumExpanded + 16 * 1024 * 1024); using var tar = new TarReader(bounded);
        var names = new HashSet<string>(StringComparer.Ordinal); long total = 0; TarEntry? entry;
        while ((entry = tar.GetNextEntry()) != null)
        {
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || !names.Add(entry.Name) || names.Count > 2001 || entry.Length > 256L * 1024 * 1024 || (total += entry.Length) > MaximumExpanded) throw new InvalidDataException("Недопустимый состав или размер архива Linux.");
            string target = Full(stage, entry.Name); Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using (var destination = new FileStream(target, FileMode.CreateNew, FileAccess.Write)) entry.DataStream?.CopyTo(destination);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(target, entry.Name == "VanBaz" ? (UnixFileMode)0x1ed : (UnixFileMode)0x1a4);
        }
        var manifest = Validate(stage); if (!names.SetEquals(manifest.Files.Keys.Append(ManifestName))) throw new InvalidDataException("В архиве есть лишние или отсутствующие файлы."); return stage;
    }
    public static string ArchiveVersion(string application, string data)
    {
        var manifest = Validate(application); string saved = Path.Combine(data, "ProgramVersions-Linux", manifest.Version + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]); CacheService.EnsureOrdinaryPath(saved); Directory.CreateDirectory(saved);
        foreach (string name in manifest.Files.Keys.Append(ManifestName)) { string target = Full(saved, name); Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.Copy(Full(application, name), target); if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(target, name == "VanBaz" ? (UnixFileMode)0x1ed : (UnixFileMode)0x1a4); } return saved;
    }
    public static Process BeginInstall(string stage, string application, string data)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("Установка Linux-пакета выполняется в Linux.");
        Validate(stage); Validate(application); using var parent = Process.GetCurrentProcess();
        var plan = new LinuxInstallPlan { Application = Path.GetFullPath(application), Data = Path.GetFullPath(data), Stage = Path.GetFullPath(stage), ParentId = parent.Id, ParentStartedUtc = parent.StartTime.ToUniversalTime().Ticks };
        string file = Path.Combine(stage, "install-plan.json"); File.WriteAllText(file, JsonSerializer.Serialize(plan, Json)); File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        var start = new ProcessStartInfo(Path.Combine(stage, "VanBaz")) { UseShellExecute = false, WorkingDirectory = stage }; start.ArgumentList.Add("--apply-linux-update"); start.ArgumentList.Add(file); return Process.Start(start) ?? throw new IOException("Не запущен установщик Linux.");
    }
    public static async Task<int> Install(string planFile)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("Установщик предназначен для Linux.");
        var plan = JsonSerializer.Deserialize<LinuxInstallPlan>(File.ReadAllText(planFile)) ?? throw new InvalidDataException("Нет плана установки.");
        if (Path.GetFullPath(plan.Stage).TrimEnd('/') != Path.GetFullPath(AppContext.BaseDirectory).TrimEnd('/') || plan.Stage == plan.Application || plan.ParentId <= 0) throw new InvalidDataException("Каталог установщика не совпадает с планом.");
        var next = Validate(plan.Stage); var current = Validate(plan.Application);
        string log = Path.Combine(plan.Data, "Updates", "linux-install.log"); CacheService.EnsureOrdinaryPath(log); Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        bool Running()
        {
            try { using var p = Process.GetProcessById(plan.ParentId); return !p.HasExited && p.StartTime.ToUniversalTime().Ticks == plan.ParentStartedUtc; } catch (ArgumentException) { return false; }
        }
        for (int i = 0; i < 300 && Running(); i++) await Task.Delay(100);
        if (Running()) throw new IOException("Прежний ВанБаз не завершился. Файлы не заменены.");
        string backup = ArchiveVersion(plan.Application, plan.Data); var changed = new List<string>();
        void Copy(string from, string to, string name)
        {
            string target = Full(to, name); Directory.CreateDirectory(Path.GetDirectoryName(target)!); string temporary = target + ".vanbaz-" + Guid.NewGuid().ToString("N");
            try { File.Copy(Full(from, name), temporary); File.SetUnixFileMode(temporary, name == "VanBaz" ? (UnixFileMode)0x1ed : (UnixFileMode)0x1a4); File.Move(temporary, target, true); }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        try
        {
            foreach (string name in next.Files.Keys) { Copy(plan.Stage, plan.Application, name); changed.Add(name); }
            foreach (string name in current.Files.Keys.Except(next.Files.Keys, StringComparer.Ordinal)) { File.Delete(Full(plan.Application, name)); changed.Add(name); }
            Copy(plan.Stage, plan.Application, ManifestName); Validate(plan.Application); File.WriteAllText(log, "Установлен ВанБаз " + next.Version + "\nПредыдущая версия: " + backup);
        }
        catch (Exception ex)
        {
            var errors = new List<string>();
            foreach (string name in changed.Distinct(StringComparer.Ordinal).Reverse())
                try { if (current.Files.ContainsKey(name)) Copy(backup, plan.Application, name); else File.Delete(Full(plan.Application, name)); } catch (Exception rollback) { errors.Add(name + ": " + rollback.Message); }
            try { Copy(backup, plan.Application, ManifestName); } catch (Exception rollback) { errors.Add(rollback.Message); }
            File.WriteAllText(log, ex + "\nКопия прежней версии: " + backup + "\nОшибки возврата: " + string.Join("\n", errors)); if (errors.Count > 0) return 1;
        }
        var restart = new ProcessStartInfo(Path.Combine(plan.Application, "VanBaz")) { UseShellExecute = false, WorkingDirectory = plan.Application }; restart.ArgumentList.Add("--data-dir"); restart.ArgumentList.Add(plan.Data);
        using var restarted = Process.Start(restart) ?? throw new IOException("Не удалось перезапустить ВанБаз. Файлы установлены; откройте приложение вручную."); File.AppendAllText(log, "\nПерезапущен процесс: " + restarted.Id); return 0;
    }
    private sealed class ExpandedLimitStream(Stream source, long maximum) : Stream
    {
        private long consumed;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => consumed; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer) { int read = source.Read(buffer); if ((consumed += read) > maximum) throw new InvalidDataException("Распакованный пакет превышает допустимый размер."); return read; }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
