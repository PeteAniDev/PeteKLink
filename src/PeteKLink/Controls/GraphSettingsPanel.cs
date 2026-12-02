using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

using PeteKLink.Models;

namespace PeteKLink.Controls;

/// <summary>The Graph settings panel: Display, Forces, Bugs and Notes sections of sliders, a switch and color swatches.
/// Edits <see cref="Look"/> and raises <see cref="Changed"/>; the window passes the result to the graph and saves it.</summary>
public sealed class GraphSettingsPanel : StackPanel
{
    readonly List<Action> _refresh = new();
    readonly ISet<string> _openSections;
    bool _syncing;

    public GraphAppearance Look { get; private set; }

    /// <summary>Raised after any setting changed (not while loading values).</summary>
    public event Action? Changed;
    public event Action? AnimateRequested;

    /// <summary>The Name distance slider (its value is the window's: a radius, or "All" at the maximum).</summary>
    public Slider LabelRadiusSlider { get; }
    public TextBlock LabelRadiusText { get; }

    public GraphSettingsPanel(GraphAppearance look, ISet<string> openSections)
    {
        Look = look.Clone();
        _openSections = openSections;

        LabelRadiusSlider = MakeSlider(40, 640, 20);
        LabelRadiusSlider.Value = 640;
        LabelRadiusText = ValueText();

        var display = Section("Display", "display");
        display.Children.Add(SwitchRow("Arrows", () => Look.Arrows, v => Look.Arrows = v,
            "Arrowheads at the end of each link (folder → content, bug or note → file)."));
        display.Children.Add(Row("Name distance", LabelRadiusSlider, LabelRadiusText,
            "Show a node's name only while the cursor is this close to it. All: every name. The selected and hovered nodes always show theirs."));
        display.Children.Add(SliderRow("Node size", 0.3, 3, 0.05, "0.00", () => Look.NodeSize, v => Look.NodeSize = v));
        display.Children.Add(SliderRow("Link thickness", 0.2, 4, 0.05, "0.00", () => Look.LinkThickness, v => Look.LinkThickness = v));
        var animate = new Button { Content = "Animate", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 2),
            ToolTip = "Lay the graph out again from scratch" };
        animate.SetResourceReference(StyleProperty, "DefaultButton");
        animate.Click += (_, _) => AnimateRequested?.Invoke();
        display.Children.Add(animate);

        var forces = Section("Forces", "forces");
        forces.Children.Add(SliderRow("Center force", 0, 1, 0.01, "0.00", () => Look.CenterForce, v => Look.CenterForce = v,
            "How strongly everything is pulled towards the middle"));
        forces.Children.Add(SliderRow("Repel force", 0, 20, 0.1, "0.00", () => Look.RepelForce, v => Look.RepelForce = v,
            "How strongly nodes push each other apart"));
        forces.Children.Add(SliderRow("Link force", 0, 1, 0.01, "0.00", () => Look.LinkForce, v => Look.LinkForce = v,
            "How strongly links pull a folder and its contents to their length"));
        forces.Children.Add(SliderRow("Link distance", 10, 250, 1, "0", () => Look.LinkDistance, v => Look.LinkDistance = v,
            "Base length of a link (bigger nodes and busy folders add to it)"));

        OverlaySection("Bugs", "bugs", () => Look.Bugs, "open bugs (fixed stay green, ignored grey)");
        OverlaySection("Notes", "notes", () => Look.Notes, "notes and the has-notes dot");

        var reset = new Button { Content = "Reset to defaults", HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(10, 8, 10, 8), ToolTip = "Display, forces, bugs and notes (not Name distance)" };
        reset.SetResourceReference(StyleProperty, "LinkButton");
        reset.Click += (_, _) => { Load(new GraphAppearance()); Changed?.Invoke(); };
        Children.Add(reset);

