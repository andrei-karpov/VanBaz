namespace VanBaz;

public class ListRow
{
    public BaseEntry? Entry { get; set; }
    public bool IsGroup { get; set; }
    public string GroupKey { get; set; } = "";
    public string Name { get; set; } = "";
    public string Icon { get; set; } = "▣";
    public System.Windows.Controls.Image DisclosureImage => UiIcons.Icon(Icon == "▸" ? "tree-closed" : "tree-open");
    public System.Windows.Media.ImageSource IconImage => UiIcons.Drawing(IsGroup ? GroupKey == "@favorites" ? "★" : Icon == "▸" ? "folder" : "folder-open" : Entry?.Kind == "Server" ? "server" : Entry?.Kind == "Web" ? "web" : "file");
    public bool MissingBold { get; set; }
    public bool MissingItalic { get; set; }
    public bool MissingStrike { get; set; }
    public string FavoriteGlyph => Entry?.Favorite == true ? "★" : "☆";
    public string Version => Entry == null ? "" : Entry.Version.Length == 0 ? "Авто" : Entry.Version;
    public string Date { get; set; } = "";
    public string Size { get; set; } = "";
    public string Hint { get; set; } = "";
    public string Foreground { get; set; } = "#141414";
    public int Indent { get; set; }
    public System.Windows.Thickness Indentation => new(Indent, 0, 0, 0);
}
