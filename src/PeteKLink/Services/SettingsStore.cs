using PeteKLink.Models;
using System.Text.Json;

namespace PeteKLink.Services;

public sealed class AppSettings
{
    public List<string> Repositories { get; set; } = new();
    public string? LastRepository { get; set; }
    public bool ShowGraphLabels { get; set; } = true;
    /// <summary>Screen pixels from the cursor within which node names show; null = all names.</summary>
    public double? LabelRadius { get; set; }
    public bool HideGitignoreFiles { get; set; } = true;
    public bool ShowBugs { get; set; }
    public bool ShowOpenBugs { get; set; } = true;
    public bool ShowFixedBugs { get; set; }
    public bool ShowIgnoredBugs { get; set; }
    public bool ShowNotes { get; set; }
    /// <summary>File types hidden from the graph, per repository root.</summary>
    public Dictionary<string, List<string>> HiddenFileTypes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool FileTypesPanelOpen { get; set; } = true;
    public GraphAppearance GraphAppearance { get; set; } = new();
    public bool GraphSettingsOpen { get; set; }
    /// <summary>File View: Markdown shown rendered (else as text/diff); images fit to the view (else 100%).</summary>
    public bool MarkdownPreview { get; set; } = true;
    public bool ImageFit { get; set; } = true;
    /// <summary>Open sections of the Graph settings panel.</summary>
    public HashSet<string> GraphSettingsSections { get; set; } = new() { "display", "forces" };
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }
    public double? LeftPaneWidth { get; set; }
    public double? RightPaneWidth { get; set; }
}

public static class SettingsStore
{
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>Settings and remembered repository states. Changed by --data, for tests.</summary>
    public static string DataFolder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PeteKLink");

    public static string FilePath => Path.Combine(DataFolder, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options) ?? new AppSettings();
        }
        catch (Exception)
        {
            // A broken settings file must not stop the app from starting.
        }
        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, Options));
        }
        catch (Exception)
        {
            // Not fatal: the settings are kept in memory for this session.
        }
    }
}
