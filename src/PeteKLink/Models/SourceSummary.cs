using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace PeteKLink.Models;

/// <summary>A source file's own description, for the Inspector: a C# type's XML <c>&lt;summary&gt;</c>, a Python
/// module docstring, or the comment block at the top of a script or shader.</summary>
public sealed record SourceSummary(string Text, string? Subject);

public static partial class SourceSummaries
{
    const int MaxLength = 1200;

    static readonly HashSet<string> SlashComment = new(StringComparer.OrdinalIgnoreCase)
    {
        ".js", ".mjs", ".cjs", ".jsx", ".ts", ".tsx", ".java", ".kt", ".go", ".rs", ".swift", ".dart",
        ".c", ".h", ".cpp", ".hpp", ".cc", ".shader", ".hlsl", ".cginc", ".compute", ".glsl", ".uss", ".css",
    };
    static readonly HashSet<string> HashComment = new(StringComparer.OrdinalIgnoreCase) { ".py", ".ps1", ".sh", ".rb" };

    public static bool Supports(string path)
    {
        var ext = Path.GetExtension(path);
        return ext.Equals(".cs", StringComparison.OrdinalIgnoreCase) || SlashComment.Contains(ext) || HashComment.Contains(ext);
    }

    /// <summary>The file's description, or null when it has none.</summary>
    public static SourceSummary? Extract(string text, string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var result = ext switch
        {
            ".cs" => CSharp(lines, StemOf(path)) ?? TopComment(lines, "//", allowBlock: true),
            ".py" => PythonDocstring(lines) ?? TopComment(lines, "#", allowBlock: false),
            _ when HashComment.Contains(ext) => TopComment(lines, "#", allowBlock: ext == ".ps1"),
            _ when SlashComment.Contains(ext) => TopComment(lines, "//", allowBlock: true),
            _ => null,
        };
        if (result is null || string.IsNullOrWhiteSpace(result.Text)) return null;
        var clean = result.Text.Trim();
        if (clean.Length > MaxLength) clean = clean[..MaxLength].TrimEnd() + "…";
        return result with { Text = clean };
    }

    static string StemOf(string path)
    {
        var name = Path.GetFileName(path);
        int dot = name.IndexOf('.');
        return dot > 0 ? name[..dot] : name;
    }

    // ------------------------------------------------------------------ C#

