using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace PeteKLink.Models;

/// <summary>A file or folder of the repository at the current version. Shared by the directory tree and the graph.</summary>
public sealed class RepoNode : INotifyPropertyChanged
{
    public RepoNode(string name, string path, bool isFolder, RepoNode? parent)
    {
        Name = name;
        Path = path;
        IsFolder = isFolder;
        Parent = parent;
        Depth = parent is null ? 0 : parent.Depth + 1;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    void OnChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public string Name { get; }
    /// <summary>Path relative to the repository root, with '/' separators. Empty for the root.</summary>
    public string Path { get; }
    public bool IsFolder { get; }
    public RepoNode? Parent { get; }
    public int Depth { get; }
    public List<RepoNode> Children { get; } = new();

    /// <summary>The repository folder this tree belongs to (set on the root).</summary>
    public string RepoKey { get; set; } = "";
    public bool IsRoot => Parent is null && Overlay is null;

    /// <summary>Set for the graph-only nodes of the bug and note overlays.</summary>
    public OverlayItem? Overlay { get; init; }
    public BugEntry? Bug => Overlay as BugEntry;
    public NoteSection? Note => Overlay as NoteSection;
    public bool IsSubmodule { get; set; }

    public long Size { get; set; }
    public bool HasSize { get; set; }
    public int FileCount { get; set; }
    public int ChangedCount { get; set; }
    public int AddedCount { get; set; }
    public int DeletedCount { get; set; }
    public ChangeKind Change { get; set; }
    public string? OldPath { get; set; }

    // ---- Directory tree state ----
    bool _treeExpanded, _treeSelected, _treeVisible = true;

    public bool IsTreeExpanded
    {
        get => _treeExpanded;
        set { if (_treeExpanded != value) { _treeExpanded = value; OnChanged(); } }
    }

    public bool IsTreeSelected
    {
        get => _treeSelected;
        set { if (_treeSelected != value) { _treeSelected = value; OnChanged(); } }
    }

    public bool IsTreeVisible
    {
        get => _treeVisible;
        set { if (_treeVisible != value) { _treeVisible = value; OnChanged(); } }
    }

    // ---- Graph state ----
    bool _graphExpanded;

    public bool GraphExpanded
    {
        get => _graphExpanded;
        set
        {
            if (_graphExpanded == value) return;
            _graphExpanded = value;
            OnChanged();
            OnChanged(nameof(GraphToggleText));
        }
    }

    public string GraphToggleText => GraphExpanded ? "Collapse in graph" : "Expand in graph";

    bool _graphHidden;

    /// <summary>Hidden from the graph (with everything under it). Selecting it in the directory shows it again.</summary>
    public bool GraphHidden
    {
        get => _graphHidden;
        set { if (_graphHidden != value) { _graphHidden = value; OnChanged(); } }
    }

    internal double X, Y, VX, VY;
    internal bool Placed;
    internal int Degree;
    internal FormattedText? Label;
    internal double LabelDpi;

    // ---- Display helpers ----
    public string IconGlyph => IsRoot ? "" : IsSubmodule ? "" : IsFolder ? "" : "";
    public bool IsPlainFolder => IsFolder && !IsRoot && !IsSubmodule;
    public string KindText => IsRoot ? "Repository" : IsSubmodule ? "Submodule" : IsFolder ? "Folder" : "File";
    public string DisplayPath => IsRoot ? "/" : Path;

    public string ChangeText => Change switch
    {
        ChangeKind.Added => "Added",
        ChangeKind.Modified => "Modified",
        ChangeKind.Deleted => "Deleted",
        ChangeKind.Renamed => "Renamed",
        _ => "",
    };

    public IEnumerable<RepoNode> Ancestors()
    {
        for (var p = Parent; p is not null; p = p.Parent) yield return p;
    }

    public IEnumerable<RepoNode> SelfAndDescendants()
    {
        var stack = new Stack<RepoNode>();
        stack.Push(this);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            yield return n;
            for (int i = n.Children.Count - 1; i >= 0; i--) stack.Push(n.Children[i]);
        }
    }

    public RepoNode? Find(string path)
    {
        if (path.Length == 0) return this;
        var node = this;
        foreach (var part in path.Split('/'))
        {
            RepoNode? next = null;
            foreach (var c in node.Children)
                if (string.Equals(c.Name, part, StringComparison.Ordinal)) { next = c; break; }
            if (next is null) return null;
            node = next;
        }
        return node;
    }

    public override string ToString() => DisplayPath;
}
