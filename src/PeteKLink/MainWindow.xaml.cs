using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using PeteKLink.Controls;
using PeteKLink.Models;
using PeteKLink.Services;
using PeteKLink.ViewModels;

namespace PeteKLink;

public partial class MainWindow : Window
{
    readonly MainViewModel _vm;
    readonly StartupOptions _options;
    bool _syncing;

    enum SelectionSource { Code, Graph, Tree }

    public MainWindow(MainViewModel vm, StartupOptions options)
    {
        _vm = vm;
        _options = options;
        InitializeComponent();
        DataContext = vm;
        Icon = CreateAppIcon();
        TitleIcon.Source = AppIcon.Render(64);

        SetupVersionPickers();

        Graph.ShowLabels = vm.Settings.ShowGraphLabels;
        SetupGraphSettings();
        vm.FileView.ContentChanged += UpdateFileContent;
        CodeList.PreviewMouseWheel += FastWheel;
        MarkdownViewer.PreviewMouseWheel += FastWheel;
        ImageScroll.PreviewMouseWheel += FastWheel;
        UpdateFileContent();
        LabelRadiusSlider.Value = vm.Settings.LabelRadius is double radius ? Math.Clamp(radius, 40, 620) : LabelRadiusSlider.Maximum;
        ApplyLabelRadius();
        ShowLabelsMenu.IsChecked = vm.Settings.ShowGraphLabels;
        HideGitignoreMenu.IsChecked = vm.Settings.HideGitignoreFiles;
        Graph.NodeClicked += (_, node) =>
        {
            if (node.Bug is BugEntry bug) SelectBug(bug);
            else if (node.Note is NoteSection note) SelectNote(note);
            else _ = SelectNodeAsync(node, SelectionSource.Graph);
        };
        Graph.NodeActivated += (_, node) =>
        {
            if (node.Bug is BugEntry bug)
            {
                BeginRenameBug(bug);
                return;
            }
            if (node.Note is NoteSection activated)
            {
                OpenNoteFile(activated);
                return;
            }
            _ = SelectNodeAsync(node, SelectionSource.Graph);
            CenterTabs.SelectedIndex = 1;
        };
        Graph.NodeContextRequested += (_, node) =>
        {
            if (node.Bug is BugEntry bug) ShowBugMenu(bug);
            else if (node.Note is NoteSection note) ShowNoteMenu(note);
            else ShowNodeMenu(node);
        };
        Graph.BugLinkRequested += (bug, node) => _ = ToggleBugLinkAsync(bug, node, forceLink: true);
        UpdateBugStatusControls();

        _vm.PropertyChanged += Vm_PropertyChanged;
        StateChanged += (_, _) => UpdateMaximizedLayout();
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        RestoreWindowBounds();
    }

    // ------------------------------------------------------------------ startup

