using PeteKLink.Models;

namespace PeteKLink.ViewModels;

/// <summary>What the File View tab shows: a file's content or its diff between two versions.</summary>
public sealed class FileViewState : ObservableObject
{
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
    }

    public void Clear() => Show("No file selected", "Select a file in the directory, the graph or a commit.",
        ChangeKind.None, Array.Empty<DiffLine>(), null, null);
}
