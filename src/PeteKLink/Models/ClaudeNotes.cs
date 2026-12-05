using System.Text;
using System.Text.RegularExpressions;
using PeteKLink.Git;

namespace PeteKLink.Models;

/// <summary>A heading section of a CLAUDE.md file, drawn as a note node.</summary>
public sealed class NoteSection : OverlayItem
{
    public NoteSection(string title, string sourcePath, int line) : base(title, $"note:{sourcePath}:{line}:")
    {
        SourcePath = sourcePath;
        Line = line;
    }

    /// <summary>Repo-relative path of the CLAUDE.md the section is in.</summary>
    public string SourcePath { get; }
    /// <summary>1-based line of the heading.</summary>
    public int Line { get; }
    public int Level { get; init; }
    /// <summary>E.g. "Slime Problem › Towers".</summary>
    public string HeadingPath { get; init; } = "";

    /// <summary>Identifies the section across reloads (keeps its place in the graph).</summary>
    public string Key => SourcePath + "#" + HeadingPath;
    public string SourceText => $"{SourcePath} · line {Line}";
}

/// <summary>A description of one file or folder, from a Layout code block in a CLAUDE.md.</summary>
public sealed record FileNote(string Text, string SourcePath, string Section);

/// <summary>Reads CLAUDE.md files: heading sections become notes linked to the files they mention, and
/// tree-shaped code blocks ("Layout") give descriptions of the files they list.</summary>
public static partial class ClaudeNotes
{
    public const string FileName = "CLAUDE.md";

    [GeneratedRegex(@"^(#{1,6})\s+(.+?)\s*#*\s*$")]
    private static partial Regex Heading();

    [GeneratedRegex("`([^`\n]+)`")]
    private static partial Regex Backticks();

    [GeneratedRegex(@"^(\S.*?)(?:\s{2,}(\S.*))?$")]
    private static partial Regex LayoutLine();

    [GeneratedRegex(@"\b(layout|structure|files|folders|directory|tree|project map)\b", RegexOptions.IgnoreCase)]
    private static partial Regex LayoutHeading();

    /// <summary>The CLAUDE.md files of the tree (not deleted ones), root first.</summary>
    public static List<RepoNode> FindFiles(RepoNode root) =>
        root.SelfAndDescendants()
            .Where(n => !n.IsFolder && n.Change != ChangeKind.Deleted && string.Equals(n.Name, FileName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n.Depth).ThenBy(n => n.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();

    sealed class RawSection
    {
        public int Level, Line;
        public string Title = "", HeadingPath = "";
        public readonly List<string> OwnLines = new();   // text up to the next heading (mentions come from here)
        public readonly List<string> BodyLines = new();  // text up to the next heading of the same or higher level
    }

    /// <summary>Parses one CLAUDE.md. <paramref name="sourcePath"/> is its repo-relative path.</summary>
    public static (List<NoteSection> Notes, Dictionary<string, List<FileNote>> FileNotes) Parse(
        string text, string sourcePath, MentionLinker linker)
    {
        var lines = TextDecoder.SplitLines(text);
        int slash = sourcePath.LastIndexOf('/');
        string baseFolder = slash < 0 ? "" : sourcePath[..slash];

        var sections = new List<RawSection>();
        var open = new List<RawSection>(); // sections whose body is still being collected, outermost first
        var fileNotes = new Dictionary<string, List<FileNote>>(StringComparer.Ordinal);
        RawSection? current = null;
        List<string>? fence = null;
        string fenceMarker = "";

        void AddBodyLine(string line)
        {
            current?.OwnLines.Add(line);
            foreach (var s in open) s.BodyLines.Add(line);
        }

        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();

            if (fence is not null)
            {
                if (trimmed.StartsWith(fenceMarker, StringComparison.Ordinal))
                {
                    ReadLayoutBlock(fence, baseFolder, sourcePath, current?.HeadingPath ?? "", linker, fileNotes);
                    fence = null;
                }
                else fence.Add(line);
                foreach (var s in open) s.BodyLines.Add(line);
                continue;
            }
            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                fenceMarker = trimmed[..3];
                fence = new List<string>();
                foreach (var s in open) s.BodyLines.Add(line);
                continue;
            }

            var h = Heading().Match(line);
            if (h.Success && h.Groups[1].Length <= 3)
            {
                int level = h.Groups[1].Length;
                open.RemoveAll(s => s.Level >= level);
                var title = h.Groups[2].Value.Replace("`", "").Replace("**", "").Trim();
                current = new RawSection
                {
                    Level = level,
                    Line = i + 1,
                    Title = title,
                    HeadingPath = string.Join(" › ", open.Select(s => s.Title).Append(title)),
                };
                foreach (var s in open) s.BodyLines.Add(line);
                open.Add(current);
                sections.Add(current);
                continue;
            }
            AddBodyLine(line);
        }
        if (fence is not null) ReadLayoutBlock(fence, baseFolder, sourcePath, current?.HeadingPath ?? "", linker, fileNotes);

        var notes = new List<NoteSection>();
        foreach (var s in sections)
        {
            var note = new NoteSection(s.Title, sourcePath, s.Line)
            {
                Level = s.Level,
                HeadingPath = s.HeadingPath,
                Body = string.Join("\n", s.BodyLines).Trim(),
            };
            bool inFence = false;
            foreach (var l in s.OwnLines)
            {
                var t = l.TrimStart();
                if (t.StartsWith("```", StringComparison.Ordinal) || t.StartsWith("~~~", StringComparison.Ordinal)) { inFence = !inFence; continue; }
                if (inFence) continue;
                foreach (Match m in Backticks().Matches(l)) note.Mentions.Add(m.Groups[1].Value.Trim());
            }
            var links = linker.Resolve(note, baseFolder);
            // A nested CLAUDE.md is about its folder.
            if (baseFolder.Length > 0 && !links.Any(l => l.Path == baseFolder)) links.Insert(0, new OverlayLink(baseFolder, false));
            note.Links = links;

            // The top heading is only worth a node when it names files.
            if (s.Level == 1 && links.Count == 0) continue;
            if (s.Level == 1 && baseFolder.Length > 0 && links.Count == 1) continue;
            // A section that names no file hangs off its CLAUDE.md instead of floating free.
            if (links.Count == 0)
            {
                links.Add(new OverlayLink(sourcePath, false));
                note.Links = links;
            }
            notes.Add(note);
        }
        return (notes, fileNotes);
    }

