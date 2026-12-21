using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace VanBaz.Desktop;

public sealed class Dialog : Window
{
    private readonly DockPanel root = new();
    private readonly StackPanel body = new() { Spacing = 5, Margin = new Thickness(14) };
    private readonly ContentControl view = new();
    private readonly List<(string Name, StackPanel Panel)> sections = new();
    private readonly ListBox navigation = new() { Name = "DialogSections", Width = 165, Margin = new Thickness(6) };
    private readonly ScrollViewer sectionView = new();
    private StackPanel Panel => sections.LastOrDefault().Panel ?? body;
    private readonly Dictionary<string, Control> fields = new();
    private readonly TextBlock error = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Firebrick, Margin = new Thickness(8) };
    private readonly Button accept;
    private readonly Button apply = new() { Name = "DialogApply", Content = "Применить", MinWidth = 95, HorizontalContentAlignment = HorizontalAlignment.Center, IsVisible = false };
    public Func<Task>? ApplyChanges { get; set; }
    public bool CloseAfterApply { get; set; }
    private readonly List<Button> actions = new();
    private bool actionBusy, deliberateClose;
    public Func<bool>? Validate { get; set; }
    public Dialog(string title, double width = 720, double height = 600, string acceptText = "Сохранить")
    {
        Title = title; Width = width; Height = height; MinWidth = 390; MinHeight = 260; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Content = root;
        FontSize = 12;
        SizeChanged += (_, _) => navigation.Width = Math.Clamp(Bounds.Width * .25, 130, 200);
        var bottom = new StackPanel(); DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom); bottom.Children.Add(error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8) }; bottom.Children.Add(buttons);
        accept = new Button { Name = "DialogAccept", Content = acceptText, IsDefault = true, MinWidth = 100, HorizontalContentAlignment = HorizontalAlignment.Center };
        var cancel = new Button { Name = "DialogCancel", Content = "Отмена", IsCancel = true, MinWidth = 100, HorizontalContentAlignment = HorizontalAlignment.Center }; buttons.Children.Add(apply); buttons.Children.Add(cancel); buttons.Children.Add(accept); cancel.Click += (_, _) => { if (!actionBusy) Close(false); };
        Opened += (_, _) => apply.IsVisible = ApplyChanges != null;
        async Task Commit(bool finish)
        {
            if (actionBusy) return;
            try
            {
                if (Validate?.Invoke() == false) return;
                if (ApplyChanges != null)
                {
                    actionBusy = true; apply.IsEnabled = accept.IsEnabled = view.IsEnabled = false;
                    await ApplyChanges();
                    error.Text = "";
                    actionBusy = false;
                }
                if (finish || CloseAfterApply) Close(true);
            }
            catch (Exception ex) { error.Text = ex.Message; }
            finally { actionBusy = false; apply.IsEnabled = accept.IsEnabled = view.IsEnabled = true; }
        }
        apply.Click += async (_, _) => await Commit(false);
        accept.Click += async (_, _) => await Commit(true);
        Closing += (_, e) => { if (actionBusy && !deliberateClose) { e.Cancel = true; error.Text = "Дождитесь завершения операции."; } };
        view.Content = new ScrollViewer { Content = body }; root.Children.Add(view);
        navigation.SelectionChanged += (_, _) => { if (navigation.SelectedIndex >= 0 && navigation.SelectedIndex < sections.Count) { sectionView.Content = sections[navigation.SelectedIndex].Panel; sectionView.Offset = new Vector(0, 0); } };
        navigation.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((title, _) => new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, MaxWidth = 174, Margin = new Thickness(2, 4) });
    }
    public TextBox TopText(string key, string label, string value)
    {
        var box = Text(key, label, value);
        var row = Panel.Children.Last();
        Panel.Children.Remove(row);
        row.Margin = new Thickness(10, 10, 10, 5);
        DockPanel.SetDock(row, Dock.Top); root.Children.Insert(0, row);
        return box;
    }
    public void UseTreeNavigation(params (string Name, string? Parent)[] nodes)
    {
        var grid = (Grid)view.Content!;
        grid.Children.Remove(navigation);
        var tree = new TreeView { Name = "SettingsNavigation", Width = 200, Margin = new Thickness(6), Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
        SizeChanged += (_, _) => tree.Width = Math.Clamp(Bounds.Width * .26, 130, 200);
        var items = new Dictionary<string, TreeViewItem>();
        foreach (var (name, parent) in nodes)
        {
            var item = new TreeViewItem
            {
                Header = new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap, MaxWidth = parent == null ? 158 : 134, Margin = new Thickness(3, 4) },
                IsExpanded = true, Tag = name
            };
            items.Add(name, item);
            if (parent == null) tree.Items.Add(item);
            else items[parent].Items.Add(item);
        }
        grid.Children.Add(tree);
        tree.SelectionChanged += (_, _) =>
        {
            if (tree.SelectedItem is TreeViewItem { Tag: string name }) navigation.SelectedItem = name;
        };
        tree.SelectedItem = items[nodes[0].Name];
    }
    public void SelectSection(int index) => navigation.SelectedIndex = index;
    public void Heading(string text) => Panel.Children.Add(new TextBlock { Text = text, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 5, 0, 2) });
    public void SetFieldVisible(string key, bool visible)
    {
        var control = fields[key];
        if (control.Parent is Grid row) row.IsVisible = visible;
        else control.IsVisible = visible;
    }
    public void Note(string text) => Panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 5) });
    public void Section(string title)
    {
        var panel = new StackPanel { Spacing = 5, Margin = new Thickness(14) }; panel.Children.Add(new TextBlock { Text = System.Text.RegularExpressions.Regex.Replace(title, @"^\d+\.\s+", ""), FontWeight = FontWeight.Bold, Margin = new Thickness(2, 5) }); sections.Add((title, panel));
        if (sections.Count == 1) body.Children.Add(panel);
        else
        {
            if (sections.Count == 2)
            {
                body.Children.Remove(sections[0].Panel); var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") }; grid.Children.Add(navigation); Grid.SetColumn(sectionView, 1); grid.Children.Add(sectionView); view.Content = grid;
            }
            navigation.ItemsSource = sections.Select(s => s.Name).ToList(); navigation.SelectedIndex = 0;
        }
    }
    public T Field<T>(string key, string label, T control) where T : Control
    {
        fields.Add(key, control); control.Name = "Field_" + key; Avalonia.Automation.AutomationProperties.SetName(control, label); ToolTip.SetTip(control, label);
        if (control is CheckBox check)
        {
            Avalonia.Automation.AutomationProperties.SetName(control, check.Content as string);
            ToolTip.SetTip(control, check.Content);
            check.Content = new TextBlock { Text = check.Content as string, TextWrapping = TextWrapping.Wrap };
            Panel.Children.Add(control); return control;
        }
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("155,*") };
        grid.SizeChanged += (_, e) => grid.ColumnDefinitions[0].Width = new GridLength(Math.Clamp(e.NewSize.Width * .34, 88, 155));
        grid.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 4) });
        Grid.SetColumn(control, 1); grid.Children.Add(control); Panel.Children.Add(grid); return control;
    }
    public TextBox Text(string key, string label, string value = "", bool multiline = false) => Field(key, label, new TextBox { Text = value, AcceptsReturn = multiline, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap, MinHeight = multiline ? 80 : 27 });
    public TextBox Password(string key, string label) => Field(key, label, new TextBox { PasswordChar = '●' });
    public ComboBox Choice(string key, string label, string value, IEnumerable<string> values)
    {
        var list = values.Distinct().ToList(); if (!list.Contains(value)) list.Insert(0, value);
        return Field(key, label, new ComboBox { ItemsSource = list, SelectedItem = value, HorizontalAlignment = HorizontalAlignment.Stretch });
    }
    public CheckBox Check(string key, string label, bool value) => Field(key, "", new CheckBox { Content = label, IsChecked = value });
    public TextBox PathField(string key, string label, string value = "", bool folder = false, bool save = false)
    {
        var box = Text(key, label, value); var button = new Button { Content = "…", Width = 29, HorizontalContentAlignment = HorizontalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        var row = (Grid)Panel.Children.Last(); row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto)); Grid.SetColumn(button, 2); row.Children.Add(button);
        box.PropertyChanged += (_, e) => { if (e.Property == TextBox.IsReadOnlyProperty) button.IsEnabled = !box.IsReadOnly; };
        button.Click += async (_, _) => { button.IsEnabled = false; try { var path = await Pick(this, folder, save); if (path != null) box.Text = path; } catch (Exception ex) { error.Text = ex.Message + " Можно ввести путь вручную."; } finally { button.IsEnabled = true; } }; return box;
    }
    public Button FieldButton(string title, Func<Task> action)
    {
        var row = (Grid)Panel.Children.Last();
        var button = Action(title, action);
        Panel.Children.Remove(button);
        row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        Grid.SetColumn(button, 2); row.Children.Add(button);
        button.Margin = new Thickness(5, 0, 0, 0);
        return button;
    }
    public Button Action(string label, Func<Task> action)
    {
        var button = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Left }; Panel.Children.Add(button);
        actions.Add(button);
        button.Click += async (_, _) => { if (actionBusy) return; actionBusy = true; foreach (var b in actions) b.IsEnabled = false; accept.IsEnabled = false; try { await action(); } catch (Exception ex) { error.Text = ex.Message; } finally { actionBusy = false; foreach (var b in actions) b.IsEnabled = true; accept.IsEnabled = true; } }; return button;
    }
    public new void Close(object? result) { deliberateClose = true; base.Close(result); }
    public void Element(Control control) => Panel.Children.Add(control);
    public string Value(string key) => fields[key] switch { TextBox t => t.Text ?? "", ComboBox c => c.SelectedItem as string ?? "", _ => "" };
    public bool Flag(string key) => ((CheckBox)fields[key]).IsChecked == true;
    public static async Task<string?> Pick(Window owner, bool folder = false, bool save = false, string? name = null)
    {
        if (folder) return (await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Выберите папку", AllowMultiple = false })).FirstOrDefault()?.TryGetLocalPath();
        if (save) return (await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Сохранить файл", SuggestedFileName = name }))?.TryGetLocalPath();
        return (await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Выберите файл", AllowMultiple = false })).FirstOrDefault()?.TryGetLocalPath();
    }
    public static async Task<bool> Confirm(Window owner, string title, string message)
    {
        var dialog = new Dialog(title, 690, 360, "Подтвердить"); dialog.accept.IsDefault = false; dialog.Note(message);
        // Destructive confirmations default to cancellation, including Enter.
        dialog.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { e.Handled = true; dialog.Close(false); } };
        return await dialog.ShowDialog<bool>(owner);
    }
    public static async Task Info(Window owner, string title, string text)
    {
        var dialog = new Dialog(title, 760, 520, "Закрыть");
        dialog.Element(new TextBox { Text = text, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 330 });
        await dialog.ShowDialog<bool>(owner);
    }
}
