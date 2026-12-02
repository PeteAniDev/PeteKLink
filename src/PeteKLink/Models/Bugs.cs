using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace PeteKLink.Models;

public enum BugStatus { Open, Fixed, Ignored }

/// <summary>A link from a bug to a file or folder (repo-relative path with '/').</summary>
public sealed record BugLink(string Path, bool Manual)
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

/// <summary>One entry of BUGS.md.</summary>
public sealed class BugEntry : INotifyPropertyChanged
{
    string _title;

    public BugEntry(string title)
    {
        _title = title;
        GraphNode = new RepoNode(title, "bug:" + title, false, null) { Bug = this };
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    void OnChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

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

    public string? Date { get; init; }
    public BugStatus Status { get; init; }
    public string Body { get; init; } = "";
    /// <summary>The entry's first line as it was read: used to find the entry again when writing.</summary>
    public string TitleLine { get; set; } = "";
    public bool HeadingStyle { get; init; }

    /// <summary>Paths listed on the entry's Related line (manual links).</summary>
    public List<string> RelatedPaths { get; } = new();
    /// <summary>Backtick mentions in the entry's text (auto links are resolved from these).</summary>
    public List<string> Mentions { get; } = new();

    List<BugLink> _links = new();
    public List<BugLink> Links
    {
        get => _links;
        set { _links = value; OnChanged(); OnChanged(nameof(ManualLinks)); OnChanged(nameof(AutoLinks)); }
    }

    public IEnumerable<BugLink> ManualLinks => _links.Where(l => l.Manual);
    public IEnumerable<BugLink> AutoLinks => _links.Where(l => !l.Manual);

    /// <summary>The graph node drawn for this bug (not part of the directory tree).</summary>
    public RepoNode GraphNode { get; }

    public string DisplayTitle => Title.Length <= 48 ? Title : Title[..47] + "…";

    /// <summary>The body without Markdown bold markers, for reading in the Inspector.</summary>
    public string DisplayBody => string.Join("\n", Body.Split('\n')
        .Where(l => !l.TrimStart(' ', '-', '*').StartsWith("Related:", StringComparison.OrdinalIgnoreCase)))
        .Replace("**", "").Trim();

    public string StatusText => Status switch
    {
        BugStatus.Fixed => "Fixed",
        BugStatus.Ignored => "Ignored",
        _ => "Open",
    };

    public override string ToString() => Title;
}

/// <summary>Reads and edits BUGS.md. Two formats are understood:
/// <c>### 2026-11-26: Title</c> entries under <c>## Open</c> / <c>## Fixed</c> sections, or top-level
/// <c>- **Title** text</c> bullets. Edits re-read the file and find the entry by its first line, so
/// changes made outside the app are kept.</summary>
public static partial class BugDocument
{
    [GeneratedRegex(@"^- \*\*(.+?)\*\*(.*)$")]
    private static partial Regex BulletTitle();

    [GeneratedRegex(@"^(\d{4}-\d{2}-\d{2})\s*:\s*(.*)$")]
    private static partial Regex DatedTitle();

