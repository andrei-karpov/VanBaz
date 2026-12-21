using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace VanBaz.Desktop;

public sealed partial class MainWindow
{
    private Task Popup(Control anchor, params object[] items)
    {
        var menu = new ContextMenu { Placement = PlacementMode.Bottom, ItemsSource = items };
        anchor.ContextMenu = menu;
        menu.Closed += (_, _) => { if (anchor.ContextMenu == menu) anchor.ContextMenu = null; };
        menu.Open(anchor);
        return Task.CompletedTask;
    }

    private Task ServiceMenu()
    {
        bool edit = State.CanEdit;
        MenuItem Mode(string name) => Item(name, () => SetMode(name), !Program.Startup.LockMode);
        return Popup(buttons["Service"],
            Sub("Списки информационных баз",
                Item("Штатные источники и личные настройки…", Sources),
                Item("Перечитать штатный список · F5", RefreshSources, icon: "↻"),
                Item("Согласовать со списком 1С…", Reconcile, edit), new Separator(),
                Item("Импорт списка .v8i…", ImportList, edit), Item("Экспорт списка .v8i…", ExportList),
                Item("Импорт каталога ВанБаз…", ImportCatalog, edit), Item("Перенести из StartManager…", ImportStartManager, edit),
                new Separator(), Item("Форматировать наименования…", FormatNames, edit),
                Item("Заменить пути файловых баз…", Relocate, edit),
                Sub("Снимки каталога", Item("Сохранённые снимки · Ctrl+L", Snapshots, edit, "▤"), Item("Сохранить снимок каталога…", SaveSnapshot, edit))),
            Item("Найти файловые базы…", FindBases, edit, "search"),
            Sub("Кэш и файлы профиля", Item("Кэш 1С и карантин…", CacheManager, edit, "⌫"), Item("Файлы профиля 1С…", ProfileFiles, edit), Item("Восстановить удалённый файл базы…", RestoreDeleted, edit)),
            Item("Процессы 1С…", Processes, icon: "process"),
            Item("Установленные платформы…", Platforms, icon: "server"),
            Item("Серверные инструменты Linux…", ServerTools, edit),
            Item("Конфигурации и релизы…", Configurations, edit, "⟳"),
            new Separator(),
            Item("Перейти к избранному · Ctrl+J", JumpFavorites, !InHistory, "★"),
            Item(favoritesOnly ? "Показать все базы" : "Только избранные", ToggleFavoritesOnly, !InHistory),
            Item("Команды и примеры параметров…", Commands, edit),
            Item("Темы и палитры…", Themes, edit),
            Item("Настройки… · F6", Settings, edit, "settings"),
            Sub("Режим работы", Mode("Пользователь"), Mode("Специалист"), Mode("Разработчик")),
            Sub("Инструменты ВанБаз", Item("Восстановление прерванных операций…", Recovery, edit),
                Item("Переносимая копия…", PortableCopy, edit), Item("Ярлык приложения…", ApplicationShortcut, edit),
                Item("Папка данных ВанБаз", () => Open(State.Store.Folder), icon: "folder-open")),
            Sub("Помощь", Item("Клавиши и действия… · F1", Help, icon: "help"),
                Item("Обновления ВанБаз Linux…", Updates, edit), Item("Восстановить версию…", Versions, edit),
                Item("Документация", Documentation), Item("Отчёт о переносе", () => Dialog.Info(this, "Отчёт о переносе", State.Catalog.Migration?.Summary ?? "Перенос из StartManager ещё не выполнялся.")),
                Item("О программе", About, icon: "info")),
            Sub("Окно", Item("Показать окно", ShowWindow),
                Item("Свернуть", () => Done(MinimizeWindow)),
                Item("Свернуть в трей", () => Done(HideToTray), TrayConfirmed)),
            new Separator(), Item("Выход", Exit, icon: "×"));
    }

    private Task Documentation() => Open("https://andrei-karpov.github.io/VanBaz/");
    private Task About() => Dialog.Info(this, "ВанБаз", "ВанБаз " + typeof(MainWindow).Assembly.GetName().Version?.ToString(3) + " · Linux x64\n\n" + State.Store.Folder);
    private Task SnapshotMenu() => Popup(buttons["Snapshots"],
        Item("Сохранить снимок каталога", SaveSnapshot), Item("Восстановить снимок… · Ctrl+L", Snapshots),
        Item("Экспортировать список .v8i…", ExportList));