    /// <summary>Reads a tree-shaped code block: indentation nests names under "folder/" lines, and text after
    /// two or more spaces describes the name(s) before it. Blocks where fewer than half of the names exist in
    /// the tree are ignored (they're code, not a layout).</summary>
    static void ReadLayoutBlock(List<string> block, string baseFolder, string sourcePath, string section,
        MentionLinker linker, Dictionary<string, List<FileNote>> fileNotes)
    {
        var stack = new List<(int Indent, string Path)>();
        var found = new List<(RepoNode Node, string? Text)>();
        int names = 0;

        foreach (var raw in block)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var line = raw.Replace("\t", "    ");
            // Strip tree-drawing characters some layouts use (├── └── │).
            var cleaned = line.TrimStart(' ', '│', '├', '└', '─', '|', '`', '-');
            int indent = line.Length - cleaned.Length;
            var m = LayoutLine().Match(cleaned.TrimEnd());
            if (!m.Success) continue;

            string namePart = m.Groups[1].Value.Trim();
            string? desc = m.Groups[2].Success ? m.Groups[2].Value.Trim() : null;

            var items = namePart.Split(new[] { ", ", " + " }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToList();
            if (items.Count == 0) continue;
            // "Scenes/SampleScene.unity the only gameplay scene": one space before the description.
            var last = items[^1];
            int space = last.IndexOf(' ');
            if (space > 0)
            {
                desc = (last[(space + 1)..].Trim() + (desc is null ? "" : "  " + desc)).Trim();
                items[^1] = last[..space];
            }
            if (items.Any(x => x.Contains(' '))) continue;

            while (stack.Count > 0 && stack[^1].Indent >= indent) stack.RemoveAt(stack.Count - 1);
            string prefix = stack.Count > 0 ? stack[^1].Path + "/" : "";

            foreach (var item in items)
            {
                bool folder = item.EndsWith('/');
                var name = item.TrimEnd('/');
                if (name.Length == 0 || name.StartsWith('#') || name.StartsWith("//", StringComparison.Ordinal)) continue;
                names++;
                var node = linker.ResolveName(prefix + name, baseFolder)
                           ?? (prefix.Length > 0 ? linker.ResolveName(name, baseFolder) : null);
                if (node is not null) found.Add((node, desc));
                if (folder && items.Count == 1)
                {
                    var path = node is not null && node.IsFolder
                        ? RelativeTo(node.Path, baseFolder)
                        : prefix + name;
                    stack.Add((indent, path));
                }
            }
        }

        // Under a heading that says it's a layout, renamed or missing files don't disqualify the block.
        bool titled = LayoutHeading().IsMatch(section);
        if (names < 2 || (titled ? found.Count == 0 : found.Count * 2 < names)) return;
        foreach (var (node, text) in found)
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            if (!fileNotes.TryGetValue(node.Path, out var list)) fileNotes[node.Path] = list = new List<FileNote>();
            list.Add(new FileNote(text, sourcePath, section));
        }
    }

    static string RelativeTo(string path, string baseFolder) =>
        baseFolder.Length > 0 && path.StartsWith(baseFolder + "/", StringComparison.Ordinal) ? path[(baseFolder.Length + 1)..] : path;
}
