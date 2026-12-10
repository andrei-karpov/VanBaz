using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using VanBaz;
using VanBaz.Desktop;

internal static class LinuxPackageCheck
{
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    public static async Task<int> Run(string archive, string work)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("Run this check on Linux.");
        string root = Path.Combine(work, "package-check-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root); Process? restarted = null;
        try
        {
            string current = LinuxPackage.Prepare(archive, Path.Combine(root, "current")), next = LinuxPackage.Prepare(archive, Path.Combine(root, "next")); var manifest = LinuxPackage.Validate(current);
            Assert(!manifest.Files.Keys.Any(k => Path.GetFileName(k) is "libcoreclr.so" or "libhostfxr.so" or "System.Private.CoreLib.dll"), "Runtime unexpectedly bundled.");
            string obsolete = Path.Combine(current, "obsolete.txt"); File.WriteAllText(obsolete, "previous version file"); manifest.Files["obsolete.txt"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(obsolete))).ToLowerInvariant();
            File.WriteAllText(Path.Combine(current, LinuxPackage.ManifestName), JsonSerializer.Serialize(manifest)); LinuxPackage.Validate(current);
            string changed = Path.Combine(next, "README-LINUX.md"), instruction = File.ReadAllText(changed); File.AppendAllText(changed, "changed"); bool rejected = false; try { LinuxPackage.Validate(next); } catch (InvalidDataException) { rejected = true; } Assert(rejected, "Modified package passed SHA-256 validation."); File.WriteAllText(changed, instruction, new UTF8Encoding(false)); LinuxPackage.Validate(next);
            string data = Path.Combine(root, "UserData"), output = Path.Combine(root, "argv.bin"), client = Path.Combine(root, "1cv8"); File.WriteAllText(client, "#!/bin/sh\nprintf '%s\\0' \"$@\" > \"$VANBAZ_CHECK_ARGV\"\n", new UTF8Encoding(false)); File.SetUnixFileMode(client, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var catalog = new Catalog(); var entry = new BaseEntry { Name = "Package native check", Kind = "Server", Location = "test-server/test-base", Executable = client, Favorite = true }; catalog.Bases.Add(entry); catalog.Settings.AfterLaunchAction = "Закрыть ВанБаз"; catalog.Settings.SourceSettings["Linux.UserList"] = Path.Combine(root, "personal.v8i"); new CatalogStore(data).Save(catalog); File.WriteAllText(Path.Combine(data, "sentinel.txt"), "user data stays");
            using var parent = Process.Start(new ProcessStartInfo("/bin/sleep") { ArgumentList = { "1" } })!;
            var plan = new LinuxInstallPlan { Application = current, Data = data, Stage = next, ParentId = parent.Id, ParentStartedUtc = parent.StartTime.ToUniversalTime().Ticks }; string planFile = Path.Combine(next, "install-plan.json"); File.WriteAllText(planFile, JsonSerializer.Serialize(plan));
            var start = new ProcessStartInfo(Path.Combine(next, "VanBaz")) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true }; start.ArgumentList.Add("--apply-linux-update"); start.ArgumentList.Add(planFile); start.Environment["VANBAZ_CHECK_ARGV"] = output;
            using var helper = Process.Start(start)!; Task<string> stdout = helper.StandardOutput.ReadToEndAsync(), stderr = helper.StandardError.ReadToEndAsync(); using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            try { await helper.WaitForExitAsync(timeout.Token); } catch { if (!helper.HasExited) helper.Kill(true); throw; } if (helper.ExitCode != 0) throw new Exception("Update helper failed: " + await stderr);
            string log = File.ReadAllText(Path.Combine(data, "Updates", "linux-install.log")); var match = Regex.Match(log, @"Перезапущен процесс: (\d+)"); Assert(match.Success, "Update did not restart native apphost."); restarted = Process.GetProcessById(int.Parse(match.Groups[1].Value));
            Assert(!File.Exists(obsolete), "Obsolete managed application file remains."); Assert(File.ReadAllText(Path.Combine(data, "sentinel.txt")) == "user data stays", "Update changed unrelated user data.");
            string backup = Directory.GetDirectories(Path.Combine(data, "ProgramVersions-Linux")).Single(); Assert(LinuxPackage.Validate(backup).Files.ContainsKey("obsolete.txt"), "Previous version backup is incomplete.");
            bool connected = false; for (int i = 0; i < 80 && !connected && !restarted.HasExited; i++) { connected = InstanceChannel.SendExisting(data, new[] { "--launch-id", entry.Id }); if (!connected) await Task.Delay(100); } Assert(connected, "Updated apphost did not open its activation channel.");
            await restarted.WaitForExitAsync(timeout.Token); Assert(File.Exists(output), "Updated app did not launch the native client."); Assert(new CatalogStore(data).Load().Bases.Single(b => b.Id == entry.Id).Favorite, "Update lost catalogue properties.");
            string errors = await stderr; Assert(!errors.Contains("Unhandled exception", StringComparison.Ordinal), "Native update emitted an exception: " + errors); Console.WriteLine("PASS package SHA-256, native updater, old-version backup, data preservation, apphost launch and graceful exit\n" + root); return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { if (restarted != null) { if (!restarted.HasExited) restarted.Kill(); restarted.Dispose(); } }
    }
}
