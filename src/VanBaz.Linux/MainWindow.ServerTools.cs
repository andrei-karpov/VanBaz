using System.Diagnostics;
using System.Text.RegularExpressions;

namespace VanBaz.Desktop;

public sealed partial class MainWindow
{
    private async Task ServerTools()
    {
        RequireEdit(); var f = new Dialog("Серверные инструменты Linux", 850, 720, "Закрыть");
        f.Section("Администрирование через RAC / RAS"); f.PathField("rac", "Нативный rac", State.Platforms.Select(p => Path.Combine(p.Directory, "rac")).FirstOrDefault(File.Exists) ?? ""); f.Text("host", "Адрес RAS", "localhost:1545");
        f.Text("args", "Команда RAC", "cluster list", true); f.Note("Команда выполняется только по нажатию. Адрес RAS добавляется последним аргументом. RAC и RAS должны быть установлены отдельно и совместимы с версией сервера. Это подключение не меняет службы локального компьютера.");
        f.Action("Выполнить команду RAC…", async () =>
        {
            string exe = f.Value("rac"); Need(File.Exists(exe) && !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase), "Укажите нативный rac Linux."); var args = RuntimePlatform.SplitArguments(f.Value("args")); Need(args.Length > 0, "Укажите команду RAC.");
            var plan = new ProcessStartInfo(exe); foreach (string a in args) plan.ArgumentList.Add(a); plan.ArgumentList.Add(f.Value("host"));
            string PreviewToken(string value) => Regex.Replace(value, @"(?i)(--[^=\s]*(?:pwd|password)[^=\s]*=).*", "$1••••••");
            if (!await Dialog.Confirm(f, "План RAC", exe + "\n" + string.Join(" ", args.Select(PreviewToken)) + "\n" + f.Value("host") + "\n\nИзменяющие команды могут повлиять на сервер и его сеансы. Выполненные действия автоматически не откатываются.")) return;
            await Dialog.Info(f, "Результат RAC", await LinuxIntegration.Capture(plan));
        });
        f.Section("Локальные службы systemd"); f.Text("service", "Имя существующей службы", "srv1cv8-8.3.27.1540@default.service");
        f.Action("Показать службы 1С", async () => { string command = LinuxIntegration.FindCommand("systemctl") ?? throw new IOException("systemctl не установлен."); var plan = new ProcessStartInfo(command); foreach (string a in new[] { "list-units", "--all", "--type=service", "--no-pager", "srv1cv8*", "ragent*", "*1c*" }) plan.ArgumentList.Add(a); await Dialog.Info(f, "Локальные службы 1С", await LinuxIntegration.Capture(plan)); });
        f.Choice("action", "Действие", "status", new[] { "status", "start", "stop", "restart" });
        f.Action("Выполнить действие службы…", async () =>
        {
            string service = f.Value("service"); Need(Regex.IsMatch(service, @"^[A-Za-z0-9@_.:-]+\.service$"), "Укажите точное имя .service без пробелов и параметров."); string action = f.Value("action"); string command = LinuxIntegration.FindCommand("systemctl") ?? throw new IOException("systemctl не установлен.");
            var plan = new ProcessStartInfo(action == "status" ? command : LinuxIntegration.FindCommand("pkexec") ?? throw new IOException("Для изменения службы нужен установленный polkit/pkexec."));
            if (action != "status") plan.ArgumentList.Add(command); foreach (string a in new[] { action, "--no-pager", "--", service }) plan.ArgumentList.Add(a);
            if (action != "status" && !await Dialog.Confirm(f, "Изменить локальную службу", LaunchService.Preview(plan) + "\n\nОстановка или перезапуск прервёт работу клиентов. Действие выполняется на локальном компьютере с подтверждением polkit; настройки RAS выше к нему не относятся.")) return;
            await Dialog.Info(f, "Результат systemd", await LinuxIntegration.Capture(plan));
        });
        f.Note("Windows MMC и регистрация COM в Linux отсутствуют. Новую службу 1С устанавливайте средствами дистрибутива платформы. Настройку версии EXE службы выполняйте штатным механизмом systemd."); await f.ShowDialog<bool>(this);
    }
}
