using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace VanBaz;

public static class RuntimePlatform
{
    public static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    public static StringComparison PathComparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    public static bool IsCurrentUserProcess(int id)
    {
        if (!OperatingSystem.IsLinux()) return false;
        try
        {
            string? Uid(string pid) => File.ReadLines("/proc/" + pid + "/status").FirstOrDefault(line => line.StartsWith("Uid:", StringComparison.Ordinal))?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(2);
            string? current = Uid("self"); return current != null && current == Uid(id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
    public static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static string OneCProfile => OperatingSystem.IsWindows()
        ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) : Path.Combine(Home, ".1cv8");
    public static string ClientName(bool thin) => (thin ? "1cv8c" : "1cv8") + (OperatingSystem.IsWindows() ? ".exe" : "");
    public static string VersionFromPath(string path) => Path.GetFullPath(path).Split(Path.DirectorySeparatorChar).Reverse()
        .FirstOrDefault(p => Regex.IsMatch(p, @"^\d+\.\d+\.\d+\.\d+$")) ?? "";
    public static PlatformScan ScanUnix(IEnumerable<string>? custom, bool standard, System.Threading.CancellationToken token)
    {
        var result = new List<PlatformInfo>(); var errors = new List<string>();
        var roots = (standard ? new[] { "/opt/1cv8", "/opt/1cv8t", "/opt/1C", "/usr/lib/1cv8" } : Array.Empty<string>()).Concat(custom ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal);
        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            var pending = new Queue<(string Path, int Depth)>(); pending.Enqueue((Path.GetFullPath(root), 0));
            int count = 0;
            while (pending.TryDequeue(out var directory) && count++ < 5000)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    string? executable = new[] { "1cv8", "1cv8c" }.Select(n => Path.Combine(directory.Path, n)).FirstOrDefault(File.Exists);
                    if (executable != null)
                    {
                        string version = VersionFromPath(executable);
                        if (Version.TryParse(version, out _)) result.Add(new(version, directory.Path, ElfArchitecture(executable)) { ThickClient = File.Exists(Path.Combine(directory.Path, "1cv8")), ThinClient = File.Exists(Path.Combine(directory.Path, "1cv8c")) });
                        else errors.Add(directory.Path + ": версия не найдена в имени каталога; EXE можно указать в свойствах базы.");
                    }
                    if (directory.Depth < 4) foreach (string child in Directory.EnumerateDirectories(directory.Path))
                        if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0) pending.Enqueue((child, directory.Depth + 1));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errors.Add(directory.Path + ": " + ex.Message); }
            }
        }
        return new(result.DistinctBy(p => p.Directory, StringComparer.Ordinal).OrderByDescending(p => Version.Parse(p.Version)).ToList(), errors);
    }
    public static string ElfArchitecture(string path)
    {
        using var stream = File.OpenRead(path); var bytes = new byte[20];
        if (stream.Read(bytes) >= 20 && bytes[0] == 0x7f && bytes[1] == 'E' && bytes[2] == 'L' && bytes[3] == 'F')
            return (bytes[4], bytes[5], bytes[18], bytes[19]) switch { (1, 1, 3, 0) => "x86", (2, 1, 62, 0) => "x64", (2, 1, 183, 0) => "arm64", _ => throw new InvalidDataException("Неизвестная архитектура ELF-клиента.") };
        throw new InvalidDataException("Выберите нативный исполняемый файл 1С ELF: " + path);
    }
    // Keep the 1C parameter editor compatible with quoted Windows catalogue values.
    // ArgumentList passes the resulting tokens directly; no shell is involved.
    public static string[] SplitArguments(string text)
    {
        var result = new List<string>(); int position = 0;
        while (position < text.Length)
        {
            while (position < text.Length && char.IsWhiteSpace(text[position])) position++;
            if (position == text.Length) break;
            var value = new StringBuilder(); bool quoted = false;
            while (position < text.Length && (quoted || !char.IsWhiteSpace(text[position])))
            {
                int slashes = 0; while (position < text.Length && text[position] == '\\') { slashes++; position++; }
                if (position < text.Length && text[position] == '"')
                {
                    value.Append('\\', slashes / 2);
                    if (slashes % 2 != 0) value.Append('"');
                    else if (quoted && position + 1 < text.Length && text[position + 1] == '"') { value.Append('"'); position++; }
                    else quoted = !quoted;
                    position++;
                }
                else { value.Append('\\', slashes); if (position < text.Length && (quoted || !char.IsWhiteSpace(text[position]))) value.Append(text[position++]); }
            }
            if (quoted) throw new ArgumentException("Закройте двойные кавычки в параметрах запуска.");
            result.Add(value.ToString());
        }
        return result.ToArray();
    }
}