    private Task ThemeMenu()
    {
        var p = State.Catalog.Settings;
        var names = ThemeService.All(p).Select(t => t.Name).ToHashSet();
        var items = new List<object>();
        foreach (var name in p.FavoriteThemes.Where(names.Contains).Distinct().Take(5))
            items.Add(Item(name, () => Done(() =>
            {
                RequireEdit();
                State.Change(c => c.Settings.Theme = name);
                ApplyTheme(); Refresh();
            }), icon: p.Theme == name ? "★" : null));
        if (items.Count > 0) items.Add(new Separator());
        items.Add(Item("Все темы и настройка…", Themes));
        return Popup(buttons["Themes"], items.ToArray());
    }

    private Task AddMenu() => Popup(buttons["AddMenu"],
        Item("Файловая база…", AddBase, icon: "file"), Item("База на сервере 1С…", () => AddBase("Server"), !InLegacy, "server"),
        Item("Веб-публикация…", () => AddBase("Web"), !InLegacy, "web"),
        Item("Создать пустую базу / из шаблона…", CreateBase, !InLegacy, "+"), new Separator(), Item("Импорт .v8i…", ImportList));
    private Task ReleaseMenu() => Popup(buttons["Releases"],
        Item("Проверить релиз базы… · F9", CheckRelease, Selected is { Version: not "7.7" }, "⟳"),
        Item("Конфигурации и релизы… · Alt+F9", Configurations));
    private Task ActionsMenu() => Popup(buttons["Actions"], BaseActions());

    private ContextMenu CreateContextMenu()
    {
        var menu = new ContextMenu();
        menu.Opening += (_, e) =>
        {
            if (busy) { e.Cancel = true; return; }
            menu.ItemsSource = columnMenuRequested && !InHistory ? ColumnActions() : InHistory ? new object[]
            {
                Item("Найти в списке баз · Enter", () => Done(SelectHistory), Selected != null, "history"),
                Item("Запустить Предприятие · F3", () => Launch(false), buttons["Enterprise"].IsEnabled, "▶"),
                Item("Запустить Конфигуратор · F4", () => Launch(true), buttons["Designer"].IsEnabled, "▧")
            } : BaseActions();
            columnMenuRequested = false;
        };
        return menu;
    }

