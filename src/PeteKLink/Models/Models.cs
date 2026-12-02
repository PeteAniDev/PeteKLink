namespace PeteKLink.Models;

public enum ChangeKind { None, Added, Modified, Deleted, Renamed }

public enum VersionKind { None, WorkingTree, Head, Branch, Remote, Tag, Commit }

/// <summary>A version of the repository that can be shown or compared: the working tree, a ref or a commit.</summary>
public sealed class VersionRef : IEquatable<VersionRef>
{
    public static readonly VersionRef None = new(VersionKind.None, null, "None", "Don't compare");

    public VersionRef(VersionKind kind, string? @ref, string name, string detail = "")
    {
        Kind = kind;
        Ref = @ref;
        Name = name;
        Detail = detail;
    }

    public VersionKind Kind { get; }
    /// <summary>The git revision (null for the working tree and for None).</summary>
    public string? Ref { get; }
    public string Name { get; }
    public string Detail { get; }

    public bool IsNone => Kind == VersionKind.None;
    public bool IsWorkingTree => Kind == VersionKind.WorkingTree;

    /// <summary>Branches, remote branches and tags open their commit history in the version picker.</summary>
    public bool HasHistory => Kind is VersionKind.Branch or VersionKind.Remote or VersionKind.Tag;

    public string Group => Kind switch
    {
        VersionKind.Branch => "Branches",
        VersionKind.Remote => "Remote branches",
        VersionKind.Tag => "Tags",
        VersionKind.Commit => "Commits",
        _ => "Local",
    };

    public string Glyph => Kind switch
    {
        VersionKind.None => "",
        VersionKind.WorkingTree => "",
        VersionKind.Head => "",
        VersionKind.Branch => "",
        VersionKind.Remote => "",
        VersionKind.Tag => "",
        _ => "",
    };

    public bool Equals(VersionRef? other) =>
        other is not null && other.Kind == Kind && string.Equals(other.Ref, Ref, StringComparison.Ordinal);

    public override bool Equals(object? obj) => Equals(obj as VersionRef);
    public override int GetHashCode() => HashCode.Combine(Kind, Ref);
    public override string ToString() => Name;
}

public sealed record FileEntry(string Path, long? Size, bool IsSubmodule);

public sealed record FileChange(ChangeKind Kind, string Path, string? OldPath)
{
    public string FileName => Path[(Path.LastIndexOf('/') + 1)..];

    public string Folder
    {
        get
        {
            int i = Path.LastIndexOf('/');
            return i < 0 ? "" : Path[..i];
        }
    }
}

public sealed class CommitInfo
{
    public required string Hash { get; init; }
    public required string ShortHash { get; init; }
    public required string[] Parents { get; init; }
    public required string Author { get; init; }
    public required string Email { get; init; }
    public required DateTimeOffset Date { get; init; }
    public required string Subject { get; init; }
    public string Body { get; init; } = "";

    public string RelativeDate => Format.RelativeTime(Date);
    public string DateText => Format.FullDate(Date);
    public bool HasBody => !string.IsNullOrWhiteSpace(Body);
    public string ParentsText => Parents.Length == 0 ? "None (root commit)" : string.Join(", ", Parents.Select(p => p[..Math.Min(7, p.Length)]));
}

public sealed record LastCommitInfo(string ShortHash, string Author, DateTimeOffset Date, string Subject);

public enum DiffLineKind { Context, Added, Deleted, Hunk, Meta, Plain }

public sealed record DiffLine(DiffLineKind Kind, string OldNo, string NewNo, string Text)
{
    public string Marker => Kind switch
    {
        DiffLineKind.Added => "+",
        DiffLineKind.Deleted => "-",
        _ => "",
    };
}

public sealed class FileDiff
{
    public List<DiffLine> Lines { get; } = new();
    public bool IsBinary { get; set; }
    public int Added { get; set; }
    public int Deleted { get; set; }
    public string? Note { get; set; }
}

public sealed class RepoEntry
{
    public RepoEntry(string path)
    {
        Path = path;
        Name = System.IO.Path.GetFileName(path.TrimEnd('\\', '/'));
        if (string.IsNullOrEmpty(Name)) Name = path;
    }

    public string Name { get; }
    public string Path { get; }
}

public static class Format
{
    public static string Size(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double v = bytes;
        int u = 0;
        while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
        return u == 0 ? $"{bytes} B" : $"{v:0.#} {units[u]}";
    }

    public static string RelativeTime(DateTimeOffset when)
    {
        var d = DateTimeOffset.Now - when;
        if (d.TotalSeconds < 60) return "just now";
        if (d.TotalMinutes < 60) return Plural((int)d.TotalMinutes, "minute");
        if (d.TotalHours < 24) return Plural((int)d.TotalHours, "hour");
        if (d.TotalDays < 30) return Plural((int)d.TotalDays, "day");
        if (d.TotalDays < 365) return Plural((int)(d.TotalDays / 30), "month");
        return Plural((int)(d.TotalDays / 365), "year");
    }

    public static string FullDate(DateTimeOffset when) => when.ToLocalTime().ToString("ddd, d MMM yyyy, HH:mm");

    static string Plural(int n, string unit) => n == 1 ? $"1 {unit} ago" : $"{n} {unit}s ago";
}
