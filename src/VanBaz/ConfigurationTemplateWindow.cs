using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Win32;

namespace VanBaz;

public sealed class ConfigurationTemplateWindow : Window
{
    public ConfigurationTemplate? SelectedTemplate { get; private set; }
    public ConfigurationTemplateWindow(IEnumerable<string> roots, string platform)
    {
        Title = "Установленные шаблоны конфигураций"; Width = 970; Height = 590; WindowStartupLocation = WindowStartupLocation.CenterOwner; DialogBehavior.FitToScreen(this);
        var root = new DockPanel { Margin = new Thickness(12) }; Content = root;
        var top = new DockPanel(); DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        var scan = new Button { Content = "Обновить" }; DockPanel.SetDock(scan, Dock.Right); top.Children.Add(scan);
        var browse = new Button { Content = "Добавить каталог…" }; DockPanel.SetDock(browse, Dock.Right); top.Children.Add(browse);
        var paths = new TextBox { Text = string.Join(Environment.NewLine, roots), AcceptsReturn = true, Height = 58, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, ToolTip = "Каталоги шаблонов, по одному в строке" }; top.Children.Add(paths);
        var footer = new DockPanel { Margin = new Thickness(0, 8, 0, 0) }; DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        var choose = new Button { Content = "Выбрать", IsDefault = true, IsEnabled = false }; DockPanel.SetDock(choose, Dock.Right); footer.Children.Add(choose);
        var close = new Button { Content = "Отмена", IsCancel = true }; close.Click += (_, _) => Close(); DockPanel.SetDock(close, Dock.Right); footer.Children.Add(close);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap }; footer.Children.Add(status);
        var tree = new TreeView { Width = 230, Margin = new Thickness(0, 8, 8, 0) }; DockPanel.SetDock(tree, Dock.Left); root.Children.Add(tree);
        var grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, Margin = new Thickness(0, 8, 0, 0) }; root.Children.Add(grid);
        foreach (var c in new[] { ("Наименование", "Name", 160d), ("Версия", "Version", 100d), ("Платформа", "Platform", 70d), ("Назначение", "Purpose", 190d), ("Источник", "Source", 200d), ("Состояние", "Status", 200d) }) grid.Columns.Add(new DataGridTextColumn { Header = c.Item1, Binding = new Binding(c.Item2), Width = c.Item3 });
        List<ConfigurationTemplate> rows = new(); CancellationTokenSource? cancellation = null;
        tree.SelectedItemChanged += (_, _) => grid.ItemsSource = tree.SelectedItem is TreeViewItem { Tag: string vendor } ? rows.Where(r => r.Vendor == vendor).ToList() : rows;
        grid.SelectionChanged += (_, _) => { choose.IsEnabled = cancellation == null && grid.SelectedItem is ConfigurationTemplate { Available: true }; status.Text = grid.SelectedItem is ConfigurationTemplate t ? t.Source + "\n" + t.Status : "Выберите доступный шаблон CF."; };
        void Select() { if (cancellation == null && grid.SelectedItem is ConfigurationTemplate { Available: true } item) { SelectedTemplate = item; DialogResult = true; } }
        choose.Click += (_, _) => Select(); grid.MouseDoubleClick += (_, e) => { if (DialogBehavior.OnItem(e.OriginalSource)) Select(); };
        async Task Refresh()
        {
            if (cancellation != null) return; cancellation = new(); scan.IsEnabled = browse.IsEnabled = choose.IsEnabled = grid.IsEnabled = tree.IsEnabled = false; status.Text = "Чтение каталогов шаблонов…";
            try { string[] selectedRoots = paths.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries); rows = await Task.Run(() => ConfigurationTemplates.Scan(selectedRoots, platform, cancellation.Token)); tree.Items.Clear(); tree.Items.Add(new TreeViewItem { Header = "Все шаблоны", IsSelected = true }); foreach (string vendor in rows.Select(r => r.Vendor).Distinct()) tree.Items.Add(new TreeViewItem { Header = vendor, Tag = vendor }); grid.ItemsSource = rows; status.Text = "Найдено: " + rows.Count + ". Доступно CF: " + rows.Count(r => r.Available); }
            catch (OperationCanceledException) { } catch (Exception ex) { status.Text = ex.Message; }
            finally { cancellation?.Dispose(); cancellation = null; scan.IsEnabled = browse.IsEnabled = grid.IsEnabled = tree.IsEnabled = true; choose.IsEnabled = grid.SelectedItem is ConfigurationTemplate { Available: true }; }
        }
        scan.Click += async (_, _) => await Refresh(); browse.Click += async (_, _) => { var picker = new OpenFolderDialog(); if (picker.ShowDialog(this) == true) { paths.Text += Environment.NewLine + picker.FolderName; await Refresh(); } };
        Loaded += async (_, _) => await Refresh(); Closing += (_, _) => cancellation?.Cancel();
    }
}
