using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VanBaz;
using VanBaz.Desktop;

internal static class Check
{
    private static string root = "";
    private static BaseEntry server = null!;
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    public static int Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--package-check") return LinuxPackageCheck.Run(args[1], args[2]).GetAwaiter().GetResult();
        if (args.Length != 1 || !Path.IsPathFullyQualified(args[0])) { Console.Error.WriteLine("LinuxCheck /absolute/temporary/work-directory"); return 2; }
        root = Path.Combine(args[0], "native-check-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => File.AppendAllText(Path.Combine(root, "unhandled.log"), e.ExceptionObject + "\nTerminating=" + e.IsTerminating + "\n");
        try { Backend(); }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        Timer? starter = null;
        starter = new Timer(_ =>
        {
            if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime lifetime || lifetime.MainWindow is not MainWindow window) return;
            starter!.Dispose(); Dispatcher.UIThread.Post(async () =>
            {
                try { await Gui(window); Console.WriteLine("PASS native catalogue, launch, quarantine and UI actions\n" + root); Click(Button(window, "Exit")); }
                catch (Exception ex) { Console.Error.WriteLine(ex); Environment.Exit(1); }
            });
        }, null, 300, 300);
        using var limit = new Timer(_ => { Console.Error.WriteLine("Native UI check exceeded 60 seconds."); Environment.Exit(1); }, null, 60000, Timeout.Infinite);
        int exitCode = VanBaz.Desktop.Program.Main(new[] { "--data-dir", Path.Combine(root, "Data"), "--list-file", Path.Combine(root, "personal.v8i") });
        Thread.Sleep(1000); return exitCode;
    }
    private static void Backend()
    {
        string id = Guid.NewGuid().ToString(), baseFolder = Path.Combine(root, "Учебная база"); Directory.CreateDirectory(baseFolder); File.WriteAllBytes(Path.Combine(baseFolder, "1Cv8.1CD"), new byte[] { 1, 2, 3 });
        var catalog = new Catalog(); catalog.Bases.Add(new() { Id = id, Name = "Учебная база", Kind = "File", Location = baseFolder, Group = "Учебные базы", Notes = "Заметки сохранены", Favorite = true }); catalog.Groups.Add(new() { Path = "Учебные базы" });
        catalog.Bases.Add(new() { Name = "Веб-публикация", Kind = "Web", Location = "https://1c.example/accounting/" });
        server = new() { Name = "Проверка запуска", Kind = "Server", Location = "test-server/test-base", Version = "8.3", UserName = "Учебный пользователь", ExtraArguments = "/C \"Ключ с пробелами\"" }; catalog.Bases.Add(server);
        catalog.Settings.AfterLaunchAction = "Ничего не делать"; catalog.Settings.Width = 735; catalog.Settings.Height = 630; catalog.Settings.FontName = "DejaVu Sans"; catalog.Settings.FontSize = 13; catalog.Settings.RowHeight = 28;
        string list = Path.Combine(root, "bases.v8i"); V8iImporter.Export(catalog, list); var imported = V8iImporter.Read(list); Assert(imported.Entries.Count == 3 && imported.Entries.Any(e => e.Id == id && e.Location == baseFolder), "UTF-8 .v8i import lost IDs or Cyrillic paths.");
        string utf16 = Path.Combine(root, "utf16.v8i"); File.WriteAllText(utf16, V8iImporter.ReadText(list), Encoding.Unicode); Assert(V8iImporter.Read(utf16).Entries.Count == 3, "UTF-16 import failed.");
        var store = new CatalogStore(Path.Combine(root, "Data")); store.Save(catalog); string snapshot = SnapshotService.Save(store, catalog, "До изменений", "Все"); catalog.Bases[0].Name = "Изменено"; store.Save(catalog);
        catalog = SnapshotService.Restore(catalog, SnapshotService.Read(snapshot)); Assert(catalog.Bases[0].Name == "Учебная база" && catalog.Bases[0].Notes == "Заметки сохранены", "Snapshot failed to restore properties.");
        string bin = Path.Combine(root, "8.3.27.1719"); Directory.CreateDirectory(bin); string client = Path.Combine(bin, OperatingSystem.IsWindows() ? "1cv8.exe" : "1cv8");
        if (!OperatingSystem.IsWindows())
        {
            File.WriteAllText(client, "#!/bin/sh\nprintf '%s\\0' \"$@\" > \"$VANBAZ_CHECK_ARGV\"\n", new UTF8Encoding(false)); File.SetUnixFileMode(client, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            server.Executable = client; var plan = LaunchService.Build(server, false, "Авто", Array.Empty<PlatformInfo>()); string argv = Path.Combine(root, "argv.bin"); plan.Environment["VANBAZ_CHECK_ARGV"] = argv;
            using var process = LaunchService.Start(plan); process.WaitForExit(); Assert(process.ExitCode == 0, "Native launch stub failed."); Assert(Encoding.UTF8.GetString(File.ReadAllBytes(argv)).Split('\0', StringSplitOptions.RemoveEmptyEntries).SequenceEqual(plan.ArgumentList), "Native argument transport changed Unicode or quoting.");
            string detachedClient = Path.Combine(root, "1cv8"); File.Copy("/bin/sleep", detachedClient); File.SetUnixFileMode(detachedClient, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            using var detached = Process.Start(new ProcessStartInfo("/usr/bin/setsid") { ArgumentList = { detachedClient, "10" } })!;
            try { Thread.Sleep(100); Assert(RuntimePlatform.IsCurrentUserProcess(detached.Id) && ClientProcesses.List().Any(p => p.Id == detached.Id) && LaunchBehavior.Running(new[] { new LaunchRecord { BaseId = id, Mode = "Предприятие", ProcessId = detached.Id, ProcessStarted = detached.StartTime } }, id, "Предприятие") != null, "Detached Linux session disappeared from current-user process tracking."); }
            finally { if (!detached.HasExited) { detached.Kill(); detached.WaitForExit(); } }
        }
        string cacheRoot = Path.Combine(root, "cache"), cachePath = Path.Combine(cacheRoot, id); Directory.CreateDirectory(Path.Combine(cachePath, "Config")); File.WriteAllText(Path.Combine(cachePath, "Config", "cache.bin"), "derived"); File.WriteAllText(Path.Combine(cachePath, "1Cv8.pfl"), "settings");
        var cache = new CacheFolder(cacheRoot, cachePath, id, "Учебная база"); CacheCleanup.ClearSelective(cache); Assert(!Directory.Exists(Path.Combine(cachePath, "Config")) && File.Exists(Path.Combine(cachePath, "1Cv8.pfl")), "Selective cache cleanup touched profile or failed to move Config.");
        CacheService.Move(new CacheFolder(cacheRoot, Path.Combine(cacheRoot, "VanBaz.Selective.Quarantine", id), id, "Учебная база"), true); Assert(File.ReadAllText(Path.Combine(cachePath, "Config", "cache.bin")) == "derived", "Quarantine restore failed.");
        catalog.Bases[catalog.Bases.FindIndex(b => b.Id == server.Id)] = server; store.Save(catalog); Console.WriteLine("PASS catalogue, UTF-16 import, snapshot, native argv and selective quarantine");
    }
    private static IEnumerable<T> Controls<T>(Control parent) where T : Control => parent.GetLogicalDescendants().OfType<T>();
    private static Button Button(Control parent, string name) => Controls<Button>(parent).Single(b => b.Name == name);
    private static void Click(Button button) { Assert(button.IsEnabled, "Button is disabled: " + button.Name); button.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent)); }
    private static async Task Wait(Func<bool> condition, string message)
    {
        var timer = Stopwatch.StartNew(); while (!condition() && timer.Elapsed < TimeSpan.FromSeconds(8)) await Task.Delay(50); Assert(condition(), message);
    }
    private static void Image(Window window, string name)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96)); bitmap.Render(window); bitmap.Save(Path.Combine(root, name), PngBitmapEncoderOptions.Default);
    }
    private static async Task Gui(MainWindow window)
    {
        await Wait(() => window.IsVisible && Button(window, "Settings").IsEnabled, "Main window did not finish opening.");
        await Wait(() => window.Bases.IsKeyboardFocusWithin, "The catalogue did not receive keyboard focus at startup.");
        window.Refresh(server.Id); await Task.Delay(150); Image(window, "main-light.png");
        await Wait(() => window.Bases.ItemsSource!.Cast<CatalogRow>().Any(r => r.Entry?.Kind == "File" && r.Size.Length > 0 && r.Date.Length > 0), "File metadata did not reach the grid.");
        async Task<Dialog> OpenDialog(string button, string expected)
        {
            var command = Button(window, button);
            Click(command);
            if (button == "Themes")
            {
                var menu = command.ContextMenu!;
                var configure = menu.ItemsSource!.OfType<MenuItem>().Last();
                menu.Close();
                configure.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            }
            await Wait(() => window.OwnedWindows.OfType<Dialog>().Any(w => w.IsVisible), "Dialog did not open: " + button); var dialog = window.OwnedWindows.OfType<Dialog>().Last(w => w.IsVisible); Assert(dialog.Title?.Contains(expected) == true, "Unexpected dialog: " + dialog.Title); return dialog;
        }
        Click(Button(window, "SystemMenu"));
        await Wait(() => window.OwnedWindows.Any(w => w.Title == "Системное меню ВанБаз"), "System menu did not open.");
        var system = window.OwnedWindows.Single(w => w.Title == "Системное меню ВанБаз");
        await Task.Delay(100);
        Image(system, "system.png");
        Click(Controls<Button>(system).Single(b => Controls<TextBlock>(b).Any(t => t.Text == "Настройки")));
        await Wait(() => window.OwnedWindows.OfType<Dialog>().Any(w => w.Title == "Настройки ВанБаз"), "Settings from system menu failed.");
        var settings = window.OwnedWindows.OfType<Dialog>().Single(w => w.IsVisible); Image(settings, "settings.png"); Click(Button(settings, "DialogCancel")); await Wait(() => Button(window, "Settings").IsEnabled, "Settings did not close.");
        settings = await OpenDialog("Settings", "Настройки"); var tree = Controls<TreeView>(settings).Single(l => l.Name == "SettingsNavigation"); tree.SelectedItem = tree.Items.OfType<TreeViewItem>().Single(t => t.Tag as string == "Информационные базы"); var font = Controls<TextBox>(settings).Single(t => t.Name == "Field_size"); font.Text = "14"; Controls<CheckBox>(settings).Single(b => b.Name == "Field_rowlaunch").IsChecked = true; Click(Button(settings, "DialogApply")); await Wait(() => Button(settings, "DialogAccept").IsEnabled, "Apply did not complete."); Click(Button(settings, "DialogCancel")); await Wait(() => Button(window, "Settings").IsEnabled, "Settings Save failed."); Assert(window.State.Catalog.Settings.FontSize == 14, "Settings did not persist.");
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.P, KeyModifiers = KeyModifiers.Control | KeyModifiers.Alt });
        await Wait(() => window.OwnedWindows.OfType<Dialog>().Any(w => w.IsVisible), "Lock dialog did not open.");
        var setup = window.OwnedWindows.OfType<Dialog>().Single(w => w.IsVisible);
        string temporary = Guid.NewGuid().ToString();
        Controls<TextBox>(setup).Single(t => t.Name == "Field_lock").Text = temporary;
        Click(Button(setup, "DialogAccept"));
        await Wait(() => window.OwnedWindows.Any(w => w.Title == "ВанБаз заблокирован"), "Lock failed.");
        var unlock = window.OwnedWindows.Single(w => w.Title == "ВанБаз заблокирован");
        var field = Controls<TextBox>(unlock).Single(t => t.Name == "UnlockKey");
        field.Text = "wrong"; Click(Button(unlock, "Unlock")); unlock.Close();
        Assert(unlock.IsVisible && !Button(window, "Settings").IsEnabled, "Lock dismissed without the right password.");
        field.Text = temporary; Click(Button(unlock, "Unlock"));
        await Wait(() => Button(window, "Settings").IsEnabled, "Unlock failed.");
        var themes = await OpenDialog("Themes", "Темы"); var choice = Controls<ComboBox>(themes).Single(c => c.Name == "Field_theme"); choice.SelectedItem = "Тёмный"; await Task.Delay(150); Image(window, "main-dark.png"); Image(themes, "themes.png"); Click(Button(themes, "DialogCancel")); await Wait(() => Button(window, "Themes").IsEnabled, "Theme cancellation failed."); Assert(window.State.Catalog.Settings.Theme == "Светло-серый", "Theme preview changed saved theme on cancel.");
        var properties = await OpenDialog("Properties", "Свойства");
        Controls<ListBox>(properties).Single(l => l.Name == "DialogSections").SelectedItem = "2. Подключение";
        var kind = Controls<ComboBox>(properties).Single(c => c.Name == "Field_kind");
        foreach (var (type, key) in new[] { ("В каталоге", "location"), ("Веб-публикация", "url"), ("На сервере 1С", "server") })
        {
            kind.SelectedItem = type;
            Assert(Controls<TextBox>(properties).Single(t => t.Name == "Field_" + key).IsEffectivelyVisible, "Wrong connection fields for " + type);
        }
        await Task.Delay(80); Image(properties, "properties.png");
        properties.SelectSection(2);
        var shared = Controls<CheckBox>(properties).Single(c => c.Name == "Field_sameLogin");
        var designerUser = Controls<TextBox>(properties).Single(t => t.Name == "Field_duser");
        Assert(shared.IsChecked == false && designerUser.IsEnabled, "Existing entries need separate logins by default.");
        designerUser.Text = "Отдельный"; shared.IsChecked = true;
        Assert(!designerUser.IsEnabled && !Controls<TextBox>(properties).Single(t => t.Name == "Field_dpassword").IsEnabled, "Linked Designer fields stayed editable.");
        Click(Button(properties, "DialogAccept"));
        await Wait(() => Button(window, "Settings").IsEnabled, "Properties did not close.");
        Assert(window.Selected?.Location == server.Location, "Switching connection type overwrote the server address.");
        Assert(window.Selected is { DesignerUsesEnterpriseLogin: true, DesignerUser: "Отдельный" } saved && saved.LoginFor(true).User == server.UserName, "Saving the link replaced the separate Designer login.");
        window.Search.Text = "Учебная база"; await Wait(() => window.Bases.ItemsSource!.Cast<CatalogRow>().Count(r => r.Entry != null && !r.InFavorites) == 1, "Search result differs after dispatch."); window.Search.Text = ""; window.Refresh(server.Id);
        RadioButton Client(string name) => Controls<RadioButton>(window).Single(c => c.Content as string == name);
        Client("Тонкий клиент").IsChecked = true; window.Refresh(server.Id);
        Assert(Client("Тонкий клиент").IsChecked == true, "Refreshing the same selected base reset its session client.");
        Client("Авто").IsChecked = true;
        window.Bases.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = InputElement.ContextRequestedEvent });
        var context = window.Bases.ContextMenu!;
        await Wait(() => context.IsOpen, "Row context menu did not open.");
        Assert(context.ItemsSource!.OfType<MenuItem>().Any(item => item.Header?.ToString() == "Свойства · Alt+Enter"), "Missing row actions.");
        context.Close();
        foreach (var key in new[] { "Service", "Actions", "EnterpriseOptions", "DesignerOptions", "StarterOptions", "Releases", "AddMenu" })
        {
            var anchor = Button(window, key);
            Click(anchor);
            await Wait(() => anchor.ContextMenu?.IsOpen == true, "Menu did not open: " + key);
            Assert(anchor.ContextMenu!.ItemCount > 0, "Empty menu: " + key);
            anchor.ContextMenu.Close();
        }
        Click(Button(window, "Collapse"));
        Assert(window.Bases.ItemsSource!.Cast<CatalogRow>().All(row => row.IsSection), "Collapse left rows visible.");
        Click(Button(window, "Expand"));
        void Press(Key key, KeyModifiers modifiers = KeyModifiers.None)
            => window.Bases.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });
        Press(Key.F11); Press(Key.J, KeyModifiers.Control);
        Assert(window.Bases.SelectedItem is CatalogRow { SectionKey: "@favorites", Collapsed: false }, "Ctrl+J did not reveal favorites.");
        Press(Key.F12); window.Refresh(server.Id);
        Button? Star() => window.Bases.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsVisible && b.DataContext is CatalogRow row && row.Entry?.Id == server.Id && b.Content as string == "☆");
        await Wait(() => Star() != null, "No favorite button on the server row after clearing the filter.");
        var arrow = window.Bases.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.DataContext is CatalogRow row && row.Entry?.Id == server.Id && b.Content as string == "▾");
        Click(arrow);
        await Wait(() => arrow.ContextMenu?.IsOpen == true, "Launch menu did not open on the row.");
        arrow.ContextMenu!.Close();
        Click(Star()!);
        await Wait(() => window.State.Catalog.Bases.Single(b => b.Id == server.Id).Favorite && Button(window, "Settings").IsEnabled, "Wrong favorite after reusing a row.");
        Assert(window.State.Catalog.Bases.Single(b => b.Kind == "File").Favorite, "Updating the server changed another favorite.");
        await window.SortBy("Name"); await window.SortBy("Name"); var orderedRows = window.Bases.ItemsSource!.Cast<CatalogRow>().ToArray(); int header = Array.FindIndex(orderedRows, r => r.IsGroup && r.Group == "Учебные базы"); Assert(header >= 0 && orderedRows[header + 1].Entry?.Group == "Учебные базы", "Sorting detached a base from its group header.");
        window.State.Change(c => c.Settings.InterfaceMode = "Пользователь"); window.Refresh(server.Id); Assert(!Button(window, "Settings").IsEnabled && !Button(window, "Designer").IsEnabled && Button(window, "Enterprise").IsEnabled, "User mode command permissions differ."); window.State.Change(c => c.Settings.InterfaceMode = "Разработчик"); window.Refresh(server.Id);
        var serverRows = window.Bases.ItemsSource!.Cast<CatalogRow>().Where(row => row.Entry?.Id == server.Id).ToArray();
        Assert(serverRows.Length == 2, "Favorite and regular entry must be visible.");
        window.Bases.SelectedItems.Add(serverRows.Single(row => !window.Bases.SelectedItems.Contains(row)));
        Assert(window.Bases.SelectedItems.Count == 2 && window.Selected?.Id == server.Id, "Same base selected twice.");
        string output = Path.Combine(root, "ui-argv.bin"); Environment.SetEnvironmentVariable("VANBAZ_CHECK_ARGV", output); Click(Button(window, "Enterprise")); await Wait(() => window.State.Catalog.History.Count == 1 && Button(window, "Enterprise").IsEnabled, "Enterprise button did not launch or write history."); Assert(File.Exists(output), "Native client spy did not receive arguments from the UI.");
        Click(Button(window, "HistoryTab"));
        Assert(Controls<DataGrid>(window).Single(c => c.Name == "HistoryGrid").IsVisible, "History did not open.");
        await Task.Delay(80); Image(window, "history.png");
        Click(Button(window, "FindHistory"));
        Assert(window.Bases.IsVisible && window.Selected?.Id == server.Id, "History did not select the launched base.");
        if (OperatingSystem.IsLinux())
        {
            var another = new BaseEntry { Name = "Вторая учебная база", Kind = "Server", Location = "test-server/second", Executable = server.Executable };
            window.State.Change(c =>
            {
                c.Bases.Add(another);
                c.Settings.SourceSettings["Linux.TrayConfirmed"] = "1";
                c.Settings.AfterLaunchAction = "Свернуть в трей";
            });
            window.Refresh(server.Id);
            window.Bases.SelectedItems.Add(window.Bases.ItemsSource!.Cast<CatalogRow>().Single(r => r.Entry?.Id == another.Id));
            Assert(window.Bases.SelectionMode == DataGridSelectionMode.Extended && !Button(window, "Properties").IsEnabled, "Multi-selection allowed single-item edits.");
            await Task.Delay(180); Image(window, "selection.png");
            Click(Button(window, "Enterprise"));
            await Wait(() => window.State.Catalog.History.Count == 3 && !window.IsVisible, "Expected two launches and a minimized tray window.");
            Assert(window.State.Catalog.History.Take(2).Select(h => h.BaseId).Distinct().Count() == 2 && window.Bases.SelectedItems.Count == 2, "Selection or history lost after launching.");
            window.Search.Text = "Вторая";
            await Wait(() => window.Selected?.Id == another.Id, "Selection does not follow the remaining base.");
            window.Search.Text = "";
            await Wait(() => window.Bases.ItemsSource!.Cast<CatalogRow>().Count(r => r.Entry != null && !r.InFavorites) == 4, "Clearing search did not restore the full list.");
            Assert(window.Selected?.Id == another.Id && window.Bases.SelectedItems.Count == 1, "Clearing search selected a hidden base again.");
        }
        var tray = TrayIcon.GetIcons(Application.Current!)?.Single(); if (window.IsVisible) window.Hide(); Assert(InstanceChannel.SendExisting(window.State.Store.Folder, Array.Empty<string>()), "Second-instance activation pipe unavailable."); await Wait(() => window.IsVisible && window.WindowState != WindowState.Minimized, "Second invocation did not restore hidden window."); Assert(ReferenceEquals(tray, TrayIcon.GetIcons(Application.Current!)?.Single()), "Restoring the window recreated its tray icon.");
        Console.WriteLine("PASS native settings, properties, themes, search, permissions, launch button and instance restore");
    }
}