    private object[] BaseActions()
    {
        bool edit = State.CanEdit;
        var b = Selected;
        if (!MultipleBases && b == null)
        {
            var items = new List<object>();
            if (Bases.SelectedItem is CatalogRow { IsGroup: true } row)
                items.Add(Item(row.Collapsed ? "Развернуть группу" : "Свернуть группу", ToggleGroup));
            if (RealGroup)
            {
                items.Add(Item("Переименовать · F2", Rename, edit, "edit"));
                items.Add(Item("Удалить группу · Delete", Delete, edit, "×"));
            }
            items.Add(Item("Добавить базу · Insert", AddBase, edit, "+"));
            items.Add(Item("Добавить группу · Ctrl+Insert", AddGroup, edit, "folder-add"));
            return items.ToArray();
        }
        bool launch = MultipleBases ? selectedBases.All(x => x.Version != "7.7") : b?.Version != "7.7";
        bool designer = launch && edit && (MultipleBases ? selectedBases.All(x => x.Kind != "Web") : b?.Kind != "Web");
        var commands = new List<object>
        {
            Item("1С:Предприятие · F3", () => Launch(false), launch, "▶"),
            Item("Конфигуратор · F4", () => Launch(true), designer, "▧")
        };
        if (MultipleBases) return commands.ToArray();
        commands.AddRange(new object[] {
            Item("Параметры на один запуск…", () => LaunchParameters(false), launch),
            Item("Профили запуска…", Profiles, launch && edit), new Separator(),
            Item("Свойства · Alt+Enter", EditBase, edit, "edit"), Item("Переименовать · F2", Rename, edit),
            Item("Дублировать · Shift+Insert", Duplicate, edit, "copy"), Item("Переместить в группу…", MoveToGroup, edit, "move"),
            Item("Добавить группу · Ctrl+Insert", AddGroup, edit, "folder-add"), Item("Избранное · F8", Favorite, icon: "★"),
            Item("Удалить из списка · Delete", Delete, edit && !b!.DisallowDelete, "×"), new Separator(),
            Item("Очистить временные файлы…", ClearSelectedCache, edit, "⌫"), Item("Открыть каталог кэша", OpenSelectedCache),
            b!.Kind == "Web" ? Item("Открыть в браузере", OpenWeb, icon: "web") : Item("Открыть каталог базы", OpenBaseFolder, b.Kind == "File", "folder-open"),
            Sub("Обслуживание", Item("Создать пустую базу / из CF…", CreateBase, edit), Item("Тестирование базы…", CheckBase, edit && designer),
                Item("Проверка файла chdbfl…", CheckFile, edit && b.Kind == "File"), Item("Установить CFU / CF…", InstallConfiguration, edit && designer),
                Item("Проверить релиз · F9", CheckRelease, launch)),
            Item("Назначить версию…", AssignVersion, edit && launch && !State.IsCommon(b)),
            Item("Создать ярлык базы…", BaseShortcut, edit), Item("Копировать строку подключения", CopyConnection, icon: "copy")
        });
        return commands.ToArray();
    }
    private Task LaunchKey(bool designer, bool options, bool prompt)
    {
        if (MultipleBases) return Launch(designer);
        if (options) return LaunchParameters(designer);
        if (!prompt) return Launch(designer);
        var b = RequireBase().Copy();
        b.EnterpriseLogin = b.DesignerLogin = false;
        b.EnterpriseSecret = b.DesignerSecret = ""; b.WindowsAuthentication = "Нет";
        return LaunchCopy(b, designer, CurrentClient);
    }
    private Task LaunchMenu(bool designer, Button? anchor = null)
    {
        anchor ??= buttons[designer ? "DesignerOptions" : "EnterpriseOptions"];
        if (MultipleBases) return Popup(anchor, BaseActions());
        var entry = RequireBase();
        var profiles = State.Catalog.LaunchProfiles.Where(p => p.Designer == designer && p.AppliesTo(entry))
            .Select(p => Item(p.Name, () => LaunchCopy(p.Apply(entry), designer, p.Client))).Cast<object>().ToList();
        if (profiles.Count > 0) profiles.Add(new Separator());
        profiles.Add(Item("Управление профилями…", Profiles, State.CanEdit));
        var items = new List<object>
        {
            Item(designer ? "Запустить · F4" : "Запустить · F3", () => Launch(designer), icon: "▶"),
            Item("Параметры на один запуск… · Ctrl+" + (designer ? "F4" : "F3"), () => LaunchParameters(designer)),
            Item("Запросить вход в окне 1С · Shift+" + (designer ? "F4" : "F3"), () => LaunchKey(designer, false, true)),
            Sub("Именованные профили", profiles.ToArray())
        };
        if (!designer && entry.Kind != "Web")
            items.Add(Item("Толстый управляемый клиент", () => LaunchCopy(entry.Copy(), false, "Толстый управляемый")));
        if (!designer && entry.Kind == "Web") items.Add(Item("Открыть веб-клиент в браузере", OpenWeb, icon: "web"));
        items.Add(new Separator());
        items.Add(Item("Посмотреть команду запуска…", () =>
        {
            var plan = LaunchService.Build(entry.Copy(), designer, CurrentClient, State.Platforms, requireInstalled: false, connectionMode: State.Catalog.Settings.ConnectionMode, starter: State.Starter);
            return Dialog.Info(this, "Команда запуска", LaunchService.Preview(plan));
        }));
        return Popup(anchor, items.ToArray());
    }

