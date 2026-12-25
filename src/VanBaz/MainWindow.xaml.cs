using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace VanBaz;

public partial class MainWindow : Window
{
    private readonly CatalogStore store;
    private Catalog catalog;
    private readonly bool isolatedSession;
    private readonly HashSet<string> collapsed = new();
    private PlatformInventory platformInventory = new();
    private Task? platformRefresh;
    private Task startupLists = Task.CompletedTask;
    private BaseEntry? pendingEnter;
    private List<PlatformInfo> platforms => platformInventory.Platforms;
    private readonly Dictionary<string, (string Date, string Size, long? Bytes, DateTime? Modified)> metadata = new();
    private bool ready;
    private bool scanning;
    private bool rebuildingSelection;
    private readonly System.Collections.ObjectModel.ObservableCollection<ListRow> displayedRows = new();
    private BaseEntry[] selectedBases = Array.Empty<BaseEntry>();
    private bool MultipleBases => IsBaseView && selectedBases.Length > 1;
    private BaseEntry? Selected => IsBaseView ? (selectedBases.Length == 1 ? selectedBases[0] : null) : HistoryTab.IsChecked == true && HistoryGrid.SelectedItem is LaunchRecord r ? catalog.Bases.FirstOrDefault(b => b.Id == r.BaseId) : null;

    public MainWindow(CatalogStore store, Catalog catalog, StartupOptions? options = null, bool useOfficialLists = false)
        : this(store, catalog, false, options, useOfficialLists) { }

    // Test harnesses can suppress external actions without a user-facing mode.
    internal MainWindow(CatalogStore store, Catalog catalog, bool isolatedSession, StartupOptions? options = null, bool useOfficialLists = false)
    {
        this.store = store; this.catalog = catalog; this.isolatedSession = isolatedSession; this.useOfficialLists = useOfficialLists && !isolatedSession; modeOverride = options?.Mode; modeLocked = options?.LockMode == true;
        InitializeComponent();
        BasesGrid.ItemsSource = displayedRows;
        SearchBox.ToolTip = "Поиск по имени, ID, группе и подключению · Ctrl+F";
        VersionFilter.ItemsSource = new[] { "Все", "8.1", "8.2", "8.3", "8.4", "8.5" };
        VersionFilter.SelectedIndex = 0;
        if (catalog.PrepareStartupSelection()?.Version == "7.7") LegacyTab.IsChecked = true;
        ready = true;
        foreach (var key in catalog.Settings.CollapsedGroups) collapsed.Add(key);
        ApplyPreferences(true);
        InitializeTray();
        InitializeInteraction(); InitializeColumns();
        Loaded += async (_, _) =>
        {
            ApplyStartupDisplay();
            if (catalog.Settings.StartMinimized) WindowState = WindowState.Minimized;
            ApplyDesktopSettings();
            ScrollToSelection(focusList: true);
            CheckPendingRecovery();
            int previousIndex = BasesGrid.SelectedIndex;
            startupLists = RefreshOfficialListsAsync();
            await startupLists;
            if (BasesGrid.SelectedIndex != previousIndex)
                ScrollToSelection(focusList: previousIndex < 0);
            if (pendingEnter is { } requested)
            {
                pendingEnter = null;
                if (IsActive && BasesGrid.IsKeyboardFocusWithin && CanLaunchSelection &&
                    Selected is { } current && current.Id == requested.Id && current.ConnectionDisplay == requested.ConnectionDisplay)
                    Launch(false);
            }
            previousIndex = BasesGrid.SelectedIndex;
            await RefreshMetadata();
            if (BasesGrid.SelectedIndex != previousIndex && (BasesGrid.IsKeyboardFocusWithin || Selected?.Id == catalog.Settings.SelectedId))
                ScrollToSelection();
            await CheckAppUpdateOnStartup();
        };
        Closed += (_, _) => { platformInventory.Cancel(); hotkeys?.Dispose(); };
    }

