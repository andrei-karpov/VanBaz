using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace VanBaz.Desktop;

public sealed partial class MainWindow
{
    private bool refreshingRows;
    private bool columnMenuRequested;
    private readonly Dictionary<string, FileMetadata> metadata = new(RuntimePlatform.PathComparer);
    private readonly HashSet<string> metadataPending = new(RuntimePlatform.PathComparer);
    private readonly SemaphoreSlim metadataWorkers = new(2);
    private readonly CancellationTokenSource metadataCancellation = new();
    private bool metadataRefreshQueued;
    private sealed record FileMetadata(DateTime? Date = null, long? Size = null, bool? Exists = null);
    private static readonly FileMetadata UnknownMetadata = new();
    private CatalogRow? dragRow;
    private Point dragOrigin;
    private bool dragging;
    private static readonly string[] ColumnKeys = { "Name", "Version", "Date", "Size", "Favorite", "Properties" };

    private void SetupList()
    {
        foreach (var column in Bases.Columns.Select((column, i) => (column, i)))
        {
            if (column.i < 4 && State.Catalog.Settings.ColumnWidths.TryGetValue("Linux." + ColumnKeys[column.i], out double width) && width is >= 25 and <= 2000) column.column.Width = new DataGridLength(width);
            column.column.CanUserSort = column.i < 4;
        }
        var saved = State.Catalog.Settings.SourceSettings.GetValueOrDefault("Linux.ColumnOrder", "").Split(',');
        if (saved.Length == ColumnKeys.Length && saved.Distinct().Count() == saved.Length && saved.All(ColumnKeys.Contains))
            for (int i = 0; i < saved.Length; i++) Bases.Columns[Array.IndexOf(ColumnKeys, saved[i])].DisplayIndex = i;
        Bases.Sorting += (_, e) => { e.Handled = true; string key = ColumnKeys[Bases.Columns.IndexOf(e.Column)]; _ = Run(() => SortBy(key)); };
        Bases.LoadingRow += (_, e) =>
        {
            if (e.Row.DataContext is not CatalogRow row) return;
            e.Row.Classes.Set("group", row.IsGroup);
            e.Row.Foreground = row.Foreground;
            ToolTip.SetTip(e.Row, State.Catalog.Settings.ListTooltips && row.Entry != null ? row.Entry.ConnectionDisplay + "\n" + row.Entry.Notes : null);
        };
        Bases.AddHandler(PointerPressedEvent, (_, e) =>
        {
            dragRow = null; dragging = false;
            if (!State.CanEdit || busy || MultipleBases || e.KeyModifiers != KeyModifiers.None || !e.GetCurrentPoint(Bases).Properties.IsLeftButtonPressed || e.Source is not Control control || control.GetVisualAncestors().Prepend(control).OfType<Button>().Any()) return;
            dragRow = control.GetVisualAncestors().Prepend(control).OfType<DataGridRow>().FirstOrDefault()?.DataContext as CatalogRow; dragOrigin = e.GetPosition(Bases);
        }, RoutingStrategies.Tunnel);
        Bases.AddHandler(PointerMovedEvent, (_, e) => { var point = e.GetPosition(Bases); if (dragRow != null && e.GetCurrentPoint(Bases).Properties.IsLeftButtonPressed && Math.Abs(point.X - dragOrigin.X) + Math.Abs(point.Y - dragOrigin.Y) > 8) { dragging = true; Bases.Cursor = new Cursor(StandardCursorType.SizeAll); } }, RoutingStrategies.Tunnel);
        Bases.AddHandler(PointerReleasedEvent, async (_, e) =>
        {
            var source = dragRow; bool move = dragging; dragRow = null; dragging = false; Bases.Cursor = null;
            if (!move || source == null || busy) return;
            var hit = Bases.GetVisualAt(e.GetPosition(Bases)); var target = hit?.GetVisualAncestors().Prepend(hit).OfType<DataGridRow>().FirstOrDefault()?.DataContext as CatalogRow;
            if (target == null || target == source) return;
            e.Handled = true; await Run(() => Reorder(source, target));
        }, RoutingStrategies.Tunnel);
    }
    private void SaveColumns(Preferences p)
    {
        for (int i = 0; i < 4; i++)
        {
            var column = Bases.Columns[i];
            if (column.Width.IsStar) p.ColumnWidths.Remove("Linux." + ColumnKeys[i]);
            else if (column.IsVisible && column.ActualWidth > 0) p.ColumnWidths["Linux." + ColumnKeys[i]] = column.ActualWidth;
        }
        p.SourceSettings["Linux.ColumnOrder"] = string.Join(',', Bases.Columns.Select((c, i) => (c.DisplayIndex, Key: ColumnKeys[i])).OrderBy(c => c.DisplayIndex).Select(c => c.Key));
    }
    private object[] ColumnActions()
    {
        var p = State.Catalog.Settings;
        MenuItem Column(string name, bool enabled, Action<Preferences, bool> toggle)
        {
            var item = Item(name, () => Done(() => { State.Change(c => toggle(c.Settings, !enabled)); Refresh(); }));
            item.ToggleType = MenuItemToggleType.CheckBox;
            item.IsChecked = enabled;
            return item;
        }
        return new object[]
        {
            new MenuItem { Header = "Колонки списка", IsEnabled = false },
            Column("Платформа", p.ShowPlatform, (s, v) => s.ShowPlatform = v),
            Column("Дата изменения", p.ShowDate, (s, v) => s.ShowDate = v),
            Column("Размер файла", p.ShowSize, (s, v) => s.ShowSize = v),
            new Separator(),
            Item("Сохранить порядок элементов", () => Done(() =>
            {
                RequireEdit();
                State.Change(c =>
                {
                    var ordered = OrderEntries(c.Bases.Where(b => (b.Version == "7.7") == InLegacy)).ToArray();
                    for (int i = 0; i < ordered.Length; i++) ordered[i].Order = i * 256;
                    c.Settings.Alphabetical = false; c.Settings.SortColumn = ""; c.Settings.SortDescending = false;
                });
                Refresh(); status.Text = "Порядок элементов сохранён.";
            }), State.CanEdit),
            Item("Сбросить ширину колонок", () => Done(() =>
            {
                State.Change(c => { foreach (var key in ColumnKeys) c.Settings.ColumnWidths.Remove("Linux." + key); });
                Bases.Columns[0].Width = new DataGridLength(1, DataGridLengthUnitType.Star);
                Bases.Columns[1].Width = new DataGridLength(94);
                Bases.Columns[2].Width = new DataGridLength(75);
                Bases.Columns[3].Width = new DataGridLength(72);
            })),
            Item("Исходный порядок", () => Done(() => { State.Change(c => { c.Settings.SortColumn = ""; c.Settings.SortDescending = false; }); Refresh(); }))
        };
    }
    public Task SortBy(string key)
    {
        if (!ColumnKeys.Take(4).Contains(key)) return Task.CompletedTask;
        State.Change(c => { if (c.Settings.SortColumn != key) { c.Settings.SortColumn = key; c.Settings.SortDescending = false; } else if (!c.Settings.SortDescending) c.Settings.SortDescending = true; else { c.Settings.SortColumn = ""; c.Settings.SortDescending = false; } }); Refresh(); return Task.CompletedTask;
    }
    private IEnumerable<BaseEntry> OrderEntries(IEnumerable<BaseEntry> values)
    {
        var p = State.Catalog.Settings; string key = p.SortColumn.Length > 0 ? p.SortColumn : p.Alphabetical ? "Name" : "Order";
        IOrderedEnumerable<BaseEntry> sorted = key switch
        {
            "Version" => p.SortDescending ? values.OrderByDescending(b => Version.TryParse(b.Version, out var v) ? v : new Version()) : values.OrderBy(b => Version.TryParse(b.Version, out var v) ? v : new Version()),
            "Date" => p.SortDescending ? values.OrderByDescending(b => Metadata(b).Date) : values.OrderBy(b => Metadata(b).Date),
            "Size" => p.SortDescending ? values.OrderByDescending(b => Metadata(b).Size) : values.OrderBy(b => Metadata(b).Size),
            "Order" => values.OrderBy(b => b.Order),
            _ => p.SortDescending ? values.OrderByDescending(b => b.Name, StringComparer.CurrentCultureIgnoreCase) : values.OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase)
        };
        return sorted.ThenBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase);
    }
    private FileMetadata Metadata(BaseEntry entry)
    {
        if (entry.Kind != "File" || !Path.IsPathFullyQualified(entry.Location)) return UnknownMetadata;
        if (metadata.TryGetValue(entry.Location, out var value)) return value;
        string path = entry.Location;
        if (metadataPending.Add(path)) _ = Load();
        return UnknownMetadata;
        async Task Load()
        {
            bool acquired = false;
            try
            {
                await metadataWorkers.WaitAsync(metadataCancellation.Token); acquired = true;
                var result = await Task.Run(() => { try { var info = new FileInfo(Path.Combine(path, "1Cv8.1CD")); return info.Exists ? new FileMetadata(info.LastWriteTime, info.Length, true) : new FileMetadata(Exists: false); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new FileMetadata(); } });
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    metadataPending.Remove(path);
                    if (exiting) return;
                    metadata[path] = result;
                    if (metadataRefreshQueued) return;
                    metadataRefreshQueued = true;
                    // Batch quick file probes without delaying search or waiting for the slowest drive.
                    DispatcherTimer.RunOnce(() =>
                    {
                        metadataRefreshQueued = false;
                        if (exiting) return;
                        // Sorting by file metadata may move the restored row after the window opens.
                        int index = Bases.SelectedIndex;
                        bool follow = State.Catalog.Settings.SortColumn is "Size" or "Date" &&
                            (Bases.IsKeyboardFocusWithin || Selected?.Id == State.Catalog.Settings.SelectedId) && !InHistory && !MultipleBases;
                        Refresh();
                        if (follow && index != Bases.SelectedIndex) ScrollToSelection();
                    }, TimeSpan.FromMilliseconds(80), DispatcherPriority.Background);
                });
            }
            catch (OperationCanceledException) { }
            finally { if (acquired) metadataWorkers.Release(); }
        }
    }
    private readonly Dictionary<string, IBrush> rowColors = new();
    private IBrush RowBrush(ThemeDefinition palette, BaseEntry? entry, string? groupColor, bool favorite = false)
    {
        var p = State.Catalog.Settings; string color = palette.Colors["Text"];
        if (entry == null) color = groupColor ?? "#287EB0";
        else if (!p.UseListColors) color = palette.Colors["Text"];
        else if (p.UseFavoriteColor && favorite) color = p.FavoriteColor;
        else if (p.CheckExistence && Metadata(entry).Exists == false) color = p.MissingColor;
        else if (p.PlatformColors.Count > 0)
        {
            int dot = entry.Version.IndexOf('.');
            int second = dot < 0 ? -1 : entry.Version.IndexOf('.', dot + 1);
            string family = second < 0 ? entry.Version : entry.Version[..second];
            if (!p.DisabledPlatformColors.Contains(family) && p.PlatformColors.TryGetValue(family, out var platformColor)) color = platformColor;
        }
        if (rowColors.TryGetValue(color, out var brush)) return brush;
        if (!Color.TryParse(color, out var parsed)) parsed = Color.Parse(palette.Colors["Text"]);
        if (Color.Parse(palette.Colors["Surface"]).R < 90 && parsed.R * .2126 + parsed.G * .7152 + parsed.B * .0722 < 125) parsed = Color.FromRgb((byte)(parsed.R + (255 - parsed.R) * .5), (byte)(parsed.G + (255 - parsed.G) * .5), (byte)(parsed.B + (255 - parsed.B) * .5));
        return rowColors[color] = new SolidColorBrush(parsed);
    }
    private Task ExpandGroups(bool collapse)
    {
        State.Change(c => c.Settings.CollapsedGroups = collapse ? c.Groups.SelectMany(g => Parents(g.Path))
            .Concat(c.Bases.SelectMany(b => Parents(b.Group))).Distinct().Select(group => "group:" + group)
            .Append("@all").Append("@favorites").ToList() : new());
        Refresh();
        return Task.CompletedTask;
    }
    private Task MoveRow(int direction)
    {
        RequireEdit(); if (MultipleBases || Bases.SelectedItem is not CatalogRow source || source.IsSection || source.InFavorites) return Task.CompletedTask;
        var peers = rows.Where(r => !r.IsSection && !r.InFavorites && r.IsGroup == source.IsGroup && (r.IsGroup ? ParentGroup(r.Group) == ParentGroup(source.Group) : r.Group == source.Group)).ToList(); int target = peers.IndexOf(source) + direction;
        return target >= 0 && target < peers.Count ? Reorder(source, peers[target], direction > 0, true) : Task.CompletedTask;
    }
    private Task Reorder(CatalogRow source, CatalogRow target, bool after = false, bool fromKeyboard = false)
    {
        RequireEdit();
        if (source.IsSection || source.Entry != null && target.Entry?.Id == source.Entry.Id) return Task.CompletedTask;
        if (target.SectionKey == "@favorites") return source.Entry is { Favorite: false } b ? ToggleFavorite(b.Id) : Task.CompletedTask;
        if (source.IsGroup && target.IsSection) return Task.CompletedTask;
        var p = State.Catalog.Settings;
        bool sortedDrop = !fromKeyboard && (p.Alphabetical || p.SortColumn.Length > 0);
        if (sortedDrop && source.Entry != null && target.Group == source.Group) return Task.CompletedTask;
        State.Change(c =>
        {
            if (source.Entry != null)
            {
                var entry = c.Bases.Single(b => b.Id == source.Entry.Id);
                var siblings = c.Bases.Where(b => b.Group == target.Group && b.Id != entry.Id);
                if (sortedDrop)
                {
                    // Sorting determines the visible position. Preserve the destination's manual order.
                    entry.Order = siblings.Select(b => b.Order).DefaultIfEmpty(-256).Max() + 256;
                    entry.Group = target.Group;
                    return;
                }
                var peers = OrderEntries(siblings).ToList();
                int index = target.Entry == null ? peers.Count : peers.FindIndex(b => b.Id == target.Entry.Id) + (after ? 1 : 0);
                peers.Insert(Math.Clamp(index, 0, peers.Count), entry);
                entry.Group = target.Group;
                for (int i = 0; i < peers.Count; i++) peers[i].Order = i * 256;
            }
            else
            {
                Need(target.IsGroup && ParentGroup(source.Group) == ParentGroup(target.Group), "Группы переставляются внутри одного уровня. Для изменения пути используйте «Переименовать».");
                var peers = c.Groups.Where(g => ParentGroup(g.Path) == ParentGroup(source.Group)).OrderBy(g => g.Order).ThenBy(g => g.Path, StringComparer.CurrentCultureIgnoreCase).ToList(); var item = peers.FirstOrDefault(g => g.Path == source.Group);
                Need(item != null, "Группа отсутствует в каталоге."); peers.Remove(item!); int index = peers.FindIndex(g => g.Path == target.Group); peers.Insert(Math.Clamp(index + (after ? 1 : 0), 0, peers.Count), item!); for (int i = 0; i < peers.Count; i++) peers[i].Order = i;
            }
            c.Settings.Alphabetical = false; c.Settings.SortColumn = ""; c.Settings.SortDescending = false;
        }); Refresh(source.Entry?.Id); return Task.CompletedTask;
    }
    private async Task FindBases()
    {
        RequireEdit(); var form = new Dialog("Поиск файловых баз", 760, 540, "Закрыть"); form.PathField("root", "Каталог поиска", State.Catalog.Settings.DefaultFolder, folder: true); form.Text("depth", "Глубина поиска", "4");
        var list = new ListBox { MinHeight = 210, SelectionMode = SelectionMode.Multiple }; form.Element(list); var found = new TextBlock { TextWrapping = TextWrapping.Wrap }; form.Element(found);
        form.Action("Найти", async () =>
        {
            string root = form.Value("root"); Need(Path.IsPathFullyQualified(root) && Directory.Exists(root), "Укажите существующий абсолютный каталог Linux."); Need(int.TryParse(form.Value("depth"), out int depth) && depth is >= 0 and <= 12, "Глубина: 0–12.");
            var result = await Task.Run(() =>
            {
                var paths = new List<string>(); int skipped = 0, visited = 0; var pending = new Queue<(string Path, int Depth)>(); pending.Enqueue((root, 0));
                while (pending.TryDequeue(out var current) && visited++ < 20000)
                    try { CacheService.EnsureOrdinaryPath(current.Path); if (File.Exists(Path.Combine(current.Path, "1Cv8.1CD"))) paths.Add(current.Path); if (current.Depth < depth) foreach (string child in Directory.EnumerateDirectories(current.Path)) if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0) pending.Enqueue((child, current.Depth + 1)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; }
                return (paths, skipped, limited: pending.Count > 0);
            });
            list.ItemsSource = result.paths; found.Text = $"Найдено: {result.paths.Count}. Недоступно каталогов: {result.skipped}." + (result.limited ? " Достигнут предел 20 000 каталогов; выберите более узкий путь." : "") + " Выберите нужные записи (Ctrl / Shift).";
        });
        form.Action("Добавить выбранные", () =>
        {
            var selected = list.SelectedItems?.Cast<string>().ToArray() ?? Array.Empty<string>(); Need(selected.Length > 0, "Выберите найденные базы."); int added = 0;
            State.Change(c =>
            {
                foreach (string path in selected)
                {
                    if (c.Bases.Any(b => b.Kind == "File" && RuntimePlatform.PathComparer.Equals(b.Location.TrimEnd('/'), path.TrimEnd('/')))) continue;
                    c.Bases.Add(new BaseEntry
                    {
                        Name = Path.GetFileName(path), Location = path, Group = SelectedGroup, Version = c.Settings.DefaultVersion,
                        DoubleClickAction = c.Settings.DefaultDoubleClickAction
                    });
                    added++;
                }
            }, true);
            Refresh(); found.Text = "Добавлено: " + added; return Task.CompletedTask;
        }); await form.ShowDialog<bool>(this);
    }
}
