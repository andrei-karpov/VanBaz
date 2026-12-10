using System.Windows;

namespace VanBaz;

public partial class MainWindow
{
    private bool ChooseConnectionSpeed(BaseEntry entry)
    {
        if (entry.Kind != "Web" || entry.WebOptions?.Speed != "Выбирать при запуске") return true;
        var form = new FormDialog("Скорость соединения · " + entry.Name, 540, 310) { Owner = this }; form.Section("Подключение");
        form.Choice("speed", "Скорость", "Обычная", new[] { "Обычная", "Низкая" }); form.SetAcceptText("Запустить");
        if (form.ShowDialog() != true) return false; entry.WebOptions.Speed = form.Value("speed"); return true;
    }
}
