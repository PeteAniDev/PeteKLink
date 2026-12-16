using System.Collections.ObjectModel;
using PeteKLink.Git;
using PeteKLink.Models;
using PeteKLink.Services;

namespace PeteKLink.ViewModels;

public enum InspectorKind { None, Node, Commit, Bug, Note }

public sealed class MainViewModel : ObservableObject
{
    const int HistoryLimit = 1000;
    const int BranchHistoryLimit = 2000;

    readonly AppSettings _settings;
    readonly bool _persist;
    int _treeGen, _historyGen, _inspectGen, _fileGen;
    bool _hasHead;

    public MainViewModel(AppSettings settings, bool persist)
    {
        _settings = settings;
        _persist = persist;
        foreach (var path in settings.Repositories) Repositories.Add(new RepoEntry(path));
    }

    public AppSettings Settings => _settings;
    public ObservableCollection<RepoEntry> Repositories { get; } = new();
    public ObservableCollection<VersionRef> Versions { get; } = new();
    public ObservableCollection<VersionRef> ComparedVersions { get; } = new();
    public ObservableCollection<CommitInfo> Commits { get; } = new();
    public ObservableCollection<FileChange> CommitChanges { get; } = new();
    public ObservableCollection<KeyValuePair<string, string>> NodeDetails { get; } = new();
    public ObservableCollection<KeyValuePair<string, string>> CommitDetails { get; } = new();
    public FileViewState FileView { get; } = new();

    public GitRepository? Repo { get; private set; }

    RepoEntry? _currentRepo;
    public RepoEntry? CurrentRepo
    {
        get => _currentRepo;
        private set
        {
            if (Set(ref _currentRepo, value)) OnPropertyChanged(nameof(HasRepo));
        }
    }

    public bool HasRepo => _currentRepo is not null;

    VersionRef _currentVersion = VersionRef.None;
    public VersionRef CurrentVersion { get => _currentVersion; private set => Set(ref _currentVersion, value); }

    VersionRef _comparedVersion = VersionRef.None;
    public VersionRef ComparedVersion
    {
        get => _comparedVersion;
        private set
        {
            if (Set(ref _comparedVersion, value)) OnPropertyChanged(nameof(ComparedText));
        }
    }

    public string ComparedText => ComparedVersion.IsNone ? "— — —" : ComparedVersion.Name;

    RepoNode? _root;
    public RepoNode? Root
    {
        get => _root;
        private set
        {
            if (Set(ref _root, value)) OnPropertyChanged(nameof(TreeItems));
        }
    }

    public IReadOnlyList<RepoNode> TreeItems => _root is null ? Array.Empty<RepoNode>() : new[] { _root };

    RepoNode? _selectedNode;
    public RepoNode? SelectedNode { get => _selectedNode; private set => Set(ref _selectedNode, value); }

    CommitInfo? _selectedCommit;
    public CommitInfo? SelectedCommit { get => _selectedCommit; private set => Set(ref _selectedCommit, value); }

    InspectorKind _inspector;
    public InspectorKind Inspector { get => _inspector; private set => Set(ref _inspector, value); }

    string? _lastCommitText;
    public string? LastCommitText { get => _lastCommitText; private set => Set(ref _lastCommitText, value); }

    SourceSummary? _fileSummary;
    /// <summary>The selected source file's own description (doc comment / docstring), if it has one.</summary>
    public SourceSummary? FileSummary { get => _fileSummary; private set => Set(ref _fileSummary, value); }

    /// <summary>A Git LFS file in a commit is a small pointer: show the real size it records instead.</summary>
    async Task ShowLfsSizeAsync(int gen, RepoNode node)
    {
        if (Repo is not GitRepository repo || node.IsFolder) return;
        try
        {
            var real = await repo.GetLfsSizeAsync(CurrentVersion, node.Path, node.Size);
            if (real is not long size || gen != _inspectGen) return;
            int i = NodeDetails.ToList().FindIndex(d => d.Key == "Size");
            if (i >= 0) NodeDetails[i] = new("Size", Format.Size(size) + " (Git LFS)");
        }
        catch (Exception)
        {
            // keep the pointer's size
        }
    }

    async Task LoadFileSummaryAsync(int gen, RepoNode node)
    {
        var repo = Repo;
        if (repo is null || node.IsFolder || !SourceSummaries.Supports(node.Path)) return;
        if (node.Size > 2_000_000) return;
        try
        {
            var version = node.Change == ChangeKind.Deleted && !ComparedVersion.IsNone ? ComparedVersion : CurrentVersion;
            var bytes = await repo.GetFileBytesAsync(version, node.Path);
            if (gen != _inspectGen || bytes is null || !TextDecoder.TryDecode(bytes, out var text)) return;
            FileSummary = SourceSummaries.Extract(text, node.Path);
        }
        catch (Exception)
        {
            // no summary then
        }
    }

    string? _error;
    public string? Error { get => _error; set => Set(ref _error, value); }

    bool _isBusy;
    public bool IsBusy { get => _isBusy; private set => Set(ref _isBusy, value); }

    string _refreshText = "Never loaded";
    public string RefreshText { get => _refreshText; private set => Set(ref _refreshText, value); }

    string _changeSummary = "";
    public string ChangeSummary { get => _changeSummary; private set => Set(ref _changeSummary, value); }

    int _changedFileCount;
    public int ChangedFileCount { get => _changedFileCount; private set => Set(ref _changedFileCount, value); }

    string _historySummary = "";
    public string HistorySummary { get => _historySummary; private set => Set(ref _historySummary, value); }

    string _filterText = "";
    bool _changesOnly;

    // ------------------------------------------------------------------ repositories

    public async Task InitializeAsync(string? startupPath)
    {
        var path = startupPath ?? _settings.LastRepository ?? Repositories.FirstOrDefault()?.Path;
        if (path is not null && Directory.Exists(path)) await OpenRepoAsync(path);
    }