    /// <summary>The summary of the type named like the file, else of the first documented type.</summary>
    static SourceSummary? CSharp(string[] lines, string stem)
    {
        SourceSummary? first = null;
        var doc = new List<string>();
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith("///", StringComparison.Ordinal))
            {
                doc.Add(line[3..]);
                continue;
            }
            if (doc.Count == 0) continue;
            if (line.Length == 0 || line.StartsWith('[')) continue; // attributes between the comment and the type
            if (ModifiersOnly().IsMatch(line)) continue;           // "public sealed partial" on a line of its own
            var type = TypeDecl().Match(line);
            if (type.Success && XmlSummary(string.Join("\n", doc)) is string summary)
            {
                var found = new SourceSummary(summary, $"{type.Groups[1].Value} {type.Groups[2].Value}");
                if (type.Groups[2].Value == stem) return found;
                first ??= found;
            }
            doc.Clear();
        }
        return first;
    }

    static string? XmlSummary(string xml)
    {
        var m = SummaryTag().Match(xml);
        if (!m.Success) return null;
        var s = m.Groups[1].Value;
        s = ParaTag().Replace(s, "\n\n");
        s = SeeTag().Replace(s, mm => ShortName(mm.Groups[2].Value));
        s = Regex.Replace(s, @"<[^>]+>", "");
        s = WebUtility.HtmlDecode(s);
        return Reflow(s);
    }

    static string ShortName(string cref)
    {
        cref = cref.Contains(':') && cref.Length > 2 && cref[1] == ':' ? cref[2..] : cref; // T:Namespace.Type
        int paren = cref.IndexOf('(');
        if (paren > 0) cref = cref[..paren];
        int dot = cref.LastIndexOf('.');
        return dot >= 0 ? cref[(dot + 1)..] : cref;
    }

    // ------------------------------------------------------------------ Python

    static SourceSummary? PythonDocstring(string[] lines)
    {
        int i = 0;
        while (i < lines.Length && (lines[i].Trim().Length == 0 || lines[i].TrimStart().StartsWith('#'))) i++;
        if (i >= lines.Length) return null;
        var line = lines[i].TrimStart();
        var prefix = DocstringStart().Match(line);
        if (!prefix.Success) return null;
        var quote = prefix.Groups[1].Value;
        var rest = line[prefix.Length..];
        var body = new StringBuilder();
        int end = rest.IndexOf(quote, StringComparison.Ordinal);
        if (end >= 0) return new SourceSummary(Reflow(rest[..end]), null);
        body.Append(rest).Append('\n');
        for (i++; i < lines.Length; i++)
        {
            end = lines[i].IndexOf(quote, StringComparison.Ordinal);
            if (end >= 0)
            {
                body.Append(lines[i][..end]);
                return new SourceSummary(Reflow(Dedent(body.ToString())), null);
            }
            body.Append(lines[i]).Append('\n');
        }
        return null;
    }

    // ------------------------------------------------------------------ comment at the top

    /// <summary>The first comment block of the file (after a shebang / encoding line), if it reads like a
    /// description rather than a licence.</summary>
    static SourceSummary? TopComment(string[] lines, string marker, bool allowBlock)
    {
        int i = 0;
        while (i < lines.Length && (lines[i].Trim().Length == 0 || lines[i].StartsWith("#!") || lines[i].Contains("coding:")
                                    || lines[i].TrimStart().StartsWith("#pragma") || lines[i].TrimStart().StartsWith("// @ts-")
                                    || lines[i].Trim() is "\"use strict\";" or "'use strict';")) i++;
        if (i >= lines.Length) return null;
        var first = lines[i].TrimStart();
        var body = new List<string>();
        if (allowBlock && (first.StartsWith("/*") || first.StartsWith("<#")))
        {
            string close = first.StartsWith("<#") ? "#>" : "*/";
            var text = string.Join("\n", lines.Skip(i));
            int end = text.IndexOf(close, 2, StringComparison.Ordinal);
            if (end < 0) return null;
            foreach (var l in text[2..end].Split('\n'))
                body.Add(Regex.Replace(l.Trim(), @"^\*+\s?", "").Trim('*', ' '));
            body = body.Where(l => !l.StartsWith('@')).ToList(); // JSDoc tags
        }
        else
        {
            while (i < lines.Length && lines[i].TrimStart().StartsWith(marker, StringComparison.Ordinal))
            {
                var l = lines[i].TrimStart()[marker.Length..];
                if (marker == "//" && l.StartsWith('/')) l = l[1..];
                body.Add(l.Trim());
                i++;
            }
        }
        var joined = string.Join("\n", body);
        if (joined.Trim().Length < 12) return null;
        if (NotADescription().IsMatch(joined)) return null;
        if (Licence().IsMatch(joined)) return null;
        return new SourceSummary(Reflow(joined), null);
    }

    // ------------------------------------------------------------------ text

    /// <summary>Joins wrapped lines into paragraphs; keeps blank-line breaks and list items.</summary>
    static string Reflow(string text)
    {
        var paragraphs = new List<string>();
        var current = new StringBuilder();
        void Flush()
        {
            if (current.Length > 0) paragraphs.Add(current.ToString());
            current.Clear();
        }
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) { Flush(); continue; }
            if (Bullet().IsMatch(line)) Flush();
            if (current.Length > 0) current.Append(' ');
            current.Append(Regex.Replace(line, @"\s+", " "));
        }
        Flush();
        return string.Join("\n\n", paragraphs.Select(p => p.Trim()).Where(p => p.Length > 0));
    }

    static string Dedent(string text)
    {
        var lines = text.Split('\n');
        int indent = lines.Skip(1).Where(l => l.Trim().Length > 0).Select(l => l.Length - l.TrimStart().Length).DefaultIfEmpty(0).Min();
        return string.Join("\n", lines.Select((l, i) => i > 0 && l.Length >= indent ? l[indent..] : l));
    }

    [GeneratedRegex(@"\b(class|struct|record|interface|enum)\s+(?:struct\s+|class\s+)?([A-Za-z_]\w*)")] private static partial Regex TypeDecl();
    [GeneratedRegex(@"<summary>\s*(.*?)\s*</summary>", RegexOptions.Singleline)] private static partial Regex SummaryTag();
    [GeneratedRegex(@"</?para\s*/?>")] private static partial Regex ParaTag();
    [GeneratedRegex(@"<(see|seealso|paramref|typeparamref)\s+(?:cref|name|langword)=""([^""]*)""\s*/>")] private static partial Regex SeeTag();
    [GeneratedRegex(@"^[rRuUbBfF]{0,2}(""""""|''')")] private static partial Regex DocstringStart();
    [GeneratedRegex(@"copyright|licensed under|SPDX-License|all rights reserved|permission is hereby granted", RegexOptions.IgnoreCase)] private static partial Regex Licence();
    [GeneratedRegex(@"^([-*•]|\d+[.)])\s")] private static partial Regex Bullet();
    [GeneratedRegex(@"^((public|internal|private|protected|sealed|static|partial|abstract|readonly|unsafe|new|file|ref)\s*)+$")] private static partial Regex ModifiersOnly();
    [GeneratedRegex(@"^\s*(TODO|FIXME|HACK|XXX|NOTE:|#?region\b|#?endregion\b|<auto-generated|eslint-|prettier-|tslint:|ReSharper|noinspection|@ts-)", RegexOptions.IgnoreCase)] private static partial Regex NotADescription();
}
