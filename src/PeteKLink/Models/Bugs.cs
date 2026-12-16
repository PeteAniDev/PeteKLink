using System.Text;
using System.Text.RegularExpressions;

namespace PeteKLink.Models;

public enum BugStatus { Open, Fixed, Ignored }

/// <summary>One entry of BUGS.md.</summary>
public sealed class BugEntry : OverlayItem
{
    /// <param name="sameTitleIndex">How many earlier entries have this title (0 for the first): keeps graph keys unique.</param>
    public BugEntry(string title, int sameTitleIndex = 0) : base(title, "bug:", sameTitleIndex == 0 ? "" : $"#{sameTitleIndex + 1}")
    {
        SameTitleIndex = sameTitleIndex;
    }

    /// <summary>How many earlier entries have the same title.</summary>
    public int SameTitleIndex { get; }

    public string? Date { get; init; }
    public BugStatus Status { get; init; }
    /// <summary>The entry's first line as it was read: used to find the entry again when writing.</summary>
    public string TitleLine { get; set; } = "";
    /// <summary>The whole entry as it was read, and how many earlier entries share its first line: together they
    /// find the right one of two entries that start alike.</summary>
    public string EntryText { get; init; } = "";
    public int Occurrence { get; init; }
    public bool HeadingStyle { get; init; }

    /// <summary>Not in BUGS.md at the compared version (by title or by text).</summary>
    public bool IsNew { get; set; }

    /// <summary>Set when the entry has a <c>**Confirmed:**</c> line: the date written there (may be empty).</summary>
    public string? Confirmed { get; set; }
    public bool IsConfirmed => Confirmed is not null;
    public string ConfirmedText => string.IsNullOrWhiteSpace(Confirmed) ? "Confirmed" : $"Confirmed {Confirmed}";

    public override string DisplayBody => string.Join("\n", Body.Split('\n')
        .Where(l => !IsMetaLine(l, "Related:") && !IsMetaLine(l, "Confirmed:")))
        .Replace("**", "").Trim();

    static bool IsMetaLine(string line, string key) => line.TrimStart(' ', '-', '*').StartsWith(key, StringComparison.OrdinalIgnoreCase);

    public string StatusText => Status switch
    {
        BugStatus.Fixed => "Fixed",
        BugStatus.Ignored => "Ignored",
        _ => "Open",
    };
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