    public async Task<bool> OpenRepoAsync(string path)
    {
        try
        {
            Error = null;
            var root = await GitRepository.FindRootAsync(path);
            if (root is null)
            {
                Error = $"\"{path}\" is not inside a git repository.";
                return false;
            }

            var entry = Repositories.FirstOrDefault(r => string.Equals(r.Path, root, StringComparison.OrdinalIgnoreCase));
            if (entry is null)
            {
                entry = new RepoEntry(root);
                Repositories.Add(entry);
            }
            CurrentRepo = entry;
            Repo = new GitRepository(root);
            _settings.LastRepository = root;
            SaveSettings();

            ClearSelection();
            Root = null;
            Commits.Clear();
            await LoadVersionsAsync(reset: true);
            var state = LoadRepoState(root);
            RestoredState = state;
            if (state is not null) await RestoreVersionsAsync(state);
            _pendingState = state;
            await ReloadAsync(refreshVersions: false);
            _pendingState = null;
            return true;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            return false;
        }
    }

    public async Task RemoveRepoAsync(RepoEntry entry)
    {
        Repositories.Remove(entry);
        if (string.Equals(_settings.LastRepository, entry.Path, StringComparison.OrdinalIgnoreCase))
            _settings.LastRepository = null;
        SaveSettings();
        if (entry != CurrentRepo) return;

        CurrentRepo = null;
        Repo = null;
        ClearSelection();
        Root = null;
        Commits.Clear();
        Versions.Clear();
        ComparedVersions.Clear();
        CurrentVersion = VersionRef.None;
        ComparedVersion = VersionRef.None;
        ChangeSummary = "";
        HistorySummary = "";
        if (Repositories.Count > 0) await OpenRepoAsync(Repositories[0].Path);
    }

    void SaveSettings()
    {
        _settings.Repositories = Repositories.Select(r => r.Path).ToList();
        if (_persist) SettingsStore.Save(_settings);
    }

    public void SaveWindowSettings() => SaveSettings();

    // ------------------------------------------------------------------ remembered state (per repository)

    RepoState? _pendingState;

    /// <summary>The state the open repository was restored from (for the window to restore its own parts).</summary>
    public RepoState? RestoredState { get; private set; }

    /// <summary>Snapshot checks: read the state from this file instead of the repository's (never saved).</summary>
    public string? StateFileOverride { get; set; }

    RepoState? LoadRepoState(string repoRoot)
    {
        if (StateFileOverride is not null) return RepoStateStore.Load(StateFileOverride);
        return _persist ? RepoStateStore.Load(RepoStateStore.FileFor(repoRoot)) : null;
    }

    public void SaveRepoState(RepoState state)
    {
        if (_persist && Repo is not null) RepoStateStore.Save(RepoStateStore.FileFor(Repo.Root), state);
    }

    async Task RestoreVersionsAsync(RepoState state)
    {
        var current = await ResolveSavedAsync(state.Current, compared: false);
        var compared = await ResolveSavedAsync(state.Compared, compared: true);
        if (current is not null) CurrentVersion = current;
        if (compared is not null) ComparedVersion = compared;
    }

    /// <summary>Finds a saved version again: a branch or tag that still exists, or a commit that is still in the repository.</summary>
    async Task<VersionRef?> ResolveSavedAsync(SavedVersion? saved, bool compared)
    {
        if (saved is null || Repo is null) return null;
        if (saved.Kind == VersionKind.None) return compared ? VersionRef.None : null;
        if (saved.Kind == VersionKind.Commit)
        {
            if (saved.Ref is null) return null;
            var check = await GitRunner.RunAsync(Repo.Root, "cat-file", "-e", saved.Ref + "^{commit}");
            return check.Ok ? EnsureCommitVersion(saved.Ref, saved.Name, saved.Detail ?? "") : null;
        }
        var key = new VersionRef(saved.Kind, saved.Ref, saved.Name);
        return Versions.FirstOrDefault(v => v.Equals(key));
    }

    /// <summary>Open folders, hidden nodes and positions from the saved state, applied to a freshly built tree.</summary>
    static void ApplyTreeState(RepoNode root, RepoState state)
    {
        var graphExpanded = new HashSet<string>(state.GraphExpanded, StringComparer.Ordinal);
        var treeExpanded = new HashSet<string>(state.TreeExpanded, StringComparer.Ordinal);
        var hidden = new HashSet<string>(state.GraphHidden, StringComparer.Ordinal);
        var shown = new HashSet<string>(state.GraphShown, StringComparer.Ordinal);
        foreach (var n in root.SelfAndDescendants())
        {
            if (n.IsFolder)
            {
                n.GraphExpanded = n.IsRoot || graphExpanded.Contains(n.Path);
                n.IsTreeExpanded = n.IsRoot || treeExpanded.Contains(n.Path);
            }
            if (hidden.Contains(n.Path)) n.GraphHidden = true;
            else if (shown.Contains(n.Path)) n.GraphHidden = false;
            ApplyPosition(n, state);
        }
    }

    static void ApplyPosition(RepoNode n, RepoState state)
    {
        if (!state.Positions.TryGetValue(n.Path, out var xy) || xy.Length != 2) return;
        n.X = xy[0];
        n.Y = xy[1];
        n.VX = n.VY = 0;
        n.Placed = true;
    }

    // ------------------------------------------------------------------ versions

