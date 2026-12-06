using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PeteKLink.Models;

namespace PeteKLink.Controls;

/// <summary>
/// Force-directed graph of the repository's folders and files.
/// Files and open folders are circles, collapsed folders are hexagons.
/// Click selects, double-click opens/closes a folder (or opens a file), drag moves a node,
/// dragging the background pans and the mouse wheel zooms.
/// </summary>
public sealed class GraphView : FrameworkElement
{
    public static readonly DependencyProperty RootProperty = DependencyProperty.Register(
        nameof(Root), typeof(RepoNode), typeof(GraphView),
        new PropertyMetadata(null, (d, e) => ((GraphView)d).OnRootChanged((RepoNode?)e.OldValue, (RepoNode?)e.NewValue)));

    public static readonly DependencyProperty ShowLabelsProperty = DependencyProperty.Register(
        nameof(ShowLabels), typeof(bool), typeof(GraphView),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public RepoNode? Root
    {
        get => (RepoNode?)GetValue(RootProperty);
        set => SetValue(RootProperty, value);
    }

    public bool ShowLabels
    {
        get => (bool)GetValue(ShowLabelsProperty);
        set => SetValue(ShowLabelsProperty, value);
    }

    public static readonly DependencyProperty LabelRadiusProperty = DependencyProperty.Register(
        nameof(LabelRadius), typeof(double), typeof(GraphView),
        new FrameworkPropertyMetadata(double.PositiveInfinity, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Names are drawn only for nodes this many screen pixels from the cursor (infinity = every name).
    /// The selected and hovered nodes always show theirs.</summary>
    public double LabelRadius
    {
        get => (double)GetValue(LabelRadiusProperty);
        set => SetValue(LabelRadiusProperty, value);
    }

    /// <summary>The cursor over the graph, for <see cref="LabelRadius"/> (null when it is outside).</summary>
    Point? _cursor;

    /// <summary>For snapshot checks: pretend the cursor is at this point of the graph.</summary>
    public void SimulateCursor(Point? point)
    {
        _cursor = point;
        InvalidateVisual();
    }

    /// <summary>Raised when the user clicks a node.</summary>
    public event EventHandler<RepoNode>? NodeClicked;

    /// <summary>Raised when the user double-clicks a file.</summary>
    public event EventHandler<RepoNode>? NodeActivated;

    /// <summary>Raised when the user right-clicks a node (after it was selected and NodeClicked raised).</summary>
    public event EventHandler<RepoNode>? NodeContextRequested;

    /// <summary>Raised when the user Ctrl+drags between a bug and a file or folder.</summary>
    public event Action<BugEntry, RepoNode>? BugLinkRequested;

    // ---- simulation constants (d3-force style) ----
    const double ChargeMaxDistance2 = 420 * 420;
    const double VelocityKeep = 0.6;
    const double AlphaDecay = 0.03;
    const double AlphaMin = 0.002;

    static readonly Typeface LabelFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    static readonly Typeface LabelFaceBold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    Pen LinkPen = MakePen(Palette.Line, 1.5);
    Pen LinkPenHighlight = MakePen(Palette.Accent, 2);
    static readonly Pen SelectPen = MakePen(Palette.Accent, 3);
    static readonly Pen HoverPen = MakePen(Palette.AccentSoft, 3);
    Pen BugLinkPen = null!, BugLinkManualPen = null!, BugLinkHighlightPen = null!, BugLinkManualHighlightPen = null!, LinkingPen = null!;
    Pen NoteLinkPen = null!, NoteLinkHighlightPen = null!, NoteEdgePen = null!, NoteTextPen = null!, NoteDotPen = null!;
    OverlayColor _bugColor = OverlayColor.Get("Red", "Red"), _noteColor = OverlayColor.Get("Amber", "Amber");
    GraphAppearance _look = new();

    /// <summary>Graph settings: sizes, link thickness, arrows, forces, and the bug and note looks.</summary>
    public GraphAppearance Appearance
    {
        get => _look.Clone();
        set
        {
            bool forces = value.ForceKey() != _look.ForceKey();
            _look = value.Clone();
            RebuildPens();
            foreach (var n in _nodes) if (n.Overlay is not null) n.Label = null; // label colors
            if (forces) Reheat(0.35);
            else InvalidateVisual();
        }
    }

    void RebuildPens()
    {
        double t = _look.LinkThickness;
        LinkPen = MakePen(Palette.Line, 1.5 * t);
        LinkPenHighlight = MakePen(Palette.Accent, 2 * Math.Max(1, t));
        _bugColor = OverlayColor.Get(_look.Bugs.Color, "Red");
        _noteColor = OverlayColor.Get(_look.Notes.Color, "Amber");
        double b = _look.Bugs.LinkThickness, n = _look.Notes.LinkThickness;
        BugLinkPen = MakeDashed(_bugColor.Line, 1.3 * b, new[] { 4.0, 3.0 });
        BugLinkManualPen = MakeDashed(_bugColor.Line, 1.6 * b, new[] { 1.0, 0.0 });
        BugLinkHighlightPen = MakeDashed(_bugColor.Line, 2.6 * Math.Max(1, b), new[] { 3.0, 2.0 });
        BugLinkManualHighlightPen = MakeDashed(_bugColor.Line, 2.8 * Math.Max(1, b), new[] { 1.0, 0.0 });
        LinkingPen = MakeDashed(_bugColor.Line, 2, new[] { 3.0, 2.0 });
        NoteLinkPen = MakeDashed(_noteColor.Line, 1.6 * n, new[] { 1.0, 2.2 });
        NoteLinkHighlightPen = MakeDashed(_noteColor.Dark, 2.4 * Math.Max(1, n), new[] { 1.0, 2.0 });
        NoteEdgePen = MakePen(_noteColor.Dark, 2);
        NoteTextPen = MakePen(_noteColor.Dark, 1.2);
        NoteDotPen = MakePen(_noteColor.Dark, 1.2);
    }

    /// <summary>Lays the graph out again from scratch, like opening it for the first time.</summary>
    public void Animate()
    {
        if (Root is null) return;
        foreach (var n in Root.SelfAndDescendants()) n.Placed = false;
        foreach (var o in _overlay) o.GraphNode.Placed = false;
        Rebuild();
        Reheat(1);
    }
    static readonly Dictionary<Brush, Pen> NodePens = new();
    static readonly Dictionary<Brush, Pen> DashedPens = new();

    readonly List<RepoNode> _nodes = new();
    readonly List<(RepoNode Parent, RepoNode Child)> _links = new();
    readonly List<(RepoNode Bug, RepoNode Target, bool Manual)> _bugLinks = new();
    IReadOnlyList<OverlayItem> _overlay = Array.Empty<OverlayItem>();
    HashSet<string> _notedPaths = new(StringComparer.Ordinal);
    RepoNode? _linkFrom;
    HashSet<string> _hiddenTypes = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>A file of a hidden type that was selected (e.g. in the Directory tab): shown anyway until another is.</summary>
    RepoNode? _typePeek;
    Point _linkPoint;
    readonly Random _rng = new(17);

    RepoNode? _selected, _hover;
    double _zoom = 1;
    Point _pan;
    int _newlyPlaced;
    bool _centerPending = true;
    double? _zoomTarget;
    Point? _panTarget;
    double _alpha, _alphaTarget;
    bool _ticking;
    TimeSpan _lastRenderTime;

    RepoNode? _pressNode;
    Point _pressPos, _lastPos;
    bool _moved, _dragging, _panning;

    public GraphView()
    {
        Focusable = true;
        RebuildPens();
        ClipToBounds = true;
        FocusVisualStyle = null;
        Unloaded += (_, _) => StopTicking();
        Loaded += (_, _) => { if (_alpha > AlphaMin || _panTarget is not null) StartTicking(); };
    }

    public RepoNode? SelectedNode
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            InvalidateVisual();
        }
    }

    public int VisibleNodeCount => _nodes.Count;

    /// <summary>Positions of the nodes shown now, by path (overlay nodes by their graph key).</summary>
    public IEnumerable<(string Path, double X, double Y)> NodePositions() =>
        _nodes.Where(n => n.Placed).Select(n => (n.Path, n.X, n.Y));

    /// <summary>Zoom and pan; the pan is relative to the middle of the view.</summary>
    public (double Zoom, Vector Offset) GetView() =>
        (_zoom, _centerPending ? new Vector() : _pan - new Point(ActualWidth / 2, ActualHeight / 2));

    public void SetView(double zoom, Vector offset)
    {
        _zoomTarget = null;
        _panTarget = null;
        _zoom = Math.Clamp(zoom, 0.1, 4);
        _pan = new Point(ActualWidth / 2, ActualHeight / 2) + offset;
        _centerPending = ActualWidth <= 0;
        _pendingOffset = _centerPending ? offset : null;
        InvalidateVisual();
    }

    Vector? _pendingOffset;

    // ------------------------------------------------------------------ structure

    void OnRootChanged(RepoNode? oldRoot, RepoNode? newRoot)
    {
        if (oldRoot?.RepoKey != newRoot?.RepoKey)
        {
            _centerPending = true;
            _zoom = 1;
            _zoomTarget = null;
            _panTarget = null;
        }
        _selected = null;
        _hover = null;
        _pressNode = null;
        Rebuild();
    }

    void Rebuild()
    {
        _nodes.Clear();
        _links.Clear();
        _bugLinks.Clear();
        var root = Root;
        if (root is null)
        {
            InvalidateVisual();
            return;
        }
        if (!root.Placed)
        {
            root.X = 0;
            root.Y = 0;
            root.VX = root.VY = 0;
            root.Placed = true;
        }
        _newlyPlaced = 0;
        Collect(root);
        CollectBugs(root);
        foreach (var n in _nodes) n.Degree = 0;
        foreach (var (p, c) in _links) { p.Degree++; c.Degree++; }
        // Only new nodes need the full layout; otherwise (a refresh, a restored graph) settle gently.
        Reheat(_newlyPlaced > 0 ? 0.8 : 0.12);
    }

    void Collect(RepoNode node)
    {
        _nodes.Add(node);
        if (!node.IsFolder || !node.GraphExpanded || node.Children.Count == 0) return;

        var kids = node.Children;
        int n = kids.Count;
        double baseAngle = node.Parent is null
            ? -Math.PI / 2
            : Math.Atan2(node.Y - node.Parent.Y, node.X - node.Parent.X);
        double spread = Math.Min(Math.PI * 1.3, 0.55 * n);

        for (int i = 0; i < n; i++)
        {
            var c = kids[i];
            if (c.GraphHidden || IsTypeHidden(c)) continue;
            if (!c.Placed)
            {
                double angle = node.Parent is null
                    ? baseAngle + 2 * Math.PI * i / n
                    : baseAngle + (n == 1 ? 0 : (i / (double)(n - 1) - 0.5) * spread);
                double dist = LinkDistance(node, c);
                c.X = node.X + Math.Cos(angle) * dist + (_rng.NextDouble() - 0.5) * 4;
                c.Y = node.Y + Math.Sin(angle) * dist + (_rng.NextDouble() - 0.5) * 4;
                c.VX = c.VY = 0;
                c.Placed = true;
                _newlyPlaced++;
            }
            _links.Add((node, c));
            Collect(c);
        }
    }

    /// <summary>Shows these bugs and notes on top of the directory graph (an empty list turns the overlay off).</summary>
    public void SetOverlay(IReadOnlyList<OverlayItem> items)
    {
        _overlay = items;
        if (_selected?.Overlay is OverlayItem sel && !items.Contains(sel)) _selected = null;
        if (_hover?.Overlay is not null) _hover = null;
        Rebuild();
    }

    /// <summary>Files and folders that have CLAUDE.md descriptions: drawn with a small note marker.</summary>
    public void SetNotedPaths(IEnumerable<string> paths)
    {
        _notedPaths = new HashSet<string>(paths, StringComparer.Ordinal);
        InvalidateVisual();
    }

    void CollectBugs(RepoNode root)
    {
        if (_overlay.Count == 0) return;
        var visible = new HashSet<RepoNode>(_nodes);
        int i = 0;
        foreach (var item in _overlay)
        {
            var g = item.GraphNode;
            var targets = new List<(RepoNode Node, bool Manual)>();
            foreach (var link in item.Links)
            {
                // A file inside a collapsed or hidden folder links to the nearest node that is shown.
                var n = root.Find(link.Path);
                while (n is not null && !visible.Contains(n)) n = n.Parent;
                if (n is not null && !targets.Any(t => t.Node == n)) targets.Add((n, link.Manual));
            }
            if (!g.Placed)
            {
                double cx = 0, cy = 0;
                if (targets.Count > 0)
                {
                    cx = targets.Average(t => t.Node.X);
                    cy = targets.Average(t => t.Node.Y);
                }
                double a = 2 * Math.PI * (i + 0.5) / Math.Max(1, _overlay.Count) + _rng.NextDouble() * 0.3;
                double d = targets.Count > 0 ? 70 : 220;
                g.X = cx + Math.Cos(a) * d;
                g.Y = cy + Math.Sin(a) * d;
                g.VX = g.VY = 0;
                g.Placed = true;
                _newlyPlaced++;
            }
            _nodes.Add(g);
            foreach (var (n, manual) in targets) _bugLinks.Add((g, n, manual));
            i++;
        }
    }

    static void Unplace(RepoNode node)
    {
        foreach (var c in node.SelfAndDescendants())
            if (c != node) c.Placed = false;
    }

    public void Toggle(RepoNode node)
    {
        if (!node.IsFolder) return;
        node.GraphExpanded = !node.GraphExpanded;
        if (!node.GraphExpanded) Unplace(node);
        Rebuild();
    }

    /// <summary>Rebuilds the visible graph after nodes' hidden or expanded state changed from outside.</summary>
    public void RefreshNodes()
    {
        if (_selected is not null && (_selected.GraphHidden || _selected.Ancestors().Any(a => a.GraphHidden))) _selected = null;
        _hover = null;
        Rebuild();
    }

    /// <summary>Hides the node and everything under it from the graph.</summary>
    public void Hide(RepoNode node)
    {
        if (node.IsRoot) return;
        node.GraphHidden = true;
        foreach (var n in node.SelfAndDescendants()) n.Placed = false;
        if (_selected is not null && (_selected == node || _selected.Ancestors().Contains(node))) _selected = null;
        if (_hover is not null && (_hover == node || _hover.Ancestors().Contains(node))) _hover = null;
        Rebuild();
    }

    /// <summary>Shows the node again if it or an ancestor was hidden, opens every collapsed ancestor, then selects it.</summary>
    /// <summary>Hides files with these types (see <see cref="FileTypes.Of"/>) from the graph.</summary>
    public void SetHiddenTypes(IEnumerable<string> types)
    {
        var set = new HashSet<string>(types, StringComparer.OrdinalIgnoreCase);
        if (set.SetEquals(_hiddenTypes)) return;
        _hiddenTypes = set;
        _typePeek = null;
        if (_selected is not null && IsTypeHidden(_selected)) _selected = null;
        _hover = null;
        Rebuild();
    }

    bool IsTypeHidden(RepoNode n) =>
        _hiddenTypes.Count > 0 && !n.IsFolder && n.Overlay is null && n != _typePeek && _hiddenTypes.Contains(FileTypes.Of(n));

    public void Reveal(RepoNode node, bool center)
    {
        bool changed = false;
        if (node != _typePeek && _hiddenTypes.Count > 0 && !node.IsFolder && _hiddenTypes.Contains(FileTypes.Of(node)))
        {
            _typePeek = node;
            changed = true;
        }
        if (node.GraphHidden) { node.GraphHidden = false; changed = true; }
        foreach (var a in node.Ancestors())
        {
            if (!a.GraphExpanded) { a.GraphExpanded = true; changed = true; }
            if (a.GraphHidden) { a.GraphHidden = false; changed = true; }
        }
        if (changed) Rebuild();
        SelectedNode = node;
        if (center) CenterOn(node, onlyIfOutside: true);
    }

    public void ExpandChanged()
    {
        if (Root is null) return;
        foreach (var n in Root.SelfAndDescendants())
            if (n.IsFolder && (n.IsRoot || n.ChangedCount > 0)) n.GraphExpanded = true;
        Rebuild();
    }

    public void ExpandAll()
    {
        if (Root is null) return;
        foreach (var n in Root.SelfAndDescendants())
            if (n.IsFolder) n.GraphExpanded = true;
        Rebuild();
    }

    public void CollapseAll()
    {
        if (Root is null) return;
        foreach (var n in Root.SelfAndDescendants())
            if (n.IsFolder && !n.IsRoot) { n.GraphExpanded = false; n.Placed = false; }
        Root.GraphExpanded = true;
        Rebuild();
        FitToView();
    }

    // ------------------------------------------------------------------ camera

    public void FitToView()
    {
        if (_nodes.Count == 0 || ActualWidth <= 0 || ActualHeight <= 0) return;
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var n in _nodes)
        {
            double r = Radius(n);
            minX = Math.Min(minX, n.X - r);
            minY = Math.Min(minY, n.Y - r);
            maxX = Math.Max(maxX, n.X + r + 70); // room for the label
            maxY = Math.Max(maxY, n.Y + r + 16);
        }
        double w = Math.Max(1, maxX - minX), h = Math.Max(1, maxY - minY);
        double zoom = Math.Clamp(Math.Min((ActualWidth - 60) / w, (ActualHeight - 60) / h), 0.15, 1.6);
        var center = new Point((minX + maxX) / 2, (minY + maxY) / 2);
        _zoomTarget = zoom;
        _panTarget = new Point(ActualWidth / 2 - center.X * zoom, ActualHeight / 2 - center.Y * zoom);
        StartTicking();
    }

