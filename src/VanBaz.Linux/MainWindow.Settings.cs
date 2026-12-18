using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace VanBaz.Desktop;

public sealed partial class MainWindow
{
    public async Task Settings()
    {
        RequireEdit(); var p = State.Catalog.Settings; var f = new Dialog("Настройки ВанБаз", 790, 760);
        f.Section("Общие"); f.Choice("mode", "Режим работы", State.Mode, new[] { "Пользователь", "Специалист", "Разработчик" }).IsEnabled = !Program.Startup.LockMode;
        f.Choice("after", "После запуска базы", p.AfterLaunchAction, new[] { "Ничего не делать", "Свернуть в панель задач", "Свернуть в трей", "Закрыть ВанБаз" });
        f.Check("repeat", "Предупреждать о повторном запуске через ВанБаз", p.MonitorRepeatedLaunch);
        f.Check("minimize", "При сворачивании скрывать в трей", p.MinimizeToTray);
        f.Check("close", "При закрытии скрывать в трей", p.CloseToTray); f.Check("escape", "Escape скрывает окно в трей", p.EscapeToTray);
        f.Check("tray", "Значок трея виден и открывает ВанБаз", TrayConfirmed);
        f.Note("В GNOME для трея может понадобиться расширение AppIndicator. Отметьте видимость после проверки значка. Пока она не подтверждена, окно не скрывается из панели задач. Повторный запуск приложения возвращает уже открытое окно.");
        f.Check("autorun", "Автозапуск при входе в рабочий стол", LinuxIntegration.AutostartEnabled);
        f.Check("snapshot", "Автоматический снимок каталога при запуске", p.AutoSnapshot); f.Text("days", "Интервал снимков, дней", p.AutoSnapshotDays.ToString());
        f.Section("Информационные базы"); f.Text("version", "Платформа по умолчанию", p.DefaultVersion); f.PathField("folder", "Каталог баз по умолчанию", p.DefaultFolder, folder: true);
        f.Text("roots", "Дополнительные каталоги платформ (по одному в строке)", string.Join("\n", p.PlatformRoots), true);
        f.Text("templates", "Каталоги шаблонов (по одному в строке)", string.Join("\n", p.TemplateRoots), true);
        f.Text("configs", "Дополнительные файлы 1CEStart.cfg (по одному в строке)", p.SourceSettings.GetValueOrDefault("Linux.Configurations", ""), true);
        f.Choice("connection", "Способ подключения", p.ConnectionMode, LaunchBehavior.ConnectionModes);
        f.Check("legacy", "Показывать регистрации 7.7", p.EnableLegacy77); f.Note("Нативного клиента 7.7 для Linux нет. Его регистрации можно хранить и переносить; запуск выполняется в Windows.");
        f.Section("Список и оформление"); f.Text("font", "Шрифт", p.FontName == "Tahoma" ? "DejaVu Sans" : p.FontName); f.Text("size", "Размер шрифта", p.FontSize.ToString(CultureInfo.InvariantCulture)); f.Text("height", "Высота строки", p.RowHeight.ToString(CultureInfo.InvariantCulture));
        f.Check("alpha", "Сортировать по наименованию", p.Alphabetical); f.Check("platform", "Колонка «Платформа»", p.ShowPlatform); f.Check("date", "Колонка «Дата»", p.ShowDate); f.Check("sizecol", "Колонка «Размер»", p.ShowSize);
        f.Section("Прокси для проверки релизов"); f.Choice("proxy", "Режим", p.ProxyMode, new[] { "Авто", "Без прокси", "Указать прокси" }); f.Text("proxyurl", "Адрес прокси", p.ProxyUrl); f.Text("proxyuser", "Пользователь", p.ProxyUser); f.Password("proxypass", "Пароль на этот сеанс");
        f.Validate = () => { Need(int.TryParse(f.Value("days"), out int days) && days is >= 1 and <= 3650, "Интервал: 1–3650 дней."); Need(double.TryParse(f.Value("size"), CultureInfo.InvariantCulture, out double size) && size is >= 10 and <= 28, "Размер шрифта: 10–28."); Need(double.TryParse(f.Value("height"), CultureInfo.InvariantCulture, out double height) && height is >= 22 and <= 56, "Высота строки: 22–56."); foreach (string path in Lines(f.Value("roots")).Concat(Lines(f.Value("templates")))) Need(Path.IsPathFullyQualified(path), "Нужны абсолютные пути Linux: " + path); return true; };
        if (!await f.ShowDialog<bool>(this)) return;
        string? changedMode = !Program.Startup.LockMode && f.Value("mode") != State.Mode ? f.Value("mode") : null;
        State.Change(c => { var s = c.Settings; if (changedMode != null) s.InterfaceMode = changedMode; s.AfterLaunchAction = f.Value("after"); s.MonitorRepeatedLaunch = f.Flag("repeat"); s.CloseToTray = f.Flag("close"); s.EscapeToTray = f.Flag("escape"); s.SourceSettings["Linux.TrayConfirmed"] = f.Flag("tray") ? "1" : "0";
            s.MinimizeToTray = f.Flag("minimize");
            s.AutoSnapshot = f.Flag("snapshot"); s.AutoSnapshotDays = int.Parse(f.Value("days")); s.DefaultVersion = f.Value("version"); s.DefaultFolder = f.Value("folder"); s.PlatformRoots = Lines(f.Value("roots")); s.TemplateRoots = Lines(f.Value("templates")); s.ConnectionMode = f.Value("connection"); s.EnableLegacy77 = f.Flag("legacy");
            s.SourceSettings["Linux.Configurations"] = f.Value("configs"); s.FontName = f.Value("font"); s.FontSize = double.Parse(f.Value("size"), CultureInfo.InvariantCulture); s.RowHeight = double.Parse(f.Value("height"), CultureInfo.InvariantCulture); if (s.Alphabetical != f.Flag("alpha")) { s.SortColumn = ""; s.SortDescending = false; } s.Alphabetical = f.Flag("alpha"); s.ShowPlatform = f.Flag("platform"); s.ShowDate = f.Flag("date"); s.ShowSize = f.Flag("sizecol");
            s.ProxyMode = f.Value("proxy"); s.ProxyUrl = f.Value("proxyurl"); s.ProxyUser = f.Value("proxyuser"); if (f.Value("proxypass").Length > 0) s.ProxySecret = SecretStore.Protect(f.Value("proxypass")); });
        if (f.Flag("autorun") != LinuxIntegration.AutostartEnabled) LinuxIntegration.SetAutostart(f.Flag("autorun"), State.Store.Folder);
        if (changedMode != null) State.SessionMode = null;
        ApplyTheme(); await State.ScanPlatforms(); Refresh();
    }
    private static List<string> Lines(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    public async Task Themes()
    {
        RequireEdit(); var f = new Dialog("Темы и палитры", 750, 620); var picker = f.Choice("theme", "Тема", State.Catalog.Settings.Theme, ThemeService.All(State.Catalog.Settings).Select(t => t.Name));
        picker.SelectionChanged += (_, _) => { var copy = State.Catalog.Copy().Settings; copy.Theme = f.Value("theme"); ApplyTheme(copy); Refresh(); };
        f.Note("Выбор темы показывает её предварительно. «Сохранить» применяет её; отмена возвращает прежнее оформление.");
        f.Action("Создать / изменить палитру…", async () =>
        {
            var value = ThemeService.All(State.Catalog.Settings).Single(t => t.Name == f.Value("theme")).Copy(); var d = new Dialog("Палитра", 740, 740); d.Text("name", "Название", value.Name);
            var inputs = new Dictionary<string, TextBox>();
            foreach (string key in ThemeService.ColorKeys)
            {
                var input = d.Text(key, key, value.Colors[key]); inputs[key] = input;
                d.Action("Выбрать цвет «" + key + "»…", async () => { var chosen = await ColorPicker(input.Text ?? "#000000", d); if (chosen != null) input.Text = chosen; });
            }
            d.Validate = () => { value.Name = d.Value("name"); foreach (string key in ThemeService.ColorKeys) value.Colors[key] = inputs[key].Text ?? ""; ThemeService.Validate(value); return true; };
            if (!await d.ShowDialog<bool>(f)) return; State.Change(c => { ThemeService.Upsert(c.Settings, value); c.Settings.Theme = value.Name; }); picker.ItemsSource = ThemeService.All(State.Catalog.Settings).Select(t => t.Name).ToList(); picker.SelectedItem = value.Name; ApplyTheme();
        });
        f.Action("Импорт JSON / VSF…", async () => { string? path = await Dialog.Pick(f); if (path == null) return; var theme = ThemeService.Read(path); State.Change(c => ThemeService.Upsert(c.Settings, theme)); picker.ItemsSource = ThemeService.All(State.Catalog.Settings).Select(t => t.Name).ToList(); picker.SelectedItem = theme.Name; });
        f.Action("Экспорт JSON…", async () => { string? path = await Dialog.Pick(f, save: true, name: "VanBaz-theme.json"); if (path != null) File.WriteAllText(path, JsonSerializer.Serialize(ThemeService.All(State.Catalog.Settings).Single(t => t.Name == f.Value("theme")), new JsonSerializerOptions { WriteIndented = true })); });
        try { if (await f.ShowDialog<bool>(this)) State.Change(c => c.Settings.Theme = f.Value("theme")); }
        finally { ApplyTheme(); Refresh(); }
    }
    private static async Task<string?> ColorPicker(string initial, Window owner)
    {
        var color = Color.Parse(initial); var d = new Dialog("Выбор цвета", 640, 570, "Выбрать"); var preview = new Border { Height = 85, Background = new SolidColorBrush(color), Margin = new Thickness(5) }; d.Element(preview);
        var red = d.Field("r", "Красный", new Slider { Minimum = 0, Maximum = 255, Value = color.R, TickFrequency = 1, IsSnapToTickEnabled = true });
        var green = d.Field("g", "Зелёный", new Slider { Minimum = 0, Maximum = 255, Value = color.G, TickFrequency = 1, IsSnapToTickEnabled = true });
        var blue = d.Field("b", "Синий", new Slider { Minimum = 0, Maximum = 255, Value = color.B, TickFrequency = 1, IsSnapToTickEnabled = true }); var hex = d.Text("hex", "Код цвета", initial);
        bool updating = false;
        void Update() { if (updating) return; updating = true; color = Color.FromRgb((byte)red.Value, (byte)green.Value, (byte)blue.Value); preview.Background = new SolidColorBrush(color); hex.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}"; updating = false; }
        foreach (var slider in new[] { red, green, blue }) slider.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty) Update(); };
        hex.TextChanged += (_, _) => { if (updating || !Color.TryParse(hex.Text, out var c)) return; updating = true; red.Value = c.R; green.Value = c.G; blue.Value = c.B; preview.Background = new SolidColorBrush(c); updating = false; };
        var swatches = new WrapPanel(); d.Element(swatches);
        foreach (string sample in new[] { "#FFFFFF", "#000000", "#808080", "#227BAA", "#287EB0", "#16836D", "#FFE733", "#8A0D06", "#FF0000", "#00FF00", "#0000FF", "#F2F2F2", "#25282D", "#365F85", "#80C7F0", "#FF9393" })
        { var b = new Button { Background = SolidColorBrush.Parse(sample), Width = 45, Height = 28 }; ToolTip.SetTip(b, sample); b.Click += (_, _) => hex.Text = sample; swatches.Children.Add(b); }
        d.Validate = () => Need(hex.Text?.Length == 7 && Color.TryParse(hex.Text, out _), "Укажите цвет #RRGGBB."); return await d.ShowDialog<bool>(owner) ? hex.Text : null;
    }
    public void ApplyTheme(Preferences? preview = null)
    {
        var p = preview ?? State.Catalog.Settings; listTheme = p; var theme = ThemeService.Selected(p); var app = Application.Current!;
        app.RequestedThemeVariant = theme.Name.Contains("Тём", StringComparison.OrdinalIgnoreCase) || Color.Parse(theme.Colors["Window"]).R < 90 ? ThemeVariant.Dark : ThemeVariant.Light;
        if (themeStyles != null) app.Styles.Remove(themeStyles); themeStyles = new Styles();
        IBrush Brush(string key) => SolidColorBrush.Parse(theme.Colors[key]);
        void Style<T>(params Setter[] setters) where T : Avalonia.StyledElement { var style = new Style(s => s.OfType<T>()); foreach (var setter in setters) style.Setters.Add(setter); themeStyles.Add(style); }
        Style<Window>(new Setter(BackgroundProperty, Brush("Window")), new Setter(ForegroundProperty, Brush("Text")), new Setter(FontFamilyProperty, new FontFamily(p.FontName == "Tahoma" ? "DejaVu Sans" : p.FontName)), new Setter(FontSizeProperty, Math.Clamp(p.FontSize, 10, 28)));
        Style<TextBox>(new Setter(BackgroundProperty, Brush("Surface")), new Setter(ForegroundProperty, Brush("Text")), new Setter(BorderBrushProperty, Brush("Border")));
        Style<ComboBox>(new Setter(BackgroundProperty, Brush("Surface")), new Setter(ForegroundProperty, Brush("Text")));
        Style<DataGrid>(new Setter(BackgroundProperty, Brush("Surface")), new Setter(ForegroundProperty, Brush("Text")));
        // Paint selected cells above the row selection overlay in SimpleTheme.
        var selectedCell = new Style(s => s.OfType<DataGridRow>().Class(":selected").Descendant().OfType<DataGridCell>());
        selectedCell.Setters.Add(new Setter(BackgroundProperty, Brush("Selection")));
        selectedCell.Setters.Add(new Setter(ForegroundProperty, Brush("SelectionText")));
        themeStyles.Add(selectedCell);
        Style<DataGridRow>(new Setter(BackgroundProperty, Brush("Surface")), new Setter(ForegroundProperty, new Avalonia.Data.Binding(nameof(CatalogRow.Foreground))));
        var selected = new Style(s => s.OfType<DataGridRow>().Class(":selected")); selected.Setters.Add(new Setter(BackgroundProperty, Brush("Selection"))); selected.Setters.Add(new Setter(ForegroundProperty, Brush("SelectionText"))); themeStyles.Add(selected);
        var rowHover = new Style(s => s.OfType<DataGridRow>().Class(":pointerover").Not(x => x.Class(":selected"))); rowHover.Setters.Add(new Setter(BackgroundProperty, Brush("Hover"))); themeStyles.Add(rowHover);
        Style<ListBox>(new Setter(BackgroundProperty, Brush("Surface")), new Setter(ForegroundProperty, Brush("Text")));
        Style<Button>(new Setter(BackgroundProperty, Brush("Button")), new Setter(ForegroundProperty, Brush("Text")), new Setter(BorderBrushProperty, Brush("Border")));
        var hover = new Style(s => s.OfType<Button>().Class(":pointerover")); hover.Setters.Add(new Setter(BackgroundProperty, Brush("Hover"))); themeStyles.Add(hover); app.Styles.Add(themeStyles);
    }
}
