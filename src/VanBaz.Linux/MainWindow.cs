using System.Collections.ObjectModel;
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
    public string SectionKey { get; init; } = "";
    public bool IsSection => SectionKey.Length > 0;
    public bool Missing { get; init; }
    public bool InFavorites { get; init; }
    public bool RowLaunch { get; init; }
    public bool Collapsed { get; init; }
    public int Indent { get; init; }
    public string Icon { get; init; } = "file";
    public string Favorite { get; } = Entry?.Favorite == true ? "★" : "☆";
    public IBrush Foreground { get; init; } = Brushes.Black;
}
public sealed partial class MainWindow : Window
{
    public DesktopState State { get; }
    public DataGrid Bases { get; } = new() { Name = "Bases", IsReadOnly = true, AutoGenerateColumns = false, CanUserReorderColumns = true, CanUserResizeColumns = true, SelectionMode = DataGridSelectionMode.Extended };
    public TextBox Search { get; } = new() { Name = "Search", PlaceholderText = "⌕ Поиск", MinWidth = 0 };
    public ComboBox VersionFilter { get; } = new() { ItemsSource = new[] { "Все", "8.1", "8.2", "8.3", "8.4", "8.5" }, SelectedIndex = 0, MinWidth = 0 };
    private readonly CatalogRows rows = new();
    private sealed class CatalogRows : ObservableCollection<CatalogRow>
    {
        public void ReplaceAll(List<CatalogRow> values)
        {
            CheckReentrancy();
            Items.Clear();
            foreach (var value in values) Items.Add(value);
            OnPropertyChanged(new(nameof(Count)));
            OnPropertyChanged(new("Item[]"));
            OnCollectionChanged(new(System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
        }
    }

    private readonly Dictionary<string, Button> buttons = new();
    private readonly HashSet<Control> editControls = new();
    private TrayIcon? tray;
    private InstanceChannel? channel;
    private bool busy, exiting, favoritesOnly, initialized;
    private Task startupScan = Task.CompletedTask;
    private BaseEntry? pendingEnter;
    public bool IsShuttingDown => exiting;
    private string? previousId;
    private Styles? themeStyles;
    private ThemeDefinition? listTheme;
    private BaseEntry[] selectedBases = Array.Empty<BaseEntry>();
    private bool MultipleBases => selectedBases.Length > 1;
    public BaseEntry? Selected => InHistory ? (history.SelectedItem is LaunchRecord record ? State.Catalog.Bases.FirstOrDefault(b => b.Id == record.BaseId) : null)
        : selectedBases.Length == 1 ? selectedBases[0] : null;
    public string SelectedGroup => InHistory || MultipleBases ? "" : (Bases.SelectedItem as CatalogRow)?.Group ?? "";
    private bool RealGroup => !InHistory && Bases.SelectedItem is CatalogRow { IsGroup: true, IsSection: false };
    public MainWindow(DesktopState state)
    {
        State = state;
        Width = Math.Clamp(state.Catalog.Settings.Width, 700, 2400);
        Height = Math.Clamp(state.Catalog.Settings.Height, 520, 1600);
        MinWidth = 700; MinHeight = 520;
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://VanBaz/Assets/VanBaz.ico")));
        BuildLayout();
        Search.TextChanged += (_, _) => Refresh(); VersionFilter.SelectionChanged += (_, _) => Refresh();
        Bases.SelectionChanged += (_, _) => { if (!refreshingRows && !InHistory) Selection(); };
        Bases.DoubleTapped += async (_, e) => { if (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.Source is not Control origin || !origin.GetVisualAncestors().Prepend(origin).OfType<DataGridRow>().Any()) return; if (e.Source is Control control && control.GetVisualAncestors().Prepend(control).OfType<Button>().Any()) return; e.Handled = true; await Run(() => (Bases.SelectedItem as CatalogRow)?.IsGroup == true ? ToggleGroup() : DoubleClick()); };
        Bases.AddHandler(PointerPressedEvent, (_, e) =>
        {
            columnMenuRequested = false;
            if (!e.GetCurrentPoint(Bases).Properties.IsRightButtonPressed || e.Source is not Control control) return;
            var parents = control.GetVisualAncestors().Prepend(control);
            columnMenuRequested = parents.OfType<DataGridColumnHeader>().Any();
            if (parents.OfType<DataGridRow>().FirstOrDefault()?.DataContext is CatalogRow target && !Bases.SelectedItems.Contains(target))
                SelectOnly(target);
        }, RoutingStrategies.Tunnel);
        // Handle shortcuts before DataGrid consumes Enter and the arrow keys.
        AddHandler(KeyDownEvent, async (_, e) => await KeyPressed(e), RoutingStrategies.Tunnel);
        AddHandler(PointerWheelChangedEvent, (_, e) => { if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) { _ = Run(() => { State.Change(c => c.Settings.FontSize = Math.Clamp(c.Settings.FontSize + e.Delta.Y, 10, 28)); ApplyTheme(); Refresh(); return Task.CompletedTask; }); e.Handled = true; } }, RoutingStrategies.Tunnel);
        Closing += (_, e) =>
        {
            if (busy && !exiting) { e.Cancel = true; status.Text = "Дождитесь завершения операции."; return; }
            if (!exiting && State.Catalog.Settings.CloseToTray && TrayConfirmed) { e.Cancel = true; HideToTray(); return; }
            if (!exiting) { e.Cancel = true; _ = Exit(); return; }
            exiting = true;
            try
            {
                var row = Bases.SelectedItem as CatalogRow;
                State.Change(c =>
                {
                    c.Settings.Width = Width; c.Settings.Height = Height;
                    c.Settings.SelectedId = row?.Entry?.Id ?? "";
                    c.Settings.SelectedInFavorites = row?.InFavorites;
                    SaveColumns(c.Settings);
                });
            }
            catch { }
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
            ScrollToSelection(focusList: true);
            channel = new InstanceChannel(State.Store.Folder, args => Dispatcher.UIThread.Post(async () =>
            {
                if (exiting) return;
                await ShowWindow();
                if (temporarilyLocked) return;
                int index = Array.IndexOf(args, "--launch-id");
                if (index < 0 || index + 1 >= args.Length) return;
                while (busy && !exiting && !temporarilyLocked) await Task.Delay(50);
                if (!exiting && !temporarilyLocked) await Run(() => LaunchById(args[index + 1], args.Contains("--designer")));
            }));
            startupScan = Run(async () => { await State.ScanPlatforms(); Refresh(); status.Text = State.Notice.Length > 0 ? State.Notice : "Готово. Баз: " + State.Catalog.Bases.Count; });
            await startupScan;
            int launch = Array.IndexOf(Program.Arguments, "--launch-id");
            if (launch >= 0 && launch + 1 < Program.Arguments.Length) { var id = Program.Arguments[launch + 1]; await Run(() => LaunchById(id, Program.Arguments.Contains("--designer"))); }
            else if (pendingEnter is { } requested && IsActive && !temporarilyLocked &&
                Bases.IsKeyboardFocusWithin && buttons["Enterprise"].IsEnabled && Selected?.Id == requested.Id)
                await Run(() => Launch(false));
            pendingEnter = null;
            if (Program.Startup.Minimized || State.Catalog.Settings.StartMinimized) MinimizeWindow();
            _ = CheckUpdateAtStartup();
        };
        ApplyTheme();
        Refresh(State.Catalog.PrepareStartupSelection()?.Id);
    }
    private void ScrollToSelection(bool focusList = false)
    {
        if (InHistory) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (exiting || !IsVisible || WindowState == WindowState.Minimized || InHistory) return;
            if (Bases.SelectedItem is CatalogRow row)
            {
                // Leave room for the horizontal scrollbar if it appears during layout.
                int next = Bases.SelectedIndex + 1;
                if (next > 0 && next < rows.Count) Bases.ScrollIntoView(rows[next], null);
                Bases.ScrollIntoView(row, null);
            }
            if (focusList && !temporarilyLocked && !Search.IsKeyboardFocusWithin && !connection.IsKeyboardFocusWithin &&
                !VersionFilter.IsKeyboardFocusWithin && !OwnedWindows.Any(w => w.IsVisible))
                Bases.Focus();
        }, DispatcherPriority.Loaded);
    }
    private void BuildColumns()
    {
        Bases.Columns.Add(new DataGridTemplateColumn { Header = "Наименование", SortMemberPath = "Name", Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 140,
            CellTemplate = new FuncDataTemplate<CatalogRow>((_, _) => NameCell(), supportsRecycling: true) });
        Bases.Columns.Add(new DataGridTextColumn { Header = "Платформа", Binding = new Binding(nameof(CatalogRow.Version)), Width = new DataGridLength(94) });
        Bases.Columns.Add(new DataGridTextColumn { Header = "Дата", Binding = new Binding(nameof(CatalogRow.Date)), Width = new DataGridLength(75) });
        Bases.Columns.Add(new DataGridTextColumn { Header = "Размер", Binding = new Binding(nameof(CatalogRow.Size)), Width = new DataGridLength(72) });
        foreach (bool star in new[] { true, false })
        {
            Bases.Columns.Add(new DataGridTemplateColumn { Header = "", Width = new DataGridLength(26), CanUserResize = false,
                CellTemplate = new FuncDataTemplate<CatalogRow>((_, _) => RowActions(star), supportsRecycling: true) });
        }
        Bases.ItemsSource = rows;
        Bases.ContextMenu = CreateContextMenu();
        SetupList();
        history.Columns.Add(new DataGridTextColumn { Header = "Информационная база", Binding = new Binding(nameof(LaunchRecord.Name)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        history.Columns.Add(new DataGridTextColumn { Header = "Режим", Binding = new Binding(nameof(LaunchRecord.Mode)), Width = new DataGridLength(110) });
        history.Columns.Add(new DataGridTextColumn { Header = "Запуск", Binding = new Binding(nameof(LaunchRecord.Time)) { StringFormat = "{0:dd.MM.yy HH:mm}" }, Width = new DataGridLength(125) });
        history.ContextMenu = CreateContextMenu();
        history.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(history).Properties.IsRightButtonPressed && e.Source is Control source)
                history.SelectedItem = source.GetVisualAncestors().Prepend(source).OfType<DataGridRow>().FirstOrDefault()?.DataContext as LaunchRecord;
        }, RoutingStrategies.Tunnel);
        history.DoubleTapped += (_, e) =>
        {
            if (!busy && e.Source is Control source && source.GetVisualAncestors().Prepend(source).OfType<DataGridRow>().Any()) SelectHistory();
        };
        history.SelectionChanged += (_, _) => { if (InHistory && !refreshingRows) Selection(); };
    }

    private DockPanel NameCell()
    {
        var cell = new DockPanel();
        Button? disclosure = null;
        Image? arrow = null;
        var icon = new Image { Width = 16, Height = 16 };
        var name = Line();
        icon.Margin = new Thickness(2, 0);
        DockChild(cell, icon, Dock.Left); cell.Children.Add(name);
        cell.DataContextChanged += (_, _) =>
        {
            if (cell.DataContext is not CatalogRow row) return;
            cell.Margin = new Thickness(row.Indent + (row.IsGroup ? 0 : 16), 0, 0, 0);
            if (row.IsGroup && disclosure == null)
            {
                arrow = UiIcons.Icon("tree-open");
                disclosure = new Button { Content = arrow, Width = 16, Height = 16, MinHeight = 0, MinWidth = 0, Margin = new Thickness(0), Padding = new Thickness(0), Focusable = false };
                disclosure.Classes.Add("tool");
                ToolTip.SetTip(disclosure, "Свернуть / развернуть группу");
                disclosure.Click += async (_, e) =>
                {
                    e.Handled = true;
                    if (cell.DataContext is CatalogRow { IsGroup: true } current)
                        await Run(() => { SelectOnly(current); return ToggleGroup(); });
                };
                DockPanel.SetDock(disclosure, Dock.Left); cell.Children.Insert(0, disclosure);
            }
            if (disclosure != null) disclosure.IsVisible = row.IsGroup;
            if (row.IsGroup) arrow!.Source = UiIcons.Drawing(row.Collapsed ? "tree-closed" : "tree-open");
            icon.Source = UiIcons.Drawing(row.Icon);
            var p = State.Catalog.Settings;
            name.Text = row.Name;
            name.FontWeight = row.Missing && p.MissingBold ? FontWeight.Bold : FontWeight.Normal;
            name.FontStyle = row.Missing && p.MissingItalic ? FontStyle.Italic : FontStyle.Normal;
            name.TextDecorations = row.Missing && p.MissingStrike ? TextDecorations.Strikethrough : null;
        };
        return cell;
    }

    private StackPanel RowActions(bool favorite)
    {
        var panel = Horizontal();
        panel.Classes.Add("rowActions");
        Button Action(string caption, string tip, Func<CatalogRow, Task> action, int width = 24)
        {
            var button = new Button { Content = caption, Padding = new Thickness(0), Margin = new Thickness(0), MinWidth = 0, MinHeight = 0, Height = 20, Width = width, Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Center };
            button.Classes.Add("tool");
            ToolTip.SetTip(button, tip);
            button.Click += async (_, e) =>
            {
                e.Handled = true;
                if (button.DataContext is not CatalogRow { Entry: not null } row || busy) return;
                SelectOnly(row);
                await Run(() => action(row));
            };
            panel.Children.Add(button);
            return button;
        }
        // Most rows never show actions. Construct controls only for a selected or hovered row.
        Button? run = null, options = null, star = null, edit = null;
        void Sync()
        {
            if (!panel.IsVisible || panel.DataContext is not CatalogRow { Entry: not null } row) return;
            if (!favorite)
            {
                edit ??= Action("▣", "Свойства · Alt+Enter", _ => EditBase());
                edit.IsEnabled = State.CanEdit;
                return;
            }
            if (row.RowLaunch && run == null)
            {
                run = Action("▶", "Запустить эту базу в 1С:Предприятии", _ => Launch(false));
                options = Action("▾", "Варианты запуска этой базы", _ => LaunchMenu(false, options), 17);
                if (star != null) panel.Children.Move(0, 2);
            }
            if (run != null && options != null)
            {
                run.IsVisible = options.IsVisible = row.RowLaunch;
                run.IsEnabled = options.IsEnabled = row.Version != "7.7";
            }
            star ??= Action("☆", "Добавить / убрать избранное · F8", selected => ToggleFavorite(selected.Entry!.Id));
            star.Content = row.Favorite;
        }
        panel.DataContextChanged += (_, _) => { if (panel.IsAttachedToVisualTree()) Sync(); };
        panel.AttachedToVisualTree += (_, _) => Sync();
        panel.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) Sync(); };
        return panel;
    }
    private MenuItem Item(string title, Func<Task> action, bool enabled = true, string? icon = null)
    {
        var item = new MenuItem { Header = title, IsEnabled = enabled };
        if (icon != null) item.Icon = UiIcons.Icon(icon);
        item.Click += async (_, e) => { e.Handled = true; if (item.IsEnabled) await Run(action); };
        return item;
    }
    private static MenuItem Sub(string title, params object[] items) => new() { Header = title, ItemsSource = items };

    public async Task Run(Func<Task> action)
    {
        if (busy || exiting) return; busy = true; UpdateStates();
        try { await action(); }
        catch (Exception ex) { status.Text = ex.Message; if (IsVisible) await Dialog.Info(this, "Ошибка ВанБаз", ex.Message); }
        finally { busy = false; if (IsVisible) UpdateStates(); }
    }
    private void RequireEdit() { if (!State.CanEdit) throw new InvalidOperationException("Команда недоступна в режиме «Пользователь»."); }
    private BaseEntry RequireBase() => Selected ?? throw new InvalidOperationException("Выберите информационную базу.");
    private void UpdateStates()
    {
        bool edit = State.CanEdit;
        var selected = Selected;
        bool enterprise = MultipleBases ? selectedBases.All(b => b.Version != "7.7") : selected != null && selected.Version != "7.7";
        bool designer = edit && enterprise && (MultipleBases ? selectedBases.All(b => b.Kind != "Web") : selected?.Kind != "Web");
        foreach (var (key, button) in buttons)
        {
            bool available = key switch
            {
                "Enterprise" or "EnterpriseOptions" => enterprise,
                "Designer" or "DesignerOptions" => designer,
                "Properties" => edit && (RealGroup || selected != null),
                "Delete" => edit && (RealGroup || selected is { DisallowDelete: false }),
                "Favorites" or "Copy" or "FindHistory" => selected != null,
                "Release" => selected is { Version: not "7.7" },
                "Actions" => MultipleBases || RealGroup || selected != null,
                "OpenFolder" => selected?.Kind == "File",
                _ => edit || !editControls.Contains(button)
            };
            bool enabled = !busy && available;
            if (button.IsEnabled != enabled) button.IsEnabled = enabled;
        }
        sessionPanel.IsEnabled = !busy && selected is { Kind: not "Web", Version: not "7.7" };
        sessionPanel.IsVisible = State.Mode == "Разработчик" && !MultipleBases && !InLegacy;
        busyIndicator.IsVisible = busy;
    }
    public void Refresh(string? selectId = null)
    {
        var p = State.Catalog.Settings;
        if (InLegacy && !p.EnableLegacy77 || InHistory && !p.ShowHistory) section = Section.Bases;
        if (selectId != null && !InHistory && p.EnableLegacy77)
            section = State.Catalog.Bases.FirstOrDefault(b => b.Id == selectId)?.Version == "7.7" ? Section.Legacy : Section.Bases;
        UpdateLayoutState();
        string filter = Search.Text?.Trim() ?? "";
        if (InHistory)
        {
            emptyPanel.IsVisible = false;
            RefreshHistory(filter);
            Selection();
            return;
        }
        var keep = selectId == null && Bases.SelectedItems.Count > 1
            ? Bases.SelectedItems.OfType<CatalogRow>().Where(r => !r.IsGroup).Select(r => (r.Entry!.Id, r.InFavorites)).ToHashSet() : null;
        var previous = selectId == null || (Bases.SelectedItem as CatalogRow)?.Entry?.Id == selectId ? Bases.SelectedItem as CatalogRow : null;
        string? selected = selectId ?? previous?.Entry?.Id ?? p.SelectedId;
        bool? inFavorites = !initialized ? p.SelectedInFavorites : previous?.Entry == null ? null : previous.InFavorites;
        string version = InLegacy || VersionFilter.SelectedIndex <= 0 ? "" : VersionFilter.SelectedItem as string ?? "";
        var all = State.Catalog.Bases.Where(b => (b.Version == "7.7") == InLegacy).ToList();
        var entries = all.Where(b => (!favoritesOnly || b.Favorite) &&
            (version.Length == 0 || b.Version == version || b.Version.StartsWith(version + ".", StringComparison.Ordinal)) &&
            (filter.Length == 0 || b.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                string.Join(" ", b.Name, b.Id, b.Group, b.Location, b.Notes, b.Description).Contains(filter, StringComparison.OrdinalIgnoreCase))).ToList();
        var next = new List<CatalogRow>(entries.Count + State.Catalog.Groups.Count + 2);
        var palette = listTheme ?? ThemeService.Selected(p);
        var groups = State.Catalog.Groups.ToLookup(g => g.Path);
        var byGroup = entries.ToLookup(b => b.Group);
        var collapsedGroups = p.CollapsedGroups.ToHashSet();
        bool allGroups = filter.Length == 0 && !favoritesOnly && version.Length == 0 && !InLegacy;
        var paths = byGroup.SelectMany(g => Parents(g.Key)).Concat(allGroups ? groups.SelectMany(g => Parents(g.Key)) : Array.Empty<string>()).Distinct(StringComparer.Ordinal);
        var children = paths.ToLookup(ParentGroup);
        var counts = new Dictionary<string, int>();
        if (p.ShowCounts)
            foreach (var group in byGroup)
                foreach (var path in Parents(group.Key)) counts[path] = counts.GetValueOrDefault(path) + group.Count();

        bool Header(string group, string title, int count, int indent = 0, string sectionKey = "")
        {
            bool collapsed = filter.Length == 0 && (sectionKey.Length > 0 ? collapsedGroups.Contains(sectionKey)
                : collapsedGroups.Contains("group:" + group) || IsLegacyCollapseKey(group) && collapsedGroups.Contains(group));
            string label = p.ShowCounts ? $"{title}   [{count}]" : title;
            next.Add(new(null, group, label, "", "", "")
            {
                SectionKey = sectionKey, Indent = indent, Collapsed = collapsed,
                Icon = sectionKey == "@favorites" ? "★" : collapsed ? "folder" : "folder-open",
                Foreground = RowBrush(palette, null, groups[group].FirstOrDefault()?.Color)
            });
            return !collapsed;
        }
        void AddEntry(BaseEntry entry, int indent, bool favorite = false)
        {
            var meta = Metadata(entry);
            next.Add(new(entry, entry.Group, entry.Name, entry.Version.Length == 0 ? "Авто" : entry.Version,
                meta.Date?.ToString("dd.MM.yy") ?? "", meta.Size is long bytes ? (bytes / 1048576d).ToString("0.#") + " МБ" : "")
            {
                Missing = p.UseListColors && p.CheckExistence && meta.Exists == false,
                Indent = indent, InFavorites = favorite, RowLaunch = p.ShowLaunchButtonInRow,
                Icon = entry.Kind switch { "Server" => "server", "Web" => "web", _ => "file" },
                Foreground = RowBrush(palette, entry, null, favorite)
            });
        }
        void Add(string group, int level)
        {
            void Entries() { foreach (var entry in OrderEntries(byGroup[group])) AddEntry(entry, 16 + level * 17); }
            if (!p.GroupsFirst) Entries();
            var ordered = p.Alphabetical ? children[group].OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase)
                : children[group].OrderBy(x => groups[x].FirstOrDefault()?.Order ?? 0).ThenBy(x => x, StringComparer.CurrentCultureIgnoreCase);
            foreach (string child in ordered)
                if (Header(child, child.Split('/').Last(), counts.GetValueOrDefault(child), 7 + level * 17)) Add(child, level + 1);
            if (p.GroupsFirst) Entries();
        }
        var favorites = entries.Where(b => b.Favorite).ToList();
        if (favorites.Count > 0 && Header("", "ИЗБРАННОЕ", favorites.Count, sectionKey: "@favorites"))
            foreach (var b in OrderEntries(favorites)) AddEntry(b, 17, true);
        if (!favoritesOnly && (entries.Count > 0 || allGroups && State.Catalog.Groups.Count > 0)
            && Header("", "ИНФОРМАЦИОННЫЕ БАЗЫ", entries.Count, sectionKey: "@all")) Add("", 0);
        refreshingRows = true;
        try
        {
            if (!rows.SequenceEqual(next))
            {
                Bases.SelectedItems.Clear();
                rows.ReplaceAll(next);
                if (keep != null)
                    foreach (var row in rows.Where(r => r.Entry != null && keep.Contains((r.Entry.Id, r.InFavorites)))) Bases.SelectedItems.Add(row);
            }
            if (selectId != null || keep == null || Bases.SelectedItems.Count == 0)
            {
                if (Bases.SelectedItems.Count > 1) Bases.SelectedItems.Clear();
                Bases.SelectedItem = (previous is { IsGroup: true } ? rows.FirstOrDefault(r => r.IsGroup && r.Group == previous.Group && r.SectionKey == previous.SectionKey) : null)
                    ?? (inFavorites == null ? null : rows.FirstOrDefault(r => r.Entry?.Id == selected && r.InFavorites == inFavorites))
                    ?? rows.FirstOrDefault(r => !r.IsGroup && r.Entry?.Id == selected)
                    ?? (selectId == null ? rows.FirstOrDefault(r => !r.IsGroup) : null);
            }
        }
        finally { refreshingRows = false; }
        status.Text = $"Баз: {all.Count} · найдено: {entries.Count}  |  Ctrl+щелчок — выбрать несколько баз";
        emptyPanel.IsVisible = rows.Count == 0 && all.Count == 0 && allGroups;
        noResults.Text = "По вашему запросу ничего не найдено";
        noResults.IsVisible = rows.Count == 0 && !emptyPanel.IsVisible;
        Selection();
    }
    private static IEnumerable<string> Parents(string path) { var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries); for (int i = 1; i <= parts.Length; i++) yield return string.Join('/', parts.Take(i)); }
    private static string ParentGroup(string path) => path.Contains('/') ? path[..path.LastIndexOf('/')] : "";
    private void SelectOnly(CatalogRow row)
    {
        if (Bases.SelectedItems.Count > 1) Bases.SelectedItems.Clear();
        Bases.SelectedItem = row;
    }
    private (string Column, bool Descending) sortHeader = ("", false);
    private void UpdateLayoutState()
    {
        var p = State.Catalog.Settings;
        Title = "ВанБаз — " + State.Mode;
        sectionTitle.Text = InHistory ? "История запусков" : "Информационные базы: 1С:Предприятие " + (InLegacy ? "7.7" : "8");
        buttons["LegacyTab"].IsVisible = p.EnableLegacy77;
        buttons["HistoryTab"].IsVisible = p.ShowHistory;
        buttons["ClearSearch"].IsVisible = !string.IsNullOrEmpty(Search.Text);
        foreach (var (key, page) in new[] { ("BasesTab", Section.Bases), ("LegacyTab", Section.Legacy), ("HistoryTab", Section.History) })
            buttons[key].Classes.Set("activeTab", section == page);
        history.IsVisible = historyTools.IsVisible = InHistory;
        Bases.IsVisible = baseTools.IsVisible = treeTools.IsVisible = !InHistory;
        VersionFilter.IsVisible = !InHistory && !InLegacy;
        starterPanel.IsVisible = p.ShowStarter;
        Bases.HeadersVisibility = p.ShowColumnHeaders ? DataGridHeadersVisibility.Column : DataGridHeadersVisibility.None;
        Bases.RowHeight = history.RowHeight = Math.Clamp(Math.Max(p.RowHeight, p.FontSize + 6), 22, 56);
        Bases.FontSize = history.FontSize = Math.Clamp(p.FontSize, 10, 28);
        if (sortHeader != (p.SortColumn, p.SortDescending))
        {
            sortHeader = (p.SortColumn, p.SortDescending);
            string[] titles = { "Наименование", "Платформа", "Дата", "Размер" };
            for (int i = 0; i < titles.Length; i++)
                Bases.Columns[i].Header = titles[i] + (ColumnKeys[i] == p.SortColumn ? p.SortDescending ? " ▾" : " ▴" : "");
        }
        Bases.Columns[1].IsVisible = p.ShowPlatform;
        Bases.Columns[2].IsVisible = p.ShowDate;
        Bases.Columns[3].IsVisible = p.ShowSize;
        double actionWidth = p.ShowLaunchButtonInRow ? 66 : 26;
        if (Bases.Columns[4].Width.Value != actionWidth) Bases.Columns[4].Width = new DataGridLength(actionWidth);
    }

    private void SwitchSection(Section page, string? id = null)
    {
        if (exiting || page == Section.Legacy && !State.Catalog.Settings.EnableLegacy77 || page == Section.History && !State.Catalog.Settings.ShowHistory) return;
        if (page == section && id == null) return;
        section = page;
        favoritesOnly = false;
        Search.Text = "";
        VersionFilter.SelectedIndex = 0;
        Refresh(id);
        if (InHistory) history.Focus();
        else if (Bases.SelectedItem != null) { Bases.ScrollIntoView(Bases.SelectedItem, null); Bases.Focus(); }
    }

    private void RefreshHistory(string term)
    {
        var previous = history.SelectedItem as LaunchRecord;
        var records = State.Catalog.History.Where(r => term.Length == 0 || $"{r.Name} {r.Mode} {r.BaseId}".Contains(term, StringComparison.OrdinalIgnoreCase)).OrderByDescending(h => h.Time).ToArray();
        refreshingRows = true;
        try
        {
            if (history.ItemsSource is not LaunchRecord[] current || !current.SequenceEqual(records)) history.ItemsSource = records;
            history.SelectedItem = records.FirstOrDefault(r => r.BaseId == previous?.BaseId && r.Time == previous.Time) ?? records.FirstOrDefault();
        }
        finally { refreshingRows = false; }
        status.Text = $"История: {records.Length} · Enter — найти базу";
        noResults.Text = term.Length == 0 ? "История запусков пуста" : "По вашему запросу ничего не найдено";
        noResults.IsVisible = records.Length == 0;
    }

    private string? previousClient;
    private void Selection()
    {
        if (!InHistory && Bases.SelectedItems.Count > 1)
        {
            refreshingRows = true;
            try
            {
                foreach (var group in Bases.SelectedItems.OfType<CatalogRow>().Where(r => r.IsGroup).ToArray())
                    Bases.SelectedItems.Remove(group);
            }
            finally { refreshingRows = false; }
        }
        selectedBases = InHistory ? Array.Empty<BaseEntry>() : LaunchBatch.Selection(Bases.SelectedItems.OfType<CatalogRow>().Select(r => r.Entry));
        var entry = Selected;
        string text = entry?.ConnectionDisplay ?? "";
        selectedName.Text = MultipleBases ? $"Выбрано баз: {selectedBases.Length}" : entry?.Name ?? "Выберите информационную базу";
        details.Text = entry == null ? "" : (entry.Description + " " + entry.Notes).Trim();
        if (MultipleBases)
        {
            text = "Enter или F3 — открыть все в 1С:Предприятии";
            if (State.CanEdit) text += selectedBases.Any(b => b.Kind == "Web")
                ? " · Для Конфигуратора снимите выделение с веб-баз" : " · F4 — в Конфигураторе";
            details.Text = string.Join(", ", selectedBases.Select(b => b.Name));
        }
        bool file = entry?.Kind == "File";
        connection.IsVisible = !file;
        if (connection.Text != text) connection.Text = text;
        buttons["OpenFolder"].IsVisible = file;
        if (file && (buttons["OpenFolder"].Content as TextBlock)?.Text != text)
            buttons["OpenFolder"].Content = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTip.SetTip(details, details.Text);
        ToolTip.SetTip(selectedName, selectedName.Text);
        ToolTip.SetTip(connection, text);
        platformStatus.Text = MultipleBases ? $"Выбрано: {selectedBases.Length}" : entry == null ? "Платформ: " + State.Platforms.Count : entry.Version + " · " + entry.Architecture;
        if (entry?.Id != previousId || entry?.Client != previousClient)
        {
            SelectClient(entry?.Client ?? "Авто");
            previousId = entry?.Id; previousClient = entry?.Client;
        }
        UpdateStates();
    }
    private static bool IsLegacyCollapseKey(string group) => group is not ("@all" or "@favorites") && !group.StartsWith("group:", StringComparison.Ordinal);

    private Task ToggleGroup()
    {
        if (InHistory || Bases.SelectedItem is not CatalogRow { IsGroup: true } row) return Task.CompletedTask;
        string key = row.IsSection ? row.SectionKey : "group:" + row.Group;
        State.Change(c =>
        {
            c.Settings.CollapsedGroups.RemoveAll(k => k == key || !row.IsSection && IsLegacyCollapseKey(row.Group) && k == row.Group);
            if (!row.Collapsed) c.Settings.CollapsedGroups.Add(key);
        });
        Refresh();
        return Task.CompletedTask;
    }

    private Task Properties() => RealGroup ? Rename() : EditBase();
    private Task Favorite() => Selected is { } entry ? ToggleFavorite(entry.Id) : Task.CompletedTask;
    private Task JumpFavorites()
    {
        Search.Text = "";
        favoritesOnly = false;
        if (State.Catalog.Settings.CollapsedGroups.Contains("@favorites"))
            State.Change(c => c.Settings.CollapsedGroups.Remove("@favorites"));
        Refresh();
        var header = rows.FirstOrDefault(r => r.SectionKey == "@favorites");
        if (header != null) { SelectOnly(header); Bases.ScrollIntoView(header, null); Bases.Focus(); }
        else status.Text = "В этом разделе пока нет избранных баз.";
        return Task.CompletedTask;
    }
    private Task ToggleFavoritesOnly()
    {
        favoritesOnly = !favoritesOnly;
        Refresh();
        return Task.CompletedTask;
    }
    private Task SetMode(string mode) { if (Program.Startup.LockMode) throw new InvalidOperationException("Режим закреплён параметром --lock-mode."); State.SessionMode = null; State.Change(c => c.Settings.InterfaceMode = mode); Refresh(); return Task.CompletedTask; }
    private Task ToggleFavorite(string id) { State.Change(c => { var b = c.Bases.Single(b => b.Id == id); b.Favorite = !b.Favorite; }); Refresh(id); return Task.CompletedTask; }
    private async Task DoubleClick()
    {
        if (InLegacy || (Selected == null && !MultipleBases)) return;
        if (MultipleBases) { await Launch(false); return; }
        var b = RequireBase(); string action = b.DoubleClickAction;
        if (action == "Свойства") { if (State.CanEdit) await EditBase(); }
        else if (action.Contains("параметр", StringComparison.OrdinalIgnoreCase)) await LaunchParameters(false);
        else if (action == "Предприятие с аутентификацией") await LaunchKey(false, false, true);
        else if (action.Contains("Конфигуратор")) { if (State.CanEdit && b.Kind != "Web") await Launch(true); }
        else await Launch(false);
    }
    private void SelectHistory()
    {
        if (history.SelectedItem is LaunchRecord record) Reveal(record.BaseId);
    }
    private bool Reveal(string id)
    {
        var entry = State.Catalog.Bases.FirstOrDefault(b => b.Id == id);
        if (entry == null || entry.Version == "7.7" && !State.Catalog.Settings.EnableLegacy77) return false;
        SwitchSection(entry.Version == "7.7" ? Section.Legacy : Section.Bases, id);
        if (Selected?.Id != id)
        {
            var ancestors = Parents(entry.Group).ToArray();
            State.Change(c => c.Settings.CollapsedGroups.RemoveAll(k => k == "@all" || ancestors.Any(g => k == "group:" + g || IsLegacyCollapseKey(g) && k == g)));
            Refresh(id);
        }
        if (Selected?.Id != id) return false;
        Bases.ScrollIntoView(Bases.SelectedItem, null); Bases.Focus(); return true;
    }
    private Task LaunchById(string id, bool designer)
    {
        if (!Reveal(id) || InLegacy) throw new InvalidOperationException("Не найдена доступная регистрация 1С 8 для запуска.");
        return Launch(designer);
    }
    private async Task KeyPressed(KeyEventArgs e)
    {
        if (e.Handled || VersionFilter.IsDropDownOpen) return;
        if (busy)
        {
            // Keep the first Enter during discovery. Never let the grid move to another row instead.
            if (!startupScan.IsCompleted && e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None &&
                !InHistory && Bases.IsKeyboardFocusWithin && e.Source is not Button && Selected != null)
            {
                e.Handled = true;
                pendingEnter = Selected;
            }
            return;
        }
        if (e.Source is Control origin && origin.GetVisualAncestors().Prepend(origin).Any(c => c is MenuItem or Avalonia.Controls.ContextMenu)) return;
        bool control = e.KeyModifiers.HasFlag(KeyModifiers.Control), shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift), alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        if (e.Key == Key.M && e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Alt)
        {
            e.Handled = true; await Run(NextMonitor); return;
        }
        if (e.Key == Key.P && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Alt))
        {
            e.Handled = true; await Run(LockWindow); return;
        }
        if (e.Key == Key.F && control) { Search.Focus(); Search.SelectAll(); e.Handled = true; return; }
        if (e.Key == Key.Escape)
        {
            if (!string.IsNullOrEmpty(Search.Text)) Search.Text = "";
            else if (VersionFilter.SelectedIndex != 0) VersionFilter.SelectedIndex = 0;
            else if (favoritesOnly) await ToggleFavoritesOnly();
            else if (State.Catalog.Settings.EscapeToTray && TrayConfirmed) HideToTray();
            e.Handled = true; return;
        }
        bool typing = Search.IsKeyboardFocusWithin || connection.IsKeyboardFocusWithin;
        bool inList = Bases.IsKeyboardFocusWithin && e.Source is not Button;
        bool plain = e.KeyModifiers == KeyModifiers.None;
        if (typing && e.Key is not (Key.F1 or Key.F3 or Key.F4 or Key.F5 or Key.F6 or Key.F9 or Key.F10 or Key.F11 or Key.F12) && !(control && e.Key == Key.J)) return;
        Func<Task>? action = e.Key switch
        {
            Key.F1 => Help,
            Key.F10 when alt => ServiceMenu,
            Key.F11 when alt => SystemMenu,
            Key.F11 when shift && State.CanEdit && Selected?.Kind == "File" => () => EditBase(true),
            Key.F12 when shift && Selected?.Kind == "File" => OpenBaseFolder,
            Key.F3 when !alt && buttons["Enterprise"].IsEnabled => () => LaunchKey(false, control, shift),
            Key.F4 when buttons["Designer"].IsEnabled && !alt => () => LaunchKey(true, control, shift),
            Key.F5 => InHistory ? () => Done(() => Refresh()) : RefreshSources,
            Key.F6 when State.CanEdit => Settings,
            Key.F9 when alt && State.CanEdit => Configurations,
            Key.L when control && State.CanEdit => Snapshots,
            Key.Enter when InHistory && history.IsKeyboardFocusWithin && plain => () => Done(SelectHistory),
            _ when InHistory => null,
            Key.F2 when buttons["Properties"].IsEnabled => Rename,
            Key.F8 when Selected != null => Favorite,
            Key.F9 when buttons["Release"].IsEnabled => CheckRelease,
            Key.F11 when !shift && !control => () => ExpandGroups(true),
            Key.F12 when !shift && !control && !alt => () => ExpandGroups(false),
            Key.Up when inList && alt && State.CanEdit => () => MoveRow(-1),
            Key.Down when inList && alt && State.CanEdit => () => MoveRow(1),
            Key.Left or Key.Right when plain && inList && Bases.SelectedItem is CatalogRow { IsGroup: true } row && row.Collapsed == (e.Key == Key.Right) => ToggleGroup,
            Key.Insert when control && State.CanEdit => AddGroup,
            Key.Insert when shift && State.CanEdit && Selected != null => Duplicate,
            Key.Insert when plain && State.CanEdit => AddBase,
            Key.Delete when plain && inList && buttons["Delete"].IsEnabled => Delete,
            Key.Enter when alt && buttons["Properties"].IsEnabled => Properties,
            Key.Enter when plain && inList && Bases.SelectedItem is CatalogRow { IsGroup: true } => ToggleGroup,
            Key.Enter when inList && (plain || control && MultipleBases) && buttons["Enterprise"].IsEnabled => () => Launch(false),
            Key.J when control => JumpFavorites,
            _ => null
        };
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
    private void MinimizeWindow()
    {
        // A window manager may ignore the minimize request and never raise WindowStateChanged.
        if (State.Catalog.Settings.MinimizeToTray && TrayConfirmed) HideToTray();
        else WindowState = WindowState.Minimized;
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
        bool restoring = hidingToTray || !IsVisible || WindowState == WindowState.Minimized;
        CancelTrayHide();
        var state = restoreState;
        Show(); WindowState = state; Activate(); UpdateStates();
        if (restoring) ScrollToSelection(focusList: true);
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
    private Task Help() => ShowKeys(this);
    private static Task ShowKeys(Window owner) => Dialog.Info(owner, "Клавиши ВанБаз", """
        Alt+F10 — Сервис, в том числе внешние команды и помощь
        Сервис → Окно → Свернуть в трей — скрыть окно после подтверждения значка в F6 → Общие
        В разделе «Общие» сворачивание, крестик, Escape и действие после запуска базы настраиваются отдельно.
        Alt+F11 — системное меню, перезапуск, выбор монитора
        Ctrl+M или Alt+M — следующий монитор
        Ctrl+Alt+P — временная блокировка окна ВанБаз
        F6 — настройки списка, цветов, запуска и трея
        F11 / F12 — свернуть / развернуть группы
        Ctrl+F — поиск, Escape — снять отбор
        F5 — перечитать список или обновить историю
        F8 — добавить в избранное или убрать из него
        Ctrl+J — перейти к избранному, «Сервис → Только избранные» — отобрать избранные базы
        Ctrl+L — снимки каталога
        Правый щелчок по заголовку — выбор колонок и сохранение порядка
        Ctrl+колесо — размер шрифта списка

        Ctrl+щелчок — добавить базу к выделению или снять выделение
        Enter или F3 — запустить выбранные базы в 1С:Предприятии
        F4 — открыть в Конфигураторе, если нет веб-баз
        Ctrl+F3 / Ctrl+F4 — параметры на один запуск для одной базы
        Shift+F3 / Shift+F4 — запросить вход в 1С для одной базы
        В истории Enter находит базу в каталоге.

        При запуске ВанБаз выделяет базу, выбранную при выходе. Стрелки ↑ и ↓ меняют выделение, Enter запускает 1С:Предприятие.
        Alt+Enter — свойства, раздел «Подключение» для адреса базы
        В разделе «Аутентификация» включите для Конфигуратора «Как в 1С:Предприятии», чтобы использовать одни данные для входа. Пароль действует до закрытия ВанБаз.
        Shift+F11 — изменить каталог файловой базы в свойствах
        Shift+F12 — открыть каталог файловой базы
        Insert / Ctrl+Insert — добавить базу / группу
        Shift+Insert — дублировать базу
        F2 — переименовать
        Delete — удалить регистрацию
        F9 — проверить релиз
        Alt+F9 — конфигурации и релизы

        В настройках «Применить» сохраняет изменения. При переходе в режим «Пользователь» окно закроется.
        В разделе «Общие» можно задать действие двойного щелчка для новых баз или сразу для всех.
        В разделе «Оформление» можно выбрать цвет шрифта для версий 8.1–8.5.
        Конфигуратор, настройки и изменение свойств доступны в режимах «Специалист» и «Разработчик».
        Клиент 1С и внешние инструменты устанавливаются отдельно. Трей зависит от поддержки StatusNotifierItem/AppIndicator в окружении Linux.
        """);
}