    public void CenterOn(RepoNode node, bool onlyIfOutside)
    {
        if (ActualWidth <= 0) return;
        var s = ToScreen(new Point(node.X, node.Y));
        const double margin = 60;
        if (onlyIfOutside && s.X > margin && s.Y > margin && s.X < ActualWidth - margin && s.Y < ActualHeight - margin) return;
        _zoomTarget = null;
        _panTarget = new Point(ActualWidth / 2 - node.X * _zoom, ActualHeight / 2 - node.Y * _zoom);
        StartTicking();
    }

    Point ToScreen(Point world) => new(world.X * _zoom + _pan.X, world.Y * _zoom + _pan.Y);
    Point ToWorld(Point screen) => new((screen.X - _pan.X) / _zoom, (screen.Y - _pan.Y) / _zoom);

    // ------------------------------------------------------------------ simulation

    double Radius(RepoNode n)
    {
        if (n.Overlay is not null) return 10 * (n.Note is not null ? _look.Notes.NodeSize : _look.Bugs.NodeSize);
        return BaseRadius(n) * _look.NodeSize;
    }

    static double BaseRadius(RepoNode n)
    {
        if (n.IsRoot) return 12;
        if (!n.IsFolder) return 6.5;
        if (n.GraphExpanded) return 9;
        return 11 + Math.Min(9, Math.Log2(n.FileCount + 1) * 1.4);
    }

