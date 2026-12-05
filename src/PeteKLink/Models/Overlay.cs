using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace PeteKLink.Models;

/// <summary>A link from a bug or note to a file or folder (repo-relative path with '/').</summary>
public sealed record OverlayLink(string Path, bool Manual)
{
    public string Name => Path.Length == 0 ? "/" : Path[(Path.LastIndexOf('/') + 1)..];

    public string Folder
    {
        get
        {
            int i = Path.LastIndexOf('/');
            return i < 0 ? "" : Path[..i];
        }
    }
}

/// <summary>Something drawn on top of the directory graph (a bug or a CLAUDE.md note), linked to files and folders.</summary>
public abstract class OverlayItem : INotifyPropertyChanged
{
    string _title;

    /// <param name="keySuffix">Tells apart items with the same title (e.g. two bugs named alike).</param>
    protected OverlayItem(string title, string keyPrefix, string keySuffix = "")
    {
        _title = title;
        GraphNode = new RepoNode(title, keyPrefix + title + keySuffix, false, null) { Overlay = this };
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public string Title
    {
        get => _title;
        set
        {
            if (_title == value) return;
            _title = value;
            OnChanged();
            OnChanged(nameof(DisplayTitle));
        }
    }

    public string Body { get; init; } = "";

    /// <summary>Paths listed on the item's Related line (manual links).</summary>
    public List<string> RelatedPaths { get; } = new();
    /// <summary>Backtick mentions in the item's text (auto links are resolved from these).</summary>
    public List<string> Mentions { get; } = new();

    List<OverlayLink> _links = new();
    public List<OverlayLink> Links
    {
        get => _links;
        set { _links = value; OnChanged(); OnChanged(nameof(ManualLinks)); OnChanged(nameof(AutoLinks)); }
    }

    public IEnumerable<OverlayLink> ManualLinks => _links.Where(l => l.Manual);
    public IEnumerable<OverlayLink> AutoLinks => _links.Where(l => !l.Manual);

    /// <summary>The graph node drawn for this item (not part of the directory tree).</summary>
    public RepoNode GraphNode { get; }

    public string DisplayTitle => Title.Length <= 48 ? Title : Title[..47] + "…";

    /// <summary>The body for reading in the Inspector.</summary>
    public virtual string DisplayBody => Body.Replace("**", "").Trim();

    public override string ToString() => Title;
}

/// <summary>Turns backtick mentions and Related paths into links to nodes of the current tree.</summary>
public sealed partial class MentionLinker
{
    const int MaxMatchesPerMention = 3;

    [GeneratedRegex(@":\d+(-\d+)?$")]
    private static partial Regex LineSuffix();

    [GeneratedRegex(@"^[A-Za-z_][\w-]*\.[A-Za-z0-9]{1,8}$")]
    private static partial Regex FileName();

    [GeneratedRegex(@"^[A-Za-z_]\w*$")]
    private static partial Regex Identifier();

    readonly RepoNode _root;
    readonly Dictionary<string, List<RepoNode>> _byName = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, List<RepoNode>> _byStem = new(StringComparer.Ordinal);
    readonly List<RepoNode> _all = new();

    public MentionLinker(RepoNode root)
    {
        _root = root;
        foreach (var n in root.SelfAndDescendants())
        {
            if (n.IsRoot) continue;
            if (!n.IsFolder && n.Name.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
            {
                Add(_byName, n.Name, n);
                continue;
            }
            _all.Add(n);
            Add(_byName, n.Name, n);
            if (!n.IsFolder)
            {
                int dot = n.Name.IndexOf('.');
                if (dot > 0) Add(_byStem, n.Name[..dot], n);
            }
        }
    }

    static void Add(Dictionary<string, List<RepoNode>> map, string key, RepoNode n)
    {
        if (!map.TryGetValue(key, out var list)) map[key] = list = new List<RepoNode>();
        list.Add(n);
    }

    /// <param name="baseFolder">For a nested CLAUDE.md: its folder, tried first for relative mentions.</param>
    public List<OverlayLink> Resolve(OverlayItem item, string? baseFolder = null)
    {
        var links = new List<OverlayLink>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in item.RelatedPaths)
        {
            var n = _root.Find(Normalize(p)) ?? Match(p, baseFolder).FirstOrDefault();
            var path = n?.Path ?? Normalize(p);
            if (seen.Add(path)) links.Add(new OverlayLink(path, true));
        }
        var ambiguous = new List<List<RepoNode>>();
        foreach (var mention in item.Mentions)
        {
            var candidates = Candidates(mention, baseFolder);
            if (candidates.Count > MaxMatchesPerMention)
            {
                ambiguous.Add(candidates);
                continue;
            }
            foreach (var n in candidates)
                if (seen.Add(n.Path)) links.Add(new OverlayLink(n.Path, false));
        }
        // A common name (README.md, Player) matches too many files: keep the ones nearest the item's other links.
        foreach (var candidates in ambiguous)
            foreach (var n in Nearest(candidates, links.Select(l => l.Path).Append(baseFolder ?? "").Where(p => p.Length > 0).ToList()))
                if (seen.Add(n.Path)) links.Add(new OverlayLink(n.Path, false));
        return links;
    }

