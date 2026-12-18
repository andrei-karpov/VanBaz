using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace VanBaz.Desktop;

public sealed record CatalogRow(BaseEntry? Entry, string Group, string Name, string Version, string Date, string Size)
{
    public bool IsGroup => Entry == null;
    public string Favorite => Entry?.Favorite == true ? "★" : "☆";
    public IBrush Foreground { get; init; } = Brushes.Black;
}
public sealed partial class MainWindow : Window
{
    public DesktopState State { get; }
    public DataGrid Bases { get; } = new() { Name = "Bases", IsReadOnly = true, AutoGenerateColumns = false, CanUserReorderColumns = true, CanUserResizeColumns = true, SelectionMode = DataGridSelectionMode.Extended };
    public TextBox Search { get; } = new() { Name = "Search", PlaceholderText = "Поиск баз · Ctrl+F", MinWidth = 250 };
    public ComboBox VersionFilter { get; } = new() { ItemsSource = new[] { "Все платформы", "8.1", "8.2", "8.3", "8.4", "8.5", "7.7" }, SelectedIndex = 0, MinWidth = 130 };
    private readonly ObservableCollection<CatalogRow> rows = new();
    private readonly TextBox connection = new() { IsReadOnly = true, FontFamily = new FontFamily("DejaVu Sans Mono,Consolas"), TextWrapping = TextWrapping.Wrap, MinHeight = 42 };
    private readonly TextBlock details = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(5) };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(7, 4) };
    private readonly ComboBox sessionClient = new() { ItemsSource = new[] { "Авто", "Обычный режим", "Толстый управляемый", "Тонкий клиент" }, SelectedIndex = 0 };
    private readonly DataGrid history = new() { IsReadOnly = true, AutoGenerateColumns = false };
    private readonly TabControl tabs = new();
    private readonly Dictionary<string, Button> buttons = new();
    private readonly Dictionary<string, MenuItem> menus = new();
    private readonly List<Control> editControls = new();
    private TrayIcon? tray;
    private InstanceChannel? channel;
    private bool busy, exiting, favoritesOnly, initialized;
    public bool IsShuttingDown => exiting;
    private string? previousId;
    private Styles? themeStyles;
    private Preferences? listTheme;
    private BaseEntry[] selectedBases = Array.Empty<BaseEntry>();
    private bool MultipleBases => selectedBases.Length > 1;
    public BaseEntry? Selected => selectedBases.Length == 1 ? selectedBases[0] : null;
    public string SelectedGroup => MultipleBases ? "" : (Bases.SelectedItem as CatalogRow)?.Group ?? "";
    public MainWindow(DesktopState state)
    {
        State = state; Title = "ВанБаз · Linux";
        Width = Math.Clamp(state.Catalog.Settings.Width, 920, 1800); Height = Math.Clamp(state.Catalog.Settings.Height, 600, 1400); MinWidth = 900; MinHeight = 580;
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://VanBaz/Assets/VanBaz.ico")));
        var root = new DockPanel(); Content = root;
        var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        top.Children.Add(CreateMenu());
        var toolbar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto,Auto,Auto"), Margin = new Thickness(4) };
        toolbar.Children.Add(Search); AddCell(toolbar, VersionFilter, 1);
        AddCell(toolbar, ActionButton("+", AddBase, "AddBase", "Добавить базу · Insert", true), 2);
        AddCell(toolbar, ActionButton("✎", EditBase, "Properties", "Свойства · Alt+Enter"), 3);
        AddCell(toolbar, ActionButton("★", () => { favoritesOnly = !favoritesOnly; Refresh(); return Task.CompletedTask; }, "Favorites", "Избранное · Ctrl+J"), 4);
        AddCell(toolbar, ActionButton("◐", Themes, "Themes", "Темы и палитры"), 5); top.Children.Add(toolbar);
        DockPanel.SetDock(status, Dock.Bottom); root.Children.Add(status);
        var bottom = new StackPanel { Margin = new Thickness(5) }; DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom); bottom.Children.Add(connection); bottom.Children.Add(details);
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,190") }; root.Children.Add(body);
        body.Children.Add(tabs);
        Bases.Columns.Add(new DataGridTextColumn { Header = "Наименование", Binding = new Binding(nameof(CatalogRow.Name)), Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 240 });
        Bases.Columns.Add(new DataGridTextColumn { Header = "Платформа", Binding = new Binding(nameof(CatalogRow.Version)), Width = new DataGridLength(110) });
        Bases.Columns.Add(new DataGridTextColumn { Header = "Дата", Binding = new Binding(nameof(CatalogRow.Date)), Width = new DataGridLength(105) });
        Bases.Columns.Add(new DataGridTextColumn { Header = "Размер", Binding = new Binding(nameof(CatalogRow.Size)), Width = new DataGridLength(85) });
        Bases.Columns.Add(new DataGridTemplateColumn { Header = "", Width = new DataGridLength(38), CellTemplate = new FuncDataTemplate<CatalogRow>((row, _) => row.Entry == null ? new TextBlock() : TinyButton(row.Favorite, "Избранное", () => ToggleFavorite(row.Entry.Id))) });
        Bases.Columns.Add(new DataGridTemplateColumn { Header = "", Width = new DataGridLength(38), CellTemplate = new FuncDataTemplate<CatalogRow>((row, _) => row.Entry == null ? new TextBlock() : TinyButton("▣", "Свойства базы", async () => { SelectOnly(row); await EditBase(); })) });
        Bases.ItemsSource = rows; Bases.ContextMenu = CreateContextMenu(); SetupList();
        tabs.Items.Add(new TabItem { Header = "Информационные базы", Content = Bases });
        history.Columns.Add(new DataGridTextColumn { Header = "Время", Binding = new Binding(nameof(LaunchRecord.Time)), Width = new DataGridLength(160) });
        history.Columns.Add(new DataGridTextColumn { Header = "База", Binding = new Binding(nameof(LaunchRecord.Name)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        history.Columns.Add(new DataGridTextColumn { Header = "Режим", Binding = new Binding(nameof(LaunchRecord.Mode)), Width = new DataGridLength(130) });
        tabs.Items.Add(new TabItem { Header = "История", Content = history });
        history.DoubleTapped += (_, _) => SelectHistory();
        var commands = new StackPanel { Margin = new Thickness(10) }; commands.Children.Add(ActionButton("Команды и примеры параметров…", Commands, "Commands", "Настроить внешние команды и параметры 1С", true));
        tabs.Items.Add(new TabItem { Header = "Команды", Content = commands });
        var side = new StackPanel { Margin = new Thickness(7, 0, 5, 5) }; Grid.SetColumn(side, 1); body.Children.Add(side);
        side.Children.Add(ActionButton("▶ 1С:Предприятие", () => Launch(false), "Enterprise", "Предприятие · F3"));
        side.Children.Add(ActionButton("▾ Варианты запуска", () => LaunchParameters(false), "EnterpriseOptions", "Параметры на один запуск · Ctrl+F3"));
        side.Children.Add(ActionButton("▣ Конфигуратор", () => Launch(true), "Designer", "Конфигуратор · F4"));
        side.Children.Add(ActionButton("▾ Параметры", () => LaunchParameters(true), "DesignerOptions", "Параметры Конфигуратора · Ctrl+F4"));
        side.Children.Add(new Separator());
        side.Children.Add(ActionButton("Свойства", EditBase, "PropertiesSide", "Свойства выбранной базы · Alt+Enter"));
        side.Children.Add(ActionButton("Профили запуска", Profiles, "Profiles", "Сохранённые варианты запуска", true));
        side.Children.Add(ActionButton("Открыть в браузере", OpenWeb, "Browser", "Открыть веб-клиент внешним браузером"));
        side.Children.Add(ActionButton("Каталог базы", OpenBaseFolder, "OpenFolder", "Открыть файловую базу в файловом менеджере"));
        side.Children.Add(new Separator());
        side.Children.Add(new TextBlock { Text = "Текущая сессия", FontWeight = FontWeight.Bold, Margin = new Thickness(4, 8) }); side.Children.Add(sessionClient);
        side.Children.Add(new TextBlock { Text = "Параметр действует до выбора другой базы.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4) });
        side.Children.Add(ActionButton("Настройки", Settings, "Settings", "Настройки · F6", true));
        side.Children.Add(ActionButton("Выход", Exit, "Exit", "Завершить ВанБаз"));
        Search.TextChanged += (_, _) => Refresh(); VersionFilter.SelectionChanged += (_, _) => Refresh();
        Bases.SelectionChanged += (_, _) => { if (!refreshingRows) Selection(); };
        Bases.DoubleTapped += async (_, e) => { if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) return; if (e.Source is Control control && control.GetVisualAncestors().Prepend(control).OfType<Button>().Any()) return; e.Handled = true; await Run(() => (Bases.SelectedItem as CatalogRow)?.IsGroup == true ? ToggleGroup() : DoubleClick()); };
        Bases.AddHandler(PointerPressedEvent, (_, e) => { if (e.GetCurrentPoint(Bases).Properties.IsRightButtonPressed && e.Source is Control control) { var row = control.GetVisualAncestors().OfType<DataGridRow>().FirstOrDefault(); if (row?.DataContext is CatalogRow target && !Bases.SelectedItems.Contains(target)) SelectOnly(target); } }, RoutingStrategies.Tunnel);
        Bases.AddHandler(KeyDownEvent, async (_, e) =>
        {
            if (e.Key == Key.Enter && (e.KeyModifiers == KeyModifiers.None || MultipleBases && e.KeyModifiers == KeyModifiers.Control)
                && e.Source is Control source && !source.GetVisualAncestors().Prepend(source).OfType<Button>().Any())
            {
                e.Handled = true;
                if (buttons["Enterprise"].IsEnabled) await Run(() => Launch(false));
                else if (Bases.SelectedItem is CatalogRow { IsGroup: true }) await Run(ToggleGroup);
            }
        }, RoutingStrategies.Tunnel);
        KeyDown += async (_, e) => await KeyPressed(e);
        AddHandler(PointerWheelChangedEvent, (_, e) => { if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) { _ = Run(() => { State.Change(c => c.Settings.FontSize = Math.Clamp(c.Settings.FontSize + e.Delta.Y, 10, 28)); ApplyTheme(); return Task.CompletedTask; }); e.Handled = true; } }, RoutingStrategies.Tunnel);
        Closing += (_, e) =>
        {
            if (busy && !exiting) { e.Cancel = true; status.Text = "Дождитесь завершения операции."; return; }
            if (!exiting && State.Catalog.Settings.CloseToTray && TrayConfirmed) { e.Cancel = true; HideToTray(); return; }
            if (!exiting) { e.Cancel = true; _ = Exit(); return; }
            exiting = true;
            try { State.Change(c => { c.Settings.Width = Width; c.Settings.Height = Height; c.Settings.SelectedId = selectedBases.FirstOrDefault()?.Id ?? ""; SaveColumns(c.Settings); }); } catch { }
        };
        Closed += (_, _) => { exiting = true; channel?.Dispose(); backgroundUpdates.Cancel(); metadataCancellation.Cancel(); State.Dispose(); };
        PropertyChanged += (_, e) =>
        {
            if (e.Property != WindowStateProperty) return;
            if (WindowState == WindowState.Minimized)
            {
                sawMinimize = true;
                if (State.Catalog.Settings.MinimizeToTray && TrayConfirmed) HideToTray();
            }
            else if (!hidingToTray || sawMinimize)
            {
                restoreState = WindowState;
                CancelTrayHide();
            }
        };
        Opened += async (_, _) =>
        {
            if (initialized) return; initialized = true;
            SetupTray();
            channel = new InstanceChannel(State.Store.Folder, args => Dispatcher.UIThread.Post(async () => { if (exiting) return; await ShowWindow(); int index = Array.IndexOf(args, "--launch-id"); if (index >= 0 && index + 1 < args.Length) { while (busy && !exiting) await Task.Delay(50); if (!exiting) await Run(() => { Refresh(args[index + 1]); return Launch(args.Contains("--designer")); }); } }));
            await Run(async () => { await State.ScanPlatforms(); Refresh(); status.Text = State.Notice.Length > 0 ? State.Notice : "Готово. Баз: " + State.Catalog.Bases.Count; });
            int launch = Array.IndexOf(Program.Arguments, "--launch-id");
            if (launch >= 0 && launch + 1 < Program.Arguments.Length) { var id = Program.Arguments[launch + 1]; Bases.SelectedItem = rows.FirstOrDefault(r => r.Entry?.Id == id); await Run(() => Launch(Program.Arguments.Contains("--designer"))); }
            if (Program.Startup.Minimized || State.Catalog.Settings.StartMinimized) WindowState = WindowState.Minimized;
            _ = CheckUpdateAtStartup();
        };
        ApplyTheme(); Refresh();
    }
    private static void AddCell(Grid grid, Control control, int column) { Grid.SetColumn(control, column); grid.Children.Add(control); }
    private Button TinyButton(string text, string hint, Func<Task> action)
    {
        var button = new Button { Content = text, Padding = new Thickness(2), Margin = new Thickness(0), MinWidth = 25 }; ToolTip.SetTip(button, hint); button.Click += async (_, e) => { e.Handled = true; await Run(action); }; return button;
    }
    private Button ActionButton(string text, Func<Task> action, string name, string hint, bool edit = false)
    {
        var button = new Button { Content = text, Name = name, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left }; buttons[name] = button; ToolTip.SetTip(button, hint);
        if (edit) editControls.Add(button); button.Click += async (_, _) => await Run(action); return button;
    }
    private MenuItem Item(string title, Func<Task> action, bool edit = false)
    {
        var item = new MenuItem { Header = title }; menus[title] = item;
        if (edit) editControls.Add(item); item.Click += async (_, e) => { e.Handled = true; await Run(action); }; return item;
    }
    private static MenuItem Sub(string title, params object[] items) => new() { Header = title, ItemsSource = items };
    private Menu CreateMenu() => new() { ItemsSource = new[] {
        Sub("Сервис",
            Sub("Списки информационных баз", Item("Перечитать штатный список · F5", RefreshSources), Item("Штатные источники", Sources), Item("Найти файловые базы…", FindBases, true), Item("Импорт списка .v8i…", ImportList, true), Item("Экспорт списка .v8i…", ExportList), Item("Импорт каталога ВанБаз…", ImportCatalog, true), Item("Перенести из StartManager…", ImportStartManager, true), Item("Согласовать со списком 1С…", Reconcile, true), Item("Заменить пути файловых баз…", Relocate, true), Item("Форматировать наименования…", FormatNames, true)),
            Sub("Снимки каталога", Item("Сохранить снимок…", SaveSnapshot, true), Item("Сохранённые снимки · Ctrl+L", Snapshots, true)),
            Sub("Кэш и файлы профиля", Item("Кэш 1С и карантин…", CacheManager, true), Item("Файлы профиля 1С…", ProfileFiles, true), Item("Восстановить удалённый файл базы…", RestoreDeleted, true)),
            Item("Установленные платформы…", Platforms), Item("Серверные инструменты Linux…", ServerTools, true), Item("Процессы 1С…", Processes), Item("Конфигурации и релизы…", Configurations, true), Item("Команды и примеры параметров…", Commands, true), Item("Темы и палитры…", Themes, true), Item("Настройки · F6", Settings, true),
            Sub("Режим работы", Item("Пользователь", () => SetMode("Пользователь")), Item("Специалист", () => SetMode("Специалист")), Item("Разработчик", () => SetMode("Разработчик"))),
            Sub("Инструменты ВанБаз", Item("Папка данных", () => Open(State.Store.Folder)), Item("Восстановление прерванных операций…", Recovery, true), Item("Переносимая копия…", PortableCopy, true), Item("Ярлык приложения…", ApplicationShortcut, true))),
        Sub("Помощь", Item("Клавиши · F1", Help), Item("Обновления ВанБаз Linux…", Updates, true), Item("Восстановить версию…", Versions, true), Item("Документация", () => Open("https://andrei-karpov.github.io/VanBaz/")), Item("Отчёт о переносе", () => Dialog.Info(this, "Отчёт о переносе", State.Catalog.Migration?.Summary ?? "Перенос из StartManager ещё не выполнялся.")), Item("О программе", () => Dialog.Info(this, "ВанБаз", "ВанБаз · Linux x64\nНативный интерфейс Avalonia, общий каталог с Windows-версией.\n\n" + State.Store.Folder))),
        Sub("Окно", Item("Показать окно", ShowWindow), Item("Свернуть в панель задач", () => { WindowState = WindowState.Minimized; return Task.CompletedTask; }), Item("Выход", Exit))
    }};
    private ContextMenu CreateContextMenu()
    {
        var context = new ContextMenu { ItemsSource = new object[] {
            Item("1С:Предприятие · F3", () => Launch(false)), Item("Конфигуратор · F4", () => Launch(true), true), Item("Параметры на один запуск…", () => LaunchParameters(false)),
            new Separator(), Item("Свойства · Alt+Enter", EditBase, true), Item("Переименовать · F2", Rename, true), Item("Дублировать · Shift+Insert", Duplicate, true), Item("Переместить в группу…", MoveToGroup, true), Item("Добавить группу · Ctrl+Insert", AddGroup, true), Item("Избранное · F8", () => Selected != null ? ToggleFavorite(Selected.Id) : Task.CompletedTask),
            new Separator(), Item("Удалить из списка · Delete", Delete, true), Item("Очистить временные файлы…", ClearSelectedCache, true), Item("Открыть каталог кэша", OpenSelectedCache), Item("Открыть каталог базы", OpenBaseFolder),
            Sub("Обслуживание", Item("Создать пустую базу / из CF…", CreateBase, true), Item("Тестирование базы…", CheckBase, true), Item("Проверка файла chdbfl…", CheckFile, true), Item("Установить CFU / CF…", InstallConfiguration, true), Item("Проверить релиз · F9", CheckRelease)),
            Item("Назначить версию…", AssignVersion, true), Item("Создать ярлык базы…", BaseShortcut, true), Item("Копировать строку подключения", CopyConnection)
        }};
        var items = context.ItemsSource!.Cast<object>().ToArray();
        context.Opening += (_, _) =>
        {
            context.ItemsSource = MultipleBases ? items.Take(2).ToArray() : items;
            UpdateStates();
            ((MenuItem)items[0]).IsEnabled = buttons["Enterprise"].IsEnabled;
            ((MenuItem)items[1]).IsEnabled = buttons["Designer"].IsEnabled;
        };
        return context;
    }
    public async Task Run(Func<Task> action)
    {
        if (busy) return; busy = true; UpdateStates();
        try { await action(); }
        catch (Exception ex) { status.Text = ex.Message; if (IsVisible) await Dialog.Info(this, "Ошибка ВанБаз", ex.Message); }
        finally { busy = false; if (IsVisible) UpdateStates(); }
    }
    private void RequireEdit() { if (!State.CanEdit) throw new InvalidOperationException("Команда недоступна в режиме «Пользователь»."); }
    private BaseEntry RequireBase() => Selected ?? throw new InvalidOperationException("Выберите информационную базу.");
    private void UpdateStates()
    {
        foreach (var control in buttons.Values.Cast<Control>().Concat(menus.Values)) control.IsEnabled = !busy;
        foreach (var control in editControls) control.IsEnabled = !busy && State.CanEdit;
        bool selected = Selected != null;
        foreach (string key in new[] { "Enterprise", "EnterpriseOptions", "PropertiesSide", "Browser", "OpenFolder" }) if (buttons.TryGetValue(key, out var button)) button.IsEnabled = !busy && selected;
        buttons["Designer"].IsEnabled = buttons["DesignerOptions"].IsEnabled = !busy && State.CanEdit && selected && Selected?.Kind != "Web" && Selected?.Version != "7.7";
        buttons["Properties"].IsEnabled = buttons["PropertiesSide"].IsEnabled = !busy && State.CanEdit && selected;
        buttons["Enterprise"].IsEnabled = !busy && selected && Selected?.Version != "7.7";
        if (MultipleBases)
        {
            buttons["Profiles"].IsEnabled = false;
            buttons["Enterprise"].IsEnabled = !busy && selectedBases.All(b => b.Version != "7.7");
            buttons["Designer"].IsEnabled = buttons["Enterprise"].IsEnabled && State.CanEdit && selectedBases.All(b => b.Kind != "Web");
        }
        buttons["Browser"].IsEnabled = !busy && Selected?.Kind == "Web";
        buttons["OpenFolder"].IsEnabled = !busy && Selected?.Kind == "File";
        sessionClient.IsEnabled = !busy && selected; sessionClient.IsVisible = State.Mode == "Разработчик";
        foreach (string mode in new[] { "Пользователь", "Специалист", "Разработчик" }) if (menus.TryGetValue(mode, out var item)) item.IsEnabled = !busy && !Program.Startup.LockMode;
    }
    public void Refresh(string? selectId = null)
    {
        var keep = selectId == null && MultipleBases ? selectedBases.Select(b => b.Id).ToHashSet() : null;
        string? selected = selectId ?? Selected?.Id ?? State.Catalog.Settings.SelectedId;
        string filter = Search.Text?.Trim() ?? "", version = VersionFilter.SelectedItem as string ?? "Все платформы";
        var entries = State.Catalog.Bases.Where(b => (State.Catalog.Settings.EnableLegacy77 || b.Version != "7.7") && (!favoritesOnly || b.Favorite) && (version == "Все платформы" || b.Version == version || b.Version.StartsWith(version + ".", StringComparison.Ordinal)) && (filter.Length == 0 || string.Join(" ", b.Name, b.Id, b.Group, b.Location, b.Notes, b.Description).Contains(filter, StringComparison.OrdinalIgnoreCase))).ToList();
        refreshingRows = true; rows.Clear();
        var paths = entries.SelectMany(b => Parents(b.Group)).Concat(filter.Length == 0 && !favoritesOnly ? State.Catalog.Groups.SelectMany(g => Parents(g.Path)) : Array.Empty<string>()).Distinct(StringComparer.Ordinal).ToList();
        void Add(string group, int level)
        {
            foreach (string child in paths.Where(p => ParentGroup(p) == group).OrderBy(p => State.Catalog.Groups.FirstOrDefault(g => g.Path == p)?.Order ?? 0).ThenBy(p => p, StringComparer.CurrentCultureIgnoreCase))
            {
                bool collapsed = State.Catalog.Settings.CollapsedGroups.Contains(child) && filter.Length == 0;
                rows.Add(new(null, child, new string(' ', level * 3) + (collapsed ? "▸  " : "▾  ") + child.Split('/').Last(), "", "", "") { Foreground = RowBrush(null, child) });
                if (!collapsed) Add(child, level + 1);
            }
            var ordered = OrderEntries(entries.Where(b => b.Group == group));
            foreach (var entry in ordered)
            {
                var meta = Metadata(entry);
                rows.Add(new(entry, group, new string(' ', level * 3) + (entry.Kind == "Server" ? "▤  " : entry.Kind == "Web" ? "↗  " : "▣  ") + entry.Name, entry.Version.Length == 0 ? "Авто" : entry.Version, meta.Date?.ToString("dd.MM.yy") ?? "", meta.Size is long bytes ? (bytes / 1048576d).ToString("N1") + " МБ" : "") { Foreground = RowBrush(entry, group) });
            }
        }
        Add("", 0);
        if (keep != null)
            foreach (var row in rows.Where(r => r.Entry != null && keep.Contains(r.Entry.Id))) Bases.SelectedItems.Add(row);
        if (Bases.SelectedItems.Count == 0) Bases.SelectedItem = rows.FirstOrDefault(r => r.Entry?.Id == selected);
        refreshingRows = false;
        history.ItemsSource = State.Catalog.History.OrderByDescending(h => h.Time).ToArray();
        Bases.RowHeight = Math.Clamp(State.Catalog.Settings.RowHeight, 22, 56); Bases.FontSize = State.Catalog.Settings.FontSize;
        Bases.Columns[1].IsVisible = State.Catalog.Settings.ShowPlatform; Bases.Columns[2].IsVisible = State.Catalog.Settings.ShowDate; Bases.Columns[3].IsVisible = State.Catalog.Settings.ShowSize;
        status.Text = $"Показано баз: {entries.Count} / {State.Catalog.Bases.Count} · {State.Mode}"; Selection();
    }
    private static IEnumerable<string> Parents(string path) { var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries); for (int i = 1; i <= parts.Length; i++) yield return string.Join('/', parts.Take(i)); }
    private static string ParentGroup(string path) => path.Contains('/') ? path[..path.LastIndexOf('/')] : "";
    private void SelectOnly(CatalogRow row)
    {
        if (Bases.SelectedItems.Count > 1) Bases.SelectedItems.Clear();
        Bases.SelectedItem = row;
    }
    private void Selection()
    {
        if (Bases.SelectedItems.Count > 1)
        {
            refreshingRows = true;
            try
            {
                foreach (var group in Bases.SelectedItems.OfType<CatalogRow>().Where(r => r.IsGroup).ToArray())
                    Bases.SelectedItems.Remove(group);
            }
            finally { refreshingRows = false; }
        }
        selectedBases = LaunchBatch.Selection(Bases.SelectedItems.OfType<CatalogRow>().Select(r => r.Entry));
        var entry = Selected; connection.Text = entry?.ConnectionDisplay ?? "";
        details.Text = entry == null ? SelectedGroup : entry.Name + " · " + entry.Group + "\n" + entry.Description + (entry.Notes.Length > 0 ? "\n" + entry.Notes : "");
        if (MultipleBases)
        {
            connection.Text = $"Выбрано баз: {selectedBases.Length} · ";
            if (selectedBases.Any(b => b.Version == "7.7")) connection.Text += "Для запуска снимите выделение с баз 7.7.";
            else
            {
                connection.Text += "Enter или F3 — открыть все в 1С:Предприятии";
                if (State.CanEdit) connection.Text += selectedBases.Any(b => b.Kind == "Web")
                    ? " · Для Конфигуратора снимите выделение с веб-баз" : " · F4 — в Конфигураторе";
            }
            details.Text = string.Join(", ", selectedBases.Select(b => b.Name));
        }
        details.MaxLines = MultipleBases ? 2 : 0;
        if (entry?.Id != previousId) { sessionClient.SelectedIndex = 0; previousId = entry?.Id; } UpdateStates();
    }
    private Task ToggleGroup()
    {
        string group = SelectedGroup; if (group.Length == 0) return Task.CompletedTask;
        State.Change(c => { if (!c.Settings.CollapsedGroups.Remove(group)) c.Settings.CollapsedGroups.Add(group); }); Refresh(); return Task.CompletedTask;
    }
    private Task SetMode(string mode) { if (Program.Startup.LockMode) throw new InvalidOperationException("Режим закреплён параметром --lock-mode."); State.SessionMode = null; State.Change(c => c.Settings.InterfaceMode = mode); Refresh(); return Task.CompletedTask; }
    private Task ToggleFavorite(string id) { State.Change(c => { var b = c.Bases.Single(b => b.Id == id); b.Favorite = !b.Favorite; }); Refresh(id); return Task.CompletedTask; }
    private async Task DoubleClick()
    {
        if (MultipleBases) { await Launch(false); return; }
        var b = RequireBase(); string action = b.DoubleClickAction;
        if (action == "Свойства") await EditBase(); else if (action.Contains("параметр", StringComparison.OrdinalIgnoreCase)) await LaunchParameters(false); else await Launch(action.Contains("Конфигуратор"));
    }
    private void SelectHistory()
    {
        if (history.SelectedItem is not LaunchRecord record) return; Search.Text = ""; VersionFilter.SelectedIndex = 0; favoritesOnly = false; Refresh(record.BaseId); tabs.SelectedIndex = 0;
    }
    private async Task KeyPressed(KeyEventArgs e)
    {
        if (busy) return;
        bool control = e.KeyModifiers.HasFlag(KeyModifiers.Control), shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (e.Key == Key.F && control) { Search.Focus(); Search.SelectAll(); e.Handled = true; return; }
        if (e.Key == Key.Escape) { if (!string.IsNullOrEmpty(Search.Text)) Search.Text = ""; else if (VersionFilter.SelectedIndex != 0) VersionFilter.SelectedIndex = 0; else if (State.Catalog.Settings.EscapeToTray && TrayConfirmed) HideToTray(); e.Handled = true; return; }
        bool textInput = e.Source is TextBox || e.Source is Avalonia.Controls.Presenters.TextPresenter;
        if (textInput && e.Key is not (Key.F1 or Key.F3 or Key.F4 or Key.F5 or Key.F6 or Key.F9 or Key.F11 or Key.F12)) return;
        if (MultipleBases && (e.Key is Key.Delete or Key.F2 or Key.F8 or Key.F9 ||
            e.KeyModifiers.HasFlag(KeyModifiers.Alt) && e.Key is Key.Up or Key.Down or Key.Enter ||
            e.Key == Key.F4 && !buttons["Designer"].IsEnabled || e.Key == Key.F3 && !buttons["Enterprise"].IsEnabled))
        { e.Handled = true; return; }
        Func<Task>? action = e.Key switch {
            Key.F1 => Help, Key.F2 => Rename, Key.F3 => () => control && !MultipleBases ? LaunchParameters(false) : Launch(false), Key.F4 => () => control && !MultipleBases ? LaunchParameters(true) : Launch(true), Key.F5 => RefreshSources, Key.F6 => Settings, Key.F8 => () => Selected != null ? ToggleFavorite(Selected.Id) : Task.CompletedTask, Key.F9 => CheckRelease, Key.F11 => () => ExpandGroups(false), Key.F12 => () => ExpandGroups(true), Key.Up when e.KeyModifiers.HasFlag(KeyModifiers.Alt) => () => MoveRow(-1), Key.Down when e.KeyModifiers.HasFlag(KeyModifiers.Alt) => () => MoveRow(1),
            Key.Insert => control ? AddGroup : shift ? Duplicate : AddBase, Key.Delete => Delete, Key.Enter when e.KeyModifiers.HasFlag(KeyModifiers.Alt) => EditBase, Key.Enter => () => tabs.SelectedIndex == 1 ? Task.Run(() => Dispatcher.UIThread.Post(SelectHistory)) : (Bases.SelectedItem as CatalogRow)?.IsGroup == true ? ToggleGroup() : Launch(false), Key.L when control => Snapshots, Key.J when control => () => { favoritesOnly = !favoritesOnly; Refresh(); return Task.CompletedTask; }, _ => null };
        if (action != null) { e.Handled = true; await Run(action); }
    }
    private int trayVersion;
    private WindowState restoreState = WindowState.Normal;
    private bool hidingToTray, sawMinimize;
    private void CancelTrayHide()
    {
        ++trayVersion;
        hidingToTray = sawMinimize = false;
        Opacity = 1;
    }
    private async void HideToTray()
    {
        if (hidingToTray || !IsVisible || exiting) return;
        hidingToTray = true;
        sawMinimize = WindowState == WindowState.Minimized;
        int version = ++trayVersion;
        try
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!exiting && version == trayVersion) WindowState = WindowState.Minimized;
            }, DispatcherPriority.Background);
            await Task.Delay(80);
            if (sawMinimize) await Task.Delay(160);
            else
            {
                // Some X11 window managers leave the state at Normal after a minimize request.
                for (int step = 1; step <= 10; step++)
                {
                    if (exiting || version != trayVersion) return;
                    if (!sawMinimize) Opacity = 1 - step / 10d;
                    await Task.Delay(16);
                }
            }
            if (!exiting && version == trayVersion && TrayConfirmed) Hide();
        }
        finally { if (version == trayVersion) CancelTrayHide(); }
    }
    private Task ShowWindow()
    {
        if (exiting) return Task.CompletedTask;
        CancelTrayHide();
        var state = restoreState;
        Show(); WindowState = state; Activate(); UpdateStates();
        OwnedWindows.LastOrDefault(w => w.IsVisible)?.Activate();
        return Task.CompletedTask;
    }
    private async Task Exit()
    {
        if (exiting) return; exiting = true;
        foreach (var dialog in OwnedWindows.OfType<Dialog>().ToArray()) dialog.Close(false);
        // Release DBus observers while the UI dispatcher can still process cancellation.
        TrayIcon.SetIcons(Application.Current!, null); tray = null;
        await Task.Delay(100); Close();
    }
    private void SetupTray()
    {
        try
        {
            tray = new TrayIcon { Icon = Icon, ToolTipText = "ВанБаз", IsVisible = true };
            var menu = new NativeMenu(); var show = new NativeMenuItem("Открыть ВанБаз"); show.Click += async (_, _) => await ShowWindow(); menu.Items.Add(show);
            var exit = new NativeMenuItem("Выход"); exit.Click += async (_, _) => await Run(Exit); menu.Items.Add(exit); tray.Menu = menu;
            tray.Clicked += async (_, _) => await ShowWindow(); TrayIcon.SetIcons(Application.Current!, new TrayIcons { tray });
        }
        catch { tray = null; }
    }
    private Task Open(string path) { LinuxIntegration.Open(path); return Task.CompletedTask; }
    private Task OpenBaseFolder() { var b = RequireBase(); if (b.Kind != "File") throw new InvalidOperationException("Выберите файловую базу."); return Open(b.Location); }
    private Task OpenWeb() { var b = RequireBase(); if (b.Kind != "Web" || !Uri.TryCreate(b.Location, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) throw new InvalidOperationException("Выберите веб-публикацию HTTP/HTTPS."); return Open(u.AbsoluteUri); }
    private async Task CopyConnection() { var b = RequireBase(); if (Clipboard == null) throw new InvalidOperationException("Буфер обмена недоступен."); await Clipboard.SetTextAsync(b.ConnectionDisplay); }
    private Task Help() => Dialog.Info(this, "Клавиши ВанБаз", "Ctrl+щелчок — добавить базу к выделению или снять выделение\nEnter или F3 — открыть выбранные базы в 1С:Предприятии\nF4 — открыть в Конфигураторе, если среди выбранных баз нет веб-баз\nCtrl+F3 / Ctrl+F4 — параметры на один запуск для одной базы\nAlt+Enter — свойства\nInsert / Ctrl+Insert — база / группа\nShift+Insert — дублирование\nF2 — переименование\nDelete — удаление регистрации\nCtrl+F — поиск\nF5 — перечитать список\nF6 — настройки\nF8 — избранное\nCtrl+J — отбор избранного\nCtrl+L — снимки\nF9 — проверить релиз\nCtrl+колесо — размер шрифта\n\nКлиент 1С и внешние инструменты устанавливаются отдельно. Трей зависит от поддержки StatusNotifierItem/AppIndicator в окружении Linux.");
}
