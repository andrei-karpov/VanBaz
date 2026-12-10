using System.Security.Cryptography;
using System.Text.Json;

namespace VanBaz.Desktop;

public sealed class LinuxUpdateInfo
{
    public string Product { get; set; } = "VanBaz.Linux";
    public string Runtime { get; set; } = "linux-x64";
    public string Version { get; set; } = "";
    public string Url { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
}
public static class LinuxUpdateFeed
{
    public static async Task<LinuxUpdateInfo> Fetch(string url, Preferences preferences, CancellationToken token)
    {
        var uri = ConfigurationService.Https(url); using var client = ConfigurationService.Client(preferences); using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var response = await ConfigurationService.Get(client, uri, timeout.Token); response.EnsureSuccessStatusCode(); using var content = await response.Content.ReadAsStreamAsync(timeout.Token);
        var data = await ConfigurationService.Bounded(content, 128 * 1024, timeout.Token); var update = JsonSerializer.Deserialize<LinuxUpdateInfo>(data) ?? throw new InvalidDataException("Пустой канал обновлений."); Validate(update, uri); return update;
    }
    public static void Validate(LinuxUpdateInfo update, Uri origin)
    {
        var target = ConfigurationService.Https(update.Url);
        if (update.Product != "VanBaz.Linux" || update.Runtime != "linux-x64" || !Version.TryParse(update.Version, out _) || update.Size is <= 0 or > 268435456 || update.Sha256.Length != 64 || !update.Sha256.All(Uri.IsHexDigit) || target.GetLeftPart(UriPartial.Authority) != origin.GetLeftPart(UriPartial.Authority)) throw new InvalidDataException("Канал должен описывать пакет ВанБаз Linux x64 с размером и SHA-256; архив должен находиться на том же HTTPS-источнике.");
    }
    public static async Task<string> Download(LinuxUpdateInfo update, string dataFolder, Preferences preferences, CancellationToken token)
    {
        Validate(update, ConfigurationService.Https(update.Url));
        string folder = Path.Combine(dataFolder, "Updates"); CacheService.EnsureOrdinaryPath(folder); Directory.CreateDirectory(folder);
        string cached = Path.Combine(folder, "linux-" + update.Version + "-" + update.Sha256[..12].ToLowerInvariant() + ".tar.gz"); CacheService.EnsureOrdinaryPath(cached);
        bool ValidCached() { if (!File.Exists(cached) || new FileInfo(cached).Length != update.Size) return false; using var check = File.OpenRead(cached); return Convert.ToHexString(SHA256.HashData(check)).Equals(update.Sha256, StringComparison.OrdinalIgnoreCase); }
        if (ValidCached()) return cached;
        if (File.Exists(cached)) throw new InvalidDataException("Сохранённый пакет изменён. Уберите его перед повторной загрузкой: " + cached);
        string path = Path.Combine(folder, "linux-download-" + Guid.NewGuid().ToString("N") + ".part");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromMinutes(5)); using var client = ConfigurationService.Client(preferences);
        try
        {
            using var response = await ConfigurationService.Get(client, ConfigurationService.Https(update.Url), timeout.Token); response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is long size && size != update.Size) throw new InvalidDataException("Размер пакета отличается от канала.");
            using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[81920]; long written = 0; int count;
                while ((count = await input.ReadAsync(buffer, timeout.Token)) > 0) { if ((written += count) > update.Size) throw new InvalidDataException("Пакет превышает заявленный размер."); await output.WriteAsync(buffer.AsMemory(0, count), timeout.Token); }
                output.Flush(true); if (written != update.Size) throw new InvalidDataException("Пакет загружен не полностью.");
            }
            using (var check = File.OpenRead(path)) if (!Convert.ToHexString(SHA256.HashData(check)).Equals(update.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("SHA-256 пакета отличается от канала.");
            if (ValidCached()) File.Delete(path); else File.Move(path, cached, false); return cached;
        }
        catch { if (File.Exists(path)) File.Delete(path); throw; }
    }
}
