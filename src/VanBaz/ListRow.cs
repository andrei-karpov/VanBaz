namespace VanBaz;

public class ListRow : System.ComponentModel.INotifyPropertyChanged
{
    // Keep a snapshot of displayed values. The underlying entry can be edited in place.
    public BaseEntry? Entry { get; set; }
    public bool IsGroup { get; set; }
    public string GroupKey { get; set; } = "";
    public string Name { get; set; } = "";
    public string Icon { get; set; } = "▣";
    public System.Windows.Controls.Image? DisclosureImage => IsGroup ? UiIcons.Icon(Icon == "▸" ? "tree-closed" : "tree-open") : null;
    public System.Windows.Media.ImageSource IconImage => UiIcons.Drawing(IsGroup ? GroupKey == "@favorites" ? "★" : Icon == "▸" ? "folder" : "folder-open" : Entry?.Kind == "Server" ? "server" : Entry?.Kind == "Web" ? "web" : "file");
    public bool MissingBold { get; set; }
    public bool MissingItalic { get; set; }
    public bool MissingStrike { get; set; }
    public string FavoriteGlyph { get; set; } = "☆";
    public string Version { get; set; } = "";
    public string Date { get; set; } = "";
    public string Size { get; set; } = "";
    public string Hint { get; set; } = "";
    public string Foreground { get; set; } = "#141414";
    public int Indent { get; set; }
    public System.Windows.Thickness Indentation => new(Indent, 0, 0, 0);

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    internal void UpdateFrom(ListRow row)
    {
        if (SameDisplay(row)) return;
        Entry = row.Entry;
        IsGroup = row.IsGroup;
        Name = row.Name;
        GroupKey = row.GroupKey;
        Icon = row.Icon;
        MissingBold = row.MissingBold;
        MissingItalic = row.MissingItalic;
        MissingStrike = row.MissingStrike;
        FavoriteGlyph = row.FavoriteGlyph;
        Version = row.Version;
        Date = row.Date;
        Size = row.Size;
        Hint = row.Hint;
        Foreground = row.Foreground;
        Indent = row.Indent;
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(null));
    }

    internal bool SameDisplay(ListRow other) =>
        Entry == other.Entry && IsGroup == other.IsGroup && Name == other.Name && GroupKey == other.GroupKey && Icon == other.Icon &&
        Version == other.Version && FavoriteGlyph == other.FavoriteGlyph && Date == other.Date && Size == other.Size &&
        Hint == other.Hint && Foreground == other.Foreground && Indent == other.Indent &&
        MissingBold == other.MissingBold && MissingItalic == other.MissingItalic && MissingStrike == other.MissingStrike;
}