    private IEnumerable<string> StarterFiles()
    {
        var folders = State.Platforms.Select(p => p.Directory)
            .Concat(State.Catalog.Settings.PlatformRoots.Where(Path.IsPathFullyQualified))
            .Concat(new[] { "/opt/1cv8/common", "/opt/1cv8t/common", "/usr/bin" }).Distinct();
        return new[] { "1cestart", "1cv8s", "1cv8", "1cv8c" }
            .SelectMany(file => folders.Select(path => Path.Combine(path, file)))
            .Where(File.Exists);
    }
    private Task StartStarter()
    {
        string file = StarterFiles().FirstOrDefault() ?? throw new FileNotFoundException("Клиент 1С не найден. Проверьте каталоги в окне «Установленные платформы».");
        return StartStarter(file);
    }
    private static Task StartStarter(string file)
    {
        using var process = Process.Start(new ProcessStartInfo(file) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(file)! });
        return Task.CompletedTask;
    }
    private Task StarterMenu()
    {
        var items = StarterFiles().Select(file => Item(file, () => StartStarter(file), icon: "▶")).Cast<object>().ToList();
        items.Add(new Separator());
        items.Add(Item("Установленные платформы…", Platforms, icon: "server"));
        return Popup(buttons["StarterOptions"], items.ToArray());
    }

    private Task CopySummary() => CopyText(string.Join(Environment.NewLine, new[] { RequireBase().Name, details.Text, RequireBase().ConnectionDisplay }.Where(s => !string.IsNullOrEmpty(s))));
    private async Task CopyText(string text)
    {
        if (Clipboard == null) throw new InvalidOperationException("Буфер обмена недоступен.");
        await Clipboard.SetTextAsync(text);
        status.Text = "Скопировано в буфер обмена";
    }
    private void CopyMenu(Button anchor)
    {
        var b = RequireBase();
        _ = Popup(anchor, Item("Сводную информацию", CopySummary), new Separator(),
            Item("Наименование", () => CopyText(b.Name)), Item("ID базы", () => CopyText(b.Id)),
            Item("Строку подключения", CopyConnection), Item("Адрес / каталог", () => CopyText(b.Location)),
            Item("Версию платформы", () => CopyText(b.Version)));
    }
    private async Task SystemMenu()
    {
        var panel = new StackPanel { Margin = new Avalonia.Thickness(6) };
        var dialog = new Window
        {
            Content = new Border { Child = panel, BorderThickness = new Thickness(1), BorderBrush = colors["Border"] },
            Title = "Системное меню ВанБаз", Width = 340, FontSize = 12, SizeToContent = SizeToContent.Height,
            CanResize = false, ShowInTaskbar = false, WindowDecorations = WindowDecorations.None
        };
        bool closing = false;
        dialog.Closing += (_, _) => closing = true;
        dialog.Deactivated += (_, _) => { if (!closing && dialog.IsVisible) dialog.Close(); };
        dialog.Opened += (_, _) =>
        {
            var anchor = buttons["SystemMenu"];
            var point = anchor.PointToScreen(new Point(anchor.Bounds.Width, anchor.Bounds.Height));
            var screen = Screens.ScreenFromPoint(point) ?? Screens.ScreenFromVisual(this);
            if (screen == null) return;
            var area = screen.WorkingArea;
            int width = (int)Math.Ceiling(dialog.Width * screen.Scaling);
            int height = (int)Math.Ceiling(dialog.Bounds.Height * screen.Scaling);
            dialog.Position = new PixelPoint(
                Math.Clamp(point.X - width, area.X, Math.Max(area.X, area.Right - width)),
                Math.Clamp(point.Y, area.Y, Math.Max(area.Y, area.Bottom - height)));
        };
        Func<Task>? chosen = null;
        Button Tile(string icon, string title, Func<Task> command, bool edit = false)
        {
            var button = new Button { Content = new StackPanel { Children = { UiIcons.Icon(icon), new TextBlock { Text = title, TextAlignment = TextAlignment.Center, Margin = new Avalonia.Thickness(0, 5, 0, 0) } } },
                IsEnabled = !edit || State.CanEdit, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Height = 68, Padding = new Avalonia.Thickness(1) };
            button.Click += (_, _) => { chosen = command; dialog.Close(); };
            return button;
        }
        panel.Children.Add(new UniformGrid { Columns = 3, Children =
        {
            Tile("↻", "Проверить\nобновления", Updates, true), Tile("▤", "Восстановить\nверсию", Versions, true),
            Tile("process", "Перезапустить\nВанБаз", RestartApp),
            Tile("lock", "Временная\nблокировка", LockWindow), Tile("settings", "Настройки", Settings, true), Tile("folder-open", "Каталог\nнастроек", () => Open(State.Store.Folder))
        } });
        var portable = new Button { Content = "Создать переносимую копию…", IsEnabled = State.CanEdit, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        portable.Click += (_, _) => { chosen = PortableCopy; dialog.Close(); };
        panel.Children.Add(portable);
        var monitors = new WrapPanel { Margin = new Thickness(2, 7, 2, 5) };
        monitors.Children.Add(new TextBlock { Text = "Монитор:", Margin = new Thickness(3), VerticalAlignment = VerticalAlignment.Center });
        var current = Screens.ScreenFromVisual(this);
        int number = 0;
        foreach (var target in Screens.All)
        {
            var button = new Button { Content = (++number).ToString(), MinWidth = 32, IsEnabled = !target.Equals(current) };
            ToolTip.SetTip(button, target.DisplayName ?? target.Bounds.ToString());
            button.Click += (_, _) => { chosen = () => MoveToMonitor(target); dialog.Close(); };
            monitors.Children.Add(button);
        }
        panel.Children.Add(monitors);
        var footer = Horizontal(); footer.HorizontalAlignment = HorizontalAlignment.Center;
        foreach (var (title, command) in new (string, Func<Task>?)[] { ("Перейти", ProjectLinks), ("Справка", Help), ("О программе", About), ("Закрыть", null) })
        {
            var b = new Button { Content = title, IsCancel = command == null, Padding = new Thickness(5, 3), HorizontalContentAlignment = HorizontalAlignment.Center };
            b.Click += (_, _) => { chosen = command; dialog.Close(); };
            footer.Children.Add(b);
        }
        panel.Children.Add(footer);
        await dialog.ShowDialog(this);
        if (chosen != null) { await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background); await chosen(); }
    }
}
