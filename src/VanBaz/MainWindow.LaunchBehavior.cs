using System.Diagnostics;
using System.Windows;

namespace VanBaz;

public partial class MainWindow
{
    private bool ConfirmRepeatedLaunch(BaseEntry entry, bool designer)
    {
        if (!catalog.Settings.MonitorRepeatedLaunch || isolatedSession) return true;
        var running = LaunchBehavior.Running(catalog.History, entry.Id, designer ? "Конфигуратор" : "Предприятие"); if (running == null) return true;
        var form = new FormDialog("База уже запущена", 590, 340) { Owner = this }; form.Section("Повторный запуск"); form.Note(entry.Name + " · " + running.Mode + " · процесс " + running.ProcessId);
        form.Choice("action", "Действие", "Открыть существующее окно", new[] { "Открыть существующее окно", "Запустить ещё один сеанс" }); form.SetAcceptText("Выполнить");
        if (form.ShowDialog() != true) return false;
        if (form.Value("action") == "Запустить ещё один сеанс") return true;
        try { if (!LaunchBehavior.Activate(running)) StatusText.Text = "Окно процесса пока недоступно. Можно повторить запуск и выбрать новый сеанс."; } catch (Exception ex) { Error("Открытие окна 1С", ex); }
        return false;
    }
    private void NotifyClientStarted(BaseEntry entry, bool designer)
    {
        if (!catalog.Settings.ShowLaunchBalloon || tray == null || isolatedSession) return;
        tray.Visible = true; tray.ShowBalloonTip(3500, "ВанБаз", entry.Name + " — " + (designer ? "Конфигуратор" : "Предприятие"), System.Windows.Forms.ToolTipIcon.Info);
    }
}