    async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateMaximizedLayout();
        if (_options.RestoreState is string stateFile) _vm.StateFileOverride = stateFile;
        await _vm.InitializeAsync(_options.RepoPath);
        await RestoreViewStateAsync();
        if (_options.IsSnapshot) await RunSnapshotAsync();
    }

    void RestoreWindowBounds()
    {
        if (_options.IsSnapshot)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            ShowActivated = false;
            ShowInTaskbar = false;
            Left = -20000;
            Top = 0;
            Width = _options.Width;
            Height = _options.Height;
            return;
        }
        var s = _vm.Settings;
        if (_options.EmbedIn != 0) Embedding.Attach(this, _options.EmbedIn);
        else PlaceWindow(s);
        if (s.LeftPaneWidth is double left && left >= 200) LeftPaneColumn.Width = new GridLength(left);
        if (s.RightPaneWidth is double right && right >= 220) RightPaneColumn.Width = new GridLength(right);
    }

    void PlaceWindow(AppSettings s)
    {
        if (s.WindowWidth is double w && s.WindowHeight is double h && w > 400 && h > 300)
        {
            Width = w;
            Height = h;
        }
        if (s.WindowLeft is double l && s.WindowTop is double t
            && l > SystemParameters.VirtualScreenLeft - 50 && t > SystemParameters.VirtualScreenTop - 50
            && l < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100
            && t < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = l;
            Top = t;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        if (s.WindowMaximized) WindowState = WindowState.Maximized;
    }

    void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (_options.IsSnapshot) return;
        var s = _vm.Settings;
        if (_options.EmbedIn == 0)
        {
            var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            s.WindowLeft = bounds.Left;
            s.WindowTop = bounds.Top;
            s.WindowWidth = bounds.Width;
            s.WindowHeight = bounds.Height;
            s.WindowMaximized = WindowState == WindowState.Maximized;
        }
        s.LeftPaneWidth = LeftPaneColumn.ActualWidth;
        s.RightPaneWidth = RightPaneColumn.ActualWidth;
        SaveRepoState();
        _vm.SaveWindowSettings();
    }

    // ------------------------------------------------------------------ remembered state (per repository)

    /// <summary>Everything needed to come back to the open repository as it is now.</summary>
    RepoState? CaptureState()
    {
        if (_vm.Repo is null || _vm.Root is not RepoNode root) return null;
        var state = new RepoState
        {
            Current = SavedVersion.From(_vm.CurrentVersion),
            Compared = SavedVersion.From(_vm.ComparedVersion),
            Filter = FilterBox.Text,
            ChangesOnly = ChangesOnlyToggle.IsChecked == true,
            Inspector = _vm.Inspector.ToString(),
            SelectedPath = _vm.SelectedNode?.Path,
            SelectedBug = _vm.SelectedBug?.Title,
            SelectedBugText = _vm.SelectedBug?.DisplayBody,
            SelectedBugIndex = _vm.SelectedBug?.SameTitleIndex ?? 0,
            SelectedNote = _vm.SelectedNote?.Key,
            SelectedCommit = _vm.SelectedCommit?.Hash,
            LeftTab = LeftTabs.SelectedIndex,
            CenterTab = CenterTabs.SelectedIndex,
        };
        foreach (var n in root.SelfAndDescendants())
        {
            if (n.IsFolder && n.GraphExpanded) state.GraphExpanded.Add(n.Path);
            if (n.IsFolder && n.IsTreeExpanded) state.TreeExpanded.Add(n.Path);
            if (n.GraphHidden) state.GraphHidden.Add(n.Path);
            else if (MainViewModel.IsGitignore(n)) state.GraphShown.Add(n.Path);
        }
        foreach (var (path, x, y) in Graph.NodePositions())
            state.Positions[path] = new[] { Math.Round(x, 1), Math.Round(y, 1) };
        var (zoom, offset) = Graph.GetView();
        state.Zoom = zoom;
        state.PanX = Math.Round(offset.X, 1);
        state.PanY = Math.Round(offset.Y, 1);
        return state;
    }

    void SaveRepoState()
    {
        if (CaptureState() is RepoState state) _vm.SaveRepoState(state);
    }

    /// <summary>After a repository opened: the window's part of its saved state (the view model did versions,
    /// folders and positions).</summary>
    async Task RestoreViewStateAsync()
    {
        if (_vm.RestoredState is not RepoState state || _vm.Root is not RepoNode root) return;
        _syncing = true;
        try
        {
            FilterBox.Text = state.Filter ?? "";
            ChangesOnlyToggle.IsChecked = state.ChangesOnly;
        }
        finally
        {
            _syncing = false;
        }
        _vm.SetFilter(FilterBox.Text, ChangesOnlyToggle.IsChecked == true);

        if (state.SelectedPath is string path && root.Find(path) is RepoNode node)
            await SelectNodeAsync(node, SelectionSource.Code);
        if (state.Inspector == nameof(InspectorKind.Commit) && state.SelectedCommit is string hash
            && _vm.Commits.FirstOrDefault(c => c.Hash == hash) is CommitInfo commit)
        {
            HistoryList.SelectedItem = commit;
            HistoryList.ScrollIntoView(commit);
        }
        else if (state.Inspector == nameof(InspectorKind.Bug) && state.SelectedBug is string bugTitle
                 && MainViewModel.FindBug(_vm.Bugs, bugTitle, state.SelectedBugText, state.SelectedBugIndex) is BugEntry bug)
            SelectBug(bug);
        else if (state.Inspector == nameof(InspectorKind.Note) && _vm.Notes.FirstOrDefault(n => n.Key == state.SelectedNote) is NoteSection note)
            SelectNote(note);

        LeftTabs.SelectedIndex = Math.Clamp(state.LeftTab, 0, LeftTabs.Items.Count - 1);
        CenterTabs.SelectedIndex = Math.Clamp(state.CenterTab, 0, CenterTabs.Items.Count - 1);
        // Last, so revealing the selection doesn't move the view.
        Graph.SetView(state.Zoom, new Vector(state.PanX, state.PanY));
    }

    async Task OpenRepoAsync(string path)
    {
        SaveRepoState();
        if (await _vm.OpenRepoAsync(path)) await RestoreViewStateAsync();
    }

    static ImageSource CreateAppIcon() => AppIcon.Render(64);

    // ------------------------------------------------------------------ title bar

    [DllImport("user32.dll")]
    static extern int GetSystemMetrics(int index);

    void UpdateMaximizedLayout()
    {
        if (WindowState == WindowState.Maximized)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            double frame = (GetSystemMetrics(32 /* SM_CXSIZEFRAME */) + GetSystemMetrics(92 /* SM_CXPADDEDBORDER */)) / dpi.DpiScaleX;
            RootGrid.Margin = new Thickness(frame);
            MaxButton.Content = "";
            MaxButton.ToolTip = "Restore";
        }
        else
        {
            RootGrid.Margin = new Thickness(0);
            MaxButton.Content = "";
            MaxButton.ToolTip = "Maximize";
        }
    }

    void MenuButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.ContextMenu is null) return;
        b.ContextMenu.PlacementTarget = b;
        b.ContextMenu.Placement = PlacementMode.Bottom;
        b.ContextMenu.IsOpen = true;
    }

    void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    void Close_Click(object sender, RoutedEventArgs e) => Close();
    void Exit_Click(object sender, RoutedEventArgs e) => Close();

    void About_Click(object sender, RoutedEventArgs e) =>
        MessageBox.Show(this, "PeteKLink 0.1\nManage repositories and Claude work.\n\nWPF · .NET 10", "About PeteKLink",
            MessageBoxButton.OK, MessageBoxImage.Information);

    void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5)
        {
            _ = _vm.ReloadAsync();
            e.Handled = true;
        }
        else if (e.Key == Key.F2 && _vm.SelectedBug is BugEntry bug && _vm.Inspector == InspectorKind.Bug)
        {
            BeginRenameBug(bug);
            e.Handled = true;
        }
        else if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control)
        {
            AddRepo_Click(sender, e);
            e.Handled = true;
        }
    }

    // ------------------------------------------------------------------ repositories

    async void AddRepo_Click(object sender, RoutedEventArgs e)
    {
        RepoDropdown.IsOpen = false;
        var dialog = new OpenFolderDialog { Title = "Choose a git repository folder" };
        if (dialog.ShowDialog(this) != true) return;
        await OpenRepoAsync(dialog.FolderName);
    }

    async void RemoveRepo_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.CurrentRepo is RepoEntry entry) await _vm.RemoveRepoAsync(entry);
    }

    void RepoDropdown_Opened(object? sender, EventArgs e) => RepoList.SelectedItem = _vm.CurrentRepo;

    async void RepoItem_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBoxItem { DataContext: RepoEntry entry }) return;
        RepoDropdown.IsOpen = false;
        if (entry != _vm.CurrentRepo) await OpenRepoAsync(entry.Path);
    }

    static RepoEntry? EntryFromMenu(object sender) =>
        (sender as MenuItem)?.Parent is ContextMenu { PlacementTarget: FrameworkElement { DataContext: RepoEntry entry } } ? entry : null;

    void RepoItemExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (EntryFromMenu(sender) is RepoEntry entry) OpenInExplorer(entry.Path, select: false);
    }

    async void RepoItemRemove_Click(object sender, RoutedEventArgs e)
    {
        if (EntryFromMenu(sender) is RepoEntry entry) await _vm.RemoveRepoAsync(entry);
    }

    void ShowRepoInExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Repo is not null) OpenInExplorer(_vm.Repo.Root, select: false);
    }

    void OpenTerminal_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Repo is null) return;
        try
        {
            Process.Start(new ProcessStartInfo("wt.exe", $"-d \"{_vm.Repo.Root}\"") { UseShellExecute = true });
        }
        catch (Exception)
        {
            Process.Start(new ProcessStartInfo("powershell.exe") { WorkingDirectory = _vm.Repo.Root, UseShellExecute = true });
        }
    }

    void Refresh_Click(object sender, RoutedEventArgs e) => _ = _vm.ReloadAsync();

    void DismissError_Click(object sender, RoutedEventArgs e) => _vm.Error = null;

    // ------------------------------------------------------------------ versions (branch first, then a commit in its history)

    void SetupVersionPickers()
    {
        CurrentPicker.Versions = _vm.Versions;
        ComparedPicker.Versions = _vm.ComparedVersions;
        CurrentPicker.LoadCommits = _vm.GetBranchCommitsAsync;
        ComparedPicker.LoadCommits = _vm.GetBranchCommitsAsync;

        CurrentPicker.RefPicked += v => _ = PickVersionAsync(current: true, v);
        ComparedPicker.RefPicked += v => _ = PickVersionAsync(current: false, v);
        CurrentPicker.CommitPicked += (c, branch) => _ = PickVersionAsync(current: true, _vm.VersionForCommit(c, branch));
        ComparedPicker.CommitPicked += (c, branch) => _ = PickVersionAsync(current: false, _vm.VersionForCommit(c, branch));
    }

    async Task PickVersionAsync(bool current, VersionRef version)
    {
        if (current)
        {
            CurrentVersionDropdown.IsOpen = false;
            await _vm.SetVersionsAsync(version, _vm.ComparedVersion);
        }
        else
        {
            ComparedVersionDropdown.IsOpen = false;
            await _vm.SetVersionsAsync(_vm.CurrentVersion, version);
        }
    }

    void VersionDropdown_Opened(object? sender, EventArgs e)
    {
        if (sender == CurrentVersionDropdown) CurrentPicker.Reset(_vm.CurrentVersion);
        else ComparedPicker.Reset(_vm.ComparedVersion);
    }

    // ------------------------------------------------------------------ selection sync (graph <-> tree <-> inspector)

    async Task SelectNodeAsync(RepoNode node, SelectionSource source)
    {
        if (_syncing) return;
        if (source == SelectionSource.Tree && node == _vm.SelectedNode) return;
        _syncing = true;
        try
        {
            if (source != SelectionSource.Graph) Graph.Reveal(node, center: true);
            if (source != SelectionSource.Tree) RevealInTree(node);
        }
        finally
        {
            _syncing = false;
        }
        await _vm.SelectNodeAsync(node);
    }

    void RevealInTree(RepoNode node)
    {
        if (_vm.SelectedNode is RepoNode previous && previous != node) previous.IsTreeSelected = false;
        foreach (var a in node.Ancestors()) a.IsTreeExpanded = true;
        node.IsTreeSelected = true;
        Dispatcher.BeginInvoke(() => BringTreeItemIntoView(node), System.Windows.Threading.DispatcherPriority.Background);
    }

    void BringTreeItemIntoView(RepoNode node)
    {
        ItemsControl container = DirTree;
        var path = node.Ancestors().Reverse().Append(node).ToList();
        foreach (var step in path)
        {
            if (container.ItemContainerGenerator.ContainerFromItem(step) is not TreeViewItem item)
            {
                container.UpdateLayout();
                if (container.ItemContainerGenerator.ContainerFromItem(step) is not TreeViewItem again) return;
                item = again;
            }
            if (step == node)
            {
                item.BringIntoView();
                return;
            }
            item.IsExpanded = true;
            container = item;
        }
    }

    void DirTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is RepoNode node) _ = SelectNodeAsync(node, SelectionSource.Tree);
    }

    void Vm_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.SelectedNode) && _vm.SelectedNode is RepoNode n && Graph.SelectedNode != n)
        {
            // The view model re-selected a node after a reload: mirror it.
            _syncing = true;
            try
            {
                Graph.SelectedNode = n;
                n.IsTreeSelected = true;
            }
            finally
            {
                _syncing = false;
            }
        }
        else if (e.PropertyName == nameof(MainViewModel.SelectedNode) && _vm.SelectedNode is null)
        {
            if (Graph.SelectedNode?.Overlay is null) Graph.SelectedNode = null;
        }
        else if (e.PropertyName == nameof(MainViewModel.SelectedBug))
        {
            if (_vm.SelectedBug is BugEntry bug)
            {
                Graph.SelectedNode = bug.GraphNode;
                if (BugNameBox.Text != bug.Title) BugNameBox.Text = bug.Title;
                BugNoLinksText.Visibility = bug.Links.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            else if (Graph.SelectedNode?.Bug is not null)
            {
                Graph.SelectedNode = null;
            }
        }
        else if (e.PropertyName is nameof(MainViewModel.VisibleBugs) or nameof(MainViewModel.VisibleNotes))
        {
            Graph.SetOverlay(_vm.VisibleBugs.Concat<OverlayItem>(_vm.VisibleNotes).ToList());
            if (_vm.SelectedBug is BugEntry selected && _vm.VisibleBugs.Contains(selected)) Graph.SelectedNode = selected.GraphNode;
            if (_vm.SelectedNote is NoteSection selNote && _vm.VisibleNotes.Contains(selNote)) Graph.SelectedNode = selNote.GraphNode;
        }
        else if (e.PropertyName == nameof(MainViewModel.NotedPaths))
        {
            Graph.SetNotedPaths(_vm.NotedPaths);
        }
        else if (e.PropertyName == nameof(MainViewModel.SelectedNote))
        {
            if (_vm.SelectedNote is NoteSection note)
            {
                Graph.SelectedNode = note.GraphNode;
                NoteNoLinksText.Visibility = note.Links.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            else if (Graph.SelectedNode?.Note is not null)
            {
                Graph.SelectedNode = null;
            }
        }
        else if (e.PropertyName == nameof(MainViewModel.HiddenFileTypes))
        {
            Graph.SetHiddenTypes(_vm.HiddenFileTypes);
        }
        else if (e.PropertyName is nameof(MainViewModel.Bugs))
        {
            UpdateBugStatusControls();
        }
    }

    // ------------------------------------------------------------------ notes overlay (CLAUDE.md, read-only)

    void SelectNote(NoteSection note)
    {
        if (_vm.SelectedNode is RepoNode previous) previous.IsTreeSelected = false;
        _vm.SelectNote(note);
    }

    void OpenNoteFile(NoteSection note)
    {
        if (_vm.NoteFullPath(note) is string path && File.Exists(path))
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        else
            _vm.Error = $"\"{note.SourcePath}\" is not in the working tree.";
    }

    void OpenNoteFile_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedNote is NoteSection note) OpenNoteFile(note);
    }

    void NoteShowInGraph_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedNote is not NoteSection note) return;
        CenterTabs.SelectedIndex = 0;
        if (!_vm.ShowNotes) _vm.ShowNotes = true;
        Graph.SelectedNode = note.GraphNode;
        Graph.CenterOn(note.GraphNode, onlyIfOutside: false);
    }

    void NodeNoteSection_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is NoteSection note) SelectNote(note);
    }

    void ShowNoteMenu(NoteSection note)
    {
        SelectNote(note);
        var menu = new ContextMenu { PlacementTarget = Graph, Placement = PlacementMode.MousePoint };
        void Add(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Add("_Open CLAUDE.md", () => OpenNoteFile(note));
        menu.Items.Add(new Separator());
        Add("Copy _title", () => CopyText(note.Title));
        Add("Copy te_xt", () => CopyText(note.Body));
        menu.IsOpen = true;
    }

    // ------------------------------------------------------------------ bug overlay

    void SelectBug(BugEntry bug)
    {
        if (_vm.SelectedNode is RepoNode previous) previous.IsTreeSelected = false;
        _vm.SelectBug(bug);
    }

    void UpdateBugStatusControls()
    {
        BugOpenCheck.IsChecked = _vm.IsBugStatusShown(BugStatus.Open);
        BugFixedCheck.IsChecked = _vm.IsBugStatusShown(BugStatus.Fixed);
        BugIgnoredCheck.IsChecked = _vm.IsBugStatusShown(BugStatus.Ignored);
        BugOpenCheck.Content = $"Open  ({_vm.OpenBugCount})";
        BugFixedCheck.Content = $"Fixed  ({_vm.FixedBugCount})";
        BugIgnoredCheck.Content = $"Ignored  ({_vm.IgnoredBugCount})";
        var shown = new[] { BugStatus.Open, BugStatus.Fixed, BugStatus.Ignored }.Where(_vm.IsBugStatusShown).ToList();
        BugStatusText.Text = shown.Count switch
        {
            0 => "None",
            3 => "All",
            _ => string.Join(", ", shown.Select(s => s == BugStatus.Ignored ? "Ignored" : s.ToString())),
        };
    }

    void BugStatusCheck_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox box || !Enum.TryParse<BugStatus>(box.Tag as string, out var status)) return;
        _vm.SetBugStatusShown(status, box.IsChecked == true);
        // Choosing which bugs to see implies wanting to see them.
        if (box.IsChecked == true) _vm.ShowBugs = true;
        UpdateBugStatusControls();
    }

    void BeginRenameBug(BugEntry bug)
    {
        SelectBug(bug);
        Dispatcher.BeginInvoke(() =>
        {
            BugNameBox.Focus();
            BugNameBox.SelectAll();
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    async void BugRename_Click(object sender, RoutedEventArgs e) => await CommitBugRenameAsync();

    async Task CommitBugRenameAsync()
    {
        if (_vm.SelectedBug is not BugEntry bug) return;
        var name = BugNameBox.Text.Trim();
        if (name.Length == 0)
        {
            BugNameBox.Text = bug.Title;
            return;
        }
        await _vm.RenameBugAsync(bug, name);
        if (_vm.SelectedBug is BugEntry now) BugNameBox.Text = now.Title;
    }

    async void BugNameBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await CommitBugRenameAsync();
        }
        else if (e.Key == Key.Escape && _vm.SelectedBug is BugEntry bug)
        {
            e.Handled = true;
            BugNameBox.Text = bug.Title;
            BugNameBox.SelectAll();
        }
    }

    async Task ToggleBugLinkAsync(BugEntry bug, RepoNode node, bool forceLink = false)
    {
        if (node.IsRoot || node.Bug is not null) return;
        bool linked = bug.ManualLinks.Any(l => l.Path == node.Path);
        if (linked && !forceLink) await _vm.UnlinkBugAsync(bug, node.Path);
        else if (!linked) await _vm.LinkBugAsync(bug, node);
    }

    void BugLinkOpen_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is OverlayLink link && _vm.Root?.Find(link.Path) is RepoNode node)
            _ = SelectNodeAsync(node, SelectionSource.Code);
        else if ((sender as FrameworkElement)?.DataContext is OverlayLink missing)
            _vm.Error = $"\"{missing.Path}\" is not in this version of the repository.";
    }

    async void BugUnlink_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is OverlayLink link && _vm.SelectedBug is BugEntry bug)
            await _vm.UnlinkBugAsync(bug, link.Path);
    }

    void OpenBugFile_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.BugFilePath is string path) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    void BugConfirm_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedBug is BugEntry bug) _ = _vm.SetBugConfirmedAsync(bug, !bug.IsConfirmed);
    }

    void BugShowInGraph_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedBug is not BugEntry bug) return;
        CenterTabs.SelectedIndex = 0;
        if (!_vm.ShowBugs) _vm.ShowBugs = true;
        if (!_vm.IsBugStatusShown(bug.Status))
        {
            _vm.SetBugStatusShown(bug.Status, true);
            UpdateBugStatusControls();
        }
        Graph.SelectedNode = bug.GraphNode;
        Graph.CenterOn(bug.GraphNode, onlyIfOutside: false);
    }

    void ShowBugMenu(BugEntry bug)
    {
        SelectBug(bug);
        var menu = new ContextMenu { PlacementTarget = Graph, Placement = PlacementMode.MousePoint };
        void Add(string header, Action action, string? gesture = null)
        {
            var item = new MenuItem { Header = header, InputGestureText = gesture ?? "" };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Add("_Rename", () => BeginRenameBug(bug), "F2");
        Add("Open _BUGS.md", () => OpenBugFile_Click(this, new RoutedEventArgs()));
        menu.Items.Add(new Separator());
        var confirm = new MenuItem { Header = "_Confirmed", IsChecked = bug.IsConfirmed, ToolTip = "Reproduced: it's a real bug" };
        confirm.Click += (_, _) => _ = _vm.SetBugConfirmedAsync(bug, !bug.IsConfirmed);
        menu.Items.Add(confirm);
        // Each status offers the other two.
        switch (bug.Status)
        {
            case BugStatus.Open:
                Add("_Fix", () => _ = _vm.SetBugStatusAsync(bug, BugStatus.Fixed));
                Add("_Ignore", () => _ = _vm.SetBugStatusAsync(bug, BugStatus.Ignored));
                break;
            case BugStatus.Fixed:
                Add("Re_open", () => _ = _vm.SetBugStatusAsync(bug, BugStatus.Open));
                Add("_Ignore", () => _ = _vm.SetBugStatusAsync(bug, BugStatus.Ignored));
                break;
            default:
                Add("_Open", () => _ = _vm.SetBugStatusAsync(bug, BugStatus.Open));
                Add("_Fix", () => _ = _vm.SetBugStatusAsync(bug, BugStatus.Fixed));
                break;
        }
        menu.Items.Add(new Separator());
        Add("Copy _name", () => CopyText(bug.Title));
        menu.Items.Add(new Separator());
        Add("_Delete…", () => _ = DeleteBugAsync(bug));
        menu.IsOpen = true;
    }

    async Task DeleteBugAsync(BugEntry bug)
    {
        var answer = MessageBox.Show(this, $"Delete \"{bug.Title}\" from BUGS.md?\n\nThe whole entry is removed from the file.",
            "Delete bug", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer == MessageBoxResult.Yes) await _vm.DeleteBugAsync(bug);
    }

    /// <summary>"Link to bug" submenu for a file or folder: checked bugs have it on their Related line.</summary>
    MenuItem? BuildLinkToBugMenu(RepoNode node)
    {
        if (node.IsRoot || !_vm.HasBugFile || _vm.Bugs.Count == 0) return null;
        var parent = new MenuItem { Header = "_Link to bug" };
        var bugs = _vm.VisibleBugs.Count > 0 ? _vm.VisibleBugs : _vm.Bugs.Where(b => b.Status == BugStatus.Open).ToList();
        foreach (var bug in bugs)
        {
            var item = new MenuItem
            {
                Header = bug.DisplayTitle.Replace("_", "__"),
                IsCheckable = false,
                IsChecked = bug.ManualLinks.Any(l => l.Path == node.Path),
                ToolTip = bug.Title,
            };
            item.Click += (_, _) => _ = ToggleBugLinkAsync(bug, node);
            parent.Items.Add(item);
        }
        if (parent.Items.Count == 0) return null;
        return parent;
    }

    // ------------------------------------------------------------------ graph

    void Fit_Click(object sender, RoutedEventArgs e) => Graph.FitToView();

    void FileType_Click(object sender, RoutedEventArgs e) => _vm.ApplyFileTypes();
    void FileTypesAll_Click(object sender, RoutedEventArgs e) => _vm.SetAllFileTypesShown(true);
    void FileTypesNone_Click(object sender, RoutedEventArgs e) => _vm.SetAllFileTypesShown(false);

    void FileType_RightClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not FileTypeItem only) return;
        foreach (var t in _vm.FileTypes) t.IsShown = t == only;
        _vm.ApplyFileTypes();
        e.Handled = true;
    }
    void ExpandChanges_Click(object sender, RoutedEventArgs e) => Graph.ExpandChanged();
    void CollapseAll_Click(object sender, RoutedEventArgs e) => Graph.CollapseAll();

    // The slider's top value means "every name".
    // ------------------------------------------------------------------ File View: Markdown preview and images

    void UpdateFileContent()
    {
        var fv = _vm.FileView;
        bool markdown = fv.Kind == FileViewKind.Markdown;
        bool image = fv.Kind == FileViewKind.Image;
        bool preview = markdown && _vm.Settings.MarkdownPreview;

        MarkdownModeBar.Visibility = markdown ? Visibility.Visible : Visibility.Collapsed;
        MarkdownPreviewButton.IsChecked = _vm.Settings.MarkdownPreview;
        MarkdownSourceButton.IsChecked = !_vm.Settings.MarkdownPreview;
        ImageModeBar.Visibility = image ? Visibility.Visible : Visibility.Collapsed;
        ImageFitButton.IsChecked = _vm.Settings.ImageFit;
        ImageActualButton.IsChecked = !_vm.Settings.ImageFit;

        CodeList.Visibility = preview || image ? Visibility.Collapsed : Visibility.Visible;
        MarkdownViewer.Visibility = preview ? Visibility.Visible : Visibility.Collapsed;
        ImageScroll.Visibility = image ? Visibility.Visible : Visibility.Collapsed;

        if (preview && !ReferenceEquals(_renderedMarkdown, fv.Markdown))
        {
            _renderedMarkdown = fv.Markdown;
            MarkdownViewer.Document = MarkdownRenderer.Render(fv.Markdown ?? "", fv.MarkdownFolder,
                _vm.GetShownFileBytesAsync, OpenMarkdownLink);
        }
        if (!markdown)
        {
            _renderedMarkdown = null;
            MarkdownViewer.Document = null;
        }
        if (image) BuildImagePanes();
        else ImagePanes.Children.Clear();
    }

    string? _renderedMarkdown;

    /// <summary>File View scrolls further per wheel notch than WPF's default (3 lines / 48 px).</summary>
    void FastWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return; // Ctrl+wheel etc. keep their meaning
        var viewer = sender as ScrollViewer ?? FindScrollViewer((DependencyObject)sender);
        if (viewer is null) return;
        double notches = e.Delta / 120.0;
        if (viewer.CanContentScroll && sender == CodeList)
            viewer.ScrollToVerticalOffset(viewer.VerticalOffset - notches * 8); // lines
        else
            viewer.ScrollToVerticalOffset(viewer.VerticalOffset - notches * 180); // pixels
        e.Handled = true;
    }

    static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer sv) return sv;
            if (FindScrollViewer(child) is ScrollViewer found) return found;
        }
        return null;
    }

    void MarkdownMode_Click(object sender, RoutedEventArgs e)
    {
        _vm.Settings.MarkdownPreview = sender == MarkdownPreviewButton;
        UpdateFileContent();
    }

    void ImageMode_Click(object sender, RoutedEventArgs e)
    {
        _vm.Settings.ImageFit = sender == ImageFitButton;
        UpdateFileContent();
    }

    /// <summary>A link in the Markdown preview: web links open in the browser, repository paths are selected.</summary>
    void OpenMarkdownLink(string target)
    {
        if (Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "mailto")
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
            catch (Exception ex) { _vm.Error = ex.Message; }
            return;
        }
        if (_vm.Root?.Find(target.TrimEnd('/')) is RepoNode node) _ = SelectNodeAsync(node, SelectionSource.Code);
        else _vm.Error = $"\"{target}\" is not in this version of the repository.";
    }

    void BuildImagePanes()
    {
        var fv = _vm.FileView;
        bool fit = _vm.Settings.ImageFit;
        ImageScroll.HorizontalScrollBarVisibility = fit ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        ImageScroll.VerticalScrollBarVisibility = fit ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        ImagePanes.Children.Clear();
        bool both = fv.ImageBefore is not null && fv.ImageAfter is not null;
        if (fv.ImageBefore is not null) ImagePanes.Children.Add(ImagePane(fv.ImageBefore, both || fv.ImageAfter is null ? "Before · " + fv.BeforeLabel : null, fit));
        if (fv.ImageAfter is not null) ImagePanes.Children.Add(ImagePane(fv.ImageAfter, both ? "After · " + fv.AfterLabel : null, fit));
    }

    static FrameworkElement ImagePane(byte[] bytes, string? caption, bool fit)
    {
        var bmp = MarkdownRenderer.Decode(bytes);
        var panel = new DockPanel { Margin = new Thickness(16), LastChildFill = true };
        var info = new TextBlock { Margin = new Thickness(0, 0, 0, 8), TextTrimming = TextTrimming.CharacterEllipsis };
        info.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        if (caption is not null) info.Inlines.Add(new System.Windows.Documents.Run(caption + "   ") { FontWeight = FontWeights.SemiBold });
        info.Inlines.Add(new System.Windows.Documents.Run(
            (bmp is null ? "" : $"{bmp.PixelWidth:N0} × {bmp.PixelHeight:N0} px · ") + Format.Size(bytes.LongLength)));
        DockPanel.SetDock(info, Dock.Top);
        panel.Children.Add(info);
        if (bmp is null)
        {
            panel.Children.Add(new TextBlock { Text = "This image can't be shown (unsupported or damaged).", Foreground = Palette.TextMuted });
            return panel;
        }
        var image = new Image { Source = bmp, SnapsToDevicePixels = true };
        if (fit)
        {
            image.Stretch = Stretch.Uniform;
            image.StretchDirection = StretchDirection.DownOnly;
            image.MaxWidth = bmp.PixelWidth;
            image.MaxHeight = bmp.PixelHeight;
        }
        else
        {
            image.Stretch = Stretch.Fill;
            image.Width = bmp.PixelWidth;
            image.Height = bmp.PixelHeight;
        }
        // Fit only ever shrinks; at 100% pixel art stays crisp.
        RenderOptions.SetBitmapScalingMode(image, fit ? BitmapScalingMode.HighQuality : BitmapScalingMode.NearestNeighbor);
        panel.Children.Add(new Border
        {
            Background = Checker, BorderBrush = Palette.Line, BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Child = image,
        });
        return panel;
    }

    static readonly Brush Checker = MakeChecker();

    static Brush MakeChecker()
    {
        var light = new SolidColorBrush(Color.FromRgb(0xE8, 0xEB, 0xEF));
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        var squares = new GeometryGroup();
        squares.Children.Add(new RectangleGeometry(new Rect(0, 0, 8, 8)));
        squares.Children.Add(new RectangleGeometry(new Rect(8, 8, 8, 8)));
        group.Children.Add(new GeometryDrawing(light, null, squares));
        var brush = new DrawingBrush(group) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 16, 16), ViewportUnits = BrushMappingMode.Absolute };
        brush.Freeze();
        return brush;
    }

    // ------------------------------------------------------------------ graph settings panel

    GraphSettingsPanel _graphSettings = null!;
    Slider LabelRadiusSlider => _graphSettings.LabelRadiusSlider;
    TextBlock LabelRadiusText => _graphSettings.LabelRadiusText;

    void SetupGraphSettings()
    {
        var s = _vm.Settings;
        s.GraphAppearance ??= new GraphAppearance();
        s.GraphSettingsSections ??= new HashSet<string>();
        if (_options.GraphSettings)
            foreach (var key in new[] { "display", "forces", "bugs", "notes" }) s.GraphSettingsSections.Add(key);
        _graphSettings = new GraphSettingsPanel(s.GraphAppearance, s.GraphSettingsSections);
        GraphSettingsScroll.Content = _graphSettings;
        Graph.Appearance = s.GraphAppearance;
        ApplyOverlayColors(s.GraphAppearance);
        _graphSettings.Changed += () =>
        {
            var look = _graphSettings.Look;
            _vm.Settings.GraphAppearance = look;
            Graph.Appearance = look;
            ApplyOverlayColors(look);
        };
        _graphSettings.AnimateRequested += () => Graph.Animate();
        LabelRadiusSlider.ValueChanged += LabelRadius_ValueChanged;
        SetGraphSettingsOpen(s.GraphSettingsOpen);
    }

    void SetGraphSettingsOpen(bool open)
    {
        GraphSettingsToggle.IsChecked = open;
        GraphSettingsHost.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        _vm.Settings.GraphSettingsOpen = open;
    }

    void GraphSettingsToggle_Click(object sender, RoutedEventArgs e) => SetGraphSettingsOpen(GraphSettingsToggle.IsChecked == true);

    /// <summary>The toolbar icons, legend and inspector use the chosen bug and note colors too.</summary>
    void ApplyOverlayColors(GraphAppearance look)
    {
        var bug = OverlayColor.Get(look.Bugs.Color, "Red");
        var note = OverlayColor.Get(look.Notes.Color, "Amber");
        Resources["BugBrush"] = bug.Fill;
        Resources["BugDarkBrush"] = bug.Dark;
        Resources["NoteBrush"] = note.Fill;
        Resources["NoteDarkBrush"] = note.Dark;
        Resources["BugLineBrush"] = bug.Line;
        Resources["NoteLineBrush"] = note.Line;
    }

    double? SliderLabelRadius => LabelRadiusSlider.Value >= LabelRadiusSlider.Maximum ? null : LabelRadiusSlider.Value;

    void ApplyLabelRadius()
    {
        var radius = SliderLabelRadius;
        Graph.LabelRadius = radius ?? double.PositiveInfinity;
        LabelRadiusText.Text = radius is double r ? $"{r:0} px" : "All";
    }

    void LabelRadius_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (LabelRadiusText is null || Graph is null) return; // still loading the XAML
        ApplyLabelRadius();
        _vm.Settings.LabelRadius = SliderLabelRadius;
        _vm.SaveWindowSettings();
    }

    void ShowLabels_Click(object sender, RoutedEventArgs e)
    {
        Graph.ShowLabels = ShowLabelsMenu.IsChecked;
        _vm.Settings.ShowGraphLabels = ShowLabelsMenu.IsChecked;
        _vm.SaveWindowSettings();
    }

    void HideGitignore_Click(object sender, RoutedEventArgs e)
    {
        _vm.SetHideGitignoreFiles(HideGitignoreMenu.IsChecked);
        Graph.RefreshNodes();
    }

    void OpenSettingsFile_Click(object sender, RoutedEventArgs e)
    {
        _vm.SaveWindowSettings();
        if (File.Exists(SettingsStore.FilePath)) OpenInExplorer(SettingsStore.FilePath, select: true);
    }

    // ------------------------------------------------------------------ history

    async void HistoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (HistoryList.SelectedItem is CommitInfo commit) await _vm.SelectCommitAsync(commit);
    }

    CommitInfo? SelectedCommit => _vm.SelectedCommit ?? HistoryList.SelectedItem as CommitInfo;

    async void CommitSetCurrent_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedCommit is CommitInfo c) await _vm.SetVersionsAsync(_vm.VersionForCommit(c), _vm.ComparedVersion);
    }

    async void CommitSetCompared_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedCommit is CommitInfo c) await _vm.SetVersionsAsync(_vm.CurrentVersion, _vm.VersionForCommit(c));
    }

    async void CommitCompareParent_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedCommit is CommitInfo c)
        {
            await _vm.CompareWithParentAsync(c);
            CenterTabs.SelectedIndex = 0;
            Graph.ExpandChanged();
        }
    }

    void CommitCopySha_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedCommit is CommitInfo c) Clipboard.SetText(c.Hash);
    }

    async void CommitFiles_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CommitFilesList.SelectedItem is FileChange change && _vm.SelectedCommit is CommitInfo commit)
        {
            CenterTabs.SelectedIndex = 1;
            await _vm.ShowCommitFileAsync(commit, change);
        }
    }

    // ------------------------------------------------------------------ directory filter

    void Filter_Changed(object sender, RoutedEventArgs e) =>
        _vm.SetFilter(FilterBox.Text, ChangesOnlyToggle.IsChecked == true);

    // ------------------------------------------------------------------ inspector actions

    void InspectorToggleGraph_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedNode is not RepoNode node) return;
        Graph.Toggle(node);
        CenterTabs.SelectedIndex = 0;
    }

    void InspectorViewFile_Click(object sender, RoutedEventArgs e) => CenterTabs.SelectedIndex = 1;

    void InspectorOpen_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedNode is RepoNode node) OpenNode(node);
    }

    void InspectorExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedNode is RepoNode node) ShowNodeInExplorer(node);
    }

    /// <summary>Path relative to the repository folder, e.g. src\App.xaml (empty for the root).</summary>
    static string RelativePath(RepoNode node) => node.Path.Replace('/', '\\');

    string? FullPath(RepoNode node) =>
        _vm.Repo is null ? null : node.IsRoot ? _vm.Repo.Root : Path.Combine(_vm.Repo.Root, RelativePath(node));

    bool ExistsOnDisk(RepoNode node) => FullPath(node) is string p && (File.Exists(p) || Directory.Exists(p));

    void OpenNode(RepoNode node)
    {
        if (FullPath(node) is not string path) return;
        if (!ExistsOnDisk(node))
        {
            _vm.Error = $"\"{RelativePath(node)}\" does not exist in the working tree.";
            return;
        }
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    void ShowNodeInExplorer(RepoNode node)
    {
        if (FullPath(node) is not string path) return;
        if (ExistsOnDisk(node)) OpenInExplorer(path, select: !node.IsRoot);
        else
        {
            // Not on disk (deleted, or only in another version): open the nearest folder that exists.
            for (var p = node.Parent; p is not null; p = p.Parent)
                if (ExistsOnDisk(p)) { OpenInExplorer(FullPath(p)!, select: false); return; }
        }
    }

    void CopyText(string text)
    {
        try { Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.COMException) { _vm.Error = "The clipboard is busy; try again."; }
    }

    void ShowNodeMenu(RepoNode node)
    {
        var menu = new ContextMenu { PlacementTarget = Graph, Placement = PlacementMode.MousePoint };

        void Add(string header, Action action, bool enabled = true, string? gesture = null)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled, InputGestureText = gesture ?? "" };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        Add("_View", () => CenterTabs.SelectedIndex = 1);
        Add("_Open", () => OpenNode(node), ExistsOnDisk(node));
        Add("Show in _Explorer", () => ShowNodeInExplorer(node));
        menu.Items.Add(new Separator());
        Add("Copy _path", () => CopyText(RelativePath(node)), !node.IsRoot);
        Add("Copy _file path", () => { if (FullPath(node) is string p) CopyText(p); });
        menu.Items.Add(new Separator());
        Add("_Hide", () => HideNode(node), !node.IsRoot);
        if (BuildLinkToBugMenu(node) is MenuItem linkMenu)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(linkMenu);
        }

        menu.IsOpen = true;
    }

    void HideNode(RepoNode node)
    {
        Graph.Hide(node);
        // Clear the selection so that clicking the node in the directory selects it again (and shows it).
        var selected = _vm.SelectedNode;
        if (selected is not null && (selected == node || selected.Ancestors().Contains(node)))
        {
            selected.IsTreeSelected = false;
            _vm.ClearSelection();
        }
    }

    static void OpenInExplorer(string path, bool select)
    {
        var args = select ? $"/select,\"{path}\"" : $"\"{path}\"";
        Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
    }

    // ------------------------------------------------------------------ snapshot mode (automated checks)

    /// <summary>Renders a version picker (step 1, or step 2 for <paramref name="branch"/>) to &lt;snapshot&gt;-picker.png.</summary>
    async Task SnapshotPickerAsync(string branch)
    {
        var picker = new VersionPicker { Header = "Show the repository at", Versions = _vm.Versions, LoadCommits = _vm.GetBranchCommitsAsync };
        var frame = new Border { Width = 340, Height = 480, Background = Brushes.White, Child = picker };
        var host = new Window
        {
            Content = frame, SizeToContent = SizeToContent.WidthAndHeight, WindowStyle = WindowStyle.None,
            ShowActivated = false, ShowInTaskbar = false, Left = -20000, Top = 0,
        };
        host.Show();
        picker.Reset(_vm.CurrentVersion);
        var target = _vm.Versions.FirstOrDefault(v => v.HasHistory && v.Name == branch);
        if (target is not null) await picker.ShowBranchAsync(target);
        await Task.Delay(500);
        host.UpdateLayout();
        var bmp = new RenderTargetBitmap((int)frame.ActualWidth, (int)frame.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(frame);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        await using (var fs = File.Create(Path.ChangeExtension(_options.SnapshotPath!, null) + "-picker.png")) encoder.Save(fs);
        host.Close();
    }

    async Task RunSnapshotAsync()
    {
        try
        {
            VersionRef? Find(IEnumerable<VersionRef> list, string? name)
            {
                if (name is null) return null;
                var v = list.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase) || x.Ref == name);
                if (v is not null) return v;
                var commit = _vm.Commits.FirstOrDefault(c => c.Hash.StartsWith(name, StringComparison.OrdinalIgnoreCase));
                return commit is null ? null : _vm.VersionForCommit(commit);
            }
            var current = Find(_vm.Versions, _options.Current) ?? _vm.CurrentVersion;
            var compared = Find(_vm.ComparedVersions, _options.Compare) ?? _vm.ComparedVersion;
            await _vm.SetVersionsAsync(current, compared);

            if (_options.HideTypes is string types)
            {
                var set = types.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                foreach (var t in _vm.FileTypes) t.IsShown = !set.Contains(t.Extension, StringComparer.OrdinalIgnoreCase);
                _vm.ApplyFileTypes();
            }
            if (_options.Expand == "all") Graph.ExpandAll();
            else if (_options.Expand == "changes") Graph.ExpandChanged();
            foreach (var hide in _options.Hide)
                if (_vm.Root?.Find(hide) is RepoNode hidden) HideNode(hidden);

            if (_options.SelectPath is string sel && _vm.Root?.Find(sel) is RepoNode node)
                await SelectNodeAsync(node, SelectionSource.Code);

            if (_options.Bugs is string bugStatuses)
            {
                foreach (var status in Enum.GetValues<BugStatus>())
                    _vm.SetBugStatusShown(status, bugStatuses.Contains(status.ToString(), StringComparison.OrdinalIgnoreCase));
                _vm.ShowBugs = true;
                UpdateBugStatusControls();
            }
            if (_options.Notes)
            {
                _vm.ShowNotes = true;
                if (_options.NoteIndex is int ni && ni < _vm.Notes.Count) SelectNote(_vm.Notes[ni]);
            }
            if (_options.BugIndex is int bi && bi < _vm.Bugs.Count)
            {
                var title = _vm.Bugs[bi].Title;
                SelectBug(_vm.Bugs[bi]);
                if (_options.RenameBug is string newName)
                {
                    BugNameBox.Text = newName;
                    await CommitBugRenameAsync();
                    title = newName;
                }
                // The bug picked by --bug, found again after each edit re-reads BUGS.md.
                var picked = _vm.SelectedBug;
                BugEntry Current() => (picked is null ? null : MainViewModel.FindBug(_vm.Bugs, title, picked.DisplayBody, picked.SameTitleIndex))
                                      ?? _vm.Bugs.First(b => b.Title == title);
                if (_options.LinkBug is string linkPath && _vm.Root?.Find(linkPath) is RepoNode linkNode)
                    await ToggleBugLinkAsync(Current(), linkNode, forceLink: true);
                if (_options.UnlinkBug is string unlinkPath)
                    await _vm.UnlinkBugAsync(Current(), unlinkPath);
                if (_options.ConfirmBug is string confirmValue)
                    await _vm.SetBugConfirmedAsync(Current(), confirmValue is not ("off" or "no" or "false" or "0"));
                if (_options.BugStatus is string statusName && Enum.TryParse<BugStatus>(statusName, true, out var newStatus))
                    await _vm.SetBugStatusAsync(Current(), newStatus);
                if (_options.DeleteBug)
                {
                    await _vm.DeleteBugAsync(Current());
                    title = "";
                }
                if (_vm.SelectedBug is null && _vm.Bugs.Any(b => b.Title == title)) SelectBug(Current());
            }

            if (_options.LeftTab == "history") LeftTabs.SelectedIndex = 1;
            if (_options.CommitIndex is int ci && ci < _vm.Commits.Count)
            {
                LeftTabs.SelectedIndex = 1;
                HistoryList.SelectedIndex = ci;
            }
            if (_options.CenterTab == "file") CenterTabs.SelectedIndex = 1;
            if (_options.Picker is string pickerBranch) await SnapshotPickerAsync(pickerBranch);

            if (_options.Appearance.Count > 0)
            {
                var look = _graphSettings.Look;
                foreach (var (key, value) in _options.Appearance) look.Set(key, value);
                _graphSettings.Load(look);
                Graph.Appearance = look;
                ApplyOverlayColors(look);
            }
            if (_options.Animate) Graph.Animate();
            await Task.Delay(3500);
            if (_options.Fit)
            {
                Graph.FitToView();
                await Task.Delay(1200);
            }
            if (_options.LabelRadius is double labelRadius) LabelRadiusSlider.Value = labelRadius;
            if (_options.GraphSettings)
            {
                GraphSettingsScroll.MaxHeight = _options.Height;
                SetGraphSettingsOpen(true);
            }
            if (_options.SaveState is string saveFile && CaptureState() is RepoState captured)
                RepoStateStore.Save(saveFile, captured);
            if (_options.Cursor is Point cursor) Graph.SimulateCursor(cursor);
            UpdateLayout();
            var bmp = new RenderTargetBitmap((int)RootGrid.ActualWidth, (int)RootGrid.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(RootGrid);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            await using (var fs = File.Create(_options.SnapshotPath!)) encoder.Save(fs);
        }
        catch (Exception ex)
        {
            await File.WriteAllTextAsync(_options.SnapshotPath + ".error.txt", ex.ToString());
        }
        Application.Current.Shutdown();
    }
}