    [GeneratedRegex(@"^\s*(?:-\s*)?(?:\*\*)?Confirmed:(?:\*\*)?\s*(.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex ConfirmedLine();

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

    public static List<BugEntry> Load(string path) => Load(Read(path).Lines);

    /// <summary>Reads BUGS.md content that isn't a file on disk, e.g. from another version.</summary>
    public static List<BugEntry> LoadText(string text) =>
        Load(text.TrimStart('﻿').Replace("\r\n", "\n").Split('\n').ToList());

    /// <summary>Sets <see cref="BugEntry.IsNew"/> on each bug that <paramref name="before"/> doesn't have:
    /// no entry there with the same title or the same text, so renamed or moved bugs don't count.
    /// With no <paramref name="before"/> (not comparing), nothing is new.</summary>
    public static void MarkNew(IEnumerable<BugEntry> bugs, IReadOnlyCollection<BugEntry>? before)
    {
        var titles = before?.Select(b => b.Title).ToHashSet(StringComparer.Ordinal);
        var bodies = before?.Select(b => b.DisplayBody).Where(t => t.Length > 0).ToHashSet(StringComparer.Ordinal);
        foreach (var b in bugs)
            b.IsNew = titles is not null && !titles.Contains(b.Title) && !bodies!.Contains(b.DisplayBody);
    }

    static List<BugEntry> Load(List<string> lines)
    {
        var list = new List<BugEntry>();
        var firstLines = new Dictionary<string, int>(StringComparer.Ordinal);
        var titles = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var span in Parse(lines))
        {
            var first = lines[span.Start];
            int occurrence = firstLines.GetValueOrDefault(first);
            firstLines[first] = occurrence + 1;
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

            int sameTitle = titles.GetValueOrDefault(title);
            titles[title] = sameTitle + 1;
            var bug = new BugEntry(title, sameTitle)
            {
                Date = date,
                Status = span.Status,
                Body = body,
                TitleLine = first,
                EntryText = Block(lines, span),
                Occurrence = occurrence,
                HeadingStyle = span.Heading,
            };
            for (int i = span.Start; i < span.End; i++)
            {
                var conf = ConfirmedLine().Match(lines[i]);
                if (i > span.Start && conf.Success)
                {
                    bug.Confirmed ??= conf.Groups[1].Value.Trim();
                    continue;
                }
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

    /// <summary>Marks the bug as confirmed (a <c>**Confirmed:** date</c> line under its title) or removes that line.</summary>
    public static void SetConfirmed(string path, BugEntry bug, bool confirmed)
    {
        string date = DateTime.Now.ToString("yyyy-MM-dd");
        Edit(path, bug, (lines, span) =>
        {
            int existing = -1;
            for (int i = span.Start + 1; i < span.End; i++)
                if (ConfirmedLine().IsMatch(lines[i])) { existing = i; break; }
            if (confirmed == (existing >= 0)) return;
            if (!confirmed)
            {
                lines.RemoveAt(existing);
                // The blank line that kept it apart from the description under a heading title.
                if (span.Heading && existing == span.Start + 1 && existing + 1 < lines.Count
                    && string.IsNullOrWhiteSpace(lines[existing]) && !string.IsNullOrWhiteSpace(lines[existing + 1])
                    && !lines[existing + 1].StartsWith('#'))
                    lines.RemoveAt(existing);
                return;
            }
            if (span.Heading)
            {
                // Its own paragraph, so Markdown doesn't run it into the description.
                var insert = new List<string> { "**Confirmed:** " + date };
                if (span.Start + 1 < span.End && !string.IsNullOrWhiteSpace(lines[span.Start + 1])) insert.Add("");
                lines.InsertRange(span.Start + 1, insert);
            }
            else lines.Insert(span.Start + 1, "  **Confirmed:** " + date);
        });
    }

    /// <summary>Deletes the entry (and one blank line after it).</summary>
    public static void Delete(string path, BugEntry bug) => Edit(path, bug, (lines, span) => RemoveEntry(lines, span));

    /// <summary>Moves the entry to the section for <paramref name="status"/>: the top of <c>## Fixed</c> / <c>## Ignored</c>
    /// (added at the end when missing), or <c>## Open</c> (or, without one, the list before the first <c>##</c> section).</summary>
    public static void SetStatus(string path, BugEntry bug, BugStatus status)
    {
        if (bug.Status == status) return;
        Edit(path, bug, (lines, span) =>
        {
            var block = RemoveEntry(lines, span);
            if (span.Heading) InsertHeadingEntry(lines, block, status);
            else InsertBulletEntry(lines, block, status);
        });
    }

    static List<string> RemoveEntry(List<string> lines, Span span)
    {
        var block = lines.GetRange(span.Start, span.End - span.Start);
        int count = span.End - span.Start;
        if (span.Heading && span.End < lines.Count && string.IsNullOrWhiteSpace(lines[span.End])) count++;
        lines.RemoveRange(span.Start, count);
        // Don't leave two blank lines where the entry was (e.g. a section that is now empty).
        int at = span.Start;
        if (at > 0 && at < lines.Count && string.IsNullOrWhiteSpace(lines[at - 1]) && string.IsNullOrWhiteSpace(lines[at]))
            lines.RemoveAt(at);
        return block;
    }

    static string SectionTitle(BugStatus status) => status switch
    {
        BugStatus.Fixed => "## Fixed",
        BugStatus.Ignored => "## Ignored",
        _ => "## Open",
    };

    /// <summary>The <c>##</c> heading line for the status, or -1. Open only counts a heading that says "open".</summary>
    static int FindSection(List<string> lines, BugStatus status)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            if (!lines[i].StartsWith("## ", StringComparison.Ordinal)) continue;
            var title = lines[i][3..];
            if (status == BugStatus.Open ? title.Contains("open", StringComparison.OrdinalIgnoreCase) : StatusFor(title) == status)
                return i;
        }
        return -1;
    }

    static int FirstSection(List<string> lines) => lines.FindIndex(l => l.StartsWith("## ", StringComparison.Ordinal));

    static int SkipBlank(List<string> lines, int i)
    {
        while (i < lines.Count && string.IsNullOrWhiteSpace(lines[i])) i++;
        return i;
    }

    /// <summary>Adds "## Fixed"/"## Ignored" at the end of the file and returns its line.</summary>
    static int AppendSection(List<string> lines, BugStatus status)
    {
        while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[^1])) lines.RemoveAt(lines.Count - 1);
        lines.Add("");
        lines.Add(SectionTitle(status));
        lines.Add("");
        return lines.Count - 2;
    }

