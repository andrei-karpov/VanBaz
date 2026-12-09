using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using VanBaz;

internal static class DragDropSmoke
{
    public static void Run(string folder)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var app = new App(isolatedStartup: true); app.InitializeComponent(); app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try
            {
                var cases = new (string Name, bool Alphabetical, string Column, bool Descending, string Target, string Group, bool NoOp)[]
                {
                    (Name: "alphabetical-self", Alphabetical: true, Column: "", Descending: false, Target: "alpha", Group: "Группа А", NoOp: true),
                    ("alphabetical-same-group", true, "", false, "zulu", "Группа А", true),
                    ("alphabetical-own-group-header", true, "", false, "group:Группа А", "Группа А", true),
                    ("alphabetical-cross-group", true, "", false, "other", "Группа Б", false),
                    ("alphabetical-root", true, "", false, "@all", "", false),
                    ("column-same-group", false, "Name", true, "zulu", "Группа А", true),
                    ("column-cross-group", false, "Version", true, "other", "Группа Б", false),
                    ("manual-self", false, "", false, "alpha", "Группа А", true),
                    ("manual-reorder", false, "", false, "zulu", "Группа А", false),
                    ("favorites", true, "Name", true, "@favorites", "Группа А", false)
                };
                foreach (var test in cases)
                {
                    var catalog = new Catalog(); catalog.Settings.InterfaceMode = "Разработчик";
                    catalog.Settings.AutoSnapshot = catalog.Settings.HotkeysEnabled = catalog.Settings.CloseToTray = catalog.Settings.RestorePosition = false;
                    catalog.Settings.Alphabetical = test.Alphabetical; catalog.Settings.SortColumn = test.Column; catalog.Settings.SortDescending = test.Descending;
                    catalog.Bases.AddRange(new[]
                    {
                        new BaseEntry { Id = "zulu", Name = "Яблоко", Group = "Группа А", Order = 0, Location = Path.Combine(folder, "FictionalZ") },
                        new BaseEntry { Id = "alpha", Name = "Альфа", Group = "Группа А", Order = 512, Location = Path.Combine(folder, "FictionalA") },
                        new BaseEntry { Id = "other", Name = "Другая", Group = "Группа Б", Order = 42, Location = Path.Combine(folder, "FictionalB"), Favorite = true }
                    });
                    catalog.Groups.AddRange(new[] { new BaseGroup { Path = "Группа Б" }, new BaseGroup { Path = "Группа А" } });
                    var store = new CatalogStore(Path.Combine(folder, test.Name)); store.Save(catalog);
                    var main = new MainWindow(store, catalog, true);
                    try
                    {
                        main.Show(); main.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); main.UpdateLayout();
                        var grid = (DataGrid)main.FindName("BasesGrid");
                        string[] Groups() => grid.Items.Cast<ListRow>().Where(r => r.IsGroup).Select(r => r.GroupKey).ToArray();
                        string[] Names() => grid.Items.Cast<ListRow>().Where(r => r.Entry is { Group: "Группа А" }).Select(r => r.Entry!.Name).ToArray();
                        void Require(bool condition, string detail) { if (!condition) throw new Exception(test.Name + ": " + detail); }
                        var before = File.ReadAllBytes(store.FilePath); var groups = Groups(); var names = Names();
                        var item = grid.Items.Cast<ListRow>().First(r => r.Entry?.Id == test.Target || r.GroupKey == test.Target);
                        grid.ScrollIntoView(item); main.UpdateLayout();
                        var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(item);
                        Require(row != null, "drop target must be an actual grid row");
                        var constructor = typeof(DragEventArgs).GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Single(c => c.GetParameters().Length == 5);
                        var drop = (DragEventArgs)constructor.Invoke(new object[] { new DataObject("VanBaz.Base", "alpha"), DragDropKeyStates.None, DragDropEffects.Move, row!, new Point(5, 5) });
                        drop.RoutedEvent = DragDrop.DropEvent; drop.Source = row; row!.RaiseEvent(drop);
                        var saved = store.Load(); var moved = saved.Bases.Single(b => b.Id == "alpha");
                        Require(drop.Handled && moved.Group == test.Group, "drop handling or resulting group");
                        Require(catalog.Settings.Alphabetical == test.Alphabetical && saved.Settings.Alphabetical == test.Alphabetical && saved.Settings.SortColumn == test.Column && saved.Settings.SortDescending == test.Descending, "sorting must survive in memory and on disk");
                        Require(groups.SequenceEqual(Groups()), "group ordering must survive");
                        Require(saved.Bases.Count == 3 && saved.Bases.Single(b => b.Id == "other").Order == 42, "unrelated base and its manual order must survive");
                        if (test.NoOp) Require(before.SequenceEqual(File.ReadAllBytes(store.FilePath)) && names.SequenceEqual(Names()) && drop.Effects == DragDropEffects.None, "no-op must not reorder or write the catalog");
                        else Require(drop.Effects == DragDropEffects.Move, "successful change must report Move");
                        if (test.Name == "manual-reorder") Require(Names().SequenceEqual(new[] { "Альфа", "Яблоко" }), "manual reordering must remain available");
                        if (test.Name == "favorites") Require(moved.Favorite && moved.Order == 512, "favorite drop must not move or reorder the base");
                        if (test.Column.Length > 0) Require(grid.Columns.Single(c => c.SortMemberPath == test.Column).SortDirection == (test.Descending ? System.ComponentModel.ListSortDirection.Descending : System.ComponentModel.ListSortDirection.Ascending), "column sort arrow must survive");
                        Console.WriteLine("PASS " + test.Name);
                    }
                    finally { main.Close(); }
                }
                Console.WriteLine("PASS drag/drop: actual WPF Drop events; synthetic catalog; no native mouse input or real 1C launch.");
            }
            catch (Exception ex) { failure = ex; }
            finally { app.Shutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        if (!thread.Join(45000)) throw new TimeoutException("Drag/drop regression timed out");
        if (failure != null) throw failure;
    }
}
