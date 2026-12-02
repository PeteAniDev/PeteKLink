using System.Windows.Media;
using PeteKLink.Models;

namespace PeteKLink.Controls;

/// <summary>Colors shared by code-drawn visuals and converters (GitHub Desktop light palette).</summary>
public static class Palette
{
    public static readonly SolidColorBrush Text = Make("#24292E");
    public static readonly SolidColorBrush TextSecondary = Make("#586069");
    public static readonly SolidColorBrush TextMuted = Make("#959DA5");
    public static readonly SolidColorBrush Accent = Make("#0366D6");
    public static readonly SolidColorBrush AccentSoft = Make("#C8E1FF");
    public static readonly SolidColorBrush Line = Make("#D1D5DA");
    public static readonly SolidColorBrush NodeStroke = Make("#444D56");
    public static readonly SolidColorBrush FolderFill = Make("#F1F8FF");
    public static readonly SolidColorBrush FileFill = Make("#FFFFFF");
    public static readonly SolidColorBrush Canvas = Make("#FFFFFF");
    public static readonly SolidColorBrush LabelHalo = Make("#D9FFFFFF");

    public static readonly SolidColorBrush Added = Make("#28A745");
    public static readonly SolidColorBrush Modified = Make("#E36209");
    public static readonly SolidColorBrush Deleted = Make("#D73A49");
    public static readonly SolidColorBrush Renamed = Make("#6F42C1");
    public static readonly SolidColorBrush AddedDark = Make("#1E7E34");
    public static readonly SolidColorBrush DeletedDark = Make("#9E1C2C");
    public static readonly SolidColorBrush Amber = Make("#F9C513");
    public static readonly SolidColorBrush AmberDark = Make("#8A6100");
    public static readonly SolidColorBrush AmberLine = Make("#D4A72C");

    public static readonly SolidColorBrush AddedFill = Make("#DCFFE4");
    public static readonly SolidColorBrush ModifiedFill = Make("#FFF1E5");
    public static readonly SolidColorBrush DeletedFill = Make("#FFE3E6");
    public static readonly SolidColorBrush RenamedFill = Make("#F1EBFB");

    public static SolidColorBrush? ForChange(ChangeKind kind) => kind switch
    {
        ChangeKind.Added => Added,
        ChangeKind.Modified => Modified,
        ChangeKind.Deleted => Deleted,
        ChangeKind.Renamed => Renamed,
        _ => null,
    };

    public static SolidColorBrush? FillForChange(ChangeKind kind) => kind switch
    {
        ChangeKind.Added => AddedFill,
        ChangeKind.Modified => ModifiedFill,
        ChangeKind.Deleted => DeletedFill,
        ChangeKind.Renamed => RenamedFill,
        _ => null,
    };

    public static SolidColorBrush Make(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
