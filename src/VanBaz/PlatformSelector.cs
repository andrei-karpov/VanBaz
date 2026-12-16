using System.IO;

namespace VanBaz;

public static class PlatformSelector
{
    public const string Hint = "Пустое поле включает автоподбор. Для 8.3 действуют настройки стартера. Если подходящей 8.3 нет, ВанБаз ищет более новую 8.x. Полный номер закрепляет релиз.";

    public static string Normalize(string value)
    {
        string text = value.Trim();
        if (text == "*") return "";
        if (text.EndsWith('*')) text = text[..^1];
        return text.Length > 1 && text.EndsWith('.') ? text[..^1] : text;
    }
    public static bool Valid(string value)
    {
        string normalized = Normalize(value);
        return normalized is "" or "8" || Version.TryParse(normalized, out var version) &&
            version.Major == 8 && version.ToString() == normalized;
    }

    internal static bool Matches(string version, string prefix) =>
        prefix.Length == 0 || version == prefix || version.StartsWith(prefix + ".", StringComparison.Ordinal);

    private static string Field(BaseEntry entry, string name) =>
        entry.V8iFields.FirstOrDefault(p => p.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value?.Trim() ?? "";

    internal static bool HasClient(PlatformInfo platform, bool thin, bool requireInstalled) =>
        requireInstalled ? File.Exists(Path.Combine(platform.Directory, RuntimePlatform.ClientName(thin)))
            : thin ? platform.ThinClient : platform.ThickClient;

    // Compare versions numerically. Previews only use the last scan, including for network paths.
    public static PlatformInfo? Select(BaseEntry entry, IEnumerable<PlatformInfo> platforms, bool thin,
        bool requireInstalled, bool allowNewerFamily = true, StarterConfiguration? starter = null, string? appArch = null,
        bool autoClient = false)
    {
        string requested = Normalize(entry.Version);
        if (!Valid(requested)) throw new ArgumentException("Укажите версию 8.x или оставьте поле пустым для автоматического выбора.");
        Version.TryParse(requested, out var version);
        bool pinned = version is { Revision: >= 0 };
        bool canUpgrade = allowNewerFamily && version is { Minor: >= 3, Build: -1 };
        var rule = pinned ? null : starter?.Find(requested);
        string arch = entry.Architecture;
        if (arch == "Авто")
        {
            arch = appArch ?? Field(entry, "AppArch");
            if (arch is "" or "auto" or "Auto") arch = rule?.Architecture ?? "";
        }
        else if (arch is not ("x86" or "x64" or "arm64"))
            throw new ArgumentException("Выберите разрядность платформы или укажите «Авто».");
        string preferred = arch.ToLowerInvariant() switch
        {
            "x86_64" or "x86_64_prt" or "x64" => "x64",
            "x86" or "x86_prt" => "x86",
            "arm64" => "arm64",
            _ => ""
        };
        bool strictArch = preferred.Length > 0 && !arch.EndsWith("_prt", StringComparison.OrdinalIgnoreCase);
        var ordered = platforms.Where(p => !strictArch || p.Architecture == preferred)
            .Select(p => (Platform: p, Number: Version.TryParse(p.Version, out var number) ? number : null))
            .Where(item => item.Number?.Major == 8)
            .OrderByDescending(item => item.Number)
            .ThenByDescending(item => item.Platform.Architecture == preferred)
            .Select(item => item.Platform).ToArray();

        bool Available(PlatformInfo p) => HasClient(p, thin, requireInstalled) ||
            autoClient && HasClient(p, !thin, requireInstalled);
        PlatformInfo? Find(string prefix) => ordered.FirstOrDefault(p => Matches(p.Version, prefix) && Available(p));

        if (!pinned)
        {
            string last = Field(entry, "DefaultVersion");
            if (Version.TryParse(last, out var previous) && previous.Revision >= 0 &&
                Matches(last, requested) && Find(last) is { } known) return known;
            if (rule != null && (Matches(rule.Target, requested) ||
                canUpgrade && Version.Parse(rule.Target).Minor > version!.Minor) && Find(rule.Target) is { } mapped) return mapped;
        }
        var match = Find(requested);
        if (match != null || !canUpgrade) return match;
        return ordered.FirstOrDefault(p => Version.Parse(p.Version).Minor > version!.Minor && Available(p));
    }
}
