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
    readonly ICollectionView _currentVersionsView;
    readonly ICollectionView _comparedVersionsView;
    bool _syncing;

    enum SelectionSource { Code, Graph, Tree }

    public MainWindow(MainViewModel vm, StartupOptions options)
    {
        _vm = vm;
        _options = options;
        InitializeComponent();
        DataContext = vm;
        Icon = CreateAppIcon();

        _currentVersionsView = CreateVersionView(vm.Versions, CurrentVersionFilter);
        _comparedVersionsView = CreateVersionView(vm.ComparedVersions, ComparedVersionFilter);
        CurrentVersionList.ItemsSource = _currentVersionsView;
        ComparedVersionList.ItemsSource = _comparedVersionsView;

        Graph.ShowLabels = vm.Settings.ShowGraphLabels;
        ShowLabelsMenu.IsChecked = vm.Settings.ShowGraphLabels;
        Graph.NodeClicked += (_, node) => _ = SelectNodeAsync(node, SelectionSource.Graph);
        Graph.NodeActivated += (_, node) =>
        {
            _ = SelectNodeAsync(node, SelectionSource.Graph);
            CenterTabs.SelectedIndex = 1;
        };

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
        await _vm.InitializeAsync(_options.RepoPath);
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
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        s.WindowLeft = bounds.Left;
        s.WindowTop = bounds.Top;
        s.WindowWidth = bounds.Width;
        s.WindowHeight = bounds.Height;
        s.WindowMaximized = WindowState == WindowState.Maximized;
        _vm.SaveWindowSettings();
    }

    static ImageSource CreateAppIcon()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRoundedRectangle(Palette.Accent, null, new Rect(0, 0, 64, 64), 12, 12);
            var text = new FormattedText("PK", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), 30, Brushes.White, 1.0);
            dc.DrawText(text, new Point((64 - text.Width) / 2, (64 - text.Height) / 2));
        }
        var bmp = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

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
        await _vm.OpenRepoAsync(dialog.FolderName);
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
        if (entry != _vm.CurrentRepo) await _vm.OpenRepoAsync(entry.Path);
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

    // ------------------------------------------------------------------ versions

    static ICollectionView CreateVersionView(object source, TextBox filterBox)
    {
        var view = new CollectionViewSource { Source = source }.View;
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(VersionRef.Group)));
        view.Filter = o =>
        {
            var text = filterBox.Text.Trim();
            return text.Length == 0 || o is VersionRef v &&
                (v.Name.Contains(text, StringComparison.OrdinalIgnoreCase) || v.Detail.Contains(text, StringComparison.OrdinalIgnoreCase));
        };
        return view;
    }

    void VersionDropdown_Opened(object? sender, EventArgs e)
    {
        if (sender == CurrentVersionDropdown)
        {
            CurrentVersionFilter.Text = "";
            CurrentVersionList.SelectedItem = _vm.CurrentVersion;
            CurrentVersionList.ScrollIntoView(_vm.CurrentVersion);
            CurrentVersionFilter.Focus();
        }
        else
        {
            ComparedVersionFilter.Text = "";
            ComparedVersionList.SelectedItem = _vm.ComparedVersion;
            ComparedVersionList.ScrollIntoView(_vm.ComparedVersion);
            ComparedVersionFilter.Focus();
        }
    }

    void VersionFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender == CurrentVersionFilter) _currentVersionsView.Refresh();
        else _comparedVersionsView.Refresh();
    }

    async void CurrentVersionItem_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBoxItem { DataContext: VersionRef v }) return;
        CurrentVersionDropdown.IsOpen = false;
        await _vm.SetVersionsAsync(v, _vm.ComparedVersion);
    }

    async void ComparedVersionItem_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBoxItem { DataContext: VersionRef v }) return;
        ComparedVersionDropdown.IsOpen = false;
        await _vm.SetVersionsAsync(_vm.CurrentVersion, v);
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
            Graph.SelectedNode = null;
        }
    }

    // ------------------------------------------------------------------ graph

    void Fit_Click(object sender, RoutedEventArgs e) => Graph.FitToView();
    void ExpandChanges_Click(object sender, RoutedEventArgs e) => Graph.ExpandChanged();
    void CollapseAll_Click(object sender, RoutedEventArgs e) => Graph.CollapseAll();

    void ShowLabels_Click(object sender, RoutedEventArgs e)
    {
        Graph.ShowLabels = ShowLabelsMenu.IsChecked;
        _vm.Settings.ShowGraphLabels = ShowLabelsMenu.IsChecked;
        _vm.SaveWindowSettings();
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
        if (NodeFullPath() is not string path) return;
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            _vm.Error = "This item does not exist in the working tree.";
            return;
        }
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    void InspectorExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (NodeFullPath() is not string path) return;
        if (File.Exists(path) || Directory.Exists(path)) OpenInExplorer(path, select: true);
        else if (_vm.SelectedNode?.Parent is RepoNode parent && _vm.Repo is not null)
            OpenInExplorer(Path.Combine(_vm.Repo.Root, parent.Path.Replace('/', '\\')), select: false);
    }

    string? NodeFullPath() =>
        _vm.Repo is null || _vm.SelectedNode is null
            ? null
            : Path.Combine(_vm.Repo.Root, _vm.SelectedNode.Path.Replace('/', '\\'));

    static void OpenInExplorer(string path, bool select)
    {
        var args = select ? $"/select,\"{path}\"" : $"\"{path}\"";
        Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
    }

    // ------------------------------------------------------------------ snapshot mode (automated checks)

    async Task RunSnapshotAsync()
    {
        try
        {
            if (_options.Compare is string compare)
            {
                var v = _vm.ComparedVersions.FirstOrDefault(x =>
                    string.Equals(x.Name, compare, StringComparison.OrdinalIgnoreCase) || x.Ref == compare);
                if (v is not null) await _vm.SetVersionsAsync(_vm.CurrentVersion, v);
            }
            if (_options.Expand == "all") Graph.ExpandAll();
            else if (_options.Expand == "changes") Graph.ExpandChanged();

            if (_options.SelectPath is string sel && _vm.Root?.Find(sel) is RepoNode node)
                await SelectNodeAsync(node, SelectionSource.Code);

            if (_options.LeftTab == "history") LeftTabs.SelectedIndex = 1;
            if (_options.CommitIndex is int ci && ci < _vm.Commits.Count)
            {
                LeftTabs.SelectedIndex = 1;
                HistoryList.SelectedIndex = ci;
            }
            if (_options.CenterTab == "file") CenterTabs.SelectedIndex = 1;

            await Task.Delay(3500);
            if (_options.Fit)
            {
                Graph.FitToView();
                await Task.Delay(1200);
            }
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
