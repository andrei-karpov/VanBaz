using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace VanBaz.Desktop;

public sealed partial class MainWindow
{
    private enum Section { Bases, Legacy, History }
    private Section section;
    private bool InHistory => section == Section.History;
    private bool InLegacy => section == Section.Legacy;
    private readonly TextBlock sectionTitle = new() { FontWeight = FontWeight.SemiBold, Margin = new Thickness(19, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock selectedName = Line();
    private readonly TextBlock details = Line();
    private readonly TextBlock status = Line();
    private readonly TextBlock hint = Line();
    private readonly TextBlock platformStatus = Line();
    private readonly TextBox connection = new() { IsReadOnly = true, BorderThickness = new Thickness(0), Padding = new Thickness(0), Margin = new Thickness(0), MinHeight = 17, Background = Brushes.Transparent };
    private readonly StackPanel emptyPanel = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Spacing = 5 };
    private readonly TextBlock noResults = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    private readonly DataGrid history = new() { Name = "HistoryGrid", IsReadOnly = true, AutoGenerateColumns = false, SelectionMode = DataGridSelectionMode.Single };
    private readonly StackPanel baseTools = Horizontal(), treeTools = Horizontal(), historyTools = Horizontal();
    private readonly Grid sessionPanel = new();
    private readonly StackPanel starterPanel = new();
    private readonly List<RadioButton> modes = new();
    private readonly Border summary = new() { BorderThickness = new Thickness(0, 1), Padding = new Thickness(5), MinHeight = 59 };
    private readonly Border sessionBorder = new() { BorderThickness = new Thickness(1), Margin = new Thickness(0, 9, 0, 0), Padding = new Thickness(7, 12, 4, 6) };
    private readonly Border sessionCaption = new() { Padding = new Thickness(3, 0), Margin = new Thickness(7, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = new TextBlock { Text = "Текущая сессия" } };
    private readonly ProgressBar busyIndicator = new() { Width = 50, Height = 5, IsIndeterminate = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly Dictionary<string, IBrush> colors = new();
    private static TextBlock Line() => new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private static StackPanel Horizontal() => new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private static void DockChild(DockPanel parent, Control child, Dock dock)
    {
        DockPanel.SetDock(child, dock); parent.Children.Add(child);
    }
    private string CurrentClient => modes.FirstOrDefault(b => b.IsChecked == true)?.Tag as string ?? "Авто";
    private void SelectClient(string name)
    {
        var mode = modes.FirstOrDefault(b => b.Tag as string == name) ?? modes[0];
        mode.IsChecked = true;
    }

    private Button Command(string key, object label, string tip, Func<Task> command, bool edit = false, double width = double.NaN, double height = 25, bool flat = false)
    {
        var b = new Button
        {
            Name = key, Content = label, Width = width, Height = height, MinHeight = 0, MinWidth = 0,
            Padding = new Thickness(2, 0), Margin = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        if (flat) b.Classes.Add("tool");
        buttons.Add(key, b);
        if (edit) editControls.Add(b);
        Hint(b, tip);
        b.Click += async (_, e) => { e.Handled = true; await Run(command); };
        return b;
    }

    private void Hint(Control control, string text)
    {
        ToolTip.SetTip(control, text);
        Avalonia.Automation.AutomationProperties.SetName(control, text);
        control.PointerEntered += (_, _) => { status.IsVisible = false; hint.Text = text; hint.IsVisible = true; };
        control.PointerExited += (_, _) => { hint.IsVisible = false; status.IsVisible = true; };
    }

    private static Task Done(Action action) { action(); return Task.CompletedTask; }
    private Button Tool(string name, string icon, string tip, Func<Task> command, bool edit = false, double width = 25)
        => Command(name, icon is "▾" or "☰" or "◐" ? icon : UiIcons.Icon(icon), tip, command, edit, width, flat: true);
    private void BuildLayout()
    {
        var root = new DockPanel { Margin = new Thickness(6, 3) };
        Content = root;
        FontSize = 12;
        var header = new DockPanel { Margin = new Thickness(0, 1, 0, 6) };
        DockChild(root, header, Dock.Top);
        DockChild(header, Tool("Service", "☰", "Сервис · Alt+F10", ServiceMenu, width: 25), Dock.Left);
        var tools = Horizontal();
        tools.Children.Add(Tool("Settings", "settings", "Настройки · F6", Settings, true, 28));
        tools.Children.Add(Tool("Themes", "◐", "Темы и избранные стили", ThemeMenu, true, 28));
        tools.Children.Add(Tool("Feedback", "feedback", "Сообщить об ошибке или предложить улучшение на GitHub", () => Open("https://github.com/andrei-karpov/VanBaz/issues/new"), width: 28));
        tools.Children.Add(Tool("SystemMenu", "system", "Системное меню · Alt+F11", SystemMenu, width: 28));
        DockChild(header, tools, Dock.Right);
        header.Children.Add(sectionTitle);

        var footer = new DockPanel { Margin = new Thickness(0, 3, 0, 0), MinHeight = 15 };
        DockChild(root, footer, Dock.Bottom);
        status.FontSize = hint.FontSize = platformStatus.FontSize = 11;
        platformStatus.Margin = new Thickness(10, 0, 2, 0);
        DockChild(footer, platformStatus, Dock.Right);
        DockChild(footer, busyIndicator, Dock.Right);
        hint.IsVisible = false;
        footer.Children.Add(new Grid { Children = { status, hint } });

        var tabs = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        DockChild(root, tabs, Dock.Bottom);
        DockChild(tabs, Command("Exit", "✕  Выход", "Завершить ВанБаз", Exit, width: 90, height: 27), Dock.Right);
        var strip = Horizontal();
        void Tab(string key, string icon, string name, Section page)
        {
            var b = Command(key, UiIcons.Label(icon, name), name, () => Done(() => SwitchSection(page)), height: 30, flat: true);
            b.Padding = new Thickness(7, 4);
            strip.Children.Add(b);
        }
        Tab("BasesTab", "file", "1С:Предприятие 8", Section.Bases);
        Tab("LegacyTab", "file", "7.7", Section.Legacy);
        Tab("HistoryTab", "history", "История", Section.History);
        tabs.Children.Add(strip);
        DockChild(root, summary, Dock.Bottom);
        var info = new DockPanel();
        summary.Child = info;
        var copy = Tool("Copy", "copy", "Копировать сводную информацию. Правый щелчок — отдельные поля", CopySummary, width: 26);
        copy.VerticalAlignment = VerticalAlignment.Top;
        DockChild(info, copy, Dock.Right);
        selectedName.FontWeight = FontWeight.SemiBold;
        var link = Command("OpenFolder", "", "Открыть каталог базы · Shift+F12", OpenBaseFolder, height: 17, flat: true);
        link.HorizontalContentAlignment = HorizontalAlignment.Left;
        link.Padding = new Thickness(0);
        link.Cursor = new Cursor(StandardCursorType.Hand);
        link.PointerEntered += (_, _) => { if (link.Content is TextBlock text) { text.TextDecorations = TextDecorations.Underline; text.Foreground = colors["Accent"]; } };
        link.PointerExited += (_, _) => { if (link.Content is TextBlock text) { text.TextDecorations = null; text.ClearValue(TextBlock.ForegroundProperty); } };
        var description = new StackPanel { Spacing = 2, Children = { selectedName, details, connection, link } };
        info.Children.Add(description);
        info.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Right || Selected == null) return;
            e.Handled = true; CopyMenu(copy);
        }, RoutingStrategies.Tunnel);
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,145") };
        root.Children.Add(body);
        var list = new DockPanel { Margin = new Thickness(0, 0, 5, 0) };
        body.Children.Add(list);
        DockChild(list, BuildToolbar(), Dock.Top);
        BuildColumns();
        emptyPanel.Children.Add(new TextBlock { Text = "Добавьте информационные базы", FontSize = 18, Margin = new Thickness(0, 0, 0, 9) });
        emptyPanel.Children.Add(Command("EmptyAdd", "Зарегистрировать базу…", "Добавить базу", AddBase, true));
        emptyPanel.Children.Add(Command("EmptyMigrate", "Перенести из StartManager…", "Перенести каталог", ImportStartManager, true));
        emptyPanel.Children.Add(Command("EmptyImport", "Импортировать список .v8i…", "Импортировать список", ImportList, true));
        list.Children.Add(new Grid { Children = { Bases, history, noResults, emptyPanel } });
        var side = BuildLaunchPanel();
        Grid.SetColumn(side, 1); body.Children.Add(side);
    }
    private DockPanel BuildToolbar()
    {
        var bar = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 4) };
        DockChild(bar, treeTools, Dock.Right);
        treeTools.Children.Add(Tool("Snapshots", "▤", "Сохранённые снимки списков · Ctrl+L", Snapshots, true));
        buttons["Snapshots"].AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!busy && State.CanEdit && e.GetCurrentPoint(buttons["Snapshots"]).Properties.IsRightButtonPressed)
            {
                e.Handled = true;
                _ = SnapshotMenu();
            }
        }, RoutingStrategies.Tunnel);
        treeTools.Children.Add(Tool("Refresh", "↻", "Перечитать штатный список · F5", RefreshSources));
        treeTools.Children.Add(Tool("Expand", "⊞", "Развернуть все группы · F12", () => ExpandGroups(false)));
        treeTools.Children.Add(Tool("Collapse", "⊟", "Свернуть все группы · F11", () => ExpandGroups(true)));
        Search.Padding = new Thickness(4, 1, 21, 1);
        Search.Margin = new Thickness(0); Search.Height = 25; Search.MinHeight = 0;
        Search.VerticalContentAlignment = VerticalAlignment.Center;
        Hint(Search, "Поиск · Ctrl+F");
        var clear = Command("ClearSearch", "×", "Очистить поиск · Escape", () => Done(() => { Search.Text = ""; Search.Focus(); }), width: 20, height: 23, flat: true);
        clear.HorizontalAlignment = HorizontalAlignment.Right;
        clear.Margin = new Thickness(0, 0, 1, 0);
        DockChild(bar, new Grid { Width = 90, Margin = new Thickness(0, 0, 3, 0), Children = { Search, clear } }, Dock.Left);
        baseTools.Children.Add(Tool("AddBase", "+", "Добавить базу · Insert", AddBase, true));
        baseTools.Children.Add(Tool("AddMenu", "▾", "Выбрать тип новой базы", AddMenu, true, 17));
        baseTools.Children.Add(Tool("AddGroup", "folder-add", "Добавить группу · Ctrl+Insert", AddGroup, true));
        baseTools.Children.Add(Tool("Delete", "×", "Удалить выбранную запись · Delete", Delete, true));
        baseTools.Children.Add(Tool("Properties", "edit", "Свойства базы или группы · Alt+Enter", Properties, true));
        baseTools.Children.Add(Tool("Actions", "▾", "Действия с выбранной записью", ActionsMenu, width: 17));
        baseTools.Children.Add(Tool("Release", "⟳", "Проверить релиз базы · F9", CheckRelease, true));
        baseTools.Children.Add(Tool("Releases", "▾", "Релизы и список конфигураций · Alt+F9", ReleaseMenu, true, 17));
        baseTools.Children.Add(Tool("Cache", "⌫", "Кэш 1С и карантин", CacheManager, true));
        baseTools.Children.Add(Tool("Favorites", "★", "Добавить или убрать избранное · F8", Favorite));
        DockChild(bar, baseTools, Dock.Left);
        historyTools.Children.Add(Tool("RefreshHistory", "↻", "Обновить список истории · F5", () => Done(() => Refresh())));
        historyTools.Children.Add(Command("FindHistory", "Найти базу", "Найти базу в каталоге · Enter", () => Done(SelectHistory), width: 85));
        DockChild(bar, historyTools, Dock.Left);
        VersionFilter.Margin = new Thickness(3, 0); VersionFilter.Height = 25; VersionFilter.MinHeight = 0;
        VersionFilter.Width = 66; VersionFilter.Padding = new Thickness(2, 0); VersionFilter.FontSize = 11;
        Hint(VersionFilter, "Отбор по версии платформы");
        DockChild(bar, VersionFilter, Dock.Left);
        return bar;
    }

    private DockPanel BuildLaunchPanel()
    {
        var side = new DockPanel { Margin = new Thickness(3, 29, 0, 7) };
        var stack = new StackPanel();
        void LaunchPair(StackPanel parent, string key, string title, string icon, Func<Task> launch, Func<Task> menu, int gap, string tip)
        {
            var pair = new DockPanel { Margin = new Thickness(2, gap, 2, 2) };
            var main = Command(key, UiIcons.Label(icon, title), tip, launch, height: 28);
            main.FontSize = 11;
            main.HorizontalContentAlignment = key == "Starter" ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            var options = Command(key+"Options", "▾", "Варианты запуска · " + title, menu, width: 18, height: 28);
            DockChild(pair, options, Dock.Right); pair.Children.Add(main); parent.Children.Add(pair);
        }
        LaunchPair(stack, "Enterprise", "1С:Предприятие", "▶", () => Launch(false), () => LaunchMenu(false), 2, "Запустить 1С:Предприятие · F3");
        LaunchPair(stack, "Designer", "Конфигуратор", "▧", () => Launch(true), () => LaunchMenu(true), 9, "Запустить Конфигуратор · F4");
        starterPanel.Children.Add(new Separator { Margin = new Thickness(3, 12, 3, 8) });
        LaunchPair(starterPanel, "Starter", "1С:Стартер", "▶", StartStarter, StarterMenu, 2, "Запустить штатный стартер 1С");
        stack.Children.Add(starterPanel);
        var group = new StackPanel { Spacing = 3 };
        foreach (var name in new[] { "Авто", "Обычный режим", "Толстый клиент", "Тонкий клиент" })
        {
            var mode = new RadioButton { GroupName = "Session", Content = name, Tag = name, FontSize = 11, MinHeight = 21, Padding = new Thickness(1, 0), Margin = new Thickness(0) };
            modes.Add(mode); group.Children.Add(mode);
        }
        SelectClient("Авто");
        sessionBorder.Child = group;
        sessionPanel.Children.Add(sessionBorder); sessionPanel.Children.Add(sessionCaption);
        sessionPanel.Margin = new Thickness(2, 8, 2, 0);
        ToolTip.SetTip(sessionPanel, "Режим следующего запуска. Свойства базы не меняются.");
        DockChild(side, sessionPanel, Dock.Bottom);
        side.Children.Add(stack);
        return side;
    }
}