    // "### date: title" entries: a blank line after each, newest first in their section.
    static void InsertHeadingEntry(List<string> lines, List<string> block, BugStatus status)
    {
        int section = FindSection(lines, status);
        int at;
        if (section >= 0) at = SkipBlank(lines, section + 1);
        else if (status == BugStatus.Open)
        {
            // No "## Open": the top of the file's first entries, before any section.
            int first = lines.FindIndex(l => l.StartsWith("### ", StringComparison.Ordinal));
            int firstSection = FirstSection(lines);
            at = first >= 0 && (firstSection < 0 || first < firstSection) ? first : firstSection >= 0 ? firstSection : lines.Count;
        }
        else at = SkipBlank(lines, AppendSection(lines, status) + 1);

        var insert = new List<string>(block);
        if (at > 0 && !string.IsNullOrWhiteSpace(lines[at - 1])) insert.Insert(0, "");
        if (at < lines.Count) insert.Add("");
        lines.InsertRange(at, insert);
    }

    // "- **title** text" bullets: one list per section, no blank lines between bullets.
    static void InsertBulletEntry(List<string> lines, List<string> block, BugStatus status)
    {
        int section = FindSection(lines, status);
        int at;
        if (section >= 0) at = SkipBlank(lines, section + 1);
        else if (status == BugStatus.Open)
        {
            // No "## Open": the end of the list before the first section.
            int end = FirstSection(lines);
            if (end < 0) end = lines.Count;
            at = end;
            while (at > 0 && string.IsNullOrWhiteSpace(lines[at - 1])) at--;
            if (at > 0 && lines[at - 1].StartsWith('#'))
            {
                // Only a title so far: leave a blank line under it.
                lines.Insert(at, "");
                at++;
            }
        }
        else at = SkipBlank(lines, AppendSection(lines, status) + 1);

        var insert = new List<string>(block);
        bool sectionEmpty = at >= lines.Count || lines[at].StartsWith('#');
        if (sectionEmpty && at < lines.Count) insert.Add("");
        lines.InsertRange(at, insert);
    }

    static string Block(List<string> lines, Span span) => string.Join("\n", lines.Skip(span.Start).Take(span.End - span.Start));

    static void Edit(string path, BugEntry bug, Action<List<string>, Span> edit)
    {
        var (lines, newline, encoding) = Read(path);
        // Entries can start alike: prefer the one whose whole text is unchanged, else the same occurrence.
        var matches = Parse(lines).Where(s => lines[s.Start] == bug.TitleLine).ToList();
        var span = matches.FirstOrDefault(s => Block(lines, s) == bug.EntryText)
                   ?? (bug.Occurrence < matches.Count ? matches[bug.Occurrence] : null)
                   ?? throw new InvalidOperationException($"\"{bug.Title}\" was not found in BUGS.md: it may have been edited. Refresh and try again.");
        bool endsWithNewline = lines.Count > 0 && lines[^1].Length == 0;
        edit(lines, span);
        if (endsWithNewline && (lines.Count == 0 || lines[^1].Length != 0)) lines.Add("");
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
