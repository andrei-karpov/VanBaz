using System.IO;

namespace VanBaz;

public sealed class StarterConfiguration
{
    internal sealed record Rule(string Source, string Target, string Architecture, bool Unqualified);
    private sealed record SettingsFile(string File, List<string> Values, List<string> Locations, string? Error);
    private readonly Rule[] rules;
    public IReadOnlyList<string> InstalledLocations { get; }
    private StarterConfiguration(IEnumerable<SettingsFile> files)
    {
        var settings = files.ToList();
        rules = Rules(settings.SelectMany(f => f.Values)).ToArray();
        InstalledLocations = settings.SelectMany(f => f.Locations).Distinct(RuntimePlatform.PathComparer).Take(32).ToArray();
    }
    public static StarterConfiguration Read(IEnumerable<string>? paths = null) => new(Files(paths));
    internal Rule? Find(string version) => rules.FirstOrDefault(r =>
        version is "" or "8" ? r.Unqualified || r.Source is "" or "8" : r.Source == version);

    // User settings precede computer settings. Only local configuration files can
    // refer to common settings, so a shared file cannot trigger further reads.
    private static IEnumerable<SettingsFile> Files(IEnumerable<string>? paths)
    {
        var seen = new HashSet<string>(RuntimePlatform.PathComparer);
        var shared = new List<string>();
        var local = (paths ?? OfficialListSession.ConfigurationPaths.Reverse()).ToArray();
        foreach (var path in local.Concat(shared))
        {
            if (!seen.Add(path)) continue;
            var values = new List<string>();
            var locations = new List<string>();
            bool isLocal = local.Contains(path, RuntimePlatform.PathComparer);
            string? error = null;
            try
            {
                CacheService.EnsureOrdinaryPath(path);
                if (new FileInfo(path).Length > 1024 * 1024) throw new InvalidDataException("Файл больше 1 МБ.");
                foreach (string raw in V8iImporter.ReadText(path).Split('\n'))
                {
                    string line = raw.Trim();
                    int eq = line.IndexOf('=');
                    if (eq <= 0 || line[0] is ';' or '#') continue;
                    string key = line[..eq].Trim(), value = line[(eq + 1)..].Trim();
                    if (key.Equals("DefaultVersion", StringComparison.OrdinalIgnoreCase)) values.Add(value);
                    // A shared file can express a version preference, not add an executable directory.
                    if (isLocal && key.Equals("InstalledLocation", StringComparison.OrdinalIgnoreCase))
                    {
                        string root = Environment.ExpandEnvironmentVariables(value.Trim('"'));
                        if (!Path.IsPathFullyQualified(root) || root.StartsWith(@"\\") || root.StartsWith("//")) continue;
                        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
                        if (Path.GetDirectoryName(root) != null) locations.Add(root);
                    }
                    if (isLocal && key.Equals("CommonCfgLocation", StringComparison.OrdinalIgnoreCase) && shared.Count < 16)
                    {
                        string file = Environment.ExpandEnvironmentVariables(value.Trim('"'));
                        if (file.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase))
                            shared.Add(Path.GetFullPath(file, Path.GetDirectoryName(Path.GetFullPath(path))!));
                    }
                }
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { error = "Файл отсутствует."; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException)
            { error = "Не удалось прочитать файл. " + ex.Message; }
            yield return new(path, values, locations, error);
        }
    }

    private static IEnumerable<Rule> Rules(IEnumerable<string> values)
    {
        foreach (var value in values)
        {
            var parts = value.Split(';', 2, StringSplitOptions.TrimEntries);
            var pair = parts[0].Split(new[] { '-', '=' }, 2, StringSplitOptions.TrimEntries);
            string target = pair[^1].TrimEnd('.', '*');
            if (!Version.TryParse(target, out var number) || number.Major != 8) continue;
            string source = pair.Length == 2 ? pair[0].TrimEnd('.', '*') : number.ToString(2);
            if (!PlatformSelector.Valid(source)) continue;
            yield return new(source, target, parts.Length == 2 ? parts[1] : "", pair.Length == 1);
        }
    }

    public static string Explain(IEnumerable<string>? paths = null)
    {
        var lines = new List<string>
        {
            "Закреплённый EXE имеет приоритет. Полный номер, например 8.3.27.1719, закрепляет один релиз. Для 8.3.27 подходят только сборки этой ветки.",
            "При автоматическом подборе ВанБаз учитывает DefaultVersion из записи базы в .v8i, затем из файлов ниже. Если для 8.3 нет подходящей установки, ВанБаз ищет более новую платформу 8.x с нужным клиентом и разрядностью.",
            "ВанБаз читает настройки стартера без изменения файлов.", ""
        };
        foreach (var file in Files(paths))
        {
            lines.Add(file.File);
            lines.AddRange(file.Locations.Select(v => "InstalledLocation=" + v));
            lines.AddRange(file.Values.Select(v => "DefaultVersion=" + v));
            if (file.Error != null) lines.Add(file.Error);
            else if (file.Values.Count == 0) lines.Add("DefaultVersion не задан.");
            lines.Add("");
        }
        return string.Join("\n", lines);
    }
}