    double LinkDistance(RepoNode parent, RepoNode child)
    {
        double d = _look.LinkDistance + Radius(child) * 1.6 + Math.Min(70, Math.Sqrt(parent.Children.Count) * 7);
        if (child.IsFolder && child.GraphExpanded) d += 25;
        return d;
    }

    void Reheat(double alpha)
    {
        _alpha = Math.Max(_alpha, alpha);
        StartTicking();
    }

    void StartTicking()
    {
        if (_ticking || !IsLoaded) { InvalidateVisual(); return; }
        _ticking = true;
        CompositionTarget.Rendering += OnRendering;
    }

    void StopTicking()
    {
        if (!_ticking) return;
        _ticking = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    void OnRendering(object? sender, EventArgs e)
    {
        if (e is RenderingEventArgs re)
        {
            if (re.RenderingTime == _lastRenderTime) return;
            _lastRenderTime = re.RenderingTime;
        }

        bool active = false;
        if (_alpha > AlphaMin || _alphaTarget > 0)
        {
            Tick();
            active = true;
        }
        if (_zoomTarget is double zt)
        {
            _zoom += (zt - _zoom) * 0.22;
            if (Math.Abs(zt - _zoom) < 0.001) { _zoom = zt; _zoomTarget = null; }
            active = true;
        }
        if (_panTarget is Point pt)
        {
            _pan = new Point(_pan.X + (pt.X - _pan.X) * 0.22, _pan.Y + (pt.Y - _pan.Y) * 0.22);
            if (Math.Abs(pt.X - _pan.X) < 0.5 && Math.Abs(pt.Y - _pan.Y) < 0.5) { _pan = pt; _panTarget = null; }
            active = true;
        }
        InvalidateVisual();
        if (!active) StopTicking();
    }

    void Tick()
    {
        var nodes = _nodes;
        int count = nodes.Count;
        double alpha = _alpha;
        double charge = -26 * _look.RepelForce;
        double center = 0.024 * _look.CenterForce;
        double linkForce = _look.LinkForce;

        // Repulsion: every pair for small graphs, a Barnes-Hut quadtree (O(n log n)) for big ones.
        if (count > BarnesHutThreshold) RepelBarnesHut(nodes, charge * alpha);
        else for (int i = 0; i < count; i++)
        {
            var a = nodes[i];
            for (int j = i + 1; j < count; j++)
            {
                var b = nodes[j];
                double dx = b.X - a.X, dy = b.Y - a.Y;
                double l = dx * dx + dy * dy;
                if (l > ChargeMaxDistance2) continue;
                if (l < 1)
                {
                    dx = (_rng.NextDouble() - 0.5) * 2;
                    dy = (_rng.NextDouble() - 0.5) * 2;
                    l = Math.Max(1, dx * dx + dy * dy);
                }
                double w = charge * alpha / l;
                a.VX += dx * w;
                a.VY += dy * w;
                b.VX -= dx * w;
                b.VY -= dy * w;
            }
        }

        // Springs along parent-child links.
        foreach (var (p, c) in _links)
        {
            double dx = c.X + c.VX - p.X - p.VX;
            double dy = c.Y + c.VY - p.Y - p.VY;
            double l = Math.Sqrt(dx * dx + dy * dy);
            if (l < 1e-6) l = 1e-6;
            double strength = linkForce / Math.Max(1, Math.Min(p.Degree, c.Degree));
            double k = (l - LinkDistance(p, c)) / l * alpha * strength;
            double bias = p.Degree / (double)(p.Degree + c.Degree);
            c.VX -= dx * k * bias;
            c.VY -= dy * k * bias;
            p.VX += dx * k * (1 - bias);
            p.VY += dy * k * (1 - bias);
        }

        // Bugs are pulled towards the files they name; the files barely move.
        foreach (var (b, t, _) in _bugLinks)
        {
            double dx = b.X + b.VX - t.X - t.VX;
            double dy = b.Y + b.VY - t.Y - t.VY;
            double l = Math.Sqrt(dx * dx + dy * dy);
            if (l < 1e-6) l = 1e-6;
            var look = b.Note is not null ? _look.Notes : _look.Bugs;
            double k = (l - look.LinkDistance) / l * alpha * look.LinkForce;
            b.VX -= dx * k * 0.85;
            b.VY -= dy * k * 0.85;
            t.VX += dx * k * 0.15;
            t.VY += dy * k * 0.15;
        }

        // Weak pull towards the origin, then integrate.
        var dragged = _dragging ? _pressNode : null;
        foreach (var n in nodes)
        {
            if (n == dragged) { n.VX = n.VY = 0; continue; }
            n.VX -= n.X * center * alpha;
            n.VY -= n.Y * center * alpha;
            n.VX *= VelocityKeep;
            n.VY *= VelocityKeep;
            n.X += n.VX;
            n.Y += n.VY;
        }

        _alpha += (_alphaTarget - _alpha) * AlphaDecay;
        if (_alpha < AlphaMin && _alphaTarget == 0) _alpha = 0;
    }

    const int BarnesHutThreshold = 400;
    const double Theta2 = 0.81; // (cell size / distance)^2 below which a cell counts as one body

    sealed class Quad
    {
        public double X, Y, Size;     // square: left, top, side
        public double Mass, Cx, Cy;   // centre of mass
        public RepoNode? Body;        // set while this is a leaf holding one node
        public Quad?[]? Kids;
        public int Depth;

        public void Insert(RepoNode n)
        {
            Cx = (Cx * Mass + n.X) / (Mass + 1);
            Cy = (Cy * Mass + n.Y) / (Mass + 1);
            Mass++;
            if (Mass == 1) { Body = n; return; }
            if (Depth > 24) return; // nodes on the same spot: just add up
            if (Kids is null)
            {
                Kids = new Quad?[4];
                var old = Body;
                Body = null;
                if (old is not null) Child(old).Insert(old);
            }
            Child(n).Insert(n);
        }

        Quad Child(RepoNode n)
        {
            double h = Size / 2;
            int i = (n.X >= X + h ? 1 : 0) + (n.Y >= Y + h ? 2 : 0);
            return Kids![i] ??= new Quad { X = X + (i & 1) * h, Y = Y + (i >> 1) * h, Size = h, Depth = Depth + 1 };
        }
    }

    void RepelBarnesHut(List<RepoNode> nodes, double strength)
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var n in nodes)
        {
            minX = Math.Min(minX, n.X); minY = Math.Min(minY, n.Y);
            maxX = Math.Max(maxX, n.X); maxY = Math.Max(maxY, n.Y);
        }
        var root = new Quad { X = minX - 1, Y = minY - 1, Size = Math.Max(maxX - minX, maxY - minY) + 2 };
        foreach (var n in nodes) root.Insert(n);

