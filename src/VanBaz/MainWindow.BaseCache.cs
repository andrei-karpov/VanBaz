using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace VanBaz;

public partial class MainWindow
{
    private void AddBaseCacheMenus(ItemCollection items, BaseEntry entry)
    {
        if (entry.Version == "7.7" || entry.Kind == "Web") return;
        var clear = new MenuItem { Header = "Очистить временные файлы", Icon = UiIcons.Icon("⌫") };
        var open = new MenuItem { Header = "Открыть каталог", Icon = UiIcons.Icon("folder-open") };
        foreach (bool local in new[] { false, true })
        {
            string kind = local ? "программного" : "пользовательского";
            CacheFolder? folder = null; string reason;
            try
            {
                folder = BaseProfileDirectories.Resolve(entry, local);
                reason = Directory.Exists(folder.Path) ? folder.Path : "Каталог ещё не создан или недоступен:\n" + folder.Path;
            }
            catch (Exception ex) { reason = ex.Message; }
            bool exists = folder != null && Directory.Exists(folder.Path);
            var clearItem = Item(local ? "Программный Cache" : "Пользовательский Cache", (_, _) => ClearBaseCache(entry, local), "v8");
            clearItem.IsEnabled &= exists;
            clearItem.ToolTip = clearItem.IsEnabled ? "Переместить каталог в карантин:\n" + folder!.Path + (local ? "" : "\nБудут сброшены и сохранённые настройки 1С.") : exists ? clearItem.ToolTip : reason;
            clear.Items.Add(clearItem);
            var openItem = Item("Каталог " + kind + " кэша (" + (local ? "Local" : "Roaming") + ")", (_, _) => OpenBaseProfileDirectory(entry, local), "selected");
            openItem.Icon = UiIcons.Icon("folder-open"); openItem.IsEnabled &= exists;
            openItem.ToolTip = exists && !openItem.IsEnabled ? openItem.ToolTip : reason;
            open.Items.Add(openItem);
        }
        clear.IsEnabled = clear.Items.OfType<MenuItem>().Any(item => item.IsEnabled);
        open.IsEnabled = open.Items.OfType<MenuItem>().Any(item => item.IsEnabled);
        ToolTipService.SetShowOnDisabled(clear, true); ToolTipService.SetShowOnDisabled(open, true);
        foreach (var submenu in new[] { clear, open })
        {
            string text = string.Join("\n\n", submenu.Items.OfType<MenuItem>().Select(item => item.Header + "\n" + item.ToolTip));
            foreach (var item in submenu.Items.OfType<MenuItem>()) item.ToolTip = CacheMenuHint(item.ToolTip?.ToString() ?? "");
            submenu.ToolTip = CacheMenuHint(text);
        }
        items.Add(clear); items.Add(open);
    }

    private static TextBlock CacheMenuHint(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 370 };

    private void OpenBaseProfileDirectory(BaseEntry entry, bool local)
    {
        if (locked || isolatedSession) return;
        try
        {
            string path = BaseProfileDirectories.Resolve(entry, local).Path;
            if (!Directory.Exists(path)) throw new DirectoryNotFoundException("Каталог ещё не создан или недоступен: " + path);
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path }, UseShellExecute = false });
        }
        catch (Exception ex) { Error("Каталог кэша", ex); }
    }

    private void ClearBaseCache(BaseEntry entry, bool local)
    {
        if (!CanEdit || isolatedSession) return;
        try { CreateBaseCacheDialog(BaseProfileDirectories.Resolve(entry, local), local).ShowDialog(); }
        catch (Exception ex) { Error("Очистка временных файлов", ex); }
    }

    private FormDialog CreateBaseCacheDialog(CacheFolder folder, bool local, Func<bool>? clientsRunning = null, Action<CacheFolder>? execute = null)
    {
        clientsRunning ??= CacheService.ClientsRunning;
        execute ??= item => { if (isolatedSession) throw new InvalidOperationException("Очистка рабочего кэша отключена в проверочном сеансе."); CacheService.Move(item, false); };
        var dialog = new FormDialog("Очистить временные файлы", 660, 375) { Owner = this };
        dialog.Section(local ? "Программный кэш (Local)" : "Пользовательский кэш (Roaming)");
        dialog.Note("База: " + folder.Label + "\n\n" + folder.Path);
        dialog.Note("Каталог будет целиком перемещён в карантин. Перед очисткой завершите сеансы 1С." + (local ? "" : " Будут сброшены и сохранённые настройки 1С этой базы."));
        dialog.Note("Восстановление: Сервис → Кэш и файлы профиля → Кэш 1С и карантин → Карантин (восстановление) → Восстановить.");
        dialog.SetAcceptText("Очистить"); dialog.DefaultToCancel();
        dialog.Validate = () =>
        {
            if (!CanEdit) throw new InvalidOperationException("Очистка недоступна в текущем режиме или во время другой операции.");
            if (clientsRunning()) throw new IOException("Завершите сеансы 1С перед очисткой кэша.");
            operations.Add("@basecache");
            try { execute(folder); StatusText.Text = "Кэш базы «" + folder.Label + "» перемещён в карантин."; return true; }
            finally { operations.Remove("@basecache"); }
        };
        return dialog;
    }
}
