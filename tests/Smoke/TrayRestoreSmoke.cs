using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Runtime.InteropServices;
using VanBaz;
using Forms = System.Windows.Forms;

internal static class TrayRestoreSmoke
{
    private static object? Call(object target, string method, params object?[] args) => target.GetType()
        .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args);
    private static object? Field(object target, string name) => target.GetType()
        .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target);
    [DllImport("user32.dll")] private static extern bool GetKeyboardState(byte[] state);
    [DllImport("user32.dll")] private static extern bool SetKeyboardState(byte[] state);

    private static void CtrlClick(DataGrid grid, ListRow row)
    {
        // Only the test thread's virtual key table changes. No system input is sent.
        DependencyObject target = grid.Columns[0].GetCellContent(row);
        while (target is not DataGridCell) target = VisualTreeHelper.GetParent(target);
        var cell = (DataGridCell)target;
        var keys = new byte[256];
        if (!GetKeyboardState(keys)) throw new Exception("Cannot read the test thread keyboard state.");
        try
        {
            var ctrl = new byte[256]; ctrl[0x11] = ctrl[0xA2] = 0x80;
            if (!SetKeyboardState(ctrl) || Keyboard.Modifiers != ModifierKeys.Control) throw new Exception("Test Ctrl unavailable.");
            foreach (var routed in new[] { Mouse.PreviewMouseDownEvent, Mouse.MouseDownEvent, Mouse.MouseUpEvent })
                cell.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = routed });
        }
        finally { SetKeyboardState(keys); }
    }

    private static void Pump(int milliseconds = 250)
    {
        var frame = new DispatcherFrame(); var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; }; timer.Start(); Dispatcher.PushFrame(frame);
    }
    public static void Run(string folder)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            Application? app = null; MainWindow? main = null;
            try
            {
                Directory.CreateDirectory(folder); app = UiRegression.CreateApplication();
                var catalog = new Catalog(); catalog.Settings.AutoSnapshot = catalog.Settings.HotkeysEnabled = catalog.Settings.CloseToTray = false;
                catalog.Settings.MinimizeToTray = true; catalog.Settings.RestorePosition = false;
                catalog.Settings.AfterLaunchAction = "Свернуть в трей";
                catalog.Settings.CheckAppUpdates = catalog.Settings.ShowLaunchBalloon = false;
                string observer = Path.Combine(AppContext.BaseDirectory, "1cv8.exe");
                catalog.Bases.Add(new() { Name = "Учебная бухгалтерия", Favorite = true, Kind = "Server", Location = "example/finance", Client = "Обычный режим", Executable = observer });
                catalog.Bases.Add(new() { Name = "Учебная торговля", Kind = "Server", Location = "example/trade", Executable = observer });
                var store = new CatalogStore(Path.Combine(folder, "Data")); store.Save(catalog);
                main = new MainWindow(store, catalog); main.Show(); Pump();
                var tray = (Forms.NotifyIcon)Field(main, "tray")!;
                void Require(bool value, string message) { if (!value) throw new Exception(message); Console.WriteLine("PASS " + message); }
                void LeftClick() => Call(tray, "OnMouseClick", new Forms.MouseEventArgs(Forms.MouseButtons.Left, 1, 0, 0, 0));
                void Visible(WindowState state, string message) => Require(main.IsVisible && main.WindowState == state && main.Opacity == 1 && tray.Visible && Field(main, "trayPanel") == null, message);
                Require(tray.Visible, "tray icon visible while main window is open at startup");
                var grid = (DataGrid)main.FindName("BasesGrid");
                Require(FocusManager.GetFocusedElement(main) is DataGridCell cell && cell.DataContext == grid.SelectedItem,
                    "startup keyboard navigation starts on the selected row");
                var run = (Button)main.FindName("EnterpriseButton");
                var second = grid.Items.Cast<ListRow>().Single(r => r.Entry == catalog.Bases[1]);
                CtrlClick(grid, second);
                Require(grid.SelectedItems.Count == 2 && grid.SelectedItems.Contains(second), "Ctrl+click adds a base");
                CtrlClick(grid, second);
                Require(grid.SelectedItems.Count == 1 && !grid.SelectedItems.Contains(second), "Ctrl+click removes the base");
                grid.SelectAll();
                Pump(100);
                Require(grid.SelectionMode == DataGridSelectionMode.Extended && grid.SelectedItems.Count == 3 &&
                    grid.SelectedItems.Cast<ListRow>().All(row => !row.IsGroup) && run.IsEnabled &&
                    !(bool)Call(main, "Enabled", "delete")!, "selection excludes groups and blocks single-row actions");
                var area = (FrameworkElement)main.Content;
                var bitmap = new RenderTargetBitmap((int)area.ActualWidth, (int)area.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                var visual = new DrawingVisual();
                using (var context = visual.RenderOpen())
                {
                    var rect = new Rect(0, 0, area.ActualWidth, area.ActualHeight);
                    context.DrawRectangle(main.Background, null, rect);
                    context.DrawRectangle(new VisualBrush(area) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = rect }, null, rect);
                }
                bitmap.Render(visual);
                var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
                using (var file = File.Create(Path.Combine(folder, "selection.png"))) png.Save(file);
                string captures = Directory.CreateDirectory(Path.Combine(folder, Guid.NewGuid().ToString("N"))).FullName;
                Environment.SetEnvironmentVariable("VANBAZ_CAPTURE", captures);
                bool minimized = false;
                main.StateChanged += (_, _) => { if (main.IsVisible && main.WindowState == WindowState.Minimized) minimized = true; };
                run.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for (int i = 0; i < 60 && (main.IsVisible || Directory.GetFiles(captures, "*.json").Length < 2); i++) Pump(100);
                var launches = Directory.GetFiles(captures, "*.json").Select(File.ReadAllText).ToArray();
                Require(launches.Length == 2 && launches.Single(a => a.Contains("finance")).Contains("RunModeOrdinaryApplication") &&
                    launches.Single(a => a.Contains("trade")).Contains("AppAutoCheckMode") && catalog.History.Count == 2,
                    "two distinct client launches with individual settings and history");
                Require(minimized && !main.IsVisible && tray.Visible, "native minimize precedes tray hide after batch");
                LeftClick(); Pump();
                Require(grid.SelectedItems.Count == 3, "selection retained after saving history and restoring");
                var search = (TextBox)main.FindName("SearchBox");
                search.Text = "Учебная";
                Require(grid.SelectedItems.Count == 3, "matching the same rows preserves multiple selection");
                search.Text = "торговля";
                search.Clear();
                Require(grid.SelectedItems.Count == 1 && (grid.SelectedItem as ListRow)?.Entry?.Id == catalog.Bases[1].Id,
                    "filtered-out bases are not selected again when the search clears");
                grid.SelectAll();
                Call(main, "SelectBaseInList", catalog.Bases[1].Id);
                Require(grid.SelectedItems.Count == 1, "an explicit shortcut targets only its own base");
                var bounds = Call(main, "CurrentPixelBounds");
                catalog.Settings.CloseToTray = true;
                main.Close(); Pump(350);
                Require(!main.IsVisible && main.WindowState == WindowState.Minimized, "close-to-tray completes after Closing");
                LeftClick(); Pump();
                catalog.Settings.CloseToTray = false;
                for (int i = 0; i < 3; i++)
                {
                    Call(main, "HideToTray"); Pump(350); Require(!main.IsVisible && tray.Visible, "window hidden with tray icon, cycle " + i);
                    LeftClick(); Pump();
                    Console.WriteLine($"LEFT_CLICK: visible={main.IsVisible}, state={main.WindowState}, trayIcon={tray.Visible}, panel={Field(main, "trayPanel") is Window { IsVisible: true }}");
                    Visible(WindowState.Normal, "single NotifyIcon click restores main window, cycle " + i);
                    Require(Equals(Call(main, "CurrentPixelBounds"), bounds), "normal bounds retained, cycle " + i);
                }
                Call(main, "HideToTray"); LeftClick(); Pump(350); Visible(WindowState.Normal, "single click during minimize cancels pending hide");
                main.WindowState = WindowState.Maximized; Pump();
                var maximizedBounds = Call(main, "CurrentPixelBounds");
                Require(!Equals(maximizedBounds, bounds), "maximizing changes the native window bounds");
                SystemCommands.MinimizeWindow(main); Pump(400);
                Require(!main.IsVisible && tray.Visible, "native minimize of a maximized window hides to tray");
                LeftClick(); Pump(); Visible(WindowState.Maximized, "single click restores maximized state after minimization");
                Require(Equals(Call(main, "CurrentPixelBounds"), maximizedBounds), "maximized native bounds retained after minimize");
                Call(main, "HideToTray"); Pump(350); Call(tray, "OnDoubleClick", EventArgs.Empty); LeftClick(); Pump();
                Visible(WindowState.Maximized, "double-click and trailing click remain idempotent");
                Require(Equals(Call(main, "CurrentPixelBounds"), maximizedBounds), "double-click retains maximized native bounds");
                Call(main, "HideToTray"); Pump(350);
                using var menu = new Forms.ContextMenuStrip(); Call(main, "PopulateTrayMenu", menu);
                menu.Items.OfType<Forms.ToolStripMenuItem>().Single(x => x.Text == "Панель избранного").PerformClick(); Pump();
                var panel = Field(main, "trayPanel") as Window;
                Require(panel?.IsVisible == true && !main.IsVisible, "favorites panel remains accessible from context menu");
                menu.Items.OfType<Forms.ToolStripMenuItem>().Single(x => x.Text == "Открыть ВанБаз").PerformClick(); Pump();
                Visible(WindowState.Maximized, "context-menu Open restores window and closes favorites panel");
                Call(tray, "OnBalloonTipClosed");
                Require(tray.Visible && main.IsVisible, "closing a launch notification retains the tray icon");
                bool disposed = false; tray.Disposed += (_, _) => disposed = true;
                main.Close(); Pump();
                Require(disposed && Field(main, "tray") == null, "exiting disposes the notification icon");
                Console.WriteLine("PASS tray regression: real WPF window + NotifyIcon event handlers; synthetic catalog; no native mouse input or real 1C launch.");
            }
            catch (Exception ex) { failure = ex; }
            finally { main?.Close(); app?.Shutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        if (!thread.Join(30000)) throw new TimeoutException("Tray regression timed out");
        if (failure != null) throw failure;
    }
}
