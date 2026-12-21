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
        RequireEdit(); var p = State.Catalog.Settings; var f = new Dialog("Настройки ВанБаз", 780, 620);
        f.Section("Общие"); f.Choice("mode", "Режим работы", State.Mode, new[] { "Пользователь", "Специалист", "Разработчик" }).IsEnabled = !Program.Startup.LockMode;
        f.Choice("after", "После запуска базы", p.AfterLaunchAction, new[] { "Ничего не делать", "Свернуть в панель задач", "Свернуть в трей", "Закрыть ВанБаз" });
        f.Check("minimize", "При сворачивании скрывать в трей", p.MinimizeToTray);
        f.Check("close", "При закрытии скрывать в трей", p.CloseToTray); f.Check("escape", "Escape скрывает окно в трей", p.EscapeToTray);
        f.Check("tray", "Значок трея виден и открывает ВанБаз", TrayConfirmed);
        f.Note("В GNOME для трея может понадобиться расширение AppIndicator. Отметьте видимость после проверки значка. Пока она не подтверждена, окно не скрывается из панели задач. Повторный запуск приложения возвращает уже открытое окно.");
        f.Check("autorun", "Автозапуск при входе в рабочий стол", LinuxIntegration.AutostartEnabled);
        f.Check("snapshot", "Автоматический снимок каталога при запуске", p.AutoSnapshot); f.Text("days", "Интервал снимков, дней", p.AutoSnapshotDays.ToString());
        f.Check("history", "Вкладка «История»", p.ShowHistory);
        f.Check("starter", "Кнопка штатного стартера 1С", p.ShowStarter);
        f.Check("startmin", "Свернуть ВанБаз после открытия", p.StartMinimized);
        f.Choice("doubleclick", "Двойной щелчок новых баз", p.DefaultDoubleClickAction, DoubleClickActions);
        var applyToAll = f.Check("doubleall", "Применить выбранное действие ко всем существующим базам", false);
        f.Check("legacy", "Показывать регистрации 7.7", p.EnableLegacy77); f.Note("Нативного клиента 7.7 для Linux нет. Его регистрации можно хранить и переносить; запуск выполняется в Windows.");

        f.Section("Информационные базы"); f.Text("font", "Шрифт", p.FontName == "Tahoma" ? "DejaVu Sans" : p.FontName); f.Text("size", "Размер шрифта", p.FontSize.ToString(CultureInfo.InvariantCulture)); f.Text("height", "Высота строки", p.RowHeight.ToString(CultureInfo.InvariantCulture));
        f.Check("alpha", "Сортировать по наименованию", p.Alphabetical); f.Check("platform", "Колонка «Платформа»", p.ShowPlatform); f.Check("date", "Колонка «Дата»", p.ShowDate); f.Check("sizecol", "Колонка «Размер»", p.ShowSize);
        f.Check("headers", "Отображать заголовки колонок", p.ShowColumnHeaders);
        f.Check("tooltips", "Подсказки списка", p.ListTooltips);
        f.Check("groups", "Группы в начале списка", p.GroupsFirst);
        f.Check("counts", "Показывать количество дочерних баз", p.ShowCounts);
        f.Check("rowlaunch", "Отображать кнопку запуска в строке списка", p.ShowLaunchButtonInRow);
        f.Section("Версии платформы и каталоги"); f.Text("version", "Платформа по умолчанию", p.DefaultVersion); f.PathField("folder", "Каталог баз по умолчанию", p.DefaultFolder, folder: true);
        f.Text("roots", "Дополнительные каталоги платформ (по одному в строке)", string.Join("\n", p.PlatformRoots), true);
        f.Text("templates", "Каталоги шаблонов (по одному в строке)", string.Join("\n", p.TemplateRoots), true);
        f.Section("Общие списки");
        f.Text("configs", "Дополнительные файлы 1CEStart.cfg (по одному в строке)", p.SourceSettings.GetValueOrDefault("Linux.Configurations", ""), true);
        f.Section("Параметры запуска");
        f.Choice("connection", "Способ подключения", p.ConnectionMode, LaunchBehavior.ConnectionModes);
        f.Check("repeat", "Отслеживать повторный запуск базы", p.MonitorRepeatedLaunch);
        f.Section("Настройки платформы");
        f.Note("Проверьте доступные версии 1С и каталоги установки. Дополнительные каталоги задаются в разделе «Версии платформы и каталоги».");
        f.Action("Установленные платформы…", () => ShowPlatforms(f));
        f.Section("Оформление");
        f.Check("usecolors", "Использовать цветовое оформление списка", p.UseListColors);
        f.Check("exist", "Проверять существование локальных файловых баз", p.CheckExistence);
        f.Check("favoritecolor", "Выделять избранные базы цветом", p.UseFavoriteColor);
        var favorite = ColorField(f, "favorite", "Избранные базы", p.FavoriteColor);
        var families = new[] { "8.1", "8.2", "8.3", "8.4", "8.5" };
        foreach (var family in families)
        {
            f.Check("usecolor" + family, "Платформа " + family, !p.DisabledPlatformColors.Contains(family));
            ColorField(f, "color" + family, "Цвет шрифта", p.PlatformColors.GetValueOrDefault(family, "#141414"));
        }
        var missing = ColorField(f, "missing", "Недоступные базы", p.MissingColor);
        f.Check("missingbold", "Полужирный", p.MissingBold);
        f.Check("missingitalic", "Курсив", p.MissingItalic);
        f.Check("missingstrike", "Зачёркнутый", p.MissingStrike);
        f.Section("Стили");
        f.Action("Темы и избранные стили…", () => ChooseTheme(f));
        f.Section("Обновление");
        f.Text("feed", "HTTPS-канал Linux", p.SourceSettings.GetValueOrDefault("Linux.UpdateFeed", ""));
        f.Check("checkupdates", "Проверять канал при запуске", p.SourceSettings.GetValueOrDefault("Linux.CheckUpdates") == "1");
        f.Check("downloadupdates", "Автоматически загружать новый пакет", p.SourceSettings.GetValueOrDefault("Linux.DownloadUpdates") == "1");
        f.Note("Установка требует подтверждения. Проверить канал и установить пакет можно в меню «Сервис → Помощь → Обновления ВанБаз Linux».");
        f.Section("Сервис");
        f.Note("Для вызова ВанБаз из других программ назначьте сочетание клавиш в настройках рабочего стола Linux.");
        f.Action("Клавиши и действия…", () => ShowKeys(f));
        f.Section("PROXY"); f.Choice("proxy", "Режим", p.ProxyMode, new[] { "Авто", "Без прокси", "Указать прокси" }); f.Text("proxyurl", "Адрес прокси", p.ProxyUrl); f.Text("proxyuser", "Пользователь", p.ProxyUser); f.Password("proxypass", "Пароль на этот сеанс");
        f.Validate = () => { Need(ValidColor(favorite.Text) && ValidColor(missing.Text), "Цвета списка нужно указать в формате #RRGGBB."); Need(int.TryParse(f.Value("days"), out int days) && days is >= 1 and <= 3650, "Интервал: 1–3650 дней."); Need(double.TryParse(f.Value("size"), CultureInfo.InvariantCulture, out double size) && size is >= 10 and <= 28, "Размер шрифта: 10–28."); Need(double.TryParse(f.Value("height"), CultureInfo.InvariantCulture, out double height) && height is >= 22 and <= 56, "Высота строки: 22–56."); foreach (string path in Lines(f.Value("roots")).Concat(Lines(f.Value("templates")))) Need(Path.IsPathFullyQualified(path), "Нужны абсолютные пути Linux: " + path); return true; };
        f.UseTreeNavigation(("Общие", null), ("Информационные базы", null), ("Версии платформы и каталоги", "Информационные базы"),
            ("Общие списки", "Информационные базы"), ("Параметры запуска", null), ("Настройки платформы", "Параметры запуска"),
            ("Оформление", null), ("Стили", "Оформление"), ("Обновление", null), ("Сервис", null), ("PROXY", null));
        f.ApplyChanges = async () =>
        {
            RequireEdit();
            foreach (var family in families)
                Need(ValidColor(f.Value("color" + family)), $"Для платформы {family} выберите цвет в формате #RRGGBB.");
            string? changedMode = !Program.Startup.LockMode && f.Value("mode") != State.Mode ? f.Value("mode") : null;
            State.Change(c => { var s = c.Settings; if (changedMode != null) s.InterfaceMode = changedMode; s.AfterLaunchAction = f.Value("after"); s.MonitorRepeatedLaunch = f.Flag("repeat"); s.CloseToTray = f.Flag("close"); s.EscapeToTray = f.Flag("escape"); s.SourceSettings["Linux.TrayConfirmed"] = f.Flag("tray") ? "1" : "0";
                s.MinimizeToTray = f.Flag("minimize"); s.StartMinimized = f.Flag("startmin");
                s.DefaultDoubleClickAction = f.Value("doubleclick");
                if (f.Flag("doubleall")) foreach (var b in c.Bases) b.DoubleClickAction = s.DefaultDoubleClickAction;
                s.SourceSettings["Linux.UpdateFeed"] = f.Value("feed");
                s.SourceSettings["Linux.CheckUpdates"] = f.Flag("checkupdates") ? "1" : "0";
                s.SourceSettings["Linux.DownloadUpdates"] = f.Flag("downloadupdates") ? "1" : "0";
                s.ShowHistory = f.Flag("history"); s.ShowStarter = f.Flag("starter"); s.ShowColumnHeaders = f.Flag("headers");
                s.ListTooltips = f.Flag("tooltips"); s.GroupsFirst = f.Flag("groups"); s.ShowCounts = f.Flag("counts"); s.ShowLaunchButtonInRow = f.Flag("rowlaunch");
                s.UseListColors = f.Flag("usecolors"); s.CheckExistence = f.Flag("exist"); s.UseFavoriteColor = f.Flag("favoritecolor");
                s.FavoriteColor = f.Value("favorite"); s.MissingColor = f.Value("missing");
                foreach (var family in families)
                {
                    if (f.Flag("usecolor" + family)) s.DisabledPlatformColors.RemoveAll(v => v == family);
                    else if (!s.DisabledPlatformColors.Contains(family)) s.DisabledPlatformColors.Add(family);
                    string color = f.Value("color" + family);
                    if (color != "#141414" || s.PlatformColors.ContainsKey(family)) s.PlatformColors[family] = color;
                }
                s.MissingBold = f.Flag("missingbold"); s.MissingItalic = f.Flag("missingitalic"); s.MissingStrike = f.Flag("missingstrike");
                s.AutoSnapshot = f.Flag("snapshot"); s.AutoSnapshotDays = int.Parse(f.Value("days")); s.DefaultVersion = f.Value("version"); s.DefaultFolder = f.Value("folder"); s.PlatformRoots = Lines(f.Value("roots")); s.TemplateRoots = Lines(f.Value("templates")); s.ConnectionMode = f.Value("connection"); s.EnableLegacy77 = f.Flag("legacy");
                s.SourceSettings["Linux.Configurations"] = f.Value("configs"); s.FontName = f.Value("font"); s.FontSize = double.Parse(f.Value("size"), CultureInfo.InvariantCulture); s.RowHeight = double.Parse(f.Value("height"), CultureInfo.InvariantCulture); if (s.Alphabetical != f.Flag("alpha")) { s.SortColumn = ""; s.SortDescending = false; } s.Alphabetical = f.Flag("alpha"); s.ShowPlatform = f.Flag("platform"); s.ShowDate = f.Flag("date"); s.ShowSize = f.Flag("sizecol");
                s.ProxyMode = f.Value("proxy"); s.ProxyUrl = f.Value("proxyurl"); s.ProxyUser = f.Value("proxyuser"); if (f.Value("proxypass").Length > 0) s.ProxySecret = SecretStore.Protect(f.Value("proxypass")); });
            applyToAll.IsChecked = false;
            if (f.Flag("autorun") != LinuxIntegration.AutostartEnabled) LinuxIntegration.SetAutostart(f.Flag("autorun"), State.Store.Folder);
            if (changedMode != null) State.SessionMode = null;
            f.CloseAfterApply = !State.CanEdit;
            ApplyTheme(); await State.ScanPlatforms(); Refresh();
        };
        await f.ShowDialog<bool>(this);
    }
    private static List<string> Lines(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    private static bool ValidColor(string? text) => text is { Length: 7 } && text.StartsWith('#') && Color.TryParse(text, out _);
    private static TextBox ColorField(Dialog dialog, string key, string title, string initial)
    {
        var box = dialog.Text(key, title, initial);
        var button = dialog.FieldButton("Выбрать цвет…", async () =>
        {
            var value = await ColorPicker(ValidColor(box.Text) ? box.Text! : "#000000", dialog);
            if (value != null) box.Text = value;
        });
        void Preview()
        {
            if (!ValidColor(box.Text)) return;
            var color = Color.Parse(box.Text!);
            button.Background = new SolidColorBrush(color);
            button.Foreground = color.R * .2126 + color.G * .7152 + color.B * .0722 > 140 ? Brushes.Black : Brushes.White;
        }
        box.TextChanged += (_, _) => Preview(); Preview();
        return box;
    }
    public Task Themes() => ChooseTheme(this);
    private async Task ChooseTheme(Window owner)
    {
        RequireEdit();
        var preview = State.Catalog.Settings.Copy();
        var f = new Dialog("Темы и избранные стили", 820, 710);
        f.Section("Оформление");
        f.Note("Выбранная тема сразу видна в окнах. «Применить» сохранит её без закрытия окна. «Отмена» вернёт последнюю сохранённую тему.");
        var picker = f.Choice("theme", "Текущая тема", ThemeService.Selected(preview).Name, ThemeService.All(preview).Select(t => t.Name));
        var intensity = f.Text("intensity", "Выделение от 0 до 255", preview.SelectionIntensity.ToString());
        var favorites = new List<ComboBox>();
        var hover = new Button { Content = "Наведение" };
        var selected = new Button { Content = "Выделение" };
        var sample = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "Кнопки показывают разные состояния и меняют только этот образец." };
        void PaintSample()
        {
            hover.Background = colors["Hover"]; hover.BorderBrush = colors["Accent"];
            selected.Background = colors["Selection"]; selected.Foreground = colors["SelectionText"];
            sample.Foreground = colors["Muted"];
        }
        void Preview()
        {
            if (picker.SelectedItem is not string name || !int.TryParse(intensity.Text, out int value) || value is < 0 or > 255) return;
            preview.Theme = name; preview.SelectionIntensity = value; ApplyTheme(preview); Refresh(); PaintSample();
        }
        void Reload(string selected)
        {
            var names = ThemeService.All(preview).Select(t => t.Name).ToArray();
            picker.ItemsSource = names; picker.SelectedItem = selected;
            foreach (var box in favorites)
            {
                var old = box.SelectedItem as string;
                box.ItemsSource = names.Prepend("—").ToArray();
                box.SelectedItem = names.Contains(old) ? old : "—";
            }
            Preview();
        }
        picker.SelectionChanged += (_, _) => Preview();
        intensity.TextChanged += (_, _) => { if (f.IsVisible) Preview(); };
        f.Action("Импортировать тему .vsf или .json…", async () =>
        {
            var path = await Dialog.Pick(f); if (path == null) return;
            var theme = ThemeService.Read(path); ThemeService.Upsert(preview, theme); Reload(theme.Name);
        });
        f.Action("Загрузить палитры из папки Styles…", async () =>
        {
            var path = await Dialog.Pick(f, folder: true); if (path == null) return;
            int count = ThemeService.ImportFolder(preview, path); Reload(preview.Theme);
            await Dialog.Info(f, "Палитры", $"Импортировано тем: {count}. Чтобы оставить их, нажмите «Сохранить».");
        });
        f.Action("Создать или изменить палитру…", async () =>
        {
            var value = ThemeService.Selected(preview).Copy();
            var d = new Dialog("Цвета темы", 740, 650);
            d.Section("Палитра");
            d.Text("name", "Название", value.Name);
            string[] labels = { "Фон окна", "Фон списка и полей", "Текст", "Вторичный текст", "Границы", "Кнопки", "Наведение", "Акцент", "Выделение", "Текст выделения", "Группы", "Ошибки" };
            for (int i = 0; i < ThemeService.ColorKeys.Length; i++)
            {
                string key = ThemeService.ColorKeys[i];
                ColorField(d, key, labels[i], value.Colors[key]);
            }
            d.Validate = () =>
            {
                value.Name = d.Value("name"); value.Source = ""; value.SourceHash = "";
                foreach (string key in ThemeService.ColorKeys) value.Colors[key] = d.Value(key);
                ThemeService.Validate(value); return true;
            };
            if (!await d.ShowDialog<bool>(f)) return;
            ThemeService.Upsert(preview, value); Reload(value.Name);
        });
        f.Action("Экспортировать выбранную палитру…", async () =>
        {
            var path = await Dialog.Pick(f, save: true, name: "VanBaz-theme.json");
            if (path != null) File.WriteAllText(path, JsonSerializer.Serialize(ThemeService.Selected(preview), new JsonSerializerOptions { WriteIndented = true }));
        });
        f.Heading("Образец внешнего вида");
        f.Element(new ListBox { Height = 90, ItemsSource = new[] { "▸ Группа баз", "Учебная база · 8.3", "Другая учебная база · 8.4" }, SelectedIndex = 1 });
        var states = new WrapPanel();
        foreach (var button in new[] { new Button { Content = "Обычная" }, hover, selected, new Button { Content = "Недоступна", IsEnabled = false } })
        {
            button.Click += (_, _) => sample.Text = $"Нажата кнопка «{button.Content}».";
            states.Children.Add(button);
        }
        f.Element(states); f.Element(sample); PaintSample();
        f.Section("Пять избранных");
        f.Note("Эти темы можно выбрать на верхней панели главного окна.");
        for (int i = 0; i < 5; i++)
            favorites.Add(f.Choice("favorite" + i, "Стиль " + (i + 1), preview.FavoriteThemes.ElementAtOrDefault(i) ?? "—", ThemeService.All(preview).Select(t => t.Name).Prepend("—")));
        f.Validate = () => Need(int.TryParse(intensity.Text, out int value) && value is >= 0 and <= 255, "Укажите интенсивность выделения от 0 до 255.");
        f.ApplyChanges = () => Done(() =>
        {
            State.Change(c =>
            {
                c.Settings.Theme = f.Value("theme"); c.Settings.SelectionIntensity = int.Parse(f.Value("intensity"));
                c.Settings.Themes = preview.Themes.Select(t => t.Copy()).ToList();
                c.Settings.FavoriteThemes = favorites.Select(b => b.SelectedItem as string).OfType<string>().Where(n => n != "—").Distinct().Take(5).ToList();
            });
        });
        try { await f.ShowDialog<bool>(owner); }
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
        rowColors.Clear();
        var p = preview ?? State.Catalog.Settings; var theme = listTheme = ThemeService.Selected(p); var app = Application.Current!;
        app.RequestedThemeVariant = theme.Name.Contains("Тём", StringComparison.OrdinalIgnoreCase) || Color.Parse(theme.Colors["Window"]).R < 90 ? ThemeVariant.Dark : ThemeVariant.Light;
        if (themeStyles != null) app.Styles.Remove(themeStyles); themeStyles = new Styles();
        var surface = Color.Parse(theme.Colors["Surface"]);
        var selection = Color.Parse(theme.Colors["Selection"]);
        var amount = Math.Clamp(p.SelectionIntensity, 0, 255) / 255.0;
        byte Blend(byte a, byte b) => (byte)Math.Round(a + (b - a) * amount);
        foreach (var (name, value) in theme.Colors) colors[name] = SolidColorBrush.Parse(value);
        colors["Selection"] = new SolidColorBrush(Color.FromRgb(Blend(surface.R, selection.R), Blend(surface.G, selection.G), Blend(surface.B, selection.B)));
        IBrush Brush(string key) => colors[key];
        selectedName.Foreground = hint.Foreground = Brush("Accent");
        status.Foreground = details.Foreground = connection.Foreground = platformStatus.Foreground = buttons["OpenFolder"].Foreground = Brush("Muted");
        sessionCaption.Background = Brush("Window");
        summary.BorderBrush = sessionBorder.BorderBrush = Brush("Border");
        void Rule(Func<Selector?, Selector> match, params Setter[] setters)
        {
            var rule = new Style(match);
            foreach (var setter in setters) rule.Setters.Add(setter);
            themeStyles.Add(rule);
        }
        void Style<T>(params Setter[] setters) where T : Avalonia.StyledElement { var style = new Style(s => s.OfType<T>()); foreach (var setter in setters) style.Setters.Add(setter); themeStyles.Add(style); }
        Style<Window>(new Setter(BackgroundProperty, Brush("Window")), new Setter(ForegroundProperty, Brush("Text")), new Setter(FontFamilyProperty, new FontFamily(p.FontName == "Tahoma" ? "DejaVu Sans" : p.FontName)), new Setter(FontSizeProperty, Math.Clamp(p.FontSize, 10, 28)));
        Rule(s => s.OfType<DataGridRow>().Class(":pointerover").Not(x => x.Class(":selected")).Descendant().OfType<DataGridCell>(), new Setter(BackgroundProperty, Brush("Hover")));
        Style<TextBox>(new Setter(BackgroundProperty, Brush("Surface")), new Setter(ForegroundProperty, Brush("Text")), new Setter(BorderBrushProperty, Brush("Border")));
        Style<ComboBox>(new Setter(BackgroundProperty, Brush("Surface")), new Setter(ForegroundProperty, Brush("Text")));
        Style<DataGrid>(new Setter(BackgroundProperty, Brush("Surface")), new Setter(ForegroundProperty, Brush("Text")), new Setter(DataGrid.GridLinesVisibilityProperty, DataGridGridLinesVisibility.All), new Setter(DataGrid.VerticalGridLinesBrushProperty, Brush("Window")), new Setter(DataGrid.HorizontalGridLinesBrushProperty, Brush("Window")));
        Style<DataGridColumnHeader>(new Setter(BackgroundProperty, Brush("Group")), new Setter(ForegroundProperty, Brush("Text")), new Setter(FontSizeProperty, 12d));
        Style<RadioButton>(new Setter(ForegroundProperty, Brush("Text")));
        // Paint selected cells above the row selection overlay in SimpleTheme.
        var selectedCell = new Style(s => s.OfType<DataGridRow>().Class(":selected").Descendant().OfType<DataGridCell>());
        selectedCell.Setters.Add(new Setter(BackgroundProperty, Brush("Selection")));
        selectedCell.Setters.Add(new Setter(ForegroundProperty, Brush("SelectionText")));
        themeStyles.Add(selectedCell);
        Style<DataGridRow>(new Setter(BackgroundProperty, Brush("Surface")));
        Rule(s => s.OfType<DataGridRow>().Class("group"), new Setter(BackgroundProperty, Brush("Group")));
        Rule(s => s.OfType<TreeViewItem>().Class(":selected"), new Setter(BackgroundProperty, Brush("Selection")), new Setter(ForegroundProperty, Brush("SelectionText")));
        Rule(s => s.OfType<StackPanel>().Class("rowActions"), new Setter(IsVisibleProperty, false));
        foreach (var state in new[] { ":selected", ":pointerover" })
            Rule(s => s.OfType<DataGridRow>().Class(state).Not(x => x.Class("group")).Descendant().OfType<StackPanel>().Class("rowActions"), new Setter(IsVisibleProperty, true));
        var selected = new Style(s => s.OfType<DataGridRow>().Class(":selected")); selected.Setters.Add(new Setter(BackgroundProperty, Brush("Selection"))); selected.Setters.Add(new Setter(ForegroundProperty, Brush("SelectionText"))); themeStyles.Add(selected);
        var rowHover = new Style(s => s.OfType<DataGridRow>().Class(":pointerover").Not(x => x.Class(":selected"))); rowHover.Setters.Add(new Setter(BackgroundProperty, Brush("Hover"))); themeStyles.Add(rowHover);
        Style<ListBox>(new Setter(BackgroundProperty, Brush("Surface")), new Setter(ForegroundProperty, Brush("Text")));
        Style<Button>(new Setter(BackgroundProperty, Brush("Button")), new Setter(ForegroundProperty, Brush("Text")), new Setter(BorderBrushProperty, Brush("Border")));
        Rule(s => s.OfType<Button>().Class("tool"), new Setter(BackgroundProperty, Brushes.Transparent), new Setter(BorderBrushProperty, Brushes.Transparent));
        Rule(s => s.OfType<Button>().Class("activeTab"), new Setter(BackgroundProperty, Brush("Selection")), new Setter(ForegroundProperty, Brush("SelectionText")), new Setter(BorderBrushProperty, Brush("Border")));
        Rule(s => s.OfType<Button>().Class(":pointerover"), new Setter(BackgroundProperty, Brush("Hover")), new Setter(BorderBrushProperty, Brush("Accent")));
        Rule(s => s.OfType<Button>().Class(":pressed"), new Setter(BackgroundProperty, Brush("Selection")), new Setter(ForegroundProperty, Brush("SelectionText")));
        app.Styles.Add(themeStyles);
    }
}