    async Task LoadVersionsAsync(bool reset)
    {
        var repo = Repo!;
        var branchTask = repo.GetCurrentBranchAsync();
        var headTask = repo.GetHeadAsync();
        var refsTask = repo.GetRefsAsync();
        await Task.WhenAll(branchTask, headTask, refsTask);
        var branch = branchTask.Result;
        var head = headTask.Result;
        _hasHead = head is not null;

        var list = new List<VersionRef>
        {
            new(VersionKind.WorkingTree, null, "Working tree",
                branch is not null ? $"{branch} + uncommitted changes" : "Files on disk, uncommitted changes included"),
        };
        if (head is not null)
            list.Add(new VersionRef(VersionKind.Head, "HEAD", "HEAD",
                branch is not null ? $"Last commit on {branch} ({head[..7]})" : $"Detached at {head[..7]}"));
        list.AddRange(refsTask.Result);
        // Commits picked earlier (in a picker or from History) keep their entry.
        list.AddRange(Versions.Where(v => v.Kind == VersionKind.Commit && !list.Contains(v)));

        Versions.Clear();
        foreach (var v in list) Versions.Add(v);
        ComparedVersions.Clear();
        ComparedVersions.Add(VersionRef.None);
        foreach (var v in list) ComparedVersions.Add(v);

        if (reset || !Versions.Contains(CurrentVersion))
        {
            CurrentVersion = Versions[0];
            ComparedVersion = head is not null ? Versions[1] : VersionRef.None;
        }
        else if (!ComparedVersions.Contains(ComparedVersion))
        {
            ComparedVersion = VersionRef.None;
        }
    }

    static VersionRef CommitVersion(string hash, string shortHash, string detail) =>
        new(VersionKind.Commit, hash, shortHash, detail);

    public VersionRef VersionForCommit(CommitInfo commit, VersionRef? branch = null) =>
        EnsureCommitVersion(commit.Hash, commit.ShortHash,
            branch is null ? commit.Subject : $"{branch.Name} · {commit.Subject}");

    /// <summary>The history of a branch, tag or remote branch, for the version pickers.</summary>
    public async Task<List<CommitInfo>> GetBranchCommitsAsync(VersionRef branch)
    {
        if (Repo is null || branch.Ref is null) return new List<CommitInfo>();
        try { return await Repo.GetLogAsync(branch.Ref, BranchHistoryLimit); }
        catch (Exception ex) { Error = ex.Message; return new List<CommitInfo>(); }
    }

    VersionRef EnsureCommitVersion(string hash, string shortHash, string detail)
    {
        var existing = Versions.FirstOrDefault(v => v.Kind == VersionKind.Commit && v.Ref == hash);
        if (existing is not null) return existing;
        var v = CommitVersion(hash, shortHash, detail);
        Versions.Add(v);
        ComparedVersions.Add(v);
        return v;
    }

    public async Task SetVersionsAsync(VersionRef current, VersionRef compared)
    {
        bool currentChanged = !current.Equals(CurrentVersion);
        if (!currentChanged && compared.Equals(ComparedVersion)) return;
        CurrentVersion = current;
        ComparedVersion = compared;
        if (currentChanged) await Task.WhenAll(LoadTreeAsync(), LoadHistoryAsync());
        else await LoadTreeAsync();
    }

    public async Task CompareWithParentAsync(CommitInfo commit)
    {
        var current = VersionForCommit(commit);
        var compared = commit.Parents.Length > 0
            ? EnsureCommitVersion(commit.Parents[0], commit.Parents[0][..7], "Parent of " + commit.ShortHash)
            : VersionRef.None;
        await SetVersionsAsync(current, compared);
    }

    // ------------------------------------------------------------------ loading

