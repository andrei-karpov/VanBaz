using System.IO;
using System.Text;
using System.Threading;

namespace VanBaz;

public record ConfigurationTemplate(string Name, string Version, string Platform, string Purpose, string Source, string Vendor, string Status)
{
    public bool Available => Status.StartsWith("Доступен", StringComparison.Ordinal);
    public override string ToString() => Name + " · " + Version;
}
public static class ConfigurationTemplates
{
    public static string DefaultRoot => Path.Combine(RuntimePlatform.OneCProfile, "1C", "1cv8", "tmplts");
    public static List<ConfigurationTemplate> Scan(IEnumerable<string> roots, string platform, CancellationToken token)
    {
        var result = new Dictionary<string, ConfigurationTemplate>(StringComparer.OrdinalIgnoreCase); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var pending = new Stack<string>(roots.Where(p => !string.IsNullOrWhiteSpace(p)).Select(Path.GetFullPath));
        while (pending.Count > 0 && seen.Count < 10000)
        {
            token.ThrowIfCancellationRequested(); string folder = pending.Pop(); if (!seen.Add(folder)) continue;
            try
            {
                CacheService.EnsureOrdinaryPath(folder);
                foreach (string mft in Directory.EnumerateFiles(folder, "*.mft"))
                    foreach (var entry in ReadManifest(mft, platform)) result[entry.Source] = entry;
                foreach (string file in Directory.EnumerateFiles(folder, "*.cf")) result.TryAdd(file, new(Path.GetFileNameWithoutExtension(file), "", "", "Конфигурация", file, "Без манифеста", "Доступен"));
                foreach (string child in Directory.EnumerateDirectories(folder)) if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0) pending.Push(child);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { result[folder] = new(Path.GetFileName(folder), "", "", "Ошибка чтения", folder, "Недоступные", ex.Message); }
        }
        if (pending.Count > 0) result["limit"] = new("Уточните каталоги: достигнут предел10000папок", "", "", "", "", "Недоступные", "Поиск ограничен");
        return result.Values.OrderBy(t => t.Vendor).ThenBy(t => t.Name).ThenByDescending(t => System.Version.TryParse(t.Version, out var v) ? v : new()).ToList();
    }
    public static List<ConfigurationTemplate> ReadManifest(string manifest, string platform)
    {
        if (new FileInfo(manifest).Length > 1024 * 1024) throw new InvalidDataException("Манифест шаблона слишком велик.");
        byte[] bytes = File.ReadAllBytes(manifest); string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'); } catch (DecoderFallbackException) { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); text = Encoding.GetEncoding(1251).GetString(bytes); }
        var sections = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase) { [""] = new(StringComparer.OrdinalIgnoreCase) }; var current = sections[""];
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim(); if (line.Length == 0 || line.StartsWith(';')) continue;
            if (line.StartsWith('[') && line.EndsWith(']')) { current = new(StringComparer.OrdinalIgnoreCase); sections[line[1..^1]] = current; }
            else { int equal = line.IndexOf('='); if (equal > 0) current[line[..equal].Trim()] = line[(equal + 1)..].Trim(); }
        }
        var meta = sections[""]; var result = new List<ConfigurationTemplate>(); string root = Path.GetDirectoryName(Path.GetFullPath(manifest))!;
        foreach (var fields in sections.Where(s => s.Key.Length > 0).Select(s => s.Value).Where(s => s.ContainsKey("Source")))
        {
            string source = Path.GetFullPath(Path.Combine(root, fields["Source"])); string relative = Path.GetRelativePath(root, source); if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar)) throw new InvalidDataException("Шаблон ссылается за пределы каталога манифеста.");
            string status = Path.GetExtension(source).Equals(".cf", StringComparison.OrdinalIgnoreCase) ? File.Exists(source) ? "Доступен" : "Файл отсутствует" : "Создание из этого формата не поддерживается (допускается CF)";
            string required = meta.GetValueOrDefault("AppVersion", "");
            if (status == "Доступен" && System.Version.TryParse(required, out var min) && System.Version.TryParse(platform, out var selected))
            {
                if (selected.Build < 0 && min.Build >= 0 && selected.Major == min.Major && selected.Minor == min.Minor) status = "Доступен; требуется сборка не ниже " + required;
                else if (selected < min) status = "Требуется платформа не ниже " + required;
            }
            result.Add(new(meta.GetValueOrDefault("Name", Path.GetFileName(root)), meta.GetValueOrDefault("Version", ""), required, fields.GetValueOrDefault("Catalog", fields.GetValueOrDefault("Destination", "")), source, meta.GetValueOrDefault("Vendor", "Без поставщика"), status));
        }
        return result;
    }
}
