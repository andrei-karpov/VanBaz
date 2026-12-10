using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VanBaz.Desktop;

public sealed class InstanceChannel : IDisposable
{
    private readonly CancellationTokenSource cancellation = new();
    private readonly string name;
    public InstanceChannel(string data, Action<string[]> received)
    {
        name = Name(data);
        _ = Task.Run(async () =>
        {
            while (!cancellation.IsCancellationRequested)
            {
                try
                {
                    using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await pipe.WaitForConnectionAsync(cancellation.Token);
                    using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
                    string? line = await reader.ReadLineAsync(cancellation.Token);
                    if (line == null || line.Length > 16384) continue;
                    var args = JsonSerializer.Deserialize<string[]>(line); if (args == null || args.Length > 100) continue;
                    received(args);
                    using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true }; await writer.WriteLineAsync("OK");
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException or JsonException or UnauthorizedAccessException) { }
            }
        });
    }
    private static string Name(string folder) => "VanBaz-Desktop-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(folder))));
    public static bool SendExisting(string data, string[] args)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", Name(data), PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            pipe.Connect(180);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true }; writer.WriteLine(JsonSerializer.Serialize(args));
            return true;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException) { return false; }
    }
    public void Dispose() => cancellation.Cancel();
}
