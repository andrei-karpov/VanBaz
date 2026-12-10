using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;

namespace VanBaz;

public static class DesktopIntegration
{
    public static string Quote(string value)
    {
        var text = new StringBuilder("\""); int slashes = 0;
        foreach (char c in value)
        {
            if (c == '\\') { slashes++; continue; }
            if (c == '"') { text.Append('\\', slashes * 2 + 1).Append(c); slashes = 0; continue; }
            text.Append('\\', slashes).Append(c); slashes = 0;
        }
        return text.Append('\\', slashes * 2).Append('"').ToString();
    }
}
public static class SecretStore
{
    private static readonly ConcurrentDictionary<string, string> Session = new();
    public static string Protect(string value)
    {
        if (value.Length == 0) return "";
        string id = "session:" + Guid.NewGuid().ToString("N"); Session[id] = value; return id;
    }
    public static string Reveal(string value) => value.Length == 0 ? "" : Session.TryGetValue(value, out var secret) ? secret
        : throw new InvalidOperationException("Секрет недоступен в этом сеансе Linux. Введите его заново в разовых параметрах. Секреты Windows DPAPI не переносятся.");
}
public static class Legacy77Service
{
    public static ProcessStartInfo Build(BaseEntry entry, bool designer, bool extras, bool installed)
        => throw new PlatformNotSupportedException("Нативного клиента 1С 7.7 для Linux нет. Используйте Windows-версию ВанБаз.");
}