    private void ScrollToSelection(bool focusList = false)
    {
        if (!IsBaseView) return;
        // Wait for row virtualization. A later metadata refresh must not steal focus from search.
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsVisible || WindowState == WindowState.Minimized || !IsBaseView || locked) return;
            var row = BasesGrid.SelectedItem as ListRow;
            var column = BasesGrid.Columns[0];
            if (row != null) BasesGrid.ScrollIntoView(row, column);
            if ((!focusList && !BasesGrid.IsKeyboardFocusWithin) || SearchBox.IsKeyboardFocusWithin ||
                SelectedConnection.IsKeyboardFocusWithin || VersionFilter.IsKeyboardFocusWithin ||
                OwnedWindows.Cast<Window>().Any(w => w.IsVisible)) return;
            if (row == null) { FocusManager.SetFocusedElement(this, BasesGrid); return; }

            // WPF navigates from the focused cell. Realize the saved row even outside the first viewport.
            BasesGrid.CurrentCell = new DataGridCellInfo(row, column);
            BasesGrid.UpdateLayout();
            DependencyObject? target = column.GetCellContent(row);
            while (target != null && target is not DataGridCell) target = VisualTreeHelper.GetParent(target);
            FocusManager.SetFocusedElement(this, target is DataGridCell cell ? cell : BasesGrid);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void BuildRows(string? selectId = null)
    {
        if (!ready) return;
        bool explicitTarget = selectId != null;
        var keep = selectId == null && BasesGrid.SelectedItems.Count > 1
            ? BasesGrid.SelectedItems.OfType<ListRow>().Where(r => r.Entry != null).Select(r => (r.Entry!.Id, r.Icon == "★")).ToHashSet()
            : null;
        var current = BasesGrid.SelectedItem as ListRow;
        string? selectGroup = !explicitTarget && current is { IsGroup: true } ? current.GroupKey : null;
        bool fromList = explicitTarget ? !IsLoaded && catalog.Settings.SelectedInFavorites == false
            : current is { Entry: not null, Icon: not "★" };
        selectId ??= current?.Entry?.Id;
        var term = SearchBox.Text.Trim();
        if (!IsBaseView)
        {
            RefreshHistory(term);
            EmptyPanel.Visibility = Visibility.Collapsed;
            NoResults.Visibility = Visible(term.Length > 0 && HistoryGrid.Items.Count == 0);
            StatusText.Text = $"История: {HistoryGrid.Items.Count} · Enter — найти базу";
            UpdateSelection();
            return;
        }
        bool legacy = LegacyTab.IsChecked == true;
        var version = !legacy && VersionFilter.SelectedIndex > 0 ? (string)VersionFilter.SelectedItem : "";
        var filtered = catalog.Bases.Where(b => (legacy ? b.Version == "7.7" : b.Version != "7.7") && (version.Length == 0 || b.Version == version || b.Version.StartsWith(version + ".")) &&
            (term.Length == 0 || (b.Name + " " + b.Id + " " + b.Group + " " + b.Location + " " + b.Notes + " " + b.Description).Contains(term, StringComparison.CurrentCultureIgnoreCase))).ToList();
        var rows = new List<ListRow>(filtered.Count + catalog.Groups.Count + 2);
        var groups = catalog.Groups.ToLookup(g => g.Path);
        var colors = new Dictionary<(string Color, string Background), string>();
        string Readable(string color, string background = "ThemeSurface")
        {
            if (!colors.TryGetValue((color, background), out var value))
                colors[(color, background)] = value = ThemeService.Readable(color, background);
            return value;
        }
        void AddHeader(string title, string key, int count, int indent = 0)
        {
            string color = key.StartsWith("group:") ? groups[key[6..]].FirstOrDefault()?.Color ?? "#287EB0" : "#287EB0";
            rows.Add(new() { IsGroup = true, Name = title + (catalog.Settings.ShowCounts ? "   [" + count + "]" : ""), GroupKey = key, Icon = collapsed.Contains(key) && term.Length == 0 ? "▸" : "▾", Indent = indent, Foreground = Readable(color, "ThemeGroup") });
        }
        void AddBase(BaseEntry b, int indent = 17, bool favorite = false)
        {
            bool checkedFile = metadata.TryGetValue(b.Id, out var meta);
            rows.Add(new() { Entry = b, Name = b.Name, Icon = favorite ? "★" : b.Kind switch { "Server" => "▥", "Web" => "◎", _ => "▪" },
                Date = meta.Date ?? "", Size = meta.Size ?? "", Indent = indent, Hint = b.Location, MissingBold = checkedFile && meta.Size == "" && catalog.Settings.CheckExistence && catalog.Settings.MissingBold, MissingItalic = checkedFile && meta.Size == "" && catalog.Settings.CheckExistence && catalog.Settings.MissingItalic, MissingStrike = checkedFile && meta.Size == "" && catalog.Settings.CheckExistence && catalog.Settings.MissingStrike,
                Version = b.Version.Length == 0 ? "Авто" : b.Version, FavoriteGlyph = b.Favorite ? "★" : "☆",
                Foreground = Readable(ListEntryColor(b, favorite, checkedFile && meta.Size == "" && catalog.Settings.CheckExistence)) });
        }
        var favorites = filtered.Where(b => b.Favorite).ToList();
        if (favorites.Count > 0)
        {
            AddHeader("ИЗБРАННОЕ", "@favorites", favorites.Count);
            if (!collapsed.Contains("@favorites") || term.Length > 0) foreach (var b in SortEntries(favorites)) AddBase(b, 17, true);
        }
        if (filtered.Count > 0 || catalog.Groups.Count > 0)
        {
            AddHeader("ИНФОРМАЦИОННЫЕ БАЗЫ", "@all", filtered.Count);
            if (!collapsed.Contains("@all") || term.Length > 0)
            {
                var byGroup = filtered.ToLookup(b => b.Group, StringComparer.OrdinalIgnoreCase);
                var allGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var path in catalog.Groups.Select(g => g.Path).Concat(byGroup.Select(group => group.Key)))
                {
                    string prefix = "";
                    foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries)) { prefix = prefix.Length == 0 ? part : prefix + "/" + part; allGroups.Add(prefix); }
                }
                var totals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var group in byGroup)
                {
                    int count = group.Count();
                    for (var path = group.Key; path.Length > 0; path = ParentGroup(path))
                        totals[path] = totals.GetValueOrDefault(path) + count;
                }
                var subgroups = allGroups.Where(g => term.Length == 0 && version.Length == 0 && !legacy || totals.ContainsKey(g))
                    .ToLookup(ParentGroup, StringComparer.OrdinalIgnoreCase);
                void Children(string parent, int depth)
                {
                    var children = catalog.Settings.Alphabetical ? subgroups[parent].OrderBy(g => g, StringComparer.CurrentCultureIgnoreCase) : subgroups[parent].OrderBy(g => groups[g].FirstOrDefault()?.Order ?? 0);
                    var bases = SortEntries(byGroup[parent]);
                    void AddEntries() { foreach (var b in bases) AddBase(b, 16 + depth * 17); }
                    if (!catalog.Settings.GroupsFirst) AddEntries();
                    foreach (var group in children)
                    {
                        var key = "group:" + group;
                        AddHeader(group.Split('/').Last(), key, totals.GetValueOrDefault(group), 7 + depth * 17);
                        if (!collapsed.Contains(key) || term.Length > 0) Children(group, depth + 1);
                    }
                    if (catalog.Settings.GroupsFirst) AddEntries();
                }
                Children("", 0);
            }
        }
        UpdateSortArrows();
        rebuildingSelection = true;
        try
        {
            // Reuse realized cells. Selection follows registrations, never their old positions.
            if (explicitTarget || BasesGrid.SelectedItems.Count == 0 || displayedRows.Count != rows.Count ||
                !displayedRows.Zip(rows).All(p => p.First.SameDisplay(p.Second)))
            {
                BasesGrid.UnselectAll();
                while (displayedRows.Count > rows.Count) displayedRows.RemoveAt(displayedRows.Count - 1);
                for (int i = 0; i < displayedRows.Count; i++) displayedRows[i].UpdateFrom(rows[i]);
                for (int i = displayedRows.Count; i < rows.Count; i++) displayedRows.Add(rows[i]);
                if (keep != null)
                    foreach (var row in displayedRows.Where(r => r.Entry != null && keep.Contains((r.Entry.Id, r.Icon == "★"))))
                        BasesGrid.SelectedItems.Add(row);
                if (BasesGrid.SelectedItems.Count == 0)
                    BasesGrid.SelectedItem = (fromList ? displayedRows.FirstOrDefault(r => r.Entry?.Id == selectId && r.Icon != "★") : null)
                        ?? (selectId == null ? null : displayedRows.FirstOrDefault(r => r.Entry?.Id == selectId))
                        ?? (selectGroup == null ? null : displayedRows.FirstOrDefault(r => r.GroupKey == selectGroup))
                        ?? displayedRows.FirstOrDefault(r => r.Entry != null);
            }
        }
        finally { rebuildingSelection = false; }
        int total = catalog.Bases.Count(b => legacy ? b.Version == "7.7" : b.Version != "7.7");
        EmptyPanel.Visibility = Visible(total == 0 && term.Length == 0);
        NoResults.Visibility = Visible(term.Length > 0 && filtered.Count == 0);
        StatusText.Text = $"Баз: {total} · найдено: {filtered.Count}  |  Ctrl+щелчок — выбрать несколько баз";
        UpdateSelection();
    }

    private void RefreshHistory(string term)
    {
        var historySelection = HistoryGrid.SelectedItem;
        var records = catalog.History.Where(h => term.Length == 0 || (h.Name + " " + h.Mode + " " + h.BaseId).Contains(term, StringComparison.CurrentCultureIgnoreCase)).OrderByDescending(h => h.Time).ToList();
        if (HistoryGrid.ItemsSource is List<LaunchRecord> current && current.SequenceEqual(records)) return;
        HistoryGrid.ItemsSource = records;
        HistoryGrid.SelectedItem = historySelection;
    }

    private async Task RefreshMetadata()
    {
        if (scanning) return;
        scanning = true; UpdateActionStates();
        var entries = catalog.Bases.Where(b => b.Kind == "File").Select(b => (b.Id, b.Location, b.Version)).ToArray();
        try
        {
            var result = await Task.Run(() =>
            {
                var found = new Dictionary<string, (string, string, long?, DateTime?)>();
                foreach (var b in entries)
                {
                    try
                    {
                        // Do not block UI or probe network drives just to populate a list.
                        var root = Path.GetPathRoot(b.Location);
                        if (string.IsNullOrEmpty(root) || b.Location.StartsWith(@"\\") || new DriveInfo(root).DriveType != DriveType.Fixed) continue;
                        var file = new FileInfo(Path.Combine(b.Location, b.Version == "7.7" ? "1Cv7.MD" : "1Cv8.1CD"));
                        found[b.Id] = file.Exists ? (file.LastWriteTime.ToString("dd.MM.yy"), FormatSize(file.Length), file.Length, file.LastWriteTime) : ("", "", null, null);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
                }
                return found;
            });
            if (metadata.Count == result.Count && result.All(p => metadata.TryGetValue(p.Key, out var old) && old == p.Value)) return;
            metadata.Clear();
            foreach (var item in result) metadata[item.Key] = item.Value;
            BuildRows();
        }
        finally { scanning = false; UpdateActionStates(); }
    }
    private static string FormatSize(long length) => length >= 1024L*1024*1024 ? (length / (1024d*1024*1024)).ToString("0.##") + " ГБ" : (length / (1024d*1024)).ToString("0.#") + " МБ";
    private void UpdateSelection()
    {
        selectedBases = LaunchBatch.Selection(BasesGrid.SelectedItems.OfType<ListRow>().Select(r => r.Entry));
        bool highlight = catalog.Settings.CellHighlight && BasesGrid.SelectedItems.Count <= 1;
        if ((bool)BasesGrid.GetValue(CellHighlightProperty) != highlight) BasesGrid.SetValue(CellHighlightProperty, highlight);
        var b = Selected;
        SelectedName.Text = MultipleBases ? $"Выбрано баз: {selectedBases.Length}" : b?.Name ?? "Выберите информационную базу";
        SelectedNotes.Text = MultipleBases ? string.Join(", ", selectedBases.Select(x => x.Name)) : b == null ? "" : (b.Description + " " + b.Notes).Trim();
        var connection = b?.ConnectionDisplay ?? "";
        var text = connection;
        if (MultipleBases)
        {
            text = "Enter или F3 — открыть все в 1С:Предприятии";
            if (InterfaceMode != "Пользователь") text += selectedBases.Any(x => x.Kind == "Web")
                ? " · Для Конфигуратора снимите выделение с веб-баз" : " · F4 — в Конфигураторе";
        }
        SelectedConnection.Text = text;
        bool fileLink = b?.Kind == "File";
        ConnectionLink.Content = connection;
        ConnectionLink.Visibility = fileLink ? Visibility.Visible : Visibility.Collapsed;
        SelectedConnection.Visibility = fileLink ? Visibility.Collapsed : Visibility.Visible;
        ConnectionLink.IsEnabled = fileLink && !locked;
        ConnectionLink.ToolTip = "Открыть каталог (Shift+F12)\n" + b?.Location;
        if (b != null) lastSelectedBaseId = b.Id;
        SelectedName.ToolTip = b?.Name; SelectedNotes.ToolTip = SelectedNotes.Text; SelectedConnection.ToolTip = SelectedConnection.Text;
        UpdateActionStates();
        PlatformStatus.Text = MultipleBases ? $"Выбрано: {selectedBases.Length}" : b == null ? "Платформ: " + platforms.Count : b.Version + " · " + b.Architecture;
        if (b != null && sessionBaseId != b.Id)
        {
            sessionBaseId = b.Id;
            ThinMode.IsChecked = b.Client == "Тонкий клиент";
            ThickMode.IsChecked = b.Client == "Толстый клиент";
            AutoMode.IsChecked = b.Client == "Авто";
            OrdinaryMode.IsChecked = b.Client == "Обычный режим";
        }
    }
    private bool Commit(Action mutation)
    {
        var old = catalog.Copy();
        try
        {
            if (HasPendingCatalogRecovery()) throw new IOException("Сначала завершите восстановление прерванного согласования в меню сервиса. Каталог сохранён без новых изменений.");
            mutation();
            if (useOfficialLists && OfficialListSession.HasOfficialChanges(old, catalog))
            {
                if (officialLists == null) throw new InvalidOperationException("Штатный список ещё не прочитан или недоступен. Нажмите F5. Личные настройки можно сохранять независимо.");
                catalog = officialLists.SaveChanges(old, catalog, store);
                StatusText.Text = officialLists.Warning ?? "Изменения сохранены в списке 1С. Личные настройки остаются в ВанБаз.";
            }
            else store.Save(catalog);
            BuildRows(); return true;
        }
        catch (Exception ex) { catalog = old; BuildRows(); Error("Изменение не сохранено", ex); return false; }
    }
    internal ProcessStartInfo FailureRestartPlan() => RestartPlan.Create(Path.Combine(AppContext.BaseDirectory, "VanBaz.exe"), store.Folder, InterfaceMode, modeLocked);
    private void Error(string title, Exception ex, bool applicationActions = true)
    {
        var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? this;
        string action = ErrorDialog.Present(title, ex, owner, applicationActions && owner == this && Enabled("idle") && !isolatedSession);
        if (action == "restart") Restart_Click(this, new RoutedEventArgs());
        else if (action == "exit") { exitRequested = true; Close(); }
    }
    private void Edit(BaseEntry? entry, int section = 0)
    {
        if (!AllowTools()) return;
        var dialog = new BaseEditor(entry?.Copy() ?? new BaseEntry { Group = SelectedGroupPath, Version = catalog.Settings.DefaultVersion, Location = catalog.Settings.DefaultFolder }, platforms, catalog.Bases.Select(b => b.Group).Concat(catalog.Groups.Select(g => g.Path)).Distinct().ToList(), catalog.Configurations, allowLock: !isolatedSession && entry != null, enableLegacy77: catalog.Settings.EnableLegacy77, examples: CreateParameterExamples(), metadataReader: ReadConfigurationMetadata) { Owner = this };
        if (entry == null || !catalog.Bases.Any(b => b.Id == entry.Id)) dialog.UseNewNamePolicy(catalog.Settings);
        dialog.SelectSection(section);
        if (entry != null && officialLists?.IsCommon(entry.Id) == true) dialog.UseCommonSource();
        dialog.ApplyChanges = () =>
        {
            bool saved = Commit(() =>
            {
                var value = dialog.Result.Copy();
                int index = catalog.Bases.FindIndex(b => b.Id == value.Id);
                if (index < 0) catalog.Bases.Add(value); else catalog.Bases[index] = value;
            });
            if (saved) SelectBase(dialog.Result.Id);
            return saved;
        };
        dialog.ShowDialog();
    }
    private string CurrentClient => ThinMode.IsChecked == true ? "Тонкий клиент" : ThickMode.IsChecked == true ? "Толстый клиент" : OrdinaryMode.IsChecked == true ? "Обычный режим" : "Авто";
    private async void Launch(bool designer, BaseEntry? temporary = null, string? clientOverride = null, bool clearLogin = false, bool administrator = false)
        => await LaunchAsync(designer, temporary, clientOverride, clearLogin, administrator);
    private async Task LaunchAsync(bool designer, BaseEntry? temporary = null, string? clientOverride = null, bool clearLogin = false, bool administrator = false)
    {
        if (locked || designer && !AllowTools()) return;
        if (operations.Count > 0) { MessageBox.Show("Дождитесь завершения операции с базой."); return; }
        var targets = IsBaseView ? selectedBases : Selected is { } single ? new[] { single } : Array.Empty<BaseEntry>();
        if (targets.Length == 0 || isolatedSession || temporary != null && targets.Length > 1) return;
        if (!catalog.Settings.EnableLegacy77 && targets.Any(b => (temporary ?? b).Version == "7.7")) return;
        if (designer && targets.Any(b => b.Kind == "Web")) return;
        string launchKey = string.Join(",", targets.Select(b => b.Id)) + ":" + designer;
        if (launchKey == lastLaunchKey && DateTime.UtcNow - lastLaunchClick < TimeSpan.FromMilliseconds(700)) return;
        lastLaunchKey = launchKey; lastLaunchClick = DateTime.UtcNow;
        string client = clientOverride ?? (targets.Length > 1 ? "Авто" : CurrentClient);
        string op = "launch:" + launchKey;
        operations.Add(op); UpdateActionStates();
        try
        {
            var batch = await LaunchBatch.RunAsync(targets, designer, b =>
                StartClientAsync(b, designer, temporary, client, clearLogin, administrator));
            int count = batch.Started.Count;
            if (count > 0 && !Commit(() => batch.Record(catalog))) return;
            if (targets.Length > 1)
            {
                StatusText.Text = $"Запущено баз: {count} из {targets.Length}";
                if (batch.Errors.Length > 0) FormDialog.ShowText(this, "Не удалось запустить некоторые базы", batch.Errors);
            }
            else if (count > 0)
            {
                NotifyClientStarted(targets[0], designer);
                StatusText.Text = "Создан процесс " + batch.Started[0].ProcessId + " · " + targets[0].Name;
            }
            if (count != targets.Length) return;
            switch (catalog.Settings.AfterLaunchAction.StartsWith("Закрыть ", StringComparison.Ordinal) ? "Закрыть ВанБаз" : catalog.Settings.AfterLaunchAction)
            {
                case "Свернуть в панель задач": WindowState = WindowState.Minimized; break;
                case "Свернуть в трей": HideToTray(); break;
                case "Закрыть ВанБаз": operations.Remove(op); exitRequested = true; Close(); break;
            }
        }
        catch (Exception ex) { Error("Не удалось запустить 1С", ex); }
        finally { operations.Remove(op); if (!exitRequested) UpdateActionStates(); }
    }

    private async Task<Process?> StartClientAsync(BaseEntry b, bool designer, BaseEntry? temporary, string client, bool clearLogin, bool administrator)
    {
        if (!ConfirmRepeatedLaunch(b, designer)) return null;
        var launch = (temporary ?? b).Copy();
        if (clearLogin) { launch.EnterpriseLogin = launch.DesignerLogin = false; launch.EnterpriseSecret = launch.DesignerSecret = ""; launch.WindowsAuthentication = "Нет"; }
        if (administrator) launch.RunAsAdmin = true;
        // A shortcut can arrive before asynchronous startup discovery finishes.
        if (launch.Version != "7.7" && launch.Executable.Length == 0 && platformRefresh is { IsCompleted: false } search)
        {
            StatusText.Text = "Ожидание поиска платформ…";
            try { await search.WaitAsync(TimeSpan.FromSeconds(10)); }
            catch (TimeoutException) { throw new IOException("Поиск платформ ещё выполняется. Повторите запуск после его завершения или закрепите нужный EXE в свойствах базы."); }
        }
        var available = platforms.ToList();
        if (catalog.Settings.ConnectionMode == "/IBName" && launch.Version != "7.7")
        {
            if (catalog.Bases.Count(item => item.Name.Equals(launch.Name, StringComparison.OrdinalIgnoreCase)) != 1) throw new InvalidOperationException("В каталоге несколько баз с этим именем. Выберите /IBConnectionString или прямой путь в настройках запуска.");
            var session = await Task.Run(() => OfficialListSession.Load()).WaitAsync(TimeSpan.FromSeconds(15)); session.ValidateLaunchName(launch);
        }
        if (!ChooseConnectionSpeed(launch)) return null;
        var starter = platformInventory.Starter;
        string mode = catalog.Settings.ConnectionMode;
        var plan = await Task.Run(() => LaunchService.Build(launch, designer, client, available, connectionMode: mode, starter: starter));
        if (launch.Kind == "Server" && launch.CheckServerAgent)
        {
            AgentVersionResult check;
            try { check = await Task.Run(() => ServerVersionProbe.Evaluate(launch, System.Diagnostics.FileVersionInfo.GetVersionInfo(plan.FileName).FileVersion ?? "", ServerServices.Read(), Environment.MachineName)).WaitAsync(TimeSpan.FromSeconds(10)); }
            catch (Exception ex) { check = new(false, false, "Проверка агента не выполнена: " + ex.Message); }
            if (!check.Compatible && MessageBox.Show(this, check.Message + "\n\nПродолжить запуск без подтверждения совместимости?", "Версия агента сервера", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return null;
        }
        return await Task.Run(() => LaunchService.Start(plan));
    }

    private void Add_Click(object sender, RoutedEventArgs e) => AddBase();
    private void Edit_Click(object sender, RoutedEventArgs e) { if (Selected is { } b) Edit(b); else RenameGroup_Click(sender, e); }
    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (!IsBaseView || !AllowTools()) return;
        if (Selected is not { } b) { if (IsRealGroup) DeleteGroup(); return; }
        if (b.DisallowDelete) { MessageBox.Show("Удаление записи запрещено в свойствах базы.", "ВанБаз"); return; }
        DeleteBaseFile(b);
    }
    private void Favorite_Click(object sender, RoutedEventArgs e) { if (!locked && operations.Count == 0 && Selected is { } b) Commit(() => b.Favorite = !b.Favorite); }
    private void Import_Click(object sender, RoutedEventArgs e)
    {
        if (!AllowTools()) return;
        var dialog = new OpenFileDialog { Title = "Импорт списка информационных баз", Filter = "Список 1С (*.v8i)|*.v8i|Все файлы|*.*", Multiselect = true };
        string initial = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "1C", "1CEStart");
        if (Directory.Exists(initial)) dialog.InitialDirectory = initial;
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var imports = dialog.FileNames.Select(V8iImporter.Read).ToList();
            int added = 0;
            if (!Commit(() => { foreach (var result in imports) added += V8iImporter.Merge(catalog, result); })) return;
            MessageBox.Show($"Добавлено: {added}\nПовторных подключений: {imports.Sum(i => i.Entries.Count) - added}\nГрупп в файлах: {imports.Sum(i => i.Groups.Count)}\nНеподдерживаемых записей: {imports.Sum(i => i.Skipped)}", "Импорт списка", MessageBoxButton.OK, MessageBoxImage.Information);
            _ = RefreshMetadata();
        }
        catch (Exception ex) { Error("Ошибка импорта", ex); }
    }
    private void Enterprise_Click(object sender, RoutedEventArgs e) => Launch(false);
    private void Designer_Click(object sender, RoutedEventArgs e) => Launch(true);
    private void Preview_Click(object sender, RoutedEventArgs e)
    {
        ShowLaunchPreview(false);
    }
    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (operations.Count > 0) return;
        string op = "platform-refresh:" + Guid.NewGuid(); operations.Add(op);
        try { await RefreshPlatformsAsync(); await RefreshMetadata(); await RefreshOfficialListsAsync(); }
        catch (Exception ex) { Error("Обновление платформ", ex); }
        finally { operations.Remove(op); }
    }
    private async Task RefreshPlatformsAsync(PlatformScan? prepared = null)
    {
        try
        {
            var pending = platformInventory.RefreshAsync(catalog.Settings, prepared); platformRefresh = pending;
            var scan = await pending;
            if (scan != null) StatusText.Text = "Доступно платформ: " + platforms.Count + (scan.Errors.Count == 0 ? "" : ". Часть каталогов недоступна: " + string.Join("; ", scan.Errors.Take(3)));
        }
        catch (Exception ex) { StatusText.Text = "Поиск платформ: " + ex.Message; }
    }
    private void DataFolder_Click(object sender, RoutedEventArgs e)
    {
        try { Directory.CreateDirectory(store.Folder); Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { store.Folder }, UseShellExecute = false }); }
        catch (Exception ex) { Error("Папка каталога", ex); }
    }
    private void Expand_Click(object sender, RoutedEventArgs e) { collapsed.Clear(); BuildRows(); }
    private void Collapse_Click(object sender, RoutedEventArgs e) { foreach (var row in ((IEnumerable<ListRow>)BasesGrid.ItemsSource).Where(r => r.IsGroup)) collapsed.Add(row.GroupKey); BuildRows(); }
    private void About_Click(object sender, RoutedEventArgs e) => MessageBox.Show("ВанБаз " + typeof(App).Assembly.GetName().Version?.ToString(3) + "\nМенеджер информационных баз 1С.\n\nЗапуск баз, штатные списки 1С, группы, избранное, профили запуска, кэш, ярлыки, горячие клавиши и оформление.\n\nКаталог: " + store.Folder, "О ВанБаз", MessageBoxButton.OK, MessageBoxImage.Information);
    private void Exit_Click(object sender, RoutedEventArgs e) { exitRequested = true; Close(); }
    private void Search_Changed(object sender, TextChangedEventArgs e) => BuildRows();
    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => BuildRows();
    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ready || rebuildingSelection) return;
        if (BasesGrid.SelectedItems.Count > 1)
        {
            rebuildingSelection = true;
            try
            {
                foreach (var group in BasesGrid.SelectedItems.OfType<ListRow>().Where(r => r.IsGroup).ToArray())
                    BasesGrid.SelectedItems.Remove(group);
            }
            finally { rebuildingSelection = false; }
        }
        UpdateSelection();
    }
    private void SelectOnly(ListRow? row)
    {
        if (BasesGrid.SelectedItems.Count > 1) BasesGrid.UnselectAll();
        BasesGrid.SelectedItem = row;
    }
    private void Grid_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || InButton(e.OriginalSource) || dragging || FindRow(e.OriginalSource) is not { Item: ListRow row }) return;
        SelectOnly(row);
        if (row.IsGroup) ToggleSelectedGroup();
        else if (row.Entry is { } b) { if (b.DoubleClickAction == "Свойства") Edit(b); else if (b.DoubleClickAction == "Предприятие с параметрами") LaunchOptions(false); else Launch(b.DoubleClickAction == "Конфигуратор", clearLogin: b.DoubleClickAction == "Предприятие с аутентификацией"); }
        e.Handled = true;
    }
    private static DataGridRow? FindRow(object source)
    {
        var current = source as DependencyObject;
        while (current != null && current is not DataGridRow) current = current is Visual ? VisualTreeHelper.GetParent(current) : null;
        return current as DataGridRow;
    }
    private void Grid_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (HeaderAt(e.OriginalSource) != null) return;
        var row = FindRow(e.OriginalSource)?.Item as ListRow;
        if (row == null || !BasesGrid.SelectedItems.Contains(row)) SelectOnly(row);
    }
    private void Tab_Changed(object sender, RoutedEventArgs e)
    {
        if (!ready) return;
        if (!catalog.Settings.EnableLegacy77 && LegacyTab.IsChecked == true) { BasesTab.IsChecked = true; return; }
        bool history = HistoryTab.IsChecked == true;
        HistoryGrid.Visibility = history ? Visibility.Visible : Visibility.Collapsed;
        BasesGrid.Visibility = IsBaseView ? Visibility.Visible : Visibility.Collapsed;
        VersionFilter.SelectedIndex = 0;
        SearchBox.Clear();
        BuildRows();
    }
    private void History_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FindRow(e.OriginalSource)?.Item is not LaunchRecord record) return;
        if (catalog.Bases.Any(b => b.Id == record.BaseId)) SelectBase(record.BaseId);
        else StatusText.Text = "База из этой записи истории уже удалена из каталога.";
    }
    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        HandleInteractionKey(e);
    }
}
