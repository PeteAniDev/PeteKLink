using System.Text;
using System.Text.RegularExpressions;
using PeteKLink.Models;

namespace PeteKLink.Git;

public static partial class DiffParser
{
    public const int MaxLines = 20000;

    [GeneratedRegex(@"^@@ -(\d+)(?:,\d+)? \+(\d+)(?:,\d+)? @@")]
    private static partial Regex HunkHeader();

    /// <summary>Parses the unified diff of a single file.</summary>
    public static FileDiff Parse(string text)
    {
        var diff = new FileDiff();
        int oldNo = 0, newNo = 0;
        bool inHunk = false;

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.EndsWith('\r') ? raw[..^1] : raw;

            if (line.StartsWith("diff --git", StringComparison.Ordinal)) { inHunk = false; continue; }

            if (line.StartsWith("@@", StringComparison.Ordinal))
            {
                var m = HunkHeader().Match(line);
                if (m.Success)
                {
                    oldNo = int.Parse(m.Groups[1].Value);
                    newNo = int.Parse(m.Groups[2].Value);
                }
                inHunk = true;
                Add(diff, new DiffLine(DiffLineKind.Hunk, "", "", line));
                continue;
            }

            if (!inHunk)
            {
                if (line.StartsWith("Binary files", StringComparison.Ordinal)) diff.IsBinary = true;
                else if (line.StartsWith("rename from ", StringComparison.Ordinal)) diff.Note = "Renamed from " + line["rename from ".Length..];
                continue;
            }

            if (line.Length == 0) continue;
            switch (line[0])
            {
                case '+':
                    Add(diff, new DiffLine(DiffLineKind.Added, "", (newNo++).ToString(), ExpandTabs(line[1..])));
                    diff.Added++;
                    break;
                case '-':
                    Add(diff, new DiffLine(DiffLineKind.Deleted, (oldNo++).ToString(), "", ExpandTabs(line[1..])));
                    diff.Deleted++;
                    break;
                case ' ':
                    Add(diff, new DiffLine(DiffLineKind.Context, (oldNo++).ToString(), (newNo++).ToString(), ExpandTabs(line[1..])));
                    break;
                case '\\':
                    Add(diff, new DiffLine(DiffLineKind.Meta, "", "", line.TrimStart('\\', ' ')));
                    break;
            }
        }

        if (diff.Lines.Count >= MaxLines) diff.Note = $"The diff is large: showing the first {MaxLines:N0} lines.";
        return diff;
    }

    static void Add(FileDiff diff, DiffLine line)
    {
        if (diff.Lines.Count < MaxLines) diff.Lines.Add(line);
    }

    public static string ExpandTabs(string s) => s.Contains('\t') ? s.Replace("\t", "    ") : s;
}

public static class TextDecoder
{
    /// <summary>Decodes text; returns false for binary data.</summary>
    public static bool TryDecode(byte[] data, out string text)
    {
        text = "";
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
        {
            text = Encoding.UTF8.GetString(data, 3, data.Length - 3);
            return true;
        }
        if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE)
        {
            text = Encoding.Unicode.GetString(data, 2, data.Length - 2);
            return true;
        }
        if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF)
        {
            text = Encoding.BigEndianUnicode.GetString(data, 2, data.Length - 2);
            return true;
        }
        int probe = Math.Min(data.Length, 8000);
        for (int i = 0; i < probe; i++)
            if (data[i] == 0) return false;
        text = Encoding.UTF8.GetString(data);
        return true;
    }

    public static List<string> SplitLines(string text)
    {
        var lines = new List<string>(text.Split('\n'));
        for (int i = 0; i < lines.Count; i++)
            if (lines[i].EndsWith('\r')) lines[i] = lines[i][..^1];
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }
}
