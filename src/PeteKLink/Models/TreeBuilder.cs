namespace PeteKLink.Models;

public static class TreeBuilder
{
    /// <summary>Builds the folder tree from a file list and marks the changes (deleted files become ghost nodes).</summary>
    public static RepoNode Build(string repoName, string repoKey, IEnumerable<FileEntry> files, IEnumerable<FileChange> changes)
    {
        var root = new RepoNode(repoName, "", true, null) { RepoKey = repoKey };
        var map = new Dictionary<string, RepoNode>(StringComparer.Ordinal) { [""] = root };

        RepoNode? EnsureNode(string path, bool folder)
        {
            if (map.TryGetValue(path, out var existing)) return existing;
            int slash = path.LastIndexOf('/');
            var parent = slash < 0 ? root : EnsureNode(path[..slash], true);
            if (parent is null || !parent.IsFolder) return null;
            var node = new RepoNode(path[(slash + 1)..], path, folder, parent);
            parent.Children.Add(node);
            map[path] = node;
            return node;
        }

        foreach (var f in files)
        {
            var path = f.Path.TrimEnd('/');
            if (path.Length == 0) continue;
            var node = EnsureNode(path, false);
            if (node is null) continue;
            node.IsSubmodule = f.IsSubmodule;
            if (f.Size is long size) { node.Size = size; node.HasSize = true; }
        }

        foreach (var c in changes)
        {
            var node = map.TryGetValue(c.Path, out var n) ? n : EnsureNode(c.Path, false);
            if (node is null || node.IsFolder) continue;
            node.Change = c.Kind;
            node.OldPath = c.OldPath;
        }

        Aggregate(root);
        Sort(root);
        return root;
    }

    static void Aggregate(RepoNode node)
    {
        if (!node.IsFolder)
        {
            node.FileCount = 1;
            node.ChangedCount = node.Change != ChangeKind.None ? 1 : 0;
            node.AddedCount = node.Change == ChangeKind.Added ? 1 : 0;
            node.DeletedCount = node.Change == ChangeKind.Deleted ? 1 : 0;
            return;
        }

        long size = 0;
        int files = 0, changed = 0, added = 0, deleted = 0;
        foreach (var c in node.Children)
        {
            Aggregate(c);
            size += c.Size;
            files += c.FileCount;
            changed += c.ChangedCount;
            added += c.AddedCount;
            deleted += c.DeletedCount;
        }
        node.Size = size;
        node.HasSize = true;
        node.FileCount = files;
        node.ChangedCount = changed;
        node.AddedCount = added;
        node.DeletedCount = deleted;
        node.Change = changed == 0 ? ChangeKind.None
            : added == files ? ChangeKind.Added
            : deleted == files ? ChangeKind.Deleted
            : ChangeKind.Modified;
    }

    static void Sort(RepoNode node)
    {
        if (node.Children.Count == 0) return;
        node.Children.Sort((a, b) =>
        {
            if (a.IsFolder != b.IsFolder) return a.IsFolder ? -1 : 1;
            return StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
        });
        foreach (var c in node.Children) Sort(c);
    }

    /// <summary>Carries graph positions and expansion state over from the previous tree of the same repository.</summary>
    public static void CopyState(RepoNode from, RepoNode to)
    {
        var old = new Dictionary<string, RepoNode>(StringComparer.Ordinal);
        foreach (var n in from.SelfAndDescendants()) old[n.Path] = n;
        foreach (var n in to.SelfAndDescendants())
        {
            if (!old.TryGetValue(n.Path, out var o)) continue;
            n.IsTreeExpanded = o.IsTreeExpanded;
            if (n.IsFolder == o.IsFolder) n.GraphExpanded = o.GraphExpanded;
            n.GraphHidden = o.GraphHidden;
            n.X = o.X;
            n.Y = o.Y;
            n.Placed = o.Placed;
        }
    }
}
