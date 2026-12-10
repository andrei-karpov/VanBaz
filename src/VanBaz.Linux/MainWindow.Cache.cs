using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.Templates;

namespace VanBaz.Desktop;

public sealed partial class MainWindow
{
    private Task OpenSelectedCache()
    {
        var folder = BaseProfileDirectories.Resolve(RequireBase(), false); if (!Directory.Exists(folder.Path)) throw new IOException("Каталог кэша ещё не создан: " + folder.Path); return Open(folder.Path);
    }
    private async Task ClearSelectedCache()
    {
        RequireEdit(); var folder = BaseProfileDirectories.Resolve(RequireBase(), false); if (!Directory.Exists(folder.Path)) throw new IOException("Каталог кэша не найден: " + folder.Path);
        if (!await Dialog.Confirm(this, "Очистить временные файлы", "Завершите сеансы 1С. Каталог целиком будет перемещён в карантин:\n" + folder.Path + "\n\nВместе с кэшем могут быть сброшены сохранённые настройки этой регистрации 1С. Файлы информационной базы не удаляются.")) return;
        if (CacheService.ClientsRunning()) throw new IOException("Завершите процессы 1С перед очисткой."); await Task.Run(() => CacheService.Move(folder, false)); status.Text = "Кэш перенесён в карантин.";
    }
    private async Task CacheManager()
    {
        RequireEdit(); var f = new Dialog("Кэш 1С и карантин", 870, 730, "Закрыть");
        f.PathField("root", "Корень кэша 1С", Path.Combine(RuntimePlatform.OneCProfile, "1C", "1cv8"), folder: true); f.Check("quarantine", "Карантин — восстановление", false); f.Check("current", "Только базы текущего каталога", true);
        var list = new ListBox { MinHeight = 290, SelectionMode = SelectionMode.Multiple }; f.Element(list);
        void RefreshCache()
        {
            string root = f.Value("root"); Need(Path.IsPathFullyQualified(root), "Укажите абсолютный корень кэша."); var errors = new List<string>(); var items = CacheService.Find(new[] { root }, State.Catalog.Bases, f.Flag("quarantine"), errors);
            if (f.Flag("current")) items.RemoveAll(item => !State.Catalog.Bases.Any(b => b.Id.Equals(item.BaseId, StringComparison.OrdinalIgnoreCase))); list.ItemsSource = items; if (errors.Count > 0) throw new IOException(string.Join("\n", errors));
        }
        f.Action("Обновить список", () => { RefreshCache(); return Task.CompletedTask; });
        f.Action("Выбранная база", () => { RefreshCache(); string id = RequireBase().Id; list.SelectedItems?.Clear(); foreach (var item in list.ItemsSource!.Cast<CacheFolder>().Where(c => c.BaseId.Equals(id, StringComparison.OrdinalIgnoreCase))) list.SelectedItems?.Add(item); return Task.CompletedTask; });
        f.Note("В Linux используется каталог профиля 1С выбранного пользователя. Перед операцией завершите процессы 1С. Выборочная очистка переносит Config, ConfigSave, DBNameCache и SICache. Грубая — весь GUID-каталог. Пакет выполняется по каталогам, без общего отката.");
        async Task Apply(bool selective, bool restore)
        {
            if (f.Flag("quarantine") != restore) throw new IOException(restore ? "Включите режим карантина и обновите список." : "Для очистки выключите карантин и обновите список.");
            var chosen = list.SelectedItems?.Cast<CacheFolder>().ToArray() ?? Array.Empty<CacheFolder>(); Need(chosen.Length > 0, "Выберите каталоги.");
            if (!await Dialog.Confirm(f, restore ? "Восстановить кэш" : "Очистить кэш", string.Join("\n", chosen.Select(c => c.Path)) + (restore ? "\nНовые файлы и каталоги на прежних местах не заменяются." : selective ? "\nПереносятся только известные производные каталоги." : "\nGUID-каталоги переносятся целиком, включая пользовательские настройки."))) return;
            var results = new List<string>();
            foreach (var item in chosen)
            {
                try { if (CacheService.ClientsRunning()) throw new IOException("Обнаружен процесс 1С."); await Task.Run(() => { if (selective && !restore) CacheCleanup.ClearSelective(item); else CacheService.Move(item, restore); }); results.Add("Готово: " + item.Path); }
                catch (Exception ex) { results.Add("Не выполнено: " + item.Path + "\n" + ex.Message); }
            }
            RefreshCache(); await Dialog.Info(f, "Результат по каталогам", string.Join("\n\n", results));
        }
        f.Action("Выборочная очистка…", () => Apply(true, false)); f.Action("Грубая очистка…", () => Apply(false, false)); f.Action("Восстановить из карантина…", () => Apply(false, true)); RefreshCache(); await f.ShowDialog<bool>(this);
    }
    private async Task ProfileFiles()
    {
        RequireEdit(); var f = new Dialog("Файлы профиля 1С", 890, 760, "Закрыть"); f.PathField("roaming", "Корень профиля 1С", RuntimePlatform.OneCProfile, folder: true); f.Choice("edition", "Издание", "1cv8", new[] { "1cv8", "1cv82" }); f.Text("base", "GUID регистрации базы", Selected?.Id ?? ""); f.Text("user", "GUID пользователя 1С");
        var list = new ListBox { MinHeight = 280, SelectionMode = SelectionMode.Multiple, ItemTemplate = new FuncDataTemplate<ProfileFile>((p, _) => new TextBlock { Text = p.Key + " · " + p.State + "\n" + p.Path + "\n" + p.Description, TextWrapping = Avalonia.Media.TextWrapping.Wrap }) }; f.Element(list);
        ProfileContext Context() => new() { Roaming = f.Value("roaming"), Local = f.Value("roaming"), Edition = f.Value("edition"), BaseId = f.Value("base"), UserId = f.Value("user") };
        void RefreshFiles() => list.ItemsSource = ProfileArchive.List(Context());
        string[] Keys() { var keys = list.SelectedItems?.Cast<ProfileFile>().Select(p => p.Key).ToArray() ?? Array.Empty<string>(); Need(keys.Length > 0, "Выберите файлы профиля."); return keys; }
        f.Action("Прочитать список", () => { RefreshFiles(); return Task.CompletedTask; });
        f.Action("Экспортировать выбранные…", async () => { var keys = Keys(); string? path = await Dialog.Pick(f, save: true, name: "VanBaz-profile.zip"); if (path != null) ProfileArchive.Export(Context(), keys, path); });
        async Task Change(bool restore)
        {
            var keys = Keys(); string? archive = restore ? await Dialog.Pick(f) : null; if (restore && archive == null) return;
            var paths = ProfileArchive.List(Context()).Where(p => keys.Contains(p.Key)).Select(p => p.Path);
            if (!await Dialog.Confirm(f, restore ? "Восстановить профиль" : "Сбросить профиль", string.Join("\n", paths) + "\n\nЗавершите сеансы 1С. Прежние файлы будут сохранены в архив. Восстановление может создавать, заменять и убирать файлы для возврата к состоянию архива.")) return;
            string backup = await Task.Run(() => ProfileArchive.Change(Context(), keys, archive, Path.Combine(State.Store.Folder, "ProfileRecovery"))); RefreshFiles(); await Dialog.Info(f, "Профиль изменён", "Копия прежнего состояния: " + backup);
        }
        f.Action("Сбросить выбранные…", () => Change(false)); f.Action("Восстановить выбранные из ZIP…", () => Change(true)); f.Note("GUID пользователя 1С указывается явно. Имя пользователя Linux или логин его не определяют. Пустой GUID базы оставляет общие файлы. ZIP профиля не содержит информационную базу."); RefreshFiles(); await f.ShowDialog<bool>(this);
    }
    private async Task RestoreDeleted()
    {
        RequireEdit(); Need(State.Mode == "Разработчик", "Возврат файла базы доступен в режиме «Разработчик»."); string? file = await Dialog.Pick(this); if (file == null) return;
        if (new FileInfo(file).Length > 65536) throw new IOException("Слишком большая запись удаления."); var record = JsonSerializer.Deserialize<DeletedBase>(File.ReadAllText(file)) ?? throw new IOException("Повреждённая запись удаления.");
        if (!await Dialog.Confirm(this, "Вернуть файл базы", record.BaseName + "\n" + record.OriginalFile + "\nСуществующий файл не заменяется. Регистрацию затем добавьте заново или восстановите из снимка.")) return; DeletedBaseService.Restore(record); status.Text = "Файл базы возвращён. Регистрация восстанавливается отдельно.";
    }
    private async Task Recovery()
    {
        RequireEdit(); var operations = new[] { Path.Combine(State.Store.Folder, "RecoveryOperations"), Path.Combine(State.Store.Folder, "ProfileRecovery", "RecoveryOperations") }.SelectMany(FileRecovery.Pending).ToList();
        var f = new Dialog("Восстановление прерванных операций", 850, 620, "Закрыть"); var list = new ListBox { ItemsSource = operations, MinHeight = 250 }; f.Element(list);
        f.Action("Показать план", () => list.SelectedItem is RecoveryOperation op ? Dialog.Info(f, "План восстановления", FileRecovery.Preview(op)) : Task.CompletedTask);
        f.Action("Вернуть прежние файлы…", async () => { if (list.SelectedItem is not RecoveryOperation op || !await Dialog.Confirm(f, "Восстановить прежнее состояние", FileRecovery.Preview(op))) return; FileRecovery.Restore(op); f.Close(true); });
        f.Action("Принять уже выполненные изменения…", async () => { if (list.SelectedItem is not RecoveryOperation op || !await Dialog.Confirm(f, "Подтвердить текущее состояние", FileRecovery.Preview(op))) return; FileRecovery.AcceptApplied(op); f.Close(true); }); await f.ShowDialog<bool>(this);
        if (!State.Store.HasPendingRecovery()) { State.Replace(State.Store.Load()); State.RefreshOfficial(); ApplyTheme(); Refresh(); }
    }
    private async Task PortableCopy()
    {
        RequireEdit(); var f = new Dialog("Переносимая копия ВанБаз", 760, 420); f.PathField("folder", "Новый пустой каталог", folder: true); f.Check("data", "Включить каталог, историю, темы и настройки", true); f.Note("Копируются файлы приложения и, по выбору, catalog.json. Сами базы, кэш, журналы и секреты текущего сеанса не переносятся. На другом компьютере нужны .NET Runtime и зависимости Linux-интерфейса.");
        if (!await f.ShowDialog<bool>(this)) return; string target = Path.GetFullPath(f.Value("folder")); CacheService.EnsureOrdinaryPath(target); Need(!Directory.Exists(target) || !Directory.EnumerateFileSystemEntries(target).Any(), "Для копии нужен пустой каталог.");
        string source = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        Need(!target.StartsWith(source, RuntimePlatform.PathComparison), "Копия должна находиться вне каталога исходного приложения.");
        var manifest = LinuxPackage.Validate(AppContext.BaseDirectory); Directory.CreateDirectory(target);
        foreach (string relative in manifest.Files.Keys.Append(LinuxPackage.ManifestName))
        {
            string file = Path.Combine(AppContext.BaseDirectory, relative);
            CacheService.EnsureOrdinaryPath(file); string destination = Path.Combine(target, relative); Directory.CreateDirectory(Path.GetDirectoryName(destination)!); File.Copy(file, destination, false);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(destination, File.GetUnixFileMode(file));
        }
        if (f.Flag("data")) { var copy = State.Catalog.Copy(); copy.OfficialLists = new(); copy.ListSync.Clear(); var store = new CatalogStore(Path.Combine(target, "Data")); store.Save(copy); }
        status.Text = "Копия создана: " + target + ". Вложенный Data будет использован при запуске копии.";
    }
}
