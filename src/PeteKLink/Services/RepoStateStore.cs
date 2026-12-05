using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using PeteKLink.Models;

namespace PeteKLink.Services;

/// <summary>A version as saved: enough to find it again (kind + ref) and to show it if it is a commit.</summary>
public sealed record SavedVersion(VersionKind Kind, string? Ref, string Name, string? Detail)
{
    public static SavedVersion From(VersionRef v) => new(v.Kind, v.Ref, v.Name, v.Detail);
}

/// <summary>What a repository looked like when it was last left (app closed or another repository opened).</summary>
public sealed class RepoState
{
    public SavedVersion? Current { get; set; }
    public SavedVersion? Compared { get; set; }

    public List<string> GraphExpanded { get; set; } = new();
    public List<string> GraphHidden { get; set; } = new();
    /// <summary>Nodes hidden by default (.gitignore) that the user showed.</summary>
    public List<string> GraphShown { get; set; } = new();
    public List<string> TreeExpanded { get; set; } = new();
    /// <summary>Graph positions of the nodes that were shown, by path (bugs and notes by their graph key).</summary>
    public Dictionary<string, double[]> Positions { get; set; } = new();
    public double Zoom { get; set; } = 1;
    /// <summary>Pan relative to the middle of the graph view, so a different window size keeps the same middle.</summary>
    public double PanX { get; set; }
    public double PanY { get; set; }

    public string? Filter { get; set; }
    public bool ChangesOnly { get; set; }

    public string? Inspector { get; set; }
    public string? SelectedPath { get; set; }
    public string? SelectedBug { get; set; }
    public string? SelectedBugText { get; set; }
    public int SelectedBugIndex { get; set; }
    public string? SelectedNote { get; set; }
    public string? SelectedCommit { get; set; }
    public int LeftTab { get; set; }
    public int CenterTab { get; set; }
}

/// <summary>One JSON file per repository in %AppData%\PeteKLink\state, named by a hash of the repository path.</summary>
public static class RepoStateStore
{
    static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PeteKLink", "state");

    public static string FileFor(string repoRoot)
    {
        var key = Path.GetFullPath(repoRoot).TrimEnd('\\', '/').ToLowerInvariant();
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key)))[..16].ToLowerInvariant();
        return Path.Combine(Folder, hash + ".json");
    }

    public static RepoState? Load(string file)
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<RepoState>(File.ReadAllText(file), Options) : null;
        }
        catch (Exception)
        {
            return null; // a broken state file just means starting fresh
        }
    }

    public static void Save(string file, RepoState state)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(state, Options));
        }
        catch (Exception)
        {
            // Not fatal: the repository just opens fresh next time.
        }
    }
}