    [GeneratedRegex(@"^\s*(?:-\s*)?(?:\*\*)?Related:(?:\*\*)?\s*(.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex RelatedLine();

    [GeneratedRegex("`([^`\n]+)`")]
    private static partial Regex Backticks();

    sealed class Span
    {
        public int Start, End; // lines [Start, End)
        public bool Heading;
        public BugStatus Status;
    }

    public static string? FindFile(string repoRoot)
    {
        try
        {
            return Directory.EnumerateFiles(repoRoot, "*.md")
                .FirstOrDefault(f => string.Equals(Path.GetFileName(f), "BUGS.md", StringComparison.OrdinalIgnoreCase));
        }
        catch (IOException) { return null; }
    }

    public static List<BugEntry> Load(string path)
    {
        var (lines, _, _) = Read(path);
        var list = new List<BugEntry>();
        foreach (var span in Parse(lines))
        {
            var first = lines[span.Start];
            string title, body;
            string? date = null;
            if (span.Heading)
            {
                title = first[4..].Trim();
                var m = DatedTitle().Match(title);
                if (m.Success) { date = m.Groups[1].Value; title = m.Groups[2].Value.Trim(); }
                body = string.Join("\n", lines.Skip(span.Start + 1).Take(span.End - span.Start - 1)).Trim();
            }
            else
            {
                var m = BulletTitle().Match(first);
                title = m.Groups[1].Value.Trim().TrimEnd(':').Trim();
                var rest = m.Groups[2].Value.Trim();
                body = (rest + "\n" + string.Join("\n", lines.Skip(span.Start + 1).Take(span.End - span.Start - 1)
                    .Select(l => l.Trim()))).Trim();
            }

            var bug = new BugEntry(title)
            {
                Date = date,
                Status = span.Status,
                Body = body,
                TitleLine = first,
                HeadingStyle = span.Heading,
            };
            for (int i = span.Start; i < span.End; i++)
            {
                var rel = RelatedLine().Match(lines[i]);
                if (i > span.Start && rel.Success)
                    foreach (Match t in Backticks().Matches(rel.Groups[1].Value)) bug.RelatedPaths.Add(t.Groups[1].Value.Trim());
                else
                    foreach (Match t in Backticks().Matches(lines[i])) bug.Mentions.Add(t.Groups[1].Value.Trim());
            }
            list.Add(bug);
        }
        return list;
    }

    static List<Span> Parse(List<string> lines)
    {
        var spans = new List<Span>();
        bool headingMode = lines.Any(l => l.StartsWith("### ", StringComparison.Ordinal));
        var status = BugStatus.Open;
        Span? current = null;

        void Close(int end)
        {
            if (current is null) return;
            current.End = end;
            while (current.End - 1 > current.Start && string.IsNullOrWhiteSpace(lines[current.End - 1])) current.End--;
            spans.Add(current);
            current = null;
        }

        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                Close(i);
                status = StatusFor(line[3..]);
                continue;
            }
            if (line.StartsWith("# ", StringComparison.Ordinal)) { Close(i); continue; }

            if (headingMode)
            {
                if (line.StartsWith("### ", StringComparison.Ordinal))
                {
                    Close(i);
                    current = new Span { Start = i, Heading = true, Status = status };
                }
                else if (line.StartsWith("#", StringComparison.Ordinal)) Close(i);
                continue;
            }

            if (BulletTitle().IsMatch(line))
            {
                Close(i);
                current = new Span { Start = i, Heading = false, Status = status };
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("#", StringComparison.Ordinal))
            {
                Close(i); // a top-level item that isn't a bug entry
            }
        }
        Close(lines.Count);
        return spans;
    }

    static BugStatus StatusFor(string heading)
    {
        var h = heading.ToLowerInvariant();
        if (h.Contains("ignor") || h.Contains("won't") || h.Contains("wont") || h.Contains("not a bug")) return BugStatus.Ignored;
        if (h.Contains("fix") || h.Contains("resolved") || h.Contains("closed") || h.Contains("done")) return BugStatus.Fixed;
        return BugStatus.Open;
    }

    // ------------------------------------------------------------------ editing

    public static void Rename(string path, BugEntry bug, string newTitle)
    {
        newTitle = newTitle.Replace("\r", " ").Replace("\n", " ").Trim();
        if (newTitle.Length == 0) throw new InvalidOperationException("A bug needs a name.");
        Edit(path, bug, (lines, span) =>
        {
            var first = lines[span.Start];
            if (span.Heading)
            {
                var m = DatedTitle().Match(first[4..].Trim());
                lines[span.Start] = "### " + (m.Success ? m.Groups[1].Value + ": " : "") + newTitle;
            }
            else
            {
                var m = BulletTitle().Match(first);
                bool colon = m.Groups[1].Value.TrimEnd().EndsWith(':');
                lines[span.Start] = "- **" + newTitle.Replace("**", "") + (colon ? ":" : "") + "**" + m.Groups[2].Value;
            }
            bug.TitleLine = lines[span.Start];
        });
    }

    public static void AddRelated(string path, BugEntry bug, string relPath) =>
        EditRelated(path, bug, list => { if (!list.Contains(relPath)) list.Add(relPath); });

