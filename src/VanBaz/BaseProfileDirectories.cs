using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace VanBaz;

public static class BaseProfileDirectories
{
    public static bool Supports(BaseEntry entry) => entry.Kind != "Web" && entry.Version != "7.7" && Guid.TryParse(entry.Id, out _);

    public static CacheFolder Resolve(BaseEntry entry, bool local, string? applicationData = null)
    {
        if (!Supports(entry)) throw new InvalidOperationException("Каталоги кэша доступны для баз 1С 8 с корректным ID регистрации.");
        string version = entry.Version;
        string edition = version == "8.1" || version.StartsWith("8.1.") ? "1cv81" : version == "8.2" || version.StartsWith("8.2.") ? "1cv82" : "1cv8";
        string profile = applicationData ?? (OperatingSystem.IsWindows() ? Environment.GetFolderPath(local ? Environment.SpecialFolder.LocalApplicationData : Environment.SpecialFolder.ApplicationData) : RuntimePlatform.OneCProfile);
        if (string.IsNullOrWhiteSpace(profile)) throw new IOException("Не удалось определить каталог профиля Windows.");
        string root = ResolveRoot(Path.Combine(profile, "1C", edition));
        string id = Guid.Parse(entry.Id).ToString();
        return new(root, Path.Combine(root, id), id, entry.Name);
    }

    // 1C can redirect each edition's Local or Roaming folder independently.
    public static string ResolveRoot(string folder)
    {
        string root = Path.GetFullPath(folder);
        string configuration = Path.Combine(root, "location.cfg");
        string line;
        try
        {
            using var reader = new StreamReader(configuration, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            line = reader.ReadLine() ?? "";
        }
        catch (FileNotFoundException) { return root; }
        catch (DirectoryNotFoundException) { return root; }
        var match = Regex.Match(line, "(?:^|;)\\s*location\\s*=\\s*(?:\"(?<path>[^\"]*)\"|(?<path>[^;]*))\\s*(?:;|$)", RegexOptions.IgnoreCase);
        if (!match.Success || string.IsNullOrWhiteSpace(match.Groups["path"].Value))
            throw new IOException("Не задан путь location в " + configuration);
        string target = match.Groups["path"].Value.Trim().Replace('/', Path.DirectorySeparatorChar);
        if (!Path.IsPathFullyQualified(target)) throw new IOException("В location.cfg требуется абсолютный путь: " + configuration);
        return Path.GetFullPath(target);
    }
}
