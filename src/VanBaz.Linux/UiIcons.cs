using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace VanBaz.Desktop;

internal static class UiIcons
{
    private static readonly Dictionary<string, DrawingImage> Images = new();
    public static DrawingImage Drawing(string key)
    {
        if (Images.TryGetValue(key, out var saved)) return saved;
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing { Geometry = new RectangleGeometry(new Rect(0, 0, 16, 16)), Brush = Brushes.Transparent });
        IconPaths.Draw(key, (path, color, fill) =>
        {
            var brush = SolidColorBrush.Parse(color);
            group.Children.Add(new GeometryDrawing
            {
                Geometry = Geometry.Parse(path), Brush = fill ? brush : null,
                Pen = fill ? null : new Pen(brush, 1.5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round)
            });
        });
        return Images[key] = new DrawingImage { Drawing = group };
    }

    public static Image Icon(string key) => new() { Source = Drawing(key), Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
    public static StackPanel Label(string key, string text) => new()
    {
        Orientation = Orientation.Horizontal, Spacing = 4,
        Children = { Icon(key), new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } }
    };
}
