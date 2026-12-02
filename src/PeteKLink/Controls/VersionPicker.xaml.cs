using System.Collections;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using PeteKLink.Models;

namespace PeteKLink.Controls;

/// <summary>
/// Two-step version picker: choose a branch (or tag / remote branch), then a commit in its history.
/// The working tree, HEAD and "None" are picked directly.
/// </summary>
public partial class VersionPicker : UserControl
{
    ICollectionView? _refView;
    ICollectionView? _commitView;
    VersionRef? _branch;
    VersionRef? _selected;
    int _loadGen;

    public VersionPicker() => InitializeComponent();

    /// <summary>Raised when a version is chosen directly (working tree, HEAD, none, or a branch's latest commit).</summary>
    public event Action<VersionRef>? RefPicked;

    /// <summary>Raised when a commit is chosen from a branch's history.</summary>
    public event Action<CommitInfo, VersionRef>? CommitPicked;

    /// <summary>Loads the history of a branch, tag or remote branch.</summary>
    public Func<VersionRef, Task<List<CommitInfo>>>? LoadCommits { get; set; }

    public string Header
    {
        get => HeaderText.Text;
        set => HeaderText.Text = value;
    }

    public IEnumerable? Versions
    {
        set
        {
            _refView = value is null ? null : new CollectionViewSource { Source = value }.View;
            if (_refView is not null)
            {
                _refView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(VersionRef.Group)));
                _refView.Filter = FilterRef;
            }
            RefList.ItemsSource = _refView;
        }
    }

    /// <summary>Shows step 1 with the given version highlighted. Call when the popup opens.</summary>
    public void Reset(VersionRef? selected)
    {
        _loadGen++;
        _branch = null;
        _selected = selected;
        CommitPanel.Visibility = Visibility.Collapsed;
        RefPanel.Visibility = Visibility.Visible;
        RefFilter.Text = "";
        CommitFilter.Text = "";
        _refView?.Refresh();
        RefList.SelectedItem = selected;
        if (selected is not null) RefList.ScrollIntoView(selected);
        Dispatcher.BeginInvoke(() => RefFilter.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>Shows step 2: the history of <paramref name="branch"/>.</summary>
    public async Task ShowBranchAsync(VersionRef branch)
    {
        int gen = ++_loadGen;
        _branch = branch;
        RefPanel.Visibility = Visibility.Collapsed;
        CommitPanel.Visibility = Visibility.Visible;
        BranchText.Text = branch.Name;
        CommitCountText.Text = "Loading history…";
        CommitFilter.Text = "";
        CommitList.ItemsSource = null;

        var commits = LoadCommits is null ? new List<CommitInfo>() : await LoadCommits(branch);
        if (gen != _loadGen) return;

        var items = new List<object> { new VersionRef(VersionKind.Commit, branch.Ref, $"Latest on {branch.Name}", "Follows the branch: always its newest commit") };
        items.AddRange(commits);
        _commitView = new CollectionViewSource { Source = items }.View;
        _commitView.Filter = FilterCommit;
        CommitList.ItemsSource = _commitView;
        var current = commits.FirstOrDefault(c => c.Hash == _selected?.Ref);
        if (current is not null)
        {
            CommitList.SelectedItem = current;
            CommitList.ScrollIntoView(current);
        }
        else if (branch.Equals(_selected))
        {
            CommitList.SelectedIndex = 0;
        }
        CommitCountText.Text = commits.Count == 1 ? "1 commit" : $"{commits.Count:N0} commits";
        CommitFilter.Focus();
    }

    bool FilterRef(object o)
    {
        if (o is not VersionRef v || v.Kind == VersionKind.Commit) return false;
        var text = RefFilter.Text.Trim();
        return text.Length == 0
               || v.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
               || v.Detail.Contains(text, StringComparison.OrdinalIgnoreCase);
    }

    bool FilterCommit(object o)
    {
        var text = CommitFilter.Text.Trim();
        if (text.Length == 0) return true;
        return o is CommitInfo c
               && (c.Subject.Contains(text, StringComparison.OrdinalIgnoreCase)
                   || c.Hash.StartsWith(text, StringComparison.OrdinalIgnoreCase)
                   || c.Author.Contains(text, StringComparison.OrdinalIgnoreCase));
    }

    void RefFilter_TextChanged(object sender, TextChangedEventArgs e) => _refView?.Refresh();
    void CommitFilter_TextChanged(object sender, TextChangedEventArgs e) => _commitView?.Refresh();

    void Back_Click(object sender, RoutedEventArgs e)
    {
        // Back to step 1 with the branch we came from highlighted (the current selection is kept for step 2).
        var cameFrom = _branch;
        Reset(_selected);
        if (cameFrom is not null)
        {
            RefList.SelectedItem = cameFrom;
            RefList.ScrollIntoView(cameFrom);
        }
    }

    void Item_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem item) Pick(item.DataContext);
    }

    void Item_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is ListBoxItem item)
        {
            Pick(item.DataContext);
            e.Handled = true;
        }
    }

    void Pick(object? item)
    {
        switch (item)
        {
            case VersionRef v when RefPanel.Visibility == Visibility.Visible && v.HasHistory:
                _ = ShowBranchAsync(v);
                break;
            case VersionRef v:
                // In step 2 the only VersionRef row is "Latest on <branch>": pick the branch itself.
                RefPicked?.Invoke(CommitPanel.Visibility == Visibility.Visible && _branch is not null ? _branch : v);
                break;
            case CommitInfo c when _branch is not null:
                CommitPicked?.Invoke(c, _branch);
                break;
        }
    }
}
