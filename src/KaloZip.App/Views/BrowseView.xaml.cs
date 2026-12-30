using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using KaloZip.App.ViewModels;

namespace KaloZip.App.Views;

/// <summary>
/// Code-behind for the Browse view. It only translates view events (selection, double-click,
/// scrolling, keyboard focus) into calls on <see cref="BrowseViewModel"/>.
/// </summary>
public partial class BrowseView : UserControl
{
    private const double ScrollBarWidth = 12;

    private BrowseViewModel? _viewModel;
    private ScrollViewer? _listScrollViewer;
    private Point _dragStartPoint;
    private Point _treeDragStartPoint;

    /// <summary>True while a drag-out operation started inside BrowseView is active (shared with MainWindow).</summary>
    internal static bool IsDraggingOut { get; private set; }

    public BrowseView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.FocusSearchRequested -= OnFocusSearchRequested;
            _viewModel.TreeSelectionSynced -= OnTreeSelectionSynced;
            _viewModel.ToolbarSettingsChanged -= OnToolbarSettingsChanged;
        }

        _viewModel = e.NewValue as BrowseViewModel;
        if (_viewModel is not null)
        {
            _viewModel.FocusSearchRequested += OnFocusSearchRequested;
            _viewModel.TreeSelectionSynced += OnTreeSelectionSynced;
            _viewModel.ToolbarSettingsChanged += OnToolbarSettingsChanged;
            if (_viewModel.CurrentTreeSelection is { } selected)
            {
                // The view model may have picked its tree node before this view existed.
                ScrollTreeTo(selected, 0, 40);
            }
        }
    }

    private void OnTreeSelectionSynced(object? sender, TreeNode node)
    {
        ScrollTreeTo(node, 0, 40);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AttachScrollTracking();
        Dispatcher.BeginInvoke(new Action(UpdateHeaderOffset), DispatcherPriority.Loaded);
        if (_viewModel?.CurrentTreeSelection is { } selected)
        {
            ScrollTreeTo(selected, 0, 40);
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.FocusSearchRequested -= OnFocusSearchRequested;
            _viewModel.TreeSelectionSynced -= OnTreeSelectionSynced;
            _viewModel.ToolbarSettingsChanged -= OnToolbarSettingsChanged;
        }
    }

    private void OnToolbarSettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() => UpdateToolbarLabels(ToolbarBorder.ActualWidth)), DispatcherPriority.Loaded);
    }

    private void OnFocusSearchRequested(object? sender, EventArgs e)
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    // ---------------------------------------------------------------------
    // Header alignment: keep the column headers lined up with the rows when
    // the list's vertical scroll bar appears or disappears.
    // ---------------------------------------------------------------------

    private void AttachScrollTracking()
    {
        if (_listScrollViewer is null)
        {
            _listScrollViewer = FindDescendant<ScrollViewer>(RowList);
            if (_listScrollViewer is not null)
            {
                _listScrollViewer.ScrollChanged += (_, _) => UpdateHeaderOffset();
            }
        }

        UpdateHeaderOffset();
    }

    private void OnToolbarSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateToolbarLabels(e.NewSize.Width);
    }

    private void UpdateToolbarLabels(double totalWidth)
    {
        if (totalWidth <= 0)
        {
            return;
        }

        var available = totalWidth - ToolbarBorder.Padding.Left - ToolbarBorder.Padding.Right - 14;
        var infinite = new Size(double.PositiveInfinity, double.PositiveInfinity);

        // Try showing all labels first, then measure actual rendered widths of visible buttons.
        AboutLabel.Visibility = Visibility.Visible;
        SettingsLabel.Visibility = Visibility.Visible;
        ToolsLabel.Visibility = Visibility.Visible;
        CommentLabel.Visibility = Visibility.Visible;
        if (Fits(infinite, available))
        {
            return;
        }

        // Collapse About label to icon-only first.
        AboutLabel.Visibility = Visibility.Collapsed;
        if (Fits(infinite, available))
        {
            return;
        }

        // Next collapse Settings label to icon-only.
        SettingsLabel.Visibility = Visibility.Collapsed;
        if (Fits(infinite, available))
        {
            return;
        }

        // Next collapse Tools label to icon-only.
        ToolsLabel.Visibility = Visibility.Collapsed;
        if (Fits(infinite, available))
        {
            return;
        }

        // Finally collapse Comment label to icon-only as well.
        CommentLabel.Visibility = Visibility.Collapsed;
    }

    private bool Fits(Size infinite, double available)
    {
        LeftToolbarPanel.Measure(infinite);
        RightToolbarPanel.Measure(infinite);
        return LeftToolbarPanel.DesiredSize.Width + RightToolbarPanel.DesiredSize.Width <= available;
    }

    private void OnRowListSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged)
        {
            AttachScrollTracking();
        }

        UpdateHeaderOffset();
    }

    private void UpdateHeaderOffset()
    {
        var scrollBarVisible = _listScrollViewer?.ComputedVerticalScrollBarVisibility == Visibility.Visible;
        var right = 4 + (scrollBarVisible ? ScrollBarWidth : 0);
        if (Math.Abs(HeaderGrid.Margin.Right - right) > 0.1)
        {
            HeaderGrid.Margin = new Thickness(4, 0, right, 0);
        }
    }

    // ---------------------------------------------------------------------
    // List events
    // ---------------------------------------------------------------------

    private void OnListSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        var selected = new List<EntryRow>(RowList.SelectedItems.Count);
        foreach (var item in RowList.SelectedItems)
        {
            if (item is EntryRow row)
            {
                selected.Add(row);
            }
        }

        _viewModel.UpdateSelection(selected);
    }

    private void OnRowPreviewRightClick(object sender, MouseButtonEventArgs e)
    {
        // Right-clicking an unselected row selects it first so the context menu acts on what was clicked.
        if (sender is ListBoxItem item && !item.IsSelected)
        {
            RowList.SelectedItems.Clear();
            item.IsSelected = true;
        }
    }

    private async void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel is null || e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        if (sender is ListBoxItem { DataContext: EntryRow row })
        {
            e.Handled = true;
            await _viewModel.ActivateRowAsync(row);
        }
    }

    private async void OnListPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        if (e.Key == Key.Enter && RowList.SelectedItem is EntryRow row)
        {
            e.Handled = true;
            await _viewModel.ActivateRowAsync(row);
        }
    }

    // ---------------------------------------------------------------------
    // Drag & drop (in: add/open/create; out: extract to Explorer / Desktop)
    // ---------------------------------------------------------------------

    private void OnRowListPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            _dragStartPoint = e.GetPosition(RowList);
        }
    }

    private async void OnRowListMouseMove(object sender, MouseEventArgs e)
    {
        if (_viewModel is null || IsDraggingOut || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var current = e.GetPosition(RowList);
        if (Math.Abs(current.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(current.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        // Only initiate drag-out when the pointer started on a selected row (not the scrollbar).
        if (FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) is null)
        {
            return;
        }

        var rows = new List<EntryRow>(RowList.SelectedItems.Count);
        foreach (var item in RowList.SelectedItems)
        {
            if (item is EntryRow row)
            {
                rows.Add(row);
            }
        }

        if (rows.Count == 0)
        {
            return;
        }

        IsDraggingOut = true;
        try
        {
            var paths = await _viewModel.PrepareDragOutPathsAsync(rows);
            if (paths.Length > 0)
            {
                var data = new DataObject(DataFormats.FileDrop, paths);
                DragDrop.DoDragDrop(RowList, data, DragDropEffects.Copy);
            }
        }
        finally
        {
            IsDraggingOut = false;
        }
    }

    private void OnBrowseDragEnter(object sender, DragEventArgs e)
    {
        if (IsDraggingOut)
        {
            DropOverlay.Visibility = Visibility.Collapsed;
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return;
        }

        DropOverlayText.Text = _viewModel?.DropOverlayMessage ?? "Drop files here";
        DropOverlay.Visibility = Visibility.Visible;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    private void OnBrowseDragOver(object sender, DragEventArgs e)
    {
        if (IsDraggingOut)
        {
            DropOverlay.Visibility = Visibility.Collapsed;
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnBrowseDragLeave(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
    }

    private async void OnBrowseDrop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        if (IsDraggingOut)
        {
            e.Handled = true;
            return;
        }

        if (_viewModel is null)
        {
            return;
        }

        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
        {
            e.Handled = true;
            await _viewModel.HandleExternalDropAsync(paths);
        }
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    // ---------------------------------------------------------------------
    // Tree events
    // ---------------------------------------------------------------------

    private void OnTreeSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (_viewModel is not null && e.NewValue is TreeNode node)
        {
            _viewModel.HandleTreeSelection(node);
            ScrollTreeTo(node, 0, 2);
        }
    }

    private void OnTreePreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            _treeDragStartPoint = e.GetPosition(FolderTree);
        }
    }

    private async void OnTreeMouseMove(object sender, MouseEventArgs e)
    {
        if (_viewModel is null || IsDraggingOut || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var current = e.GetPosition(FolderTree);
        if (Math.Abs(current.X - _treeDragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(current.Y - _treeDragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var item = FindAncestor<TreeViewItem>(e.OriginalSource as DependencyObject);
        if (item?.DataContext is not TreeNode node || node.IsPlaceholder)
        {
            return;
        }

        IsDraggingOut = true;
        try
        {
            var paths = await _viewModel.PrepareTreeDragOutPathsAsync(node);
            if (paths.Length > 0)
            {
                DragDrop.DoDragDrop(FolderTree, new DataObject(DataFormats.FileDrop, paths), DragDropEffects.Copy);
            }
        }
        finally
        {
            IsDraggingOut = false;
        }
    }

    private void OnTreeDragOver(object sender, DragEventArgs e)
    {
        if (IsDraggingOut)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnTreeDrop(object sender, DragEventArgs e)
    {
        if (IsDraggingOut)
        {
            e.Handled = true;
            return;
        }

        if (_viewModel is null)
        {
            return;
        }

        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
        {
            var item = FindAncestor<TreeViewItem>(e.OriginalSource as DependencyObject);
            var targetNode = item?.DataContext as TreeNode;
            e.Handled = true;
            await _viewModel.HandleTreeDropAsync(targetNode, paths);
        }
    }

    /// <summary>
    /// Scrolls the folder tree so the selected node is visible (e.g. after opening a deep folder).
    /// Containers for freshly expanded nodes only exist after a layout pass, so this retries at low priority.
    /// </summary>
    private void ScrollTreeTo(TreeNode node, int attempt, int maxAttempts)
    {
        Dispatcher.BeginInvoke(
            new Action(() =>
            {
                ItemsControl parent = FolderTree;
                var chain = new List<TreeNode>();
                for (var current = node; current is not null; current = current.Parent)
                {
                    chain.Add(current);
                }

                chain.Reverse();
                foreach (var step in chain)
                {
                    if (parent.ItemContainerGenerator.ContainerFromItem(step) is not TreeViewItem container)
                    {
                        if (attempt < maxAttempts)
                        {
                            ScrollTreeTo(node, attempt + 1, maxAttempts);
                        }

                        return;
                    }

                    if (ReferenceEquals(step, node))
                    {
                        container.BringIntoView();
                        return;
                    }

                    parent = container;
                }
            }),
            attempt == 0 ? DispatcherPriority.Loaded : DispatcherPriority.ContextIdle);
    }

    // ---------------------------------------------------------------------
    // Address + search boxes
    // ---------------------------------------------------------------------

    private void OnAddressKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (_viewModel?.GoToAddressCommand.CanExecute(null) == true)
            {
                _viewModel.GoToAddressCommand.Execute(null);
            }
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            _viewModel?.ResetAddress();
            Keyboard.ClearFocus();
        }
    }

    private void OnAddressLostFocus(object sender, RoutedEventArgs e)
    {
        _viewModel?.ResetAddress();
    }

    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (_viewModel is null)
            {
                return;
            }

            if (_viewModel.SearchText.Length > 0)
            {
                _viewModel.SearchText = "";
            }
            else
            {
                RowList.Focus();
            }
        }
    }

    // ---------------------------------------------------------------------

    private static T? FindDescendant<T>(DependencyObject root)
        where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                return match;
            }

            var nested = FindDescendant<T>(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }
}
