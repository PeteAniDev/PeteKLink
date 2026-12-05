using PeteKLink.Models;

namespace PeteKLink.Git;

/// <summary>Read-only queries against one repository, all through the git command line.</summary>
public sealed class GitRepository
{
    public GitRepository(string root) => Root = root;

    public string Root { get; }
    public string Name => Path.GetFileName(Root.TrimEnd('\\', '/'));

    Task<GitResult> Git(params string[] args) => GitRunner.RunAsync(Root, args);

    public static async Task<string?> FindRootAsync(string path)
    {
        if (!Directory.Exists(path)) return null;
        var r = await GitRunner.RunAsync(path, "rev-parse", "--show-toplevel");
        if (!r.Ok) return null;
        var top = r.Output.Trim();
        return top.Length == 0 ? null : Path.GetFullPath(top);
    }

    public async Task<string?> GetCurrentBranchAsync()
    {
        var r = await Git("symbolic-ref", "--short", "-q", "HEAD");
        return r.Ok ? r.Output.Trim() : null;
    }

    public async Task<string?> GetHeadAsync()
    {
        var r = await Git("rev-parse", "-q", "--verify", "HEAD^{commit}");
        return r.Ok ? r.Output.Trim() : null;
    }

    public async Task<List<VersionRef>> GetRefsAsync()
    {
        var r = await Git("for-each-ref", "--format=%(refname)%09%(refname:short)%09%(objectname:short)",
            "refs/heads", "refs/remotes", "refs/tags");
        var list = new List<VersionRef>();
        if (!r.Ok) return list;
        foreach (var line in r.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.TrimEnd('\r').Split('\t');
            if (parts.Length < 3) continue;
            var (full, shortName, hash) = (parts[0], parts[1], parts[2]);
            if (full.EndsWith("/HEAD", StringComparison.Ordinal)) continue;
            var kind = full.StartsWith("refs/heads/", StringComparison.Ordinal) ? VersionKind.Branch
                : full.StartsWith("refs/remotes/", StringComparison.Ordinal) ? VersionKind.Remote
                : VersionKind.Tag;
            list.Add(new VersionRef(kind, full, shortName, hash));
        }
        return list;
    }

    // ---------------------------------------------------------------- files

