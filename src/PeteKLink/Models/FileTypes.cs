using PeteKLink.ViewModels;

namespace PeteKLink.Models;

public static class FileTypes
{
    public const string None = "(no extension)";

    /// <summary>The file's type as shown in the File types list: its extension in lower case (".cs"), or "(no extension)".</summary>
    public static string Of(RepoNode file)
    {
        var ext = Path.GetExtension(file.Name);
        return string.IsNullOrEmpty(ext) || ext == "." ? None : ext.ToLowerInvariant();
    }
}

/// <summary>One row of the graph's File types list.</summary>
public sealed class FileTypeItem : ObservableObject
{
    bool _isShown = true;

    public FileTypeItem(string extension, int count)
    {
        Extension = extension;
        Count = count;
    }

    public string Extension { get; }
    public int Count { get; }
    public string CountText => Count.ToString("N0");

    public bool IsShown { get => _isShown; set => Set(ref _isShown, value); }
}
