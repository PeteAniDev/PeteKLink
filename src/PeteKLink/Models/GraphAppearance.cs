using System.Globalization;
using System.Windows.Media;

namespace PeteKLink.Models;

/// <summary>How bug or note nodes look and pull on the graph.</summary>
public sealed class OverlayAppearance
{
    public double NodeSize { get; set; } = 1;
    public double LinkThickness { get; set; } = 1;
    public double LinkDistance { get; set; } = 75;
    public double LinkForce { get; set; } = 0.35;
    public string Color { get; set; } = "Red";

    public OverlayAppearance Clone() => (OverlayAppearance)MemberwiseClone();
}

/// <summary>Graph View look and forces (Graph settings panel). Saved in settings.json.</summary>
public sealed class GraphAppearance
{
    // Display
    public bool Arrows { get; set; }
    public double NodeSize { get; set; } = 1;
    public double LinkThickness { get; set; } = 1;

    // Forces
    public double CenterForce { get; set; } = 0.5;
    public double RepelForce { get; set; } = 10;
    public double LinkForce { get; set; } = 1;
    public double LinkDistance { get; set; } = 42;

    public OverlayAppearance Bugs { get; set; } = new() { Color = "Red" };
    public OverlayAppearance Notes { get; set; } = new() { Color = "Amber" };

    public GraphAppearance Clone()
    {
        var c = (GraphAppearance)MemberwiseClone();
        c.Bugs = Bugs.Clone();
        c.Notes = Notes.Clone();
        return c;
    }

    /// <summary>The values the layout depends on, to tell whether a change needs the simulation to run again.</summary>
    public string ForceKey() => string.Join("|", NodeSize, CenterForce, RepelForce, LinkForce, LinkDistance,
        Bugs.NodeSize, Bugs.LinkDistance, Bugs.LinkForce, Notes.NodeSize, Notes.LinkDistance, Notes.LinkForce);

    /// <summary>Sets one value by name ("arrows", "nodesize", "bugs.color", ...), for --appearance in snapshots.</summary>
    public bool Set(string key, string value)
    {
        var parts = key.ToLowerInvariant().Split('.');
        double D() => double.Parse(value, CultureInfo.InvariantCulture);
        if (parts.Length == 2)
        {
            var o = parts[0] switch { "bugs" => Bugs, "notes" => Notes, _ => null };
            if (o is null) return false;
            switch (parts[1])
            {
                case "nodesize": o.NodeSize = D(); return true;
                case "linkthickness": o.LinkThickness = D(); return true;
                case "linkdistance": o.LinkDistance = D(); return true;
                case "linkforce": o.LinkForce = D(); return true;
                case "color": o.Color = value; return true;
            }
            return false;
        }
        switch (parts[0])
        {
            case "arrows": Arrows = value is "1" or "true" or "on"; return true;
            case "nodesize": NodeSize = D(); return true;
            case "linkthickness": LinkThickness = D(); return true;
            case "centerforce": CenterForce = D(); return true;
            case "repelforce": RepelForce = D(); return true;
            case "linkforce": LinkForce = D(); return true;
            case "linkdistance": LinkDistance = D(); return true;
        }
        return false;
    }
}

/// <summary>The colors bugs and notes can take: a fill, a dark edge/label color, and a link color.</summary>
public sealed record OverlayColor(string Name, SolidColorBrush Fill, SolidColorBrush Dark, SolidColorBrush Line)
{
    public static readonly IReadOnlyList<OverlayColor> All = new[]
    {
        Make("Red", "#D73A49", "#9E1C2C", "#D73A49"),
        Make("Orange", "#F66A0A", "#A04100", "#F66A0A"),
        Make("Amber", "#F9C513", "#8A6100", "#D4A72C"),
        Make("Green", "#28A745", "#1E7E34", "#28A745"),
        Make("Teal", "#1B9AAA", "#0E5C66", "#1B9AAA"),
        Make("Blue", "#0366D6", "#044289", "#2188FF"),
        Make("Purple", "#6F42C1", "#4C2889", "#8A63D2"),
        Make("Pink", "#EA4AAA", "#9C1D6A", "#EA4AAA"),
    };

    public static OverlayColor Get(string? name, string fallback) =>
        All.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))
        ?? All.First(c => c.Name == fallback);

    static OverlayColor Make(string name, string fill, string dark, string line) => new(name, Brush(fill), Brush(dark), Brush(line));

    static SolidColorBrush Brush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
