using PeteKLink.Models;

namespace PeteKLink.ViewModels;

public enum FileViewKind { Text, Markdown, Image }

/// <summary>What the File View tab shows: a file's content or its diff between two versions.</summary>
public sealed class FileViewState : ObservableObject
{
    /// <summary>Raised after the shown file changed (text, Markdown or images): the window rebuilds its preview.</summary>
    public event Action? ContentChanged;

    public FileViewKind Kind { get; private set; }
    /// <summary>Markdown source (Kind = Markdown), its repository folder, and the version it was read at (for its images).</summary>
    public string? Markdown { get; private set; }
    public string MarkdownFolder { get; private set; } = "";
    public VersionRef? ContentVersion { get; private set; }
    /// <summary>Kind = Image: the file before (compared version) and after; either may be null (added / deleted).</summary>
    public byte[]? ImageBefore { get; private set; }
    public byte[]? ImageAfter { get; private set; }
    public string? BeforeLabel { get; private set; }
    public string? AfterLabel { get; private set; }

    public void ShowMarkdown(string markdown, string folder, VersionRef version)
    {
        Markdown = markdown;
        MarkdownFolder = folder;
        ContentVersion = version;
        Kind = FileViewKind.Markdown;
        ContentChanged?.Invoke();
    }

    public void ShowImages(byte[]? before, byte[]? after, string? beforeLabel, string? afterLabel)
    {
        ImageBefore = before;
        ImageAfter = after;
        BeforeLabel = beforeLabel;
        AfterLabel = afterLabel;
        Kind = FileViewKind.Image;
        Message = before is null && after is null ? "The image could not be read." : null;
        ContentChanged?.Invoke();
    }

    string _title = "No file selected";
    string? _subtitle = "Select a file in the directory, the graph or a commit.";
    string? _message;
    string? _stats;
    ChangeKind _change;
    bool _isLoading;
    IReadOnlyList<DiffLine> _lines = Array.Empty<DiffLine>();

    public string Title { get => _title; private set => Set(ref _title, value); }
    public string? Subtitle { get => _subtitle; private set => Set(ref _subtitle, value); }
    public string? Message { get => _message; private set => Set(ref _message, value); }
    public string? Stats { get => _stats; private set => Set(ref _stats, value); }
    public ChangeKind Change { get => _change; private set => Set(ref _change, value); }
    public bool IsLoading { get => _isLoading; set => Set(ref _isLoading, value); }
    public IReadOnlyList<DiffLine> Lines { get => _lines; private set => Set(ref _lines, value); }

    public void Show(string title, string? subtitle, ChangeKind change, IReadOnlyList<DiffLine> lines, string? stats, string? message)
    {
        Title = title;
        Subtitle = subtitle;
        Change = change;
        Lines = lines;
        Stats = stats;
        Message = message;
        IsLoading = false;
        Kind = FileViewKind.Text;
        Markdown = null;
        ImageBefore = ImageAfter = null;
        ContentChanged?.Invoke();
    }

    public void Clear() => Show("No file selected", "Select a file in the directory, the graph or a commit.",
        ChangeKind.None, Array.Empty<DiffLine>(), null, null);
}