    /// <summary>The candidates whose folder shares the most leading folders with one of <paramref name="anchors"/>;
    /// none when nothing is shared or the best still matches too many.</summary>
    static IEnumerable<RepoNode> Nearest(List<RepoNode> candidates, List<string> anchors)
    {
        if (anchors.Count == 0) return Array.Empty<RepoNode>();
        static string[] Folders(string path)
        {
            var parts = path.Split('/');
            return parts[..^1];
        }
        int Shared(RepoNode n)
        {
            var mine = Folders(n.Path);
            int best = 0;
            foreach (var anchor in anchors)
            {
                var theirs = anchor.Split('/');
                int k = 0;
                while (k < mine.Length && k < theirs.Length && string.Equals(mine[k], theirs[k], StringComparison.OrdinalIgnoreCase)) k++;
                best = Math.Max(best, k);
            }
            return best;
        }
        var scored = candidates.Select(n => (Node: n, Score: Shared(n))).ToList();
        int top = scored.Max(x => x.Score);
        if (top == 0) return Array.Empty<RepoNode>();
        var best = scored.Where(x => x.Score == top).Select(x => x.Node).ToList();
        return best.Count <= MaxMatchesPerMention ? best : Array.Empty<RepoNode>();
    }

    static readonly HashSet<string> CodeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".py", ".js", ".mjs", ".cjs", ".jsx", ".ts", ".tsx", ".go", ".rs", ".java", ".kt", ".c", ".h", ".cpp", ".hpp",
        ".cc", ".shader", ".hlsl", ".compute", ".cginc", ".glsl", ".ps1", ".sh", ".rb", ".swift", ".dart", ".lua", ".gd",
        ".xaml", ".vue", ".svelte", ".php",
    };

    /// <summary>The node a Layout-block name refers to: relative to <paramref name="baseFolder"/>, then repo-wide.</summary>
    public RepoNode? ResolveName(string name, string baseFolder)
    {
        var t = Normalize(name);
        if (t.Length == 0) return null;
        if (baseFolder.Length > 0 && _root.Find(baseFolder + "/" + t) is RepoNode rel) return rel;
        if (_root.Find(t) is RepoNode exact) return exact;
        var m = Match(t, baseFolder).ToList();
        return m.Count == 1 ? m[0] : null;
    }

    static string Normalize(string p)
    {
        p = p.Trim().Replace('\\', '/');
        if (p.StartsWith("./", StringComparison.Ordinal)) p = p[2..];
        return p.Trim('/');
    }

    IEnumerable<RepoNode> Match(string mention, string? baseFolder = null)
    {
        var all = Candidates(mention, baseFolder);
        return all.Count <= MaxMatchesPerMention ? all : Array.Empty<RepoNode>();
    }

    /// <summary>Every node a mention could mean (not capped).</summary>
    List<RepoNode> Candidates(string mention, string? baseFolder = null)
    {
        var t = mention.Trim().TrimEnd('.', ',', ';', ')').Replace("()", "");
        t = LineSuffix().Replace(t, "");
        if (t.Length < 2 || t.Contains(' ')) return new List<RepoNode>();
        t = Normalize(t);
        if (t.Length == 0) return new List<RepoNode>();

        if (!string.IsNullOrEmpty(baseFolder) && _root.Find(baseFolder + "/" + t) is RepoNode relative) return new List<RepoNode> { relative };

        if (t.Contains('/'))
        {
            if (_root.Find(t) is RepoNode exact) return new List<RepoNode> { exact };
            return _all.Where(n => n.Path.EndsWith("/" + t, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        if (FileName().IsMatch(t) && _byName.TryGetValue(t, out var byName))
            return byName.ToList();

        // Code references such as PPLaser.Start, SavingSystem or ff.sheet: match the file named after the type/module.
        var stem = t.Split('.', '(')[0];
        if (Identifier().IsMatch(stem) && _byStem.TryGetValue(stem, out var byStem))
        {
            // With a member (ff.sheet, Player.Jump) only source files count; a bare name may be any file (SampleScene.unity).
            var code = byStem.Where(n => CodeExtensions.Contains(Path.GetExtension(n.Name))).ToList();
            bool member = t.Length > stem.Length && t[stem.Length] == '.';
            return member || code.Count > 0 ? code : byStem.ToList();
        }

        return new List<RepoNode>();
    }
}
