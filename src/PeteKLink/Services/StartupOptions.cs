using System.Windows;

namespace PeteKLink.Services;

/// <summary>
/// Command line: <c>PeteKLink.exe [repoPath] [--data FOLDER]</c>.
/// Snapshot mode (for automated checks; never saves settings):
/// <c>--snapshot out.png [--select path] [--left history] [--center file] [--commit N] [--current REF] [--compare REF] [--hide path] [--picker -|BRANCH] [--expand changes|all] [--fit] [--size 1400x860]
/// [--bugs open,fixed,ignored] [--bug N] [--rename-bug TEXT] [--link-bug PATH] [--unlink-bug PATH] [--bug-status open|fixed|ignored] [--confirm-bug on|off] [--delete-bug] [--restore-state FILE] [--save-state FILE] [--hide-types .a,.b] [--notes] [--note N] [--label-radius PX] [--appearance key=value,...] [--graph-settings] [--animate] [--cursor X,Y]</c>.
/// The bug options edit BUGS.md: use them on a scratch repository.
/// </summary>
public sealed class StartupOptions
{
    public string? RepoPath { get; private set; }
    public string? SnapshotPath { get; private set; }
    public string? SelectPath { get; private set; }
    public string? LeftTab { get; private set; }
    public string? CenterTab { get; private set; }
    public int? CommitIndex { get; private set; }
    public string? Compare { get; private set; }
    public string? Current { get; private set; }
    public List<string> Hide { get; } = new();
    /// <summary>Also render the version picker: "-" for step 1, or a branch name for its commit list.</summary>
    public string? Picker { get; private set; }
    public string? Expand { get; private set; }
    public bool Fit { get; private set; }
    /// <summary>Turn the bug overlay on, showing these statuses (comma separated).</summary>
    public string? Bugs { get; private set; }
    public int? BugIndex { get; private set; }
    public string? RenameBug { get; private set; }
    public string? LinkBug { get; private set; }
    public string? UnlinkBug { get; private set; }
    public string? BugStatus { get; private set; }
    /// <summary>"on" or "off": marks the --bug bug as confirmed or not.</summary>
    public string? ConfirmBug { get; private set; }
    public bool DeleteBug { get; private set; }
    /// <summary>Restore from / write the captured state to these files (snapshot checks of remembering).</summary>
    public string? RestoreState { get; private set; }
    public string? SaveState { get; private set; }
    /// <summary>Hide these file types in the graph (comma separated, e.g. ".meta,.png").</summary>
    public string? HideTypes { get; private set; }
    public bool Notes { get; private set; }
    public int? NoteIndex { get; private set; }
    /// <summary>Name distance in px, and where the cursor is (graph coordinates), for checking it.</summary>
    public double? LabelRadius { get; private set; }
    /// <summary>--appearance key=value,... (see GraphAppearance.Set) and --graph-settings (open the panel, all sections).</summary>
    public List<(string Key, string Value)> Appearance { get; } = new();
    public bool GraphSettings { get; private set; }
    public bool Animate { get; private set; }
    public Point? Cursor { get; private set; }
    /// <summary>--embed=HWND: open inside this window (see <see cref="Embedding"/>).</summary>
    public nint EmbedIn { get; private set; }
    public int Width { get; private set; } = 1400;
    public int Height { get; private set; } = 860;

    public bool IsSnapshot => SnapshotPath is not null;

    public static StartupOptions Parse(string[] args)
    {
        var o = new StartupOptions { EmbedIn = Embedding.ParentFrom(args) };
        for (int i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : "";
            switch (args[i])
            {
                case "--snapshot": o.SnapshotPath = Next(); break;
                case "--data": SettingsStore.DataFolder = System.IO.Path.GetFullPath(Next()); break;
                case "--select": o.SelectPath = Next(); break;
                case "--left": o.LeftTab = Next(); break;
                case "--center": o.CenterTab = Next(); break;
                case "--commit": o.CommitIndex = int.TryParse(Next(), out var c) ? c : null; break;
                case "--compare": o.Compare = Next(); break;
                case "--current": o.Current = Next(); break;
                case "--hide": o.Hide.Add(Next()); break;
                case "--picker": o.Picker = Next(); break;
                case "--expand": o.Expand = Next(); break;
                case "--fit": o.Fit = true; break;
                case "--bugs": o.Bugs = Next(); break;
                case "--bug": o.BugIndex = int.TryParse(Next(), out var b) ? b : null; break;
                case "--rename-bug": o.RenameBug = Next(); break;
                case "--link-bug": o.LinkBug = Next(); break;
                case "--unlink-bug": o.UnlinkBug = Next(); break;
                case "--bug-status": o.BugStatus = Next(); break;
                case "--confirm-bug": o.ConfirmBug = Next().ToLowerInvariant(); break;
                case "--delete-bug": o.DeleteBug = true; break;
                case "--restore-state": o.RestoreState = Next(); break;
                case "--save-state": o.SaveState = Next(); break;
                case "--hide-types": o.HideTypes = Next(); break;
                case "--notes": o.Notes = true; break;
                case "--appearance":
                    foreach (var pair in Next().Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        int eq = pair.IndexOf('=');
                        if (eq > 0) o.Appearance.Add((pair[..eq].Trim(), pair[(eq + 1)..].Trim()));
                    }
                    break;
                case "--graph-settings": o.GraphSettings = true; break;
                case "--animate": o.Animate = true; break;
                case "--label-radius": o.LabelRadius = double.TryParse(Next(), System.Globalization.CultureInfo.InvariantCulture, out var lr) ? lr : null; break;
                case "--cursor":
                    var xy = Next().Split(',');
                    if (xy.Length == 2 && double.TryParse(xy[0], System.Globalization.CultureInfo.InvariantCulture, out var cx)
                        && double.TryParse(xy[1], System.Globalization.CultureInfo.InvariantCulture, out var cy))
                        o.Cursor = new Point(cx, cy);
                    break;
                case "--note": o.Notes = true; o.NoteIndex = int.TryParse(Next(), out var ni) ? ni : null; break;
                case "--size":
                    var parts = Next().Split('x');
                    if (parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h))
                    {
                        o.Width = w;
                        o.Height = h;
                    }
                    break;
                default:
                    if (!args[i].StartsWith("--", StringComparison.Ordinal)) o.RepoPath = args[i];
                    break;
            }
        }
        return o;
    }
}