        Refresh();
    }

    /// <summary>Shows these values (without raising Changed).</summary>
    public void Load(GraphAppearance look)
    {
        Look = look.Clone();
        Refresh();
    }

    void Refresh()
    {
        _syncing = true;
        try { foreach (var r in _refresh) r(); }
        finally { _syncing = false; }
    }

    void Raise()
    {
        if (!_syncing) Changed?.Invoke();
    }

    // ------------------------------------------------------------------ building

    void OverlaySection(string title, string key, Func<OverlayAppearance> get, string colorHint)
    {
        var s = Section(title, key);
        s.Children.Add(SliderRow("Node size", 0.3, 3, 0.05, "0.00", () => get().NodeSize, v => get().NodeSize = v));
        s.Children.Add(SliderRow("Link thickness", 0.2, 4, 0.05, "0.00", () => get().LinkThickness, v => get().LinkThickness = v));
        s.Children.Add(SliderRow("Link distance", 20, 300, 1, "0", () => get().LinkDistance, v => get().LinkDistance = v,
            $"How far {title.ToLowerInvariant()} sit from the files they link to"));
        s.Children.Add(SliderRow("Link force", 0, 1, 0.01, "0.00", () => get().LinkForce, v => get().LinkForce = v,
            $"How strongly {title.ToLowerInvariant()} are pulled to that distance"));
        s.Children.Add(Label("Color"));
        var swatches = new WrapPanel { Margin = new Thickness(0, 2, 0, 2), ToolTip = "Color of " + colorHint };
        foreach (var c in OverlayColor.All)
        {
            var swatch = new Border
            {
                Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 5, 4),
                Background = c.Fill, BorderThickness = new Thickness(2), Cursor = Cursors.Hand, ToolTip = c.Name,
            };
            swatch.MouseLeftButtonUp += (_, _) => { get().Color = c.Name; Refresh(); Raise(); };
            _refresh.Add(() =>
            {
                bool on = string.Equals(get().Color, c.Name, StringComparison.OrdinalIgnoreCase);
                swatch.BorderBrush = on ? Palette.Text : Brushes.White;
            });
            swatches.Children.Add(swatch);
        }
        s.Children.Add(swatches);
    }

    /// <summary>A collapsible section; returns the panel its rows go in.</summary>
    StackPanel Section(string title, string key)
    {
        var body = new StackPanel { Margin = new Thickness(12, 0, 12, 8) };
        var chevron = new TextBlock { FontSize = 9, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
        chevron.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        chevron.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(chevron);
        header.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold });
        var button = new Border { Child = header, Padding = new Thickness(10, 7, 10, 7), Background = Brushes.Transparent, Cursor = Cursors.Hand };
        void Apply()
        {
            bool open = _openSections.Contains(key);
            body.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            chevron.Text = open ? "" : ""; // down / right
        }
        button.MouseLeftButtonUp += (_, _) =>
        {
            if (!_openSections.Remove(key)) _openSections.Add(key);
            Apply();
        };
        Apply();

        var section = new StackPanel();
        if (Children.Count > 0)
        {
            var line = new Border { Height = 1 };
            line.SetResourceReference(Border.BackgroundProperty, "LineBrush");
            section.Children.Add(line);
        }
        section.Children.Add(button);
        section.Children.Add(body);
        Children.Add(section);
        return body;
    }

    static TextBlock Label(string text)
    {
        var t = new TextBlock { Text = text, Margin = new Thickness(0, 6, 0, 2) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        return t;
    }

    static TextBlock ValueText() => new() { Width = 38, VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5 };

    static Slider MakeSlider(double min, double max, double step)
    {
        var s = new Slider
        {
            Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 10,
            TickFrequency = step, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center,
        };
        s.SetResourceReference(StyleProperty, "SettingSlider");
        return s;
    }

    static FrameworkElement Row(string label, Slider slider, TextBlock value, string? tip = null)
    {
        var panel = new StackPanel { ToolTip = tip };
        panel.Children.Add(Label(label));
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(value);
        Grid.SetColumn(slider, 1);
        grid.Children.Add(slider);
        panel.Children.Add(grid);
        return panel;
    }

    FrameworkElement SliderRow(string label, double min, double max, double step, string format,
        Func<double> get, Action<double> set, string? tip = null)
    {
        var slider = MakeSlider(min, max, step);
        var value = ValueText();
        slider.ValueChanged += (_, e) =>
        {
            value.Text = e.NewValue.ToString(format, CultureInfo.CurrentCulture);
            if (_syncing) return;
            set(Math.Round(e.NewValue, 4));
            Raise();
        };
        _refresh.Add(() =>
        {
            slider.Value = Math.Clamp(get(), min, max);
            value.Text = slider.Value.ToString(format, CultureInfo.CurrentCulture);
        });
        return Row(label, slider, value, tip);
    }

    FrameworkElement SwitchRow(string label, Func<bool> get, Action<bool> set, string? tip = null)
    {
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 2), ToolTip = tip };
        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        grid.Children.Add(text);
        var toggle = new ToggleButton { HorizontalAlignment = HorizontalAlignment.Right };
        toggle.SetResourceReference(StyleProperty, "SwitchToggle");
        toggle.Click += (_, _) => { set(toggle.IsChecked == true); Raise(); };
        _refresh.Add(() => toggle.IsChecked = get());
        grid.Children.Add(toggle);
        return grid;
    }
}