    public async Task<List<FileEntry>> ListFilesAsync(VersionRef version)
    {
        var list = new List<FileEntry>();
        if (version.IsNone) return list;

        if (version.IsWorkingTree)
        {
            var r = await Git("ls-files", "-z", "-c", "-o", "--exclude-standard");
            if (!r.Ok) throw new InvalidOperationException(r.Error.Trim());
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var raw in r.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!seen.Add(raw)) continue;
                var full = Path.Combine(Root, raw.TrimEnd('/'));
                if (raw.EndsWith('/') || Directory.Exists(full))
                    list.Add(new FileEntry(raw.TrimEnd('/'), null, true));
                else if (File.Exists(full))
                    list.Add(new FileEntry(raw, new FileInfo(full).Length, false));
                // Tracked but missing on disk: the diff adds it back as a deleted ghost.
            }
            return list;
        }

        var t = await Git("ls-tree", "-r", "-z", "-l", "--full-tree", version.Ref!);
        if (!t.Ok) throw new InvalidOperationException(t.Error.Trim());
        foreach (var entry in t.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            int tab = entry.IndexOf('\t');
            if (tab < 0) continue;
            var meta = entry[..tab].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var path = entry[(tab + 1)..];
            bool submodule = meta.Length > 1 && meta[1] == "commit";
            long? size = meta.Length > 3 && long.TryParse(meta[3], out var s) ? s : null;
            list.Add(new FileEntry(path, size, submodule));
        }
        return list;
    }

    public async Task<byte[]?> GetFileBytesAsync(VersionRef version, string path)
    {
        if (version.IsNone) return null;
        if (version.IsWorkingTree)
        {
            var full = Path.Combine(Root, path);
            if (!File.Exists(full)) return null;
            try { return await File.ReadAllBytesAsync(full); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
        var (code, data) = await GitRunner.RunBytesAsync(Root, "show", $"{version.Ref}:{path}");
        if (code != 0) return null;
        return await ReadLfsObjectAsync(data) ?? data;
    }

    /// <summary>The real file size a Git LFS pointer records, or null when the data isn't a pointer.</summary>
    public static long? LfsPointerSize(byte[] data)
    {
        if (data.Length > 1024 || !data.AsSpan().StartsWith(LfsPointerStart)) return null;
        foreach (var line in System.Text.Encoding.ASCII.GetString(data).Split('\n'))
            if (line.StartsWith("size ", StringComparison.Ordinal) && long.TryParse(line[5..].Trim(), out var size)) return size;
        return null;
    }

    /// <summary>Reads the blob only when it is small enough to be an LFS pointer.</summary>
    public async Task<long?> GetLfsSizeAsync(VersionRef version, string path, long blobSize)
    {
        if (version.IsWorkingTree || version.IsNone || blobSize > 400) return null;
        var (code, data) = await GitRunner.RunBytesAsync(Root, "show", $"{version.Ref}:{path}");
        return code == 0 ? LfsPointerSize(data) : null;
    }

    static readonly byte[] LfsPointerStart = System.Text.Encoding.ASCII.GetBytes("version https://git-lfs.github.com/spec/v1");
    string? _lfsObjects;

    /// <summary>A Git LFS pointer → the real file from the local LFS store (.git/lfs/objects), if it was downloaded.
    /// Null when the data isn't a pointer or the object isn't there (no network access).</summary>
    async Task<byte[]?> ReadLfsObjectAsync(byte[] data)
    {
        if (data.Length > 1024 || !data.AsSpan().StartsWith(LfsPointerStart)) return null;
        var text = System.Text.Encoding.ASCII.GetString(data);
        var oid = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("oid sha256:", StringComparison.Ordinal))?[11..];
        if (oid is null || oid.Length < 5) return null;
        if (_lfsObjects is null)
        {
            var r = await GitRunner.RunAsync(Root, "rev-parse", "--git-common-dir");
            var gitDir = r.Ok ? r.Output.Trim() : ".git";
            _lfsObjects = Path.Combine(Path.IsPathRooted(gitDir) ? gitDir : Path.Combine(Root, gitDir), "lfs", "objects");
        }
        var file = Path.Combine(_lfsObjects, oid[..2], oid[2..4], oid);
        try { return File.Exists(file) ? await File.ReadAllBytesAsync(file) : null; }
        catch (IOException) { return null; }
    }

    // ---------------------------------------------------------------- changes

    /// <summary>Files that differ going from <paramref name="oldVersion"/> to <paramref name="newVersion"/>.</summary>
    public async Task<List<FileChange>> GetChangesAsync(VersionRef oldVersion, VersionRef newVersion)
    {
        var list = new List<FileChange>();
        if (oldVersion.IsNone || newVersion.IsNone || oldVersion.Equals(newVersion)) return list;
        if (oldVersion.IsWorkingTree && newVersion.IsWorkingTree) return list;

        var args = new List<string> { "diff", "--name-status", "-z", "-M", "--no-ext-diff" };
        AddRange(args, oldVersion, newVersion);
        var r = await GitRunner.RunAsync(Root, args, CancellationToken.None);
        if (!r.Ok) throw new InvalidOperationException(r.Error.Trim());
        ParseNameStatus(r.Output, list);

        if (newVersion.IsWorkingTree || oldVersion.IsWorkingTree)
        {
            var kind = newVersion.IsWorkingTree ? ChangeKind.Added : ChangeKind.Deleted;
            var u = await Git("ls-files", "-z", "-o", "--exclude-standard");
            if (u.Ok)
                foreach (var p in u.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
                    if (!p.EndsWith('/')) list.Add(new FileChange(kind, p, null));
        }
        return list;
    }

    /// <summary>The changes one commit made, relative to its first parent.</summary>
    public async Task<List<FileChange>> GetCommitChangesAsync(string hash)
    {
        var list = new List<FileChange>();
        var r = await Git("show", "--format=", "--name-status", "-z", "-M", "--diff-merges=first-parent", hash);
        if (r.Ok) ParseNameStatus(r.Output, list);
        return list;
    }

    static void AddRange(List<string> args, VersionRef oldVersion, VersionRef newVersion)
    {
        if (newVersion.IsWorkingTree) args.Add(oldVersion.Ref!);
        else if (oldVersion.IsWorkingTree) { args.Add("-R"); args.Add(newVersion.Ref!); }
        else { args.Add(oldVersion.Ref!); args.Add(newVersion.Ref!); }
    }

    static void ParseNameStatus(string output, List<FileChange> list)
    {
        var tokens = output.Split('\0');
        int i = 0;
        while (i < tokens.Length)
        {
            var status = tokens[i++].Trim();
            if (status.Length == 0) continue;
            char code = status[0];
            if (code is 'R' or 'C')
            {
                if (i + 1 >= tokens.Length) break;
                var oldPath = tokens[i++];
                var newPath = tokens[i++];
                list.Add(code == 'R'
                    ? new FileChange(ChangeKind.Renamed, newPath, oldPath)
                    : new FileChange(ChangeKind.Added, newPath, null));
                continue;
            }
            if (i >= tokens.Length) break;
            var path = tokens[i++];
            var kind = code switch
            {
                'A' => ChangeKind.Added,
                'D' => ChangeKind.Deleted,
                _ => ChangeKind.Modified,
            };
            list.Add(new FileChange(kind, path, null));
        }
    }

    // ---------------------------------------------------------------- diffs

    public async Task<FileDiff> GetFileDiffAsync(VersionRef? oldVersion, VersionRef newVersion, string path, string? oldPath, ChangeKind kind)
    {
        if (oldVersion is null || oldVersion.IsNone)
            return Synthesize(await GetFileBytesAsync(newVersion, path), DiffLineKind.Added);

        if (oldVersion.IsWorkingTree && newVersion.IsWorkingTree)
            return Synthesize(await GetFileBytesAsync(newVersion, path), DiffLineKind.Plain);

        var args = new List<string> { "diff", "--no-color", "--no-ext-diff", "-M", "-U3" };
        AddRange(args, oldVersion, newVersion);
        args.Add("--");
        args.Add(path);
        if (!string.IsNullOrEmpty(oldPath) && oldPath != path) args.Add(oldPath);

        var r = await GitRunner.RunAsync(Root, args, CancellationToken.None);
        var diff = DiffParser.Parse(r.Output);
        if (diff.IsBinary || diff.Lines.Count > 0) return diff;

        if (kind == ChangeKind.Added)
            return Synthesize(await GetFileBytesAsync(newVersion, path), DiffLineKind.Added);
        if (kind == ChangeKind.Deleted)
            return Synthesize(await GetFileBytesAsync(oldVersion, oldPath ?? path), DiffLineKind.Deleted);

        diff.Note ??= "No content changes (only the file mode or rename).";
        return diff;
    }

    public static FileDiff Synthesize(byte[]? data, DiffLineKind kind)
    {
        var diff = new FileDiff();
        if (data is null) { diff.Note = "The file could not be read."; return diff; }
        if (!TextDecoder.TryDecode(data, out var text)) { diff.IsBinary = true; return diff; }

        var lines = TextDecoder.SplitLines(text);
        int max = Math.Min(lines.Count, DiffParser.MaxLines);
        for (int i = 0; i < max; i++)
        {
            var no = (i + 1).ToString();
            diff.Lines.Add(kind switch
            {
                DiffLineKind.Added => new DiffLine(kind, "", no, DiffParser.ExpandTabs(lines[i])),
                DiffLineKind.Deleted => new DiffLine(kind, no, "", DiffParser.ExpandTabs(lines[i])),
                _ => new DiffLine(DiffLineKind.Plain, no, "", DiffParser.ExpandTabs(lines[i])),
            });
        }
        if (kind == DiffLineKind.Added) diff.Added = lines.Count;
        if (kind == DiffLineKind.Deleted) diff.Deleted = lines.Count;
        if (lines.Count > max) diff.Note = $"Showing the first {max:N0} of {lines.Count:N0} lines.";
        return diff;
    }

    // ---------------------------------------------------------------- history

    public async Task<List<CommitInfo>> GetLogAsync(string revision, int max)
    {
        var r = await Git("log", "-z", $"-n{max}",
            "--format=%H%x1f%h%x1f%P%x1f%an%x1f%ae%x1f%at%x1f%s%x1f%b", revision, "--");
        var list = new List<CommitInfo>();
        if (!r.Ok) return list;
        foreach (var rec in r.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var f = rec.Trim('\n', '\r').Split('\x1f');
            if (f.Length < 7) continue;
            list.Add(new CommitInfo
            {
                Hash = f[0],
                ShortHash = f[1],
                Parents = f[2].Split(' ', StringSplitOptions.RemoveEmptyEntries),
                Author = f[3],
                Email = f[4],
                Date = long.TryParse(f[5], out var t) ? DateTimeOffset.FromUnixTimeSeconds(t) : DateTimeOffset.MinValue,
                Subject = f[6],
                Body = f.Length > 7 ? f[7].Trim() : "",
            });
        }
        return list;
    }

    public async Task<LastCommitInfo?> GetLastCommitAsync(string revision, string path)
    {
        var r = await Git("log", "-1", "--format=%h%x1f%an%x1f%at%x1f%s", revision, "--", path.Length == 0 ? "." : path);
        if (!r.Ok) return null;
        var f = r.Output.Trim().Split('\x1f');
        if (f.Length < 4) return null;
        var date = long.TryParse(f[2], out var t) ? DateTimeOffset.FromUnixTimeSeconds(t) : DateTimeOffset.MinValue;
        return new LastCommitInfo(f[0], f[1], date, f[3]);
    }
}