        var stack = new Stack<Quad>();
        foreach (var a in nodes)
        {
            stack.Push(root);
            while (stack.Count > 0)
            {
                var q = stack.Pop();
                if (q.Body == a && q.Mass == 1) continue;
                double dx = q.Cx - a.X, dy = q.Cy - a.Y;
                double l = dx * dx + dy * dy;
                bool far = q.Kids is null || q.Size * q.Size < Theta2 * l;
                if (!far)
                {
                    foreach (var k in q.Kids!) if (k is not null) stack.Push(k);
                    continue;
                }
                if (l > ChargeMaxDistance2) continue;
                if (l < 1)
                {
                    dx = (_rng.NextDouble() - 0.5) * 2;
                    dy = (_rng.NextDouble() - 0.5) * 2;
                    l = Math.Max(1, dx * dx + dy * dy);
                }
                double w = strength * q.Mass / l;
                a.VX += dx * w;
                a.VY += dy * w;
            }
        }
    }

    // ------------------------------------------------------------------ rendering

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Palette.Canvas, null, new Rect(RenderSize));
        if (_centerPending && ActualWidth > 0)
        {
            _pan = new Point(ActualWidth / 2, ActualHeight / 2) + (_pendingOffset ?? new Vector());
            _pendingOffset = null;
            _centerPending = false;
        }
        if (Root is null || _nodes.Count == 0) return;

        var highlight = new HashSet<RepoNode>();
        if (_selected is not null)
        {
            highlight.Add(_selected);
            foreach (var a in _selected.Ancestors()) highlight.Add(a);
        }

        dc.PushTransform(new MatrixTransform(_zoom, 0, 0, _zoom, _pan.X, _pan.Y));

        foreach (var (p, c) in _links)
        {
            bool hl = highlight.Contains(p) && highlight.Contains(c);
            if (!hl) dc.DrawLine(LinkPen, new Point(p.X, p.Y), new Point(c.X, c.Y));
            if (!hl && _look.Arrows) DrawArrow(dc, Palette.NodeStroke, p, c, 1.5 * _look.LinkThickness);
        }
        foreach (var (p, c) in _links)
        {
            if (highlight.Contains(p) && highlight.Contains(c))
            {
                dc.DrawLine(LinkPenHighlight, new Point(p.X, p.Y), new Point(c.X, c.Y));
                if (_look.Arrows) DrawArrow(dc, Palette.Accent, p, c, 2 * Math.Max(1, _look.LinkThickness));
            }
        }

        foreach (var (b, t, manual) in _bugLinks)
        {
            bool hl = b == _selected || t == _selected;
            var pen = b.Note is not null
                ? (hl ? NoteLinkHighlightPen : NoteLinkPen)
                : manual ? (hl ? BugLinkManualHighlightPen : BugLinkManualPen) : (hl ? BugLinkHighlightPen : BugLinkPen);
            dc.DrawLine(pen, new Point(b.X, b.Y), new Point(t.X, t.Y));
            if (_look.Arrows) DrawArrow(dc, pen.Brush, b, t, pen.Thickness);
        }

        foreach (var n in _nodes) DrawNode(dc, n);

        if (_linkFrom is not null)
            dc.DrawLine(LinkingPen, new Point(_linkFrom.X, _linkFrom.Y), ToWorld(_linkPoint));

        dc.Pop();

        if (ShowLabels) DrawLabels(dc);
    }

    /// <summary>An arrowhead where the link from <paramref name="from"/> meets the edge of <paramref name="to"/>.</summary>
    void DrawArrow(DrawingContext dc, Brush brush, RepoNode from, RepoNode to, double thickness)
    {
        var d = new Vector(to.X - from.X, to.Y - from.Y);
        double len = d.Length;
        double r = Radius(to) + 1.5;
        double size = 4 + thickness * 1.6;
        if (len < r + size + 2) return;
        d /= len;
        var tip = new Point(to.X - d.X * r, to.Y - d.Y * r);
        var back = tip - d * size;
        var side = new Vector(-d.Y, d.X) * size * 0.55;
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(tip, true, true);
            ctx.LineTo(back + side, true, false);
            ctx.LineTo(back - side, true, false);
        }
        g.Freeze();
        dc.DrawGeometry(brush, null, g);
    }

    void DrawNode(DrawingContext dc, RepoNode n)
    {
        double r = Radius(n);
        var center = new Point(n.X, n.Y);
        if (n.Note is not null)
        {
            if (n == _selected) dc.DrawRoundedRectangle(null, SelectPen, Square(center, r + 5), 4, 4);
            else if (n == _hover) dc.DrawRoundedRectangle(null, HoverPen, Square(center, r + 4), 4, 4);
            dc.DrawRoundedRectangle(_noteColor.Fill, NoteEdgePen, Square(center, r), 3, 3);
            // three text lines
            for (int k = -1; k <= 1; k++)
                dc.DrawLine(NoteTextPen, new Point(center.X - r * 0.5, center.Y + k * r * 0.4), new Point(center.X + r * 0.5, center.Y + k * r * 0.4));
            return;
        }
        if (n.Bug is BugEntry bug)
        {
            var (bugFill, edge) = bug.Status switch
            {
                BugStatus.Fixed => (Palette.Added, Palette.AddedDark),
                BugStatus.Ignored => (Palette.TextMuted, Palette.TextSecondary),
                _ => ((Brush)_bugColor.Fill, (Brush)_bugColor.Dark),
            };
            if (n == _selected) dc.DrawGeometry(null, SelectPen, Diamond(center, r + 5));
            else if (n == _hover) dc.DrawGeometry(null, HoverPen, Diamond(center, r + 4));
            dc.DrawGeometry(bugFill, NodePen(edge), Diamond(center, r));
            if (bug.IsConfirmed && bug.Status == BugStatus.Open) DrawCheck(dc, center, r);
            return;
        }
        bool hexagon = n.IsFolder && !n.GraphExpanded;
        var changeBrush = Palette.ForChange(n.Change);
        var stroke = changeBrush ?? Palette.NodeStroke;
        var fill = Palette.FillForChange(n.Change) ?? (n.IsFolder ? Palette.FolderFill : Palette.FileFill);
        var pen = n.Change == ChangeKind.Deleted && !n.IsFolder ? DashedPen(stroke) : NodePen(stroke);

        if (n == _selected) DrawShape(dc, null, SelectPen, center, r + 5, hexagon);
        else if (n == _hover) DrawShape(dc, null, HoverPen, center, r + 4, hexagon);

        DrawShape(dc, fill, pen, center, r, hexagon);
        if (n.IsRoot) dc.DrawEllipse(stroke, null, center, r * 0.38, r * 0.38);
        if (_notedPaths.Count > 0 && _notedPaths.Contains(n.Path))
            dc.DrawEllipse(_noteColor.Fill, NoteDotPen, new Point(n.X + r * 0.78, n.Y - r * 0.78), 3.6, 3.6);
    }


    /// <summary>A white check mark inside a confirmed bug's diamond.</summary>
    static void DrawCheck(DrawingContext dc, Point c, double r)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(c.X - r * 0.42, c.Y + r * 0.02), false, false);
            ctx.LineTo(new Point(c.X - r * 0.12, c.Y + r * 0.32), true, true);
            ctx.LineTo(new Point(c.X + r * 0.42, c.Y - r * 0.28), true, true);
        }
        g.Freeze();
        dc.DrawGeometry(null, MakePen(Brushes.White, Math.Max(1.6, r * 0.2)), g);
    }

    static Rect Square(Point c, double r) => new(c.X - r * 0.9, c.Y - r * 0.9, r * 1.8, r * 1.8);

    static Geometry Diamond(Point c, double r)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(c.X, c.Y - r), true, true);
            ctx.LineTo(new Point(c.X + r, c.Y), true, true);
            ctx.LineTo(new Point(c.X, c.Y + r), true, true);
            ctx.LineTo(new Point(c.X - r, c.Y), true, true);
        }
        g.Freeze();
        return g;
    }

    static Pen MakeDashed(Brush brush, double thickness, double[] dashes)
    {
        var p = new Pen(brush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (dashes[1] > 0) p.DashStyle = new DashStyle(dashes, 0);
        p.Freeze();
        return p;
    }

    static void DrawShape(DrawingContext dc, Brush? fill, Pen pen, Point c, double r, bool hexagon)
    {
        if (!hexagon)
        {
            dc.DrawEllipse(fill, pen, c, r, r);
            return;
        }
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            for (int i = 0; i < 6; i++)
            {
                double a = Math.PI / 180 * (60 * i - 90);
                var p = new Point(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a));
                if (i == 0) ctx.BeginFigure(p, true, true);
                else ctx.LineTo(p, true, true);
            }
        }
        g.Freeze();
        dc.DrawGeometry(fill, pen, g);
    }

    void DrawLabels(DrawingContext dc)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        bool showAll = _zoom >= 0.45;
        double radius = LabelRadius;
        bool limited = !double.IsInfinity(radius);
        var labels = new List<(FormattedText Text, Point Origin, double Opacity, int Rank, double Near)>();
        foreach (var n in _nodes)
        {
            bool always = n == _selected || n == _hover;
            var s = ToScreen(new Point(n.X, n.Y));
            double opacity = 1;
            if (limited && !always)
            {
                // Near the cursor every name shows, whatever the zoom; names fade out over the last quarter.
                if (_cursor is not Point c) continue;
                double d = (s - c).Length;
                if (d > radius) continue;
                opacity = Math.Clamp((radius - d) / Math.Max(1, radius * 0.25), 0, 1);
            }
            else if (!limited)
            {
                bool important = n.IsFolder || n.Overlay is not null || always;
                if (!showAll && !important) continue;
                if (_zoom < 0.22 && !always && !n.IsRoot) continue;
            }

            var text = GetLabel(n, dpi);
            double r = Radius(n) * _zoom;
            var origin = new Point(s.X + r * 0.75 + 4, s.Y + r * 0.45);
            if (origin.X > ActualWidth || origin.Y > ActualHeight || origin.X + text.Width < 0 || origin.Y + text.Height < 0) continue;
            int rank = always ? 0 : n.Overlay is not null ? 1 : n.IsRoot ? 2 : n.IsFolder ? 3 : 4;
            double near = _cursor is Point cur ? (s - cur).LengthSquared : 0;
            labels.Add((text, origin, opacity, rank, near));
        }

        // Most important first; a name that would overlap one already drawn is left out (hover to see it).
        labels.Sort((a, b) => a.Rank != b.Rank ? a.Rank.CompareTo(b.Rank) : a.Near.CompareTo(b.Near));
        _labelGrid.Clear();
        foreach (var (text, origin, opacity, rank, _) in labels)
        {
            var box = new Rect(origin.X - 2, origin.Y, text.Width + 4, text.Height);
            if (rank > 0 && Overlaps(box)) continue;
            Claim(box);
            if (opacity < 1) dc.PushOpacity(opacity);
            dc.DrawRoundedRectangle(Palette.LabelHalo, null, box, 3, 3);
            dc.DrawText(text, origin);
            if (opacity < 1) dc.Pop();
        }
    }

    // Placed label boxes, bucketed by 64 px cells so the overlap test stays cheap with many names.
    readonly Dictionary<(int, int), List<Rect>> _labelGrid = new();
    const double LabelCell = 64;

    IEnumerable<(int, int)> Cells(Rect r)
    {
        for (int x = (int)Math.Floor(r.Left / LabelCell); x <= (int)Math.Floor(r.Right / LabelCell); x++)
            for (int y = (int)Math.Floor(r.Top / LabelCell); y <= (int)Math.Floor(r.Bottom / LabelCell); y++)
                yield return (x, y);
    }

    bool Overlaps(Rect box)
    {
        var shrunk = new Rect(box.X + 1, box.Y + 1, Math.Max(0, box.Width - 2), Math.Max(0, box.Height - 2));
        foreach (var cell in Cells(box))
            if (_labelGrid.TryGetValue(cell, out var list))
                foreach (var other in list)
                    if (other.IntersectsWith(shrunk)) return true;
        return false;
    }

    void Claim(Rect box)
    {
        foreach (var cell in Cells(box))
        {
            if (!_labelGrid.TryGetValue(cell, out var list)) _labelGrid[cell] = list = new List<Rect>();
            list.Add(box);
        }
    }

    FormattedText GetLabel(RepoNode n, double dpi)
    {
        string name = n.Overlay?.DisplayTitle ?? n.Name;
        string suffix = n.IsFolder && !n.GraphExpanded ? $"  {n.FileCount:N0}" : "";
        if (n.Label is not null && n.LabelDpi == dpi && n.Label.Text == name + suffix) return n.Label;
        var brush = n.Note is not null ? _noteColor.Dark : n.Bug?.Status switch
        {
            BugStatus.Open => _bugColor.Dark,
            BugStatus.Fixed => Palette.AddedDark,
            BugStatus.Ignored => Palette.TextSecondary,
            _ => n.Change == ChangeKind.Deleted ? Palette.Deleted : Palette.Text,
        };
        var ft = new FormattedText(name + suffix, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            n.IsFolder || n.Overlay is not null ? LabelFaceBold : LabelFace, 12, brush, dpi);
        if (suffix.Length > 0)
        {
            ft.SetForegroundBrush(Palette.TextMuted, name.Length, suffix.Length);
            ft.SetFontWeight(FontWeights.Normal, name.Length, suffix.Length);
        }
        n.Label = ft;
        n.LabelDpi = dpi;
        return ft;
    }

    static Pen MakePen(Brush brush, double thickness)
    {
        var p = new Pen(brush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        p.Freeze();
        return p;
    }

    static Pen NodePen(Brush brush)
    {
        if (!NodePens.TryGetValue(brush, out var pen)) NodePens[brush] = pen = MakePen(brush, 2);
        return pen;
    }

    static Pen DashedPen(Brush brush)
    {
        if (!DashedPens.TryGetValue(brush, out var pen))
        {
            pen = new Pen(brush, 2) { DashStyle = new DashStyle(new[] { 2.0, 1.5 }, 0) };
            pen.Freeze();
            DashedPens[brush] = pen;
        }
        return pen;
    }

    // ------------------------------------------------------------------ input

    RepoNode? HitTest(Point screen)
    {
        var w = ToWorld(screen);
        double slack = 3 / _zoom;
        for (int i = _nodes.Count - 1; i >= 0; i--)
        {
            var n = _nodes[i];
            double r = Radius(n) + slack;
            double dx = w.X - n.X, dy = w.Y - n.Y;
            if (dx * dx + dy * dy <= r * r) return n;
        }
        return null;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        var p = e.GetPosition(this);
        var hit = HitTest(p);
        if (e.ClickCount == 2 && hit is not null)
        {
            if (hit.IsFolder) Toggle(hit);
            else NodeActivated?.Invoke(this, hit);
            e.Handled = true;
            return;
        }
        if (hit is not null && hit.Note is null && _overlay.Any(o => o is BugEntry) && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            // Ctrl+drag between a bug and a file/folder links them.
            _linkFrom = hit;
            _linkPoint = p;
            CaptureMouse();
            e.Handled = true;
            return;
        }
        _pressNode = hit;
        _pressPos = _lastPos = p;
        _moved = _dragging = false;
        _panning = hit is null;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        _cursor = p;
        if (!double.IsInfinity(LabelRadius) && ShowLabels) InvalidateVisual();
        if (_linkFrom is not null)
        {
            _linkPoint = p;
            _hover = HitTest(p);
            InvalidateVisual();
            return;
        }
        if (IsMouseCaptured)
        {
            if (!_moved && (p - _pressPos).Length > 3)
            {
                _moved = true;
                if (_pressNode is not null)
                {
                    _dragging = true;
                    _alphaTarget = 0.25;
                    Reheat(0.25);
                }
            }
            if (_moved)
            {
                if (_dragging && _pressNode is not null)
                {
                    var w = ToWorld(p);
                    _pressNode.X = w.X;
                    _pressNode.Y = w.Y;
                }
                else if (_panning)
                {
                    _panTarget = null;
                    _pan += p - _lastPos;
                    InvalidateVisual();
                }
            }
            _lastPos = p;
            return;
        }

        var h = HitTest(p);
        if (h != _hover)
        {
            _hover = h;
            Cursor = h is null ? null : Cursors.Hand;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_linkFrom is not null)
        {
            var from = _linkFrom;
            _linkFrom = null;
            ReleaseMouseCapture();
            var to = HitTest(e.GetPosition(this));
            if (to is not null && to != from)
            {
                if (from.Bug is not null && to.Overlay is null) BugLinkRequested?.Invoke(from.Bug, to);
                else if (from.Overlay is null && to.Bug is not null) BugLinkRequested?.Invoke(to.Bug, from);
            }
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        if (!IsMouseCaptured) return;
        var node = _pressNode;
        bool click = !_moved;
        ReleaseMouseCapture();
        if (click && node is not null)
        {
            SelectedNode = node;
            NodeClicked?.Invoke(this, node);
        }
        e.Handled = true;
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        var hit = HitTest(e.GetPosition(this));
        if (hit is null) return;
        SelectedNode = hit;
        NodeClicked?.Invoke(this, hit);
        NodeContextRequested?.Invoke(this, hit);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        _dragging = _panning = false;
        _pressNode = null;
        if (_linkFrom is not null) { _linkFrom = null; InvalidateVisual(); }
        _alphaTarget = 0;
        base.OnLostMouseCapture(e);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _cursor = null;
        if (!double.IsInfinity(LabelRadius)) InvalidateVisual();
        if (_hover is not null)
        {
            _hover = null;
            InvalidateVisual();
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        var p = e.GetPosition(this);
        var world = ToWorld(p);
        double factor = Math.Pow(1.15, e.Delta / 120.0);
        _zoom = Math.Clamp(_zoom * factor, 0.1, 4);
        _zoomTarget = null;
        _panTarget = null;
        _pan = new Point(p.X - world.X * _zoom, p.Y - world.Y * _zoom);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.F) { FitToView(); e.Handled = true; }
        else if (e.Key == Key.Enter && _selected is not null)
        {
            if (_selected.IsFolder) Toggle(_selected);
            else NodeActivated?.Invoke(this, _selected);
            e.Handled = true;
        }
    }
}
