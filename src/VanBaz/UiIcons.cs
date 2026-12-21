using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VanBaz;

public static class UiIcons
{
    // Frozen drawings can be shared. Each button still owns its own Image control.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ImageSource> drawings = new();
    public static ImageSource Drawing(string key) => drawings.GetOrAdd(key, CreateDrawing);
    private static ImageSource CreateDrawing(string key)
    {
        var group = new DrawingGroup();
        void Shape(string path, string color, bool fill = false) => group.Children.Add(new GeometryDrawing(fill ? (Brush)new BrushConverter().ConvertFromString(color)! : null, fill ? null : new Pen((Brush)new BrushConverter().ConvertFromString(color)!, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, Geometry.Parse(path)));
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        IconPaths.Draw(key, Shape);
        var image = new DrawingImage(group); image.Freeze(); return image;
    }
    // Explicit command identities keep icons stable when captions are renamed or localized.
    public static Image MenuIcon(string caption, string command = "") => Icon(command switch
    {
        "AddGroup_Click" => "folder-add", "Add_Click" or "AddCommand_Click" => "+",
        "Edit_Click" or "EditCommand_Click" or "RenameBase_Click" or "RenameGroup_Click" => "edit",
        "Summary_Click" => "info", "MoveToGroup_Click" => "move",
        "CopySummary_Click" or "CopyConnection_Click" or "Duplicate_Click" => "copy",
        "Delete_Click" or "DeleteCommand_Click" or "Exit_Click" => "×",
        "Enterprise_Click" or "Starter_Click" or "WebClient_Click" => "▶",
        "Designer_Click" => "▧", "Favorite_Click" => "★",
        "SessionLock_Click" or "Lock_Click" => "lock",
        "BaseFolder_Click" or "DataFolder_Click" => "folder-open",
        "Refresh_Click" or "ReloadOfficialLists_Click" or "CheckUpdates_Click" or "ActualReleases_Click" => "↻",
        "Cache_Click" or "LegacyIndexes_Click" => "⌫",
        "Settings_Click" or "Themes_Click" or "AssignVersion_Click" => "settings",
        "Help_Click" or "About_Click" => "help",
        "SnapshotList_Click" or "Snapshot_Click" => "▤",
        "Collapse_Click" => "⊟", "Expand_Click" => "⊞",
        _ => CaptionIcon(caption)
    });
    private static string CaptionIcon(string caption) => caption.TrimEnd('…') switch
    {
        "Списки информационных баз" or "Снимки каталога" => "▤",
        "Найти файловые базы" => "search",
        "Кэш и файлы профиля" => "⌫",
        "Процессы 1С" => "process",
        "Установленные платформы" => "server",
        "Релизы конфигураций" => "↻",
        "Закладки" => "★",
        "Инструменты ВанБаз" or "Профили запуска" => "settings",
        "Помощь" => "help",
        "Копировать" or "Копировать путь" or "Копировать строку соединения" or "Наименование" or "ID базы" or "Строку подключения" or "Адрес / каталог" or "Версию платформы" or "Сводную информацию" or "Копировать версию" => "copy",
        "Сводная информация" => "info",
        "Добавить базу" or "Новая команда" => "+", "Добавить группу" => "folder-add",
        "Добавить в избранное" or "Убрать из избранного" => "★",
        "Свойства" or "Изменить" or "Изменить каталог" or "Переименовать" or "Вставить версию" => "edit",
        "Открыть каталог" or "Открыть папку базы" or "Папка данных ВанБаз" => "folder-open",
        "Обслуживание" or "Блокировка входа" or "Блокировка входа в базу" or "Временно заблокировать" => "lock",
        "Настройки" or "Темы" or "Колонки списка" or "Режим работы" or "Каталоги платформ и браузер" => "settings",
        "Обновления" or "Перечитать штатный список" or "Проверить релиз базы" or "Актуальные релизы" => "↻",
        "Выход" or "Удалить из списка" or "Удалить группу" or "Удалить" => "×",
        "Клавиши и действия" or "О программе" => "help",
        "1С:Предприятие" or "Обычный запуск стартера" or "Открыть веб-клиент в браузере" or "Запуск по клавишам" => "▶",
        "Конфигуратор" => "▧", "История" => "history",
        "Сохранённые снимки" or "Сохранить снимок каталога" or "Восстановить снимок" => "▤",
        "Переместить в группу" => "move", "Свернуть / развернуть" => "⊞",
        "Кэш 1С и карантин" or "Очистить временные файлы" or "Пользовательский Cache" or "Программный Cache" => "⌫", _ => "▣"
    };
    public static Image Icon(string key) => new() { Source = Drawing(key), Width = 16, Height = 16, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, SnapsToDevicePixels = true };
    public static StackPanel Label(string key, string text)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal }; var icon = Icon(key); icon.Margin = new(0, 0, 4, 0); panel.Children.Add(icon); panel.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }); return panel;
    }
}
