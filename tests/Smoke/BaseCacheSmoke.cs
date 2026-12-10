using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VanBaz;

internal static class BaseCacheSmoke
{
    public static void Run(string folder)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var app = new App(isolatedStartup: true); app.InitializeComponent(); app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            MainWindow? main = null;
            try
            {
                Directory.CreateDirectory(folder);
                void Require(bool ok, string detail) { if (!ok) throw new Exception(detail); }
                void Reject(Action action) { try { action(); } catch (Exception ex) when (ex is IOException or InvalidOperationException) { return; } throw new Exception("Unsafe path accepted"); }
                string profile = Path.Combine(folder, "WindowsProfile"), localData = Path.Combine(profile, "AppData", "Local"), roamingData = Path.Combine(profile, "AppData", "Roaming");
                Directory.CreateDirectory(localData); Directory.CreateDirectory(roamingData);
                var entry = new BaseEntry { Id = "11111111-2222-3333-4444-555555555555", Name = "Учебная база", Version = "8.3.27.1719", Kind = "File", Location = Path.Combine(folder, "FictionalBase") };
                foreach (var pair in new[] { ("8.1.15", "1cv81"), ("8.2", "1cv82"), ("8.3.27.1719", "1cv8") })
                {
                    entry.Version = pair.Item1;
                    Require(BaseProfileDirectories.Resolve(entry, true, localData).Path == Path.Combine(localData, "1C", pair.Item2, entry.Id), "Version or Local path");
                    Require(BaseProfileDirectories.Resolve(entry, false, roamingData).Path == Path.Combine(roamingData, "1C", pair.Item2, entry.Id), "Roaming path");
                }
                string redirect = Path.Combine(folder, "Кэш с пробелами"), originalRoot = Path.Combine(localData, "1C", "1cv8"); Directory.CreateDirectory(originalRoot);
                File.WriteAllText(Path.Combine(originalRoot, "location.cfg"), "location=\"" + redirect.Replace('\\', '/') + "\";\n");
                Require(BaseProfileDirectories.Resolve(entry, true, localData).Root == redirect && CacheService.ProfileRoots(profile, true, false, "1cv8").Single() == redirect, "Redirect must be shared with discovery and recovery");
                Console.WriteLine("PASS Local/Roaming, 8.1/8.2/8.3, location.cfg and recovery roots");
                string id = entry.Id; entry.Id = "../wrong"; Reject(() => BaseProfileDirectories.Resolve(entry, true, localData)); entry.Id = id;
                File.WriteAllText(Path.Combine(originalRoot, "location.cfg"), "location=../outside;"); Reject(() => BaseProfileDirectories.Resolve(entry, true, localData));
                File.WriteAllText(Path.Combine(originalRoot, "location.cfg"), "location=" + redirect + ";");
                Console.WriteLine("PASS invalid ID and relative redirection rejected");
                var catalog = new Catalog(); catalog.Bases.Add(entry); var store = new CatalogStore(Path.Combine(folder, "Data")); store.Save(catalog);
                var catalogBefore = File.ReadAllBytes(store.FilePath);
                main = new MainWindow(store, catalog, true); main.Show(); main.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                var grid = (DataGrid)main.FindName("BasesGrid"); grid.SelectedItem = grid.Items.Cast<ListRow>().First(r => r.Entry?.Id == entry.Id);
                object Call(string method, params object[] args) => typeof(MainWindow).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, args)!;
                ContextMenu Menu() => (ContextMenu)Call("BaseActions");
                var menu = Menu(); var headers = menu.Items.OfType<MenuItem>().Select(m => m.Header.ToString()).ToArray();
                int clear = Array.IndexOf(headers, "Очистить временные файлы"), open = Array.IndexOf(headers, "Открыть каталог");
                Require(clear == Array.IndexOf(headers, "Удалить из списка…") + 1 && open == clear + 1 && Array.IndexOf(headers, "Переименовать…") == open + 1, "Original context-menu placement");
                Require(menu.Items.OfType<MenuItem>().Where(m => m.Header.ToString() is "Очистить временные файлы" or "Открыть каталог").All(m => m.Items.Count == 2), "Both menus must have Local and Roaming actions");
                entry.Id = "invalid-id"; Require(Menu().Items.OfType<MenuItem>().Where(m => m.Header.ToString() is "Очистить временные файлы" or "Открыть каталог").All(m => !m.IsEnabled && ((TextBlock)m.ToolTip).Text.Contains("корректным ID")), "Invalid ID must disable cache commands and explain why on hover"); entry.Id = id;
                foreach (var kind in new[] { "Server", "Web" }) { entry.Kind = kind; Require(Menu().Items.OfType<MenuItem>().Any(m => m.Header.ToString() == "Очистить временные файлы") == (kind == "Server"), "Server/Web applicability"); }
                entry.Kind = "File"; entry.Version = "7.7"; Require(!Menu().Items.OfType<MenuItem>().Any(m => m.Header.ToString() == "Очистить временные файлы"), "No 8.x cache for 7.7"); entry.Version = "8.3";
                Console.WriteLine("PASS context-menu order, two branches, File/Server/Web/7.7 applicability");
                var cache = BaseProfileDirectories.Resolve(entry, false, roamingData); Directory.CreateDirectory(cache.Path);
                File.WriteAllText(Path.Combine(cache.Path, "1Cv8.pfl"), "saved settings"); File.WriteAllText(Path.Combine(cache.Path, "cache.bin"), "cache");
                string other = Path.Combine(cache.Root, "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"); Directory.CreateDirectory(other); File.WriteAllText(Path.Combine(other, "keep"), "another base");
                FormDialog Dialog(bool running) => (FormDialog)Call("CreateBaseCacheDialog", cache, false, (Func<bool>)(() => running), (Action<CacheFolder>)(item => CacheService.Move(item, false)));
                void Show(FormDialog dialog, Action<FormDialog> action)
                {
                    dialog.Loaded += (_, _) => dialog.Dispatcher.BeginInvoke(() => { try { action(dialog); } catch (Exception ex) { failure = ex; dialog.Close(); } }, DispatcherPriority.ApplicationIdle);
                    dialog.ShowDialog(); if (failure != null) throw failure;
                }
                Button Button(FormDialog d, string text) => Descendants(d).OfType<Button>().Single(b => b.Content?.ToString() == text);
                void Click(FormDialog d, string text) => Button(d, text).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Show(Dialog(false), d => { Require(Button(d, "Отмена").IsDefault && !Button(d, "Очистить").IsDefault, "Destructive dialog must default to cancel"); Render(d, Path.Combine(folder, "clear-roaming.png")); Click(d, "Отмена"); });
                Show(Dialog(true), d => { Click(d, "Очистить"); Require(d.IsVisible && Descendants(d).OfType<TextBlock>().Any(t => t.Text.Contains("Завершите сеансы 1С")), "Running client must block clearing without closing dialog"); Click(d, "Отмена"); });
                Require(File.ReadAllText(Path.Combine(cache.Path, "1Cv8.pfl")) == "saved settings", "Cancel/block changed files");
                Console.WriteLine("PASS real WPF confirm/cancel buttons, safe default and running-client block");
                Show(Dialog(false), d => Click(d, "Очистить"));
                Require(!Directory.Exists(cache.Path) && File.ReadAllText(Path.Combine(other, "keep")) == "another base", "Clear must affect only selected base");
                var saved = CacheService.Find(CacheService.ProfileRoots(profile, false, true, "1cv8"), new[] { entry }, true).Single(); CacheService.Move(saved, true);
                Require(File.ReadAllText(Path.Combine(cache.Path, "1Cv8.pfl")) == "saved settings" && File.ReadAllText(Path.Combine(cache.Path, "cache.bin")) == "cache" && catalogBefore.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Quarantine restore or catalog preservation");
                Console.WriteLine("PASS full selected-folder quarantine, restore, sibling and catalog preserved");
                menu.PlacementTarget = grid; menu.IsOpen = true; menu.UpdateLayout(); Render(menu, Path.Combine(folder, "base-context.png")); menu.IsOpen = false;
                Console.WriteLine("PASS base-cache: synthetic files only; WPF button events, no native mouse input or real 1C launch.");
            }
            catch (Exception ex) { failure = ex; }
            finally { main?.Close(); app.Shutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        if (!thread.Join(45000)) throw new TimeoutException("Base-cache smoke timed out");
        if (failure != null) throw failure;
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) { var child = VisualTreeHelper.GetChild(root, i); yield return child; foreach (var nested in Descendants(child)) yield return nested; }
    }
    private static void Render(FrameworkElement element, string path)
    {
        element.UpdateLayout(); var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth), (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32); bitmap.Render(element);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var stream = File.Create(path); encoder.Save(stream);
    }
}