    public static void RemoveRelated(string path, BugEntry bug, string relPath) =>
        EditRelated(path, bug, list => list.Remove(relPath));

    static void EditRelated(string path, BugEntry bug, Action<List<string>> change)
    {
        Edit(path, bug, (lines, span) =>
        {
            int lineIndex = -1;
            var items = new List<string>();
            for (int i = span.Start + 1; i < span.End; i++)
            {
                var m = RelatedLine().Match(lines[i]);
                if (!m.Success) continue;
                lineIndex = i;
                foreach (Match t in Backticks().Matches(m.Groups[1].Value)) items.Add(t.Groups[1].Value.Trim());
                break;
            }
            change(items);

            string text = (span.Heading ? "- **Related:** " : "  **Related:** ") + string.Join(", ", items.Select(p => $"`{p}`"));
            if (lineIndex >= 0)
            {
                if (items.Count == 0) lines.RemoveAt(lineIndex);
                else lines[lineIndex] = text;
            }
            else if (items.Count > 0)
            {
                lines.Insert(span.End, text);
            }
        });
    }

    static void Edit(string path, BugEntry bug, Action<List<string>, Span> edit)
    {
        var (lines, newline, encoding) = Read(path);
        var span = Parse(lines).FirstOrDefault(s => lines[s.Start] == bug.TitleLine)
                   ?? throw new InvalidOperationException($"\"{bug.Title}\" was not found in BUGS.md: it may have been edited. Refresh and try again.");
        edit(lines, span);
        File.WriteAllText(path, string.Join(newline, lines), encoding);
    }

    static (List<string> Lines, string Newline, Encoding Encoding) Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var text = Encoding.UTF8.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
        string newline = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        return (lines, newline, new UTF8Encoding(bom));
    }
}

/// <summary>Turns a bug's mentions and Related paths into links to nodes of the current tree.</summary>
public sealed partial class BugLinker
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

    public BugLinker(RepoNode root)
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

    public List<BugLink> Resolve(BugEntry bug)
    {
        var links = new List<BugLink>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in bug.RelatedPaths)
        {
            var n = _root.Find(Normalize(p)) ?? Match(p).FirstOrDefault();
            var path = n?.Path ?? Normalize(p);
            if (seen.Add(path)) links.Add(new BugLink(path, true));
        }
        foreach (var mention in bug.Mentions)
            foreach (var n in Match(mention))
                if (seen.Add(n.Path)) links.Add(new BugLink(n.Path, false));
        return links;
    }

    static string Normalize(string p)
    {
        p = p.Trim().Replace('\\', '/');
        if (p.StartsWith("./", StringComparison.Ordinal)) p = p[2..];
        return p.Trim('/');
    }

    IEnumerable<RepoNode> Match(string mention)
    {
        var t = mention.Trim().TrimEnd('.', ',', ';', ')').Replace("()", "");
        t = LineSuffix().Replace(t, "");
        if (t.Length < 2 || t.Contains(' ')) return Array.Empty<RepoNode>();
        t = Normalize(t);
        if (t.Length == 0) return Array.Empty<RepoNode>();

        if (t.Contains('/'))
        {
            if (_root.Find(t) is RepoNode exact) return new[] { exact };
            var suffix = _all.Where(n => n.Path.EndsWith("/" + t, StringComparison.OrdinalIgnoreCase)).Take(MaxMatchesPerMention + 1).ToList();
            return suffix.Count <= MaxMatchesPerMention ? suffix : Array.Empty<RepoNode>();
        }

        if (FileName().IsMatch(t) && _byName.TryGetValue(t, out var byName))
            return byName.Count <= MaxMatchesPerMention ? byName : Array.Empty<RepoNode>();

        // Code references such as PPLaser.Start, SavingSystem or ff.sheet: match the file named after the type/module.
        var stem = t.Split('.', '(')[0];
        if (Identifier().IsMatch(stem) && _byStem.TryGetValue(stem, out var byStem))
            return byStem.Count <= MaxMatchesPerMention ? byStem : Array.Empty<RepoNode>();

        return Array.Empty<RepoNode>();
    }
}
