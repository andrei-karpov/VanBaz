using System.Windows;
using System.Windows.Media;

namespace VanBaz;

public static partial class ThemeService
{
    private static Color ColorOf(string value) => (Color)ColorConverter.ConvertFromString(value);
    private static Color Blend(Color a, Color b, double amount) => Color.FromRgb(
        (byte)Math.Round(a.R * (1 - amount) + b.R * amount), (byte)Math.Round(a.G * (1 - amount) + b.G * amount), (byte)Math.Round(a.B * (1 - amount) + b.B * amount));
    private static double Luminance(Color c)
    {
        double Linear(byte v) { double n = v / 255.0; return n <= .04045 ? n / 12.92 : Math.Pow((n + .055) / 1.055, 2.4); }
        return .2126 * Linear(c.R) + .7152 * Linear(c.G) + .0722 * Linear(c.B);
    }
    private static double Contrast(Color a, Color b) => (Math.Max(Luminance(a), Luminance(b)) + .05) / (Math.Min(Luminance(a), Luminance(b)) + .05);
    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    public static string Readable(string color, string backgroundKey = "ThemeSurface")
    {
        var background = (Application.Current.TryFindResource(backgroundKey) as SolidColorBrush)?.Color ?? Colors.White;
        Color foreground;
        try { foreground = ColorOf(color); } catch { foreground = Colors.Black; }
        Color target = Luminance(background) < .3 ? Colors.White : Colors.Black;
        for (int step = 0; step < 20 && Contrast(foreground, background) < 4.5; step++) foreground = Blend(foreground, target, .15);
        return Hex(foreground);
    }
    public static string TextColor => Hex(((SolidColorBrush)Application.Current.FindResource("ThemeText")).Color);
    public static void Apply(Preferences p)
    {
        var theme = Selected(p);
        var colors = theme.Colors.ToDictionary(k => k.Key, k => ColorOf(k.Value));
        // VCL GrayText is intended for disabled controls; our notes must remain readable.
        Color mutedTarget = Luminance(colors["Window"]) < .3 ? Colors.White : Colors.Black;
        for (int step = 0; step < 20 && Contrast(colors["Muted"], colors["Window"]) < 4.5; step++)
            colors["Muted"] = Blend(colors["Muted"], mutedTarget, .15);
        colors["Selection"] = Blend(colors["Surface"], colors["Selection"], Math.Clamp(p.SelectionIntensity, 0, 255) / 255.0);
        if (Contrast(colors["Selection"], colors["SelectionText"]) < 4.5)
            colors["SelectionText"] = Luminance(colors["Selection"]) < .3 ? Colors.White : Colors.Black;
        var resources = Application.Current.Resources;
        foreach (var pair in colors) { var brush = new SolidColorBrush(pair.Value); brush.Freeze(); resources["Theme" + pair.Key] = brush; }
        void SystemBrush(ResourceKey key, string color) => resources[key] = resources["Theme" + color];
        SystemBrush(SystemColors.WindowBrushKey, "Surface"); SystemBrush(SystemColors.WindowTextBrushKey, "Text");
        SystemBrush(SystemColors.ControlBrushKey, "Window"); SystemBrush(SystemColors.ControlTextBrushKey, "Text");
        SystemBrush(SystemColors.GrayTextBrushKey, "Muted"); SystemBrush(SystemColors.HighlightBrushKey, "Selection");
        SystemBrush(SystemColors.HighlightTextBrushKey, "SelectionText");
        SystemBrush(SystemColors.InactiveSelectionHighlightBrushKey, "Selection"); SystemBrush(SystemColors.InactiveSelectionHighlightTextBrushKey, "SelectionText");
        SystemBrush(SystemColors.MenuBrushKey, "Surface"); SystemBrush(SystemColors.MenuTextBrushKey, "Text");
    }
}