    public async Task ReloadAsync(bool refreshVersions = true)
    {
        if (Repo is null) return;
        try
        {
            Error = null;
            if (refreshVersions) await LoadVersionsAsync(reset: false);
            await Task.WhenAll(LoadTreeAsync(), LoadHistoryAsync());
            RefreshText = "Updated " + DateTime.Now.ToString("t");
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
    }

    async Task LoadTreeAsync()
    {
        var repo = Repo;
        if (repo is null) return;
        int gen = ++_treeGen;
        var current = CurrentVersion;
        var compared = ComparedVersion;
        IsBusy = true;
        try
        {
            var filesTask = repo.ListFilesAsync(current);
            var changesTask = repo.GetChangesAsync(compared, current);
            await Task.WhenAll(filesTask, changesTask);
            if (gen != _treeGen) return;

            var root = TreeBuilder.Build(repo.Name, repo.Root, filesTask.Result, changesTask.Result);
            // Default for new nodes; CopyState below keeps what the user changed on known ones.
            if (_settings.HideGitignoreFiles) SetGitignoreHidden(root, true);
            var old = Root;
            if (old is not null && old.RepoKey == root.RepoKey)
            {
                TreeBuilder.CopyState(old, root);
            }
            else
            {
                root.GraphExpanded = true;
                root.IsTreeExpanded = true;
            }

            if (_pendingState is RepoState restoring) ApplyTreeState(root, restoring);

            var selectedPath = SelectedNode?.Path;
            LoadFileTypes(root);
            Root = root;
            ChangedFileCount = changesTask.Result.Count;
            ChangeSummary = compared.IsNone
                ? $"{root.FileCount:N0} files · not comparing"
                : ChangedFileCount == 0
                    ? $"No changes since {compared.Name}"
                    : $"{ChangedFileCount:N0} changed file{(ChangedFileCount == 1 ? "" : "s")} since {compared.Name}";
            ApplyFilter();

            var bugsBefore = await LoadComparedBugsAsync(repo, compared);
            if (gen != _treeGen) return;
            LoadBugs(bugsBefore);
            await LoadNotesAsync(gen, repo, current, root);
            if (gen != _treeGen) return;
            if (_pendingState is RepoState overlayState)
            {
                foreach (var b in Bugs) ApplyPosition(b.GraphNode, overlayState);
                foreach (var n in Notes) ApplyPosition(n.GraphNode, overlayState);
                UpdateVisibleBugs();
                UpdateVisibleNotes();
            }

            if (selectedPath is not null)
            {
                var again = root.Find(selectedPath);
                if (again is not null) await SelectNodeAsync(again);
                else ClearSelection();
            }
        }
        catch (Exception ex)
        {
            if (gen == _treeGen) Error = ex.Message;
        }
        finally
        {
            if (gen == _treeGen) IsBusy = false;
        }
    }

    async Task LoadHistoryAsync()
    {
        var repo = Repo;
        if (repo is null) return;
        int gen = ++_historyGen;
        var revision = CurrentVersion.IsWorkingTree || CurrentVersion.IsNone
            ? (_hasHead ? "HEAD" : null)
            : CurrentVersion.Ref;

        var commits = revision is null ? new List<CommitInfo>() : await repo.GetLogAsync(revision, HistoryLimit);
        if (gen != _historyGen) return;

        Commits.Clear();
        foreach (var c in commits) Commits.Add(c);
        HistorySummary = revision is null
            ? "No commits yet"
            : commits.Count >= HistoryLimit
                ? $"Latest {HistoryLimit:N0} commits of {CurrentVersion.Name}"
                : $"{commits.Count:N0} commit{(commits.Count == 1 ? "" : "s")} in {CurrentVersion.Name}";
    }

    public static bool IsGitignore(RepoNode node) =>
        !node.IsFolder && string.Equals(node.Name, ".gitignore", StringComparison.OrdinalIgnoreCase);

    static void SetGitignoreHidden(RepoNode root, bool hidden)
    {
        foreach (var n in root.SelfAndDescendants())
            if (IsGitignore(n)) n.GraphHidden = hidden;
    }

    /// <summary>Changes the setting and applies it to the current tree.</summary>
    public void SetHideGitignoreFiles(bool hide)
    {
        _settings.HideGitignoreFiles = hide;
        SaveSettings();
        if (Root is not null) SetGitignoreHidden(Root, hide);
    }

    // ------------------------------------------------------------------ file types (graph filter)

    public ObservableCollection<FileTypeItem> FileTypes { get; } = new();

    IReadOnlyList<string> _hiddenFileTypes = Array.Empty<string>();
    /// <summary>The types hidden from the graph in this repository.</summary>
    public IReadOnlyList<string> HiddenFileTypes { get => _hiddenFileTypes; private set => Set(ref _hiddenFileTypes, value); }

    string _fileTypesHeader = "File types";
    public string FileTypesHeader { get => _fileTypesHeader; private set => Set(ref _fileTypesHeader, value); }

    public bool FileTypesPanelOpen
    {
        get => _settings.FileTypesPanelOpen;
        set
        {
            if (_settings.FileTypesPanelOpen == value) return;
            _settings.FileTypesPanelOpen = value;
            SaveSettings();
            OnPropertyChanged();
        }
    }

    /// <summary>Lists the file types of this tree (most files first), keeping the repository's hidden ones hidden.</summary>
    void LoadFileTypes(RepoNode root)
    {
        var key = Repo?.Root ?? "";
        var hidden = new HashSet<string>(
            _settings.HiddenFileTypes.TryGetValue(key, out var saved) ? saved : new List<string>(), StringComparer.OrdinalIgnoreCase);
        var counts = root.SelfAndDescendants()
            .Where(n => !n.IsFolder)
            .GroupBy(Models.FileTypes.Of, StringComparer.OrdinalIgnoreCase)
            .Select(g => new FileTypeItem(g.Key, g.Count()) { IsShown = !hidden.Contains(g.Key) })
            .OrderByDescending(t => t.Count)
            .ThenBy(t => t.Extension, StringComparer.OrdinalIgnoreCase);
        FileTypes.Clear();
        foreach (var t in counts) FileTypes.Add(t);
        // Keep types that are hidden but absent from this version, so they stay hidden when they come back.
        HiddenFileTypes = hidden.OrderBy(h => h).ToList();
        UpdateFileTypesHeader();
    }

    /// <summary>Call after changing <see cref="FileTypeItem.IsShown"/> on rows.</summary>
    public void ApplyFileTypes()
    {
        var key = Repo?.Root;
        if (key is null) return;
        var listed = new HashSet<string>(FileTypes.Select(t => t.Extension), StringComparer.OrdinalIgnoreCase);
        var hidden = HiddenFileTypes.Where(h => !listed.Contains(h))
            .Concat(FileTypes.Where(t => !t.IsShown).Select(t => t.Extension))
            .OrderBy(h => h).ToList();
        if (hidden.Count == 0) _settings.HiddenFileTypes.Remove(key);
        else _settings.HiddenFileTypes[key] = hidden;
        SaveSettings();
        HiddenFileTypes = hidden;
        UpdateFileTypesHeader();
    }

    public void SetAllFileTypesShown(bool shown)
    {
        foreach (var t in FileTypes) t.IsShown = shown;
        ApplyFileTypes();
    }

    void UpdateFileTypesHeader()
    {
        int hiddenCount = FileTypes.Count(t => !t.IsShown);
        FileTypesHeader = hiddenCount == 0 ? $"File types ({FileTypes.Count})" : $"File types ({hiddenCount} of {FileTypes.Count} hidden)";
    }

    // ------------------------------------------------------------------ notes overlay (CLAUDE.md)

    public List<NoteSection> Notes { get; private set; } = new();

    IReadOnlyList<NoteSection> _visibleNotes = Array.Empty<NoteSection>();
    public IReadOnlyList<NoteSection> VisibleNotes { get => _visibleNotes; private set => Set(ref _visibleNotes, value); }

    /// <summary>Layout-block descriptions by repo-relative path.</summary>
    public Dictionary<string, List<FileNote>> FileNotes { get; private set; } = new();

    IReadOnlyCollection<string> _notedPaths = Array.Empty<string>();
    /// <summary>Paths that get a note marker in the graph (none while the overlay is off).</summary>
    public IReadOnlyCollection<string> NotedPaths { get => _notedPaths; private set => Set(ref _notedPaths, value); }

    public List<RepoNode> NoteFiles { get; private set; } = new();
    public bool HasNotes => NoteFiles.Count > 0;

    string _notesButtonText = "Notes";
    public string NotesButtonText { get => _notesButtonText; private set => Set(ref _notesButtonText, value); }

    NoteSection? _selectedNote;
    public NoteSection? SelectedNote { get => _selectedNote; private set => Set(ref _selectedNote, value); }

    /// <summary>For the node Inspector: the selected node's Layout descriptions and the sections that link to it.</summary>
    public ObservableCollection<FileNote> NodeFileNotes { get; } = new();
    public ObservableCollection<NoteSection> NodeNoteSections { get; } = new();

    bool _hasNodeNotes;
    public bool HasNodeNotes { get => _hasNodeNotes; private set => Set(ref _hasNodeNotes, value); }

    public bool ShowNotes
    {
        get => _settings.ShowNotes;
        set
        {
            if (_settings.ShowNotes == value) return;
            _settings.ShowNotes = value;
            SaveSettings();
            OnPropertyChanged();
            UpdateVisibleNotes();
        }
    }

    /// <summary>Reads every CLAUDE.md of the current version and links its notes to the tree.</summary>
    async Task LoadNotesAsync(int gen, GitRepository repo, VersionRef version, RepoNode root)
    {
        var files = ClaudeNotes.FindFiles(root);
        var notes = new List<NoteSection>();
        var fileNotes = new Dictionary<string, List<FileNote>>(StringComparer.Ordinal);
        if (files.Count > 0)
        {
            var linker = new MentionLinker(root);
            var old = Notes.GroupBy(n => n.Key).ToDictionary(g => g.Key, g => g.First());
            foreach (var f in files)
            {
                try
                {
                    var bytes = await repo.GetFileBytesAsync(version, f.Path);
                    if (gen != _treeGen) return;
                    if (bytes is null || !TextDecoder.TryDecode(bytes, out var text)) continue;
                    var (sectionNotes, descriptions) = ClaudeNotes.Parse(text, f.Path, linker);
                    foreach (var n in sectionNotes)
                    {
                        if (old.TryGetValue(n.Key, out var o) && o.GraphNode.Placed)
                        {
                            n.GraphNode.X = o.GraphNode.X;
                            n.GraphNode.Y = o.GraphNode.Y;
                            n.GraphNode.Placed = true;
                        }
                        notes.Add(n);
                    }
                    foreach (var (path, list) in descriptions)
                    {
                        if (!fileNotes.TryGetValue(path, out var all)) fileNotes[path] = all = new List<FileNote>();
                        all.AddRange(list);
                    }
                }
                catch (Exception ex)
                {
                    Error = $"Could not read {f.Path}: {ex.Message}";
                }
            }
        }
        NoteFiles = files;
        Notes = notes;
        FileNotes = fileNotes;
        OnPropertyChanged(nameof(Notes));
        OnPropertyChanged(nameof(HasNotes));
        NotesButtonText = files.Count == 0 ? "Notes" : $"Notes ({notes.Count})";

        if (SelectedNote is not null)
        {
            var again = notes.FirstOrDefault(n => n.Key == SelectedNote.Key);
            SelectedNote = again;
            if (again is null && Inspector == InspectorKind.Note) Inspector = InspectorKind.None;
        }
        UpdateVisibleNotes();
    }

    void UpdateVisibleNotes()
    {
        VisibleNotes = ShowNotes ? Notes : Array.Empty<NoteSection>();
        NotedPaths = ShowNotes ? FileNotes.Keys.ToList() : Array.Empty<string>();
    }

    void FillNodeNotes(RepoNode node)
    {
        NodeFileNotes.Clear();
        NodeNoteSections.Clear();
        if (FileNotes.TryGetValue(node.Path, out var list))
            foreach (var n in list) NodeFileNotes.Add(n);
        if (!node.IsRoot)
            foreach (var n in Notes.Where(n => n.SourcePath != node.Path && n.Links.Any(l => l.Path == node.Path))) NodeNoteSections.Add(n);
        HasNodeNotes = NodeFileNotes.Count + NodeNoteSections.Count > 0;
    }

    public void SelectNote(NoteSection note)
    {
        if (SelectedNode is not null) SelectedNode.IsTreeSelected = false;
        SelectedNode = null;
        SelectedBug = null;
        SelectedNote = note;
        Inspector = InspectorKind.Note;
    }

    /// <summary>Full path of the selected note's CLAUDE.md in the working tree.</summary>
    public string? NoteFullPath(NoteSection note) =>
        Repo is null ? null : Path.Combine(Repo.Root, note.SourcePath.Replace('/', Path.DirectorySeparatorChar));

    // ------------------------------------------------------------------ bug overlay (BUGS.md)

    public List<BugEntry> Bugs { get; private set; } = new();

    IReadOnlyList<BugEntry> _visibleBugs = Array.Empty<BugEntry>();
    /// <summary>The bugs the graph shows: none while the overlay is off, else those whose status is toggled on.</summary>
    public IReadOnlyList<BugEntry> VisibleBugs { get => _visibleBugs; private set => Set(ref _visibleBugs, value); }

    public string? BugFilePath { get; private set; }
    public bool HasBugFile => BugFilePath is not null;

    string _bugsButtonText = "Bugs";
    public string BugsButtonText { get => _bugsButtonText; private set => Set(ref _bugsButtonText, value); }

    public int OpenBugCount => Bugs.Count(b => b.Status == BugStatus.Open);
    public int FixedBugCount => Bugs.Count(b => b.Status == BugStatus.Fixed);
    public int IgnoredBugCount => Bugs.Count(b => b.Status == BugStatus.Ignored);

    BugEntry? _selectedBug;
    public BugEntry? SelectedBug { get => _selectedBug; private set => Set(ref _selectedBug, value); }

    public bool ShowBugs
    {
        get => _settings.ShowBugs;
        set
        {
            if (_settings.ShowBugs == value) return;
            _settings.ShowBugs = value;
            SaveSettings();
            OnPropertyChanged();
            UpdateVisibleBugs();
        }
    }

    public void SetBugStatusShown(BugStatus status, bool shown)
    {
        switch (status)
        {
            case BugStatus.Open: _settings.ShowOpenBugs = shown; break;
            case BugStatus.Fixed: _settings.ShowFixedBugs = shown; break;
            default: _settings.ShowIgnoredBugs = shown; break;
        }
        SaveSettings();
        UpdateVisibleBugs();
    }

    public bool IsBugStatusShown(BugStatus status) => status switch
    {
        BugStatus.Open => _settings.ShowOpenBugs,
        BugStatus.Fixed => _settings.ShowFixedBugs,
        _ => _settings.ShowIgnoredBugs,
    };

    /// <summary>The bugs in BUGS.md at the compared version: empty when it had no BUGS.md, null when not comparing.</summary>
    static async Task<List<BugEntry>?> LoadComparedBugsAsync(GitRepository repo, VersionRef compared)
    {
        if (compared.IsNone || BugDocument.FindFile(repo.Root) is not string path) return null;
        try
        {
            var rel = Path.GetRelativePath(repo.Root, path).Replace('\\', '/');
            var bytes = await repo.GetFileBytesAsync(compared, rel);
            return bytes is null ? new List<BugEntry>() : BugDocument.LoadText(System.Text.Encoding.UTF8.GetString(bytes));
        }
        catch (Exception)
        {
            return null; // can't tell: mark nothing as new
        }
    }

    /// <summary>Re-reads BUGS.md (working tree) and links every bug to the current tree. Bugs that
    /// <paramref name="before"/> (the compared version's) doesn't have are marked new.</summary>
    void LoadBugs(List<BugEntry>? before)
    {
        var repo = Repo;
        var root = Root;
        var old = Bugs.GroupBy(b => b.GraphNode.Path).ToDictionary(g => g.Key, g => g.First());
        var bugs = new List<BugEntry>();
        BugFilePath = repo is null ? null : BugDocument.FindFile(repo.Root);
        if (BugFilePath is not null && root is not null)
        {
            try
            {
                bugs = BugDocument.Load(BugFilePath);
                BugDocument.MarkNew(bugs, before);
                var linker = new MentionLinker(root);
                foreach (var b in bugs)
                {
                    b.Links = linker.Resolve(b);
                    if (old.TryGetValue(b.GraphNode.Path, out var o) && o.GraphNode.Placed)
                    {
                        b.GraphNode.X = o.GraphNode.X;
                        b.GraphNode.Y = o.GraphNode.Y;
                        b.GraphNode.Placed = true;
                    }
                }
            }
            catch (Exception ex)
            {
                Error = "Could not read BUGS.md: " + ex.Message;
            }
        }
        Bugs = bugs;
        OnPropertyChanged(nameof(Bugs));
        OnPropertyChanged(nameof(HasBugFile));
        OnPropertyChanged(nameof(OpenBugCount));
        OnPropertyChanged(nameof(FixedBugCount));
        OnPropertyChanged(nameof(IgnoredBugCount));
        BugsButtonText = BugFilePath is null ? "Bugs" : $"Bugs ({OpenBugCount})";

        if (SelectedBug is not null)
        {
            var again = FindBug(bugs, SelectedBug.Title, SelectedBug.DisplayBody, SelectedBug.SameTitleIndex);
            SelectedBug = again;
            if (again is null && Inspector == InspectorKind.Bug) Inspector = InspectorKind.None;
        }
        UpdateVisibleBugs();
    }

    void UpdateVisibleBugs() =>
        VisibleBugs = ShowBugs ? Bugs.Where(b => IsBugStatusShown(b.Status)).ToList() : Array.Empty<BugEntry>();

    public void SelectBug(BugEntry bug)
    {
        if (SelectedNode is not null) SelectedNode.IsTreeSelected = false;
        SelectedNode = null;
        SelectedNote = null;
        SelectedBug = bug;
        Inspector = InspectorKind.Bug;
    }

    /// <summary>A bug again after BUGS.md was re-read: by title, then (when two share it) by its text, then by
    /// which of them it was.</summary>
    public static BugEntry? FindBug(IEnumerable<BugEntry> bugs, string title, string? body, int sameTitleIndex)
    {
        var named = bugs.Where(b => b.Title == title).ToList();
        if (named.Count == 0) // renamed outside the app: the same text is the same bug
            return string.IsNullOrWhiteSpace(body) ? null : bugs.Where(b => b.DisplayBody == body).Take(2).Count() == 1 ? bugs.First(b => b.DisplayBody == body) : null;
        if (named.Count == 1) return named[0];
        return named.FirstOrDefault(b => body is not null && b.DisplayBody == body)
               ?? named.ElementAtOrDefault(sameTitleIndex) ?? named[0];
    }

    public async Task RenameBugAsync(BugEntry bug, string newTitle)
    {
        if (BugFilePath is null || newTitle.Trim() == bug.Title) return;
        try
        {
            BugDocument.Rename(BugFilePath, bug, newTitle);
            // LoadBugs matches old entries by title: renaming this one first keeps its place and selection.
            bug.Title = newTitle.Trim();
            await LoadTreeAsync();
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
    }

    /// <summary>Moves the bug to the Open / Fixed / Ignored section of BUGS.md.</summary>
    public async Task SetBugStatusAsync(BugEntry bug, BugStatus status)
    {
        if (BugFilePath is null || bug.Status == status) return;
        try
        {
            BugDocument.SetStatus(BugFilePath, bug, status);
            await LoadTreeAsync();
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
    }

    /// <summary>Adds or removes the bug's <c>**Confirmed:**</c> line in BUGS.md.</summary>
    public async Task SetBugConfirmedAsync(BugEntry bug, bool confirmed)
    {
        if (BugFilePath is null || bug.IsConfirmed == confirmed) return;
        try
        {
            BugDocument.SetConfirmed(BugFilePath, bug, confirmed);
            await LoadTreeAsync();
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
    }

    public async Task DeleteBugAsync(BugEntry bug)
    {
        if (BugFilePath is null) return;
        try
        {
            BugDocument.Delete(BugFilePath, bug);
            await LoadTreeAsync();
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
    }

    public async Task LinkBugAsync(BugEntry bug, RepoNode node)
    {
        if (BugFilePath is null || node.IsRoot || node.Bug is not null) return;
        try
        {
            BugDocument.AddRelated(BugFilePath, bug, node.Path);
            await LoadTreeAsync();
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
    }

    public async Task UnlinkBugAsync(BugEntry bug, string path)
    {
        if (BugFilePath is null) return;
        try
        {
            BugDocument.RemoveRelated(BugFilePath, bug, path);
            await LoadTreeAsync();
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
    }

    // ------------------------------------------------------------------ filter

    public void SetFilter(string text, bool changesOnly)
    {
        _filterText = text.Trim();
        _changesOnly = changesOnly;
        ApplyFilter();
    }

    void ApplyFilter()
    {
        if (Root is null) return;
        bool filtering = _filterText.Length > 0 || _changesOnly;
        Visit(Root);

        bool Visit(RepoNode node)
        {
            bool childVisible = false;
            foreach (var c in node.Children)
                childVisible |= Visit(c);

            bool selfMatch = (_filterText.Length == 0 || node.Name.Contains(_filterText, StringComparison.OrdinalIgnoreCase))
                             && (!_changesOnly || node.Change != ChangeKind.None)
                             && !node.IsFolder;
            bool visible = !filtering || node.IsRoot || selfMatch || childVisible
                           || (node.IsFolder && _filterText.Length > 0 && !_changesOnly
                               && node.Name.Contains(_filterText, StringComparison.OrdinalIgnoreCase));
            node.IsTreeVisible = visible;
            if (filtering && childVisible) node.IsTreeExpanded = true;
            return visible && !node.IsRoot;
        }
    }

    // ------------------------------------------------------------------ selection / inspector

    public void ClearSelection()
    {
        if (SelectedNode is not null) SelectedNode.IsTreeSelected = false;
        SelectedNode = null;
        SelectedCommit = null;
        SelectedBug = null;
        SelectedNote = null;
        Inspector = InspectorKind.None;
        NodeDetails.Clear();
        CommitDetails.Clear();
        CommitChanges.Clear();
        LastCommitText = null;
        FileView.Clear();
    }

    public async Task SelectNodeAsync(RepoNode? node)
    {
        if (node is null)
        {
            if (Inspector == InspectorKind.Node) ClearSelection();
            return;
        }
        int gen = ++_inspectGen;
        SelectedNode = node;
        SelectedBug = null;
        SelectedNote = null;
        Inspector = InspectorKind.Node;
        FillNodeNotes(node);

        NodeDetails.Clear();
        NodeDetails.Add(new("Type", node.KindText));
        NodeDetails.Add(new("Path", node.DisplayPath));
        if (node.IsFolder)
        {
            NodeDetails.Add(new("Contains", $"{node.FileCount:N0} file{(node.FileCount == 1 ? "" : "s")}"));
            NodeDetails.Add(new("Total size", Format.Size(node.Size)));
            if (!ComparedVersion.IsNone)
                NodeDetails.Add(new("Changed", $"{node.ChangedCount:N0} file{(node.ChangedCount == 1 ? "" : "s")}"));
        }
        else if (node.HasSize)
        {
            NodeDetails.Add(new("Size", Format.Size(node.Size)));
            _ = ShowLfsSizeAsync(gen, node);
        }
        if (!string.IsNullOrEmpty(node.OldPath)) NodeDetails.Add(new("Renamed from", node.OldPath));
        NodeDetails.Add(new("Version", CurrentVersion.Name));

        LastCommitText = "Loading…";
        FileSummary = null;
        var summaryTask = LoadFileSummaryAsync(gen, node);
        var fileTask = LoadFileViewAsync(node);
        var repo = Repo;
        LastCommitInfo? last = null;
        if (repo is not null)
        {
            var revision = node.Change == ChangeKind.Deleted && !ComparedVersion.IsWorkingTree ? ComparedVersion.Ref
                : CurrentVersion.IsWorkingTree ? (_hasHead ? "HEAD" : null)
                : CurrentVersion.Ref;
            if (revision is not null) last = await repo.GetLastCommitAsync(revision, node.Path);
        }
        if (gen == _inspectGen)
            LastCommitText = last is null
                ? "Not committed yet"
                : $"{last.Subject}\n{last.ShortHash} · {last.Author} · {Format.RelativeTime(last.Date)}";
        await fileTask;
        await summaryTask;
    }

    async Task LoadFileViewAsync(RepoNode node)
    {
        var repo = Repo;
        if (repo is null) return;
        int gen = ++_fileGen;

        if (node.IsFolder || node.IsSubmodule)
        {
            var what = node.IsSubmodule ? "This is a submodule." : $"Folder with {node.FileCount:N0} files.";
            FileView.Show(node.IsRoot ? repo.Name : node.Path, CurrentVersion.Name, node.Change,
                Array.Empty<DiffLine>(), null, what + " Select a file to see its contents or changes.");
            return;
        }

        FileView.IsLoading = true;
        var current = CurrentVersion;
        var compared = ComparedVersion;
        bool showDiff = !compared.IsNone && node.Change != ChangeKind.None;
        FileDiff diff;
        string subtitle;
        if (showDiff)
        {
            diff = await repo.GetFileDiffAsync(compared, current, node.Path, node.OldPath, node.Change);
            subtitle = $"Changes from {compared.Name} to {current.Name}";
        }
        else
        {
            var source = node.Change == ChangeKind.Deleted ? compared : current;
            diff = GitRepository.Synthesize(await repo.GetFileBytesAsync(source, node.Path), DiffLineKind.Plain);
            subtitle = compared.IsNone ? $"Contents at {current.Name}" : $"Contents at {current.Name} · unchanged since {compared.Name}";
        }
        if (gen != _fileGen) return;
        ShowDiff(node.Path, subtitle, node.Change, diff, showDiff);
        var after = showDiff ? current : node.Change == ChangeKind.Deleted ? compared : current;
        await ShowRichAsync(gen, node.Path, node.OldPath, node.Change, showDiff ? compared : null, after);
    }

    static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".ico", ".tif", ".tiff" };

    public static bool IsImagePath(string path) => ImageExtensions.Contains(Path.GetExtension(path));

    public static bool IsMarkdownPath(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".md" or ".markdown" or ".mdown";

    /// <summary>After the text/diff is shown: images (before and after) and Markdown (for the preview).</summary>
    async Task ShowRichAsync(int gen, string path, string? oldPath, ChangeKind change, VersionRef? before, VersionRef after)
    {
        var repo = Repo;
        if (repo is null) return;
        bool deleted = change == ChangeKind.Deleted;
        try
        {
            if (IsImagePath(path))
            {
                var afterBytes = deleted && before is not null ? null : await repo.GetFileBytesAsync(after, path);
                var beforeBytes = before is null || change == ChangeKind.Added ? null : await repo.GetFileBytesAsync(before, oldPath ?? path);
                if (gen != _fileGen) return;
                FileView.ShowImages(beforeBytes, afterBytes, before?.Name, after.Name);
            }
            else if (IsMarkdownPath(path))
            {
                var version = deleted && before is not null ? before : after;
                var bytes = await repo.GetFileBytesAsync(version, deleted ? oldPath ?? path : path);
                if (gen != _fileGen || bytes is null || !TextDecoder.TryDecode(bytes, out var text)) return;
                int slash = path.LastIndexOf('/');
                FileView.ShowMarkdown(text, slash < 0 ? "" : path[..slash], version);
            }
        }
        catch (Exception ex)
        {
            if (gen == _fileGen) Error = ex.Message;
        }
    }

    /// <summary>A repository file's bytes at the version shown in the File View (images inside a Markdown preview).</summary>
    public async Task<byte[]?> GetShownFileBytesAsync(string path)
    {
        if (Repo is null) return null;
        try { return await Repo.GetFileBytesAsync(FileView.ContentVersion ?? CurrentVersion, path); }
        catch (Exception) { return null; }
    }

    void ShowDiff(string title, string subtitle, ChangeKind change, FileDiff diff, bool isDiff)
    {
        string? message = diff.IsBinary ? "Binary file: no text to show." : diff.Note;
        if (!diff.IsBinary && diff.Lines.Count == 0 && message is null) message = "The file is empty.";
        string? stats = isDiff && !diff.IsBinary ? $"+{diff.Added}  −{diff.Deleted}" : null;
        FileView.Show(title, subtitle, change, diff.Lines, stats, message);
    }

    public async Task SelectCommitAsync(CommitInfo? commit)
    {
        SelectedCommit = commit;
        if (commit is null)
        {
            if (Inspector == InspectorKind.Commit)
                Inspector = SelectedBug is not null ? InspectorKind.Bug : SelectedNote is not null ? InspectorKind.Note : SelectedNode is null ? InspectorKind.None : InspectorKind.Node;
            return;
        }
        int gen = ++_inspectGen;
        Inspector = InspectorKind.Commit;
        CommitDetails.Clear();
        CommitDetails.Add(new("Commit", commit.Hash));
        CommitDetails.Add(new("Author", $"{commit.Author} <{commit.Email}>"));
        CommitDetails.Add(new("Date", $"{commit.DateText} ({commit.RelativeDate})"));
        CommitDetails.Add(new("Parents", commit.ParentsText));
        CommitChanges.Clear();

        var repo = Repo;
        if (repo is null) return;
        var changes = await repo.GetCommitChangesAsync(commit.Hash);
        if (gen != _inspectGen) return;
        foreach (var c in changes) CommitChanges.Add(c);
    }

    public async Task ShowCommitFileAsync(CommitInfo commit, FileChange change)
    {
        var repo = Repo;
        if (repo is null) return;
        int gen = ++_fileGen;
        FileView.IsLoading = true;
        var newVersion = new VersionRef(VersionKind.Commit, commit.Hash, commit.ShortHash);
        VersionRef? oldVersion = commit.Parents.Length > 0
            ? new VersionRef(VersionKind.Commit, commit.Parents[0], commit.Parents[0][..7])
            : null;
        var diff = await repo.GetFileDiffAsync(oldVersion, newVersion, change.Path, change.OldPath, change.Kind);
        if (gen != _fileGen) return;
        ShowDiff(change.Path, $"Changes in commit {commit.ShortHash}: {commit.Subject}", change.Kind, diff, true);
        await ShowRichAsync(gen, change.Path, change.OldPath, change.Kind, oldVersion, newVersion);
    }
}
