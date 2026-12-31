using System.Collections.ObjectModel;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using KaloZip.App.Infrastructure;
using KaloZip.App.Services;
using KaloZip.App.Views;
using KaloZip.Core;
using KaloZip.Core.Models;

namespace KaloZip.App.ViewModels;

/// <summary>
/// Backs the Browse view: navigation history, folder tree, details list (sorting, search),
/// comment pane, status bar and every archive / file operation reachable from the toolbar.
/// </summary>
public sealed class BrowseViewModel : ObservableObject
{
    private enum SortColumn
    {
        Name,
        Size,
        Packed,
        Type,
        Modified,
        Crc,
        Ratio,
        Attributes,
    }

    private sealed record NavState(bool IsArchive, string Location);

    private readonly MainViewModel _shell;
    private readonly SettingsService _settings;
    private readonly DialogService _dialogs;
    private readonly ArchiveService _archive = new();
    private readonly List<NavState> _history = new();
    private readonly List<System.Windows.Input.ICommand> _watchedCommands = new();
    private int _historyIndex = -1;

    // Session state
    private ArchiveListing? _listing;
    private ArchiveFolder? _archiveRoot;
    private ArchiveFolder? _currentArchiveFolder;
    private string? _archivePath;
    private string? _password;
    private string _location = "";
    private bool _isArchiveMode;
    private bool _syncingTree;
    private string? _folderError;
    private NavState? _upTarget;

    // Rows
    private List<EntryRow> _allRows = new();
    private IReadOnlyList<EntryRow> _selectedRows = Array.Empty<EntryRow>();
    private EntryRow? _primarySelection;
    private ObservableCollection<EntryRow> _items = new();
    private ObservableCollection<TreeNode> _treeRoots = new();
    private SortColumn _sortColumn = SortColumn.Name;
    private bool _sortAscending = true;

    // Display text
    private string _searchText = "";
    private string _addressText = "";
    private string _itemsText = "";
    private string _sizeText = "";
    private string _selectionText = "";
    private string _emptyTitle = "";
    private string _emptyHint = "";
    private bool _showCommentPane = true;

    public BrowseViewModel(MainViewModel shell, SettingsService settings, DialogService dialogs)
    {
        _shell = shell;
        _settings = settings;
        _dialogs = dialogs;

        BackCommand = Watch(new RelayCommand(GoBack, () => CanGoBack));
        ForwardCommand = Watch(new RelayCommand(GoForward, () => CanGoForward));
        UpCommand = Watch(new RelayCommand(GoUp, () => CanGoUp));
        RefreshCommand = Watch(new AsyncRelayCommand(RefreshAsync));
        AddCommand = Watch(new AsyncRelayCommand(AddAsync, () => CanAdd));
        ExtractCommand = Watch(new AsyncRelayCommand(ExtractQuickAsync, () => CanExtract));
        ExtractToCommand = Watch(new AsyncRelayCommand(ExtractWithDialogAsync, () => CanExtract));
        TestCommand = Watch(new AsyncRelayCommand(TestAsync, () => CanTest));
        ViewCommand = Watch(new AsyncRelayCommand(ViewAsync, () => CanView));
        DeleteCommand = Watch(new AsyncRelayCommand(DeleteAsync, () => CanDelete));
        RenameCommand = Watch(new AsyncRelayCommand(RenameAsync, () => CanRename));
        ActivateSelectedCommand = Watch(new AsyncRelayCommand(() => ActivateRowAsync(_primarySelection), () => _selectedRows.Count == 1));
        InfoCommand = Watch(new RelayCommand(ShowInfo, () => _listing is not null || !_isArchiveMode));
        CreateSfxCommand = Watch(new RelayCommand(OpenCreateSfx, () => CanCreateSfx));
        ToolsCommand = Watch(new RelayCommand(OpenTools));
        EditCommentCommand = Watch(new AsyncRelayCommand(EditCommentAsync, () => IsArchiveMode));
        ToggleCommentCommand = Watch(new RelayCommand(ToggleComment, () => IsArchiveMode));
        ToggleToolbarSizeCommand = new RelayCommand(ToggleToolbarSize);
        GoToAddressCommand = Watch(new RelayCommand(GoToAddress));
        SortByCommand = Watch(new RelayCommand(p => SortBy(p as string)));
        ClearSearchCommand = Watch(new RelayCommand(() => SearchText = ""));
        FocusSearchCommand = Watch(new RelayCommand(() => FocusSearchRequested?.Invoke(this, EventArgs.Empty)));
    }

    /// <summary>Raised when any command's CanExecute may have changed (the shell mirrors these for window shortcuts).</summary>
    public event EventHandler? CommandsChanged;

    /// <summary>Raised when the view should move keyboard focus to the search box (Ctrl+F).</summary>
    public event EventHandler? FocusSearchRequested;

    /// <summary>Raised when toolbar visibility or size settings change so labels can re-measure.</summary>
    public event EventHandler? ToolbarSettingsChanged;

    /// <summary>Raised after the tree selection was moved programmatically so the view can scroll it into sight.</summary>
    public event EventHandler<TreeNode>? TreeSelectionSynced;

    /// <summary>The node the folder tree should show as selected (may be set before the view exists).</summary>
    public TreeNode? CurrentTreeSelection { get; private set; }

    // ---------------------------------------------------------------------
    // Commands
    // ---------------------------------------------------------------------

    public RelayCommand BackCommand { get; }

    public RelayCommand ForwardCommand { get; }

    public RelayCommand UpCommand { get; }

    public AsyncRelayCommand RefreshCommand { get; }

    public AsyncRelayCommand AddCommand { get; }

    public AsyncRelayCommand ExtractCommand { get; }

    public AsyncRelayCommand ExtractToCommand { get; }

    public AsyncRelayCommand TestCommand { get; }

    public AsyncRelayCommand ViewCommand { get; }

    public AsyncRelayCommand DeleteCommand { get; }

    public AsyncRelayCommand RenameCommand { get; }

    public AsyncRelayCommand ActivateSelectedCommand { get; }

    public RelayCommand InfoCommand { get; }

    public RelayCommand CreateSfxCommand { get; }

    public RelayCommand ToolsCommand { get; }

    public AsyncRelayCommand EditCommentCommand { get; }

    public RelayCommand ToggleCommentCommand { get; }

    public RelayCommand ToggleToolbarSizeCommand { get; }

    public bool LargeToolbarButtons
    {
        get => _settings.Current.LargeToolbarButtons;
        set
        {
            if (_settings.Current.LargeToolbarButtons != value)
            {
                _settings.Current.LargeToolbarButtons = value;
                _settings.Save();
                OnPropertyChanged();
                OnPropertyChanged(nameof(ToolbarSizeToggleToolTip));
            }
        }
    }

    public string ToolbarSizeToggleToolTip => LargeToolbarButtons
        ? "Switch to standard toolbar buttons"
        : "Switch to double-height toolbar buttons (HaoZip / WinRAR style)";

    private bool IsButtonVisible(string key) =>
        _settings.Current.HiddenToolbarButtons is null ||
        !_settings.Current.HiddenToolbarButtons.Contains(key, StringComparer.OrdinalIgnoreCase);

    public bool ShowAddButton => IsButtonVisible("Add");

    public bool ShowExtractButton => IsButtonVisible("Extract");

    public bool ShowExtractToButton => IsButtonVisible("ExtractTo");

    public bool ShowTestButton => IsButtonVisible("Test");

    public bool ShowViewButton => IsButtonVisible("View");

    public bool ShowRenameButton => IsButtonVisible("Rename");

    public bool ShowDeleteButton => IsButtonVisible("Delete");

    public bool ShowInfoButton => IsButtonVisible("Info");

    public bool ShowCommentButton => IsButtonVisible("Comment");

    public bool ShowToolsButton => IsButtonVisible("Tools");

    public void NotifyToolbarSettingsChanged()
    {
        OnPropertyChanged(nameof(LargeToolbarButtons));
        OnPropertyChanged(nameof(ToolbarSizeToggleToolTip));
        OnPropertyChanged(nameof(ShowAddButton));
        OnPropertyChanged(nameof(ShowExtractButton));
        OnPropertyChanged(nameof(ShowExtractToButton));
        OnPropertyChanged(nameof(ShowTestButton));
        OnPropertyChanged(nameof(ShowViewButton));
        OnPropertyChanged(nameof(ShowRenameButton));
        OnPropertyChanged(nameof(ShowDeleteButton));
        OnPropertyChanged(nameof(ShowInfoButton));
        OnPropertyChanged(nameof(ShowCommentButton));
        OnPropertyChanged(nameof(ShowToolsButton));
        ToolbarSettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ToggleToolbarSize() => LargeToolbarButtons = !LargeToolbarButtons;

    public RelayCommand GoToAddressCommand { get; }

    public RelayCommand SortByCommand { get; }

    public RelayCommand ClearSearchCommand { get; }

    public RelayCommand FocusSearchCommand { get; }

    // ---------------------------------------------------------------------
    // Bindable state
    // ---------------------------------------------------------------------

    public ObservableCollection<EntryRow> Items
    {
        get => _items;
        private set => SetProperty(ref _items, value);
    }

    public ObservableCollection<TreeNode> TreeRoots
    {
        get => _treeRoots;
        private set => SetProperty(ref _treeRoots, value);
    }

    public bool IsArchiveMode => _isArchiveMode;

    public bool IsFolderMode => !_isArchiveMode;

    public bool IsEncryptedArchive => _listing?.IsEncrypted == true;

    public bool HasComment => !string.IsNullOrEmpty(_listing?.Comment);

    public string CommentText => _listing?.Comment ?? "";

    public string CommentActionText => HasComment ? "Edit comment…" : "Add a comment…";

    public bool IsCommentPaneVisible => _isArchiveMode && _showCommentPane;

    public string FormatBadgeText => _isArchiveMode && _listing is not null
        ? ArchiveFormats.DisplayName(_listing.Format)
        : "Folder";

    public string SearchPlaceholder => _isArchiveMode ? "Search this archive folder" : "Search this folder";

    public string WindowTitle
    {
        get
        {
            if (_archivePath is not null && _listing is not null)
            {
                return $"{_listing.FileName} — KaloZip";
            }

            var trimmed = _location.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var name = Path.GetFileName(trimmed);
            if (string.IsNullOrEmpty(name))
            {
                name = _location;
            }

            return $"{name} — KaloZip";
        }
    }

    public string AddressText
    {
        get => _addressText;
        set => SetProperty(ref _addressText, value ?? "");
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? ""))
            {
                RefreshView();
            }
        }
    }

    public string ItemsText
    {
        get => _itemsText;
        private set => SetProperty(ref _itemsText, value);
    }

    public string SizeText
    {
        get => _sizeText;
        private set => SetProperty(ref _sizeText, value);
    }

    public string SelectionText
    {
        get => _selectionText;
        private set
        {
            if (SetProperty(ref _selectionText, value))
            {
                OnPropertyChanged(nameof(HasSelectionText));
            }
        }
    }

    public bool HasSelectionText => _selectionText.Length > 0;

    public bool IsEmpty => _items.Count == 0;

    public string EmptyTitle
    {
        get => _emptyTitle;
        private set => SetProperty(ref _emptyTitle, value);
    }

    public string EmptyHint
    {
        get => _emptyHint;
        private set => SetProperty(ref _emptyHint, value);
    }

    public int SelectedCount => _selectedRows.Count;

    public bool HasSelection => _selectedRows.Count > 0;

    public bool HasSingleSelection => _selectedRows.Count == 1;

    public EntryRow? PrimarySelection => _primarySelection;

    public bool CanGoBack => _historyIndex > 0;

    public bool CanGoForward => _historyIndex >= 0 && _historyIndex < _history.Count - 1;

    public bool CanGoUp => _upTarget is not null;

    // ---------------------------------------------------------------------
    // Command availability + tooltips
    // ---------------------------------------------------------------------

    private bool CanAdd =>
        (!_isArchiveMode && _selectedRows.Count > 0) ||
        (_isArchiveMode && _listing is { Format: ArchiveFormat.Zip or ArchiveFormat.SevenZip, IsEncrypted: false });

    private bool CanExtract => _isArchiveMode || SelectedArchiveFile is not null;

    private bool CanTest => _isArchiveMode || SelectedArchiveFile is not null;

    private bool CanView => _selectedRows.Count == 1 && _primarySelection is { IsDirectory: false };

    private bool CanDelete => _selectedRows.Count > 0;

    private bool CanRename => _selectedRows.Count == 1;

    private bool CanCreateSfx =>
        (_isArchiveMode && _listing?.Format == ArchiveFormat.SevenZip && !string.IsNullOrEmpty(_archivePath)) ||
        (!_isArchiveMode && SelectedArchiveFile is not null && string.Equals(Path.GetExtension(SelectedArchiveFile.Key), ".7z", StringComparison.OrdinalIgnoreCase));

    private void OpenCreateSfx()
    {
        var source = _isArchiveMode
            ? _archivePath
            : SelectedArchiveFile?.Key;
        var window = new SfxMakerWindow(source) { Owner = Application.Current?.MainWindow };
        window.ShowDialog();
    }

    private void OpenTools()
    {
        var current = _isArchiveMode ? _archivePath : SelectedArchiveFile?.Key;
        var window = new ToolsWindow(current) { Owner = Application.Current?.MainWindow };
        window.ShowDialog();
    }

    private EntryRow? SelectedArchiveFile =>
        _selectedRows.Count == 1 && !_primarySelection!.IsDirectory && IsArchiveFilePath(_primarySelection.Key) ? _primarySelection : null;

    public string AddToolTip => _isArchiveMode
        ? (_listing is { Format: ArchiveFormat.Zip, IsEncrypted: false }
            ? "Add files to this archive (Alt+A)"
            : "Adding files is currently supported for unencrypted ZIP archives")
        : "Create a new archive from the selected items (Alt+A)";

    public string ExtractToolTip => !_isArchiveMode
        ? "Extract the selected archive (Alt+E)"
        : _selectedRows.Count > 0
            ? "Extract the selected items to a folder beside this archive (Alt+E)"
            : "Extract everything to a folder beside this archive (Alt+E)";

    public string ExtractToToolTip => _isArchiveMode
        ? "Choose where to extract the selected items and how to handle existing files"
        : "Extract the selected archive to a folder you choose";

    public string TestToolTip => _isArchiveMode
        ? "Check every file in this archive for errors (Alt+T)"
        : "Check the selected archive for errors (Alt+T)";

    public string ViewToolTip => _isArchiveMode
        ? "Unpack and open the selected file in its default app (Alt+V)"
        : "Open the selected file in its default app (Alt+V)";

    public string DeleteToolTip => _isArchiveMode
        ? "Delete the selected items from this archive (Del)"
        : "Move the selected items to the Recycle Bin (Del)";

    public string RenameToolTip => _isArchiveMode
        ? "Rename the selected item inside this archive (F2)"
        : "Rename the selected item (F2)";

    public string InfoToolTip => _isArchiveMode
        ? "Archive and file properties (Alt+Enter)"
        : "Folder and file properties (Alt+Enter)";

    // ---------------------------------------------------------------------
    // Loading
    // ---------------------------------------------------------------------

    public async Task LoadArchiveAsync(string path)
    {
        var listing = await _archive.ListAsync(path);
        _archivePath = listing.FilePath;
        _listing = listing;
        _password = null;
        _archiveRoot = ArchiveFolder.Build(listing);
        BuildArchiveTree();
        _history.Clear();
        _historyIndex = -1;
        _showCommentPane = true;
        Navigate(new NavState(true, ""));
    }

    public Task LoadFolderAsync(string path)
    {
        var full = Path.GetFullPath(path);
        if (!Directory.Exists(full))
        {
            throw new ArchiveException($"KaloZip can't find this folder: {full}");
        }

        _archivePath = null;
        _listing = null;
        _archiveRoot = null;
        _password = null;
        BuildFolderTree();
        _history.Clear();
        _historyIndex = -1;
        Navigate(new NavState(false, full));
        return Task.CompletedTask;
    }

    // ---------------------------------------------------------------------
    // Navigation
    // ---------------------------------------------------------------------

    private void Navigate(NavState state)
    {
        if (_historyIndex >= 0 && _historyIndex < _history.Count && _history[_historyIndex] == state)
        {
            ApplyState(state);
            return;
        }

        if (_historyIndex + 1 < _history.Count)
        {
            _history.RemoveRange(_historyIndex + 1, _history.Count - _historyIndex - 1);
        }

        _history.Add(state);
        _historyIndex = _history.Count - 1;
        ApplyState(state);
    }

    private void GoBack()
    {
        if (!CanGoBack)
        {
            return;
        }

        _historyIndex--;
        ApplyState(_history[_historyIndex]);
    }

    private void GoForward()
    {
        if (!CanGoForward)
        {
            return;
        }

        _historyIndex++;
        ApplyState(_history[_historyIndex]);
    }

    private void GoUp()
    {
        if (_upTarget is not null)
        {
            Navigate(_upTarget);
        }
    }

    private async Task RefreshAsync()
    {
        if (_isArchiveMode)
        {
            await ReloadArchiveAsync(_location);
            return;
        }

        // Keep the existing drive tree: replacing TreeRoots while the tree already has containers makes
        // the TreeView reset its selection to the first node, which navigates away from the current folder.
        ApplyState(new NavState(false, _location));
    }

    /// <summary>Re-reads the current archive after an edit (or a refresh) and shows the nearest surviving folder.</summary>
    private async Task ReloadArchiveAsync(string? folderKey)
    {
        if (_archivePath is null)
        {
            return;
        }

        try
        {
            var listing = await _archive.ListAsync(_archivePath);
            _listing = listing;
            _archiveRoot = ArchiveFolder.Build(listing);
            BuildArchiveTree();
            var folder = FindClosestFolder(_archiveRoot, folderKey) ?? _archiveRoot;
            _history.Clear();
            _historyIndex = -1;
            Navigate(new NavState(true, folder.Key));
        }
        catch (ArchiveException ex)
        {
            _dialogs.ShowError(ex.Message, "Can't refresh archive");
            _shell.GoHome();
        }
    }

    private void ApplyState(NavState state)
    {
        _isArchiveMode = state.IsArchive;
        _upTarget = null;
        _folderError = null;

        if (state.IsArchive)
        {
            var folder = _archiveRoot is null ? null : FindClosestFolder(_archiveRoot, state.Location);
            _currentArchiveFolder = folder;
            _location = folder?.Key ?? "";
            BuildArchiveRows(folder);
            if (folder?.Parent is not null)
            {
                _upTarget = new NavState(true, folder.Parent.Key);
            }
        }
        else
        {
            _currentArchiveFolder = null;
            _location = state.Location;
            BuildFolderRows(state.Location);
            try
            {
                var parent = Directory.GetParent(_location);
                if (parent is not null)
                {
                    _upTarget = new NavState(false, parent.FullName);
                }
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
            {
            }
        }

        if (_searchText.Length > 0)
        {
            _searchText = "";
            OnPropertyChanged(nameof(SearchText));
        }

        _addressText = FormatAddress();
        OnPropertyChanged(nameof(AddressText));
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(IsArchiveMode));
        OnPropertyChanged(nameof(IsFolderMode));
        OnPropertyChanged(nameof(IsEncryptedArchive));
        OnPropertyChanged(nameof(HasComment));
        OnPropertyChanged(nameof(CommentText));
        OnPropertyChanged(nameof(CommentActionText));
        OnPropertyChanged(nameof(IsCommentPaneVisible));
        OnPropertyChanged(nameof(FormatBadgeText));
        OnPropertyChanged(nameof(SearchPlaceholder));

        RefreshView();
        SyncTreeSelection();
        RaiseNavigationState();
    }

    private void RaiseNavigationState()
    {
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
        OnPropertyChanged(nameof(CanGoUp));
        BackCommand.RaiseCanExecuteChanged();
        ForwardCommand.RaiseCanExecuteChanged();
        UpCommand.RaiseCanExecuteChanged();
    }

    private static ArchiveFolder? FindClosestFolder(ArchiveFolder root, string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return root;
        }

        var parts = key.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var length = parts.Length; length > 0; length--)
        {
            var found = root.FindLoose(string.Join('/', parts.Take(length)));
            if (found is not null)
            {
                return found;
            }
        }

        return root;
    }

    private string FormatAddress()
    {
        if (_isArchiveMode && _archivePath is not null)
        {
            return _location.Length == 0
                ? _archivePath
                : _archivePath + "  ›  " + _location.Replace("/", "  ›  ");
        }

        return _location;
    }

    public void ResetAddress() => AddressText = FormatAddress();

    private void GoToAddress()
    {
        var input = AddressText.Trim();
        if (_isArchiveMode && _archivePath is not null)
        {
            if (input.StartsWith(_archivePath, StringComparison.OrdinalIgnoreCase))
            {
                input = input[_archivePath.Length..];
            }

            input = input.Replace("›", "/").Replace('\\', '/').Trim('/', ' ');
            var folder = input.Length == 0 ? _archiveRoot : _archiveRoot?.FindLoose(input);
            if (folder is null)
            {
                _dialogs.ShowInfo($"KaloZip can't find a folder named '{input}' in this archive.", "Folder not found");
                ResetAddress();
                return;
            }

            Navigate(new NavState(true, folder.Key));
            return;
        }

        try
        {
            var full = Path.GetFullPath(input.Trim('"'));
            if (Directory.Exists(full))
            {
                Navigate(new NavState(false, full));
                return;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
        }

        _dialogs.ShowInfo($"KaloZip can't find that folder:\n{input}", "Folder not found");
        ResetAddress();
    }

    // ---------------------------------------------------------------------
    // Row building
    // ---------------------------------------------------------------------

    private void BuildArchiveRows(ArchiveFolder? folder)
    {
        _allRows = new List<EntryRow>();
        if (folder is null)
        {
            return;
        }

        var folders = new List<EntryRow>();
        foreach (var child in folder.Folders.Values)
        {
            folders.Add(EntryRow.FromArchiveFolder(
                child.Key,
                child.Name,
                child.TotalSize,
                child.TotalPacked,
                child.Modified,
                child.ExplicitEntry?.Attributes));
        }

        _allRows.AddRange(folders);
        foreach (var file in folder.Files)
        {
            _allRows.Add(EntryRow.FromArchive(file));
        }
    }

    private void BuildFolderRows(string directory)
    {
        _allRows = new List<EntryRow>();
        _folderError = null;

        try
        {
            var info = new DirectoryInfo(directory);
            if (!info.Exists)
            {
                _folderError = "This folder no longer exists. It may have been moved, renamed or deleted.";
                return;
            }

            foreach (var entry in info.EnumerateFileSystemInfos())
            {
                _allRows.Add(EntryRow.FromFileSystem(entry));
            }
        }
        catch (UnauthorizedAccessException)
        {
            _folderError = "You don't have permission to view this folder.";
        }
        catch (Exception ex) when (ex is IOException or System.Security.SecurityException or ArgumentException)
        {
            _folderError = "KaloZip couldn't read this folder. " + ex.Message;
        }
    }

    // ---------------------------------------------------------------------
    // Sorting, filtering, status
    // ---------------------------------------------------------------------

    private void SortBy(string? columnName)
    {
        if (!Enum.TryParse<SortColumn>(columnName, ignoreCase: true, out var column))
        {
            return;
        }

        if (_sortColumn == column)
        {
            _sortAscending = !_sortAscending;
        }
        else
        {
            _sortColumn = column;
            _sortAscending = true;
        }

        RefreshView();
    }

    private void RefreshView()
    {
        var query = _searchText.Trim();
        var filtering = query.Length > 0;
        IEnumerable<EntryRow> rows;
        if (filtering && _isArchiveMode && _listing is not null)
        {
            // Recursive search across every folder inside the archive.
            rows = _listing.Entries
                .Where(e => e.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                            e.Key.Contains(query, StringComparison.OrdinalIgnoreCase))
                .Select(EntryRow.FromArchive);
        }
        else if (filtering)
        {
            rows = _allRows.Where(r => r.Name.Contains(query, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            rows = _allRows;
        }

        var list = rows.ToList();
        var column = _sortColumn;
        var ascending = _sortAscending;
        list.Sort((a, b) =>
        {
            // Folders stay on top, exactly like File Explorer.
            var byKind = b.IsDirectory.CompareTo(a.IsDirectory);
            return byKind != 0 ? byKind : CompareRows(a, b, column, ascending);
        });

        Items = new ObservableCollection<EntryRow>(list);
        UpdateEmptyState(filtering);
        UpdateStatus();
        OnPropertyChanged(nameof(IsEmpty));
        RaiseSortGlyphs();
        UpdateSelection(Array.Empty<EntryRow>());
    }

    private static int CompareRows(EntryRow a, EntryRow b, SortColumn column, bool ascending)
    {
        int result;
        switch (column)
        {
            case SortColumn.Size:
                result = a.Size.CompareTo(b.Size);
                break;
            case SortColumn.Packed:
                result = (a.PackedSize ?? -1).CompareTo(b.PackedSize ?? -1);
                break;
            case SortColumn.Type:
                result = string.Compare(a.TypeLabel, b.TypeLabel, StringComparison.OrdinalIgnoreCase);
                break;
            case SortColumn.Modified:
                result = Nullable.Compare(a.Modified, b.Modified);
                break;
            case SortColumn.Crc:
                result = Nullable.Compare(a.Crc32, b.Crc32);
                break;
            case SortColumn.Ratio:
                result = Nullable.Compare(RatioOrNull(a), RatioOrNull(b));
                break;
            case SortColumn.Attributes:
                result = string.Compare(a.Attributes, b.Attributes, StringComparison.OrdinalIgnoreCase);
                break;
            default:
                result = 0;
                break;
        }

        if (result == 0 && column != SortColumn.Name)
        {
            result = NaturalStringComparer.Instance.Compare(a.Name, b.Name);
        }
        else if (column == SortColumn.Name)
        {
            result = NaturalStringComparer.Instance.Compare(a.Name, b.Name);
        }

        return ascending ? result : -result;
    }

    private static double? RatioOrNull(EntryRow row) =>
        !row.IsDirectory && row.PackedSize is long packed && row.Size > 0 ? packed * 100.0 / row.Size : null;

    private void UpdateEmptyState(bool filtering)
    {
        if (_items.Count > 0)
        {
            EmptyTitle = "";
            EmptyHint = "";
            return;
        }

        if (filtering)
        {
            EmptyTitle = "No matching items";
            EmptyHint = $"Nothing in this folder matches \"{_searchText.Trim()}\".";
            return;
        }

        if (_isArchiveMode)
        {
            if (_listing is not null && _listing.Entries.Count == 0)
            {
                EmptyTitle = "This archive is empty";
                EmptyHint = "It has no files yet. The Home view can create a new ZIP from files on your PC.";
            }
            else
            {
                EmptyTitle = "This folder is empty";
                EmptyHint = "Nothing is stored in this folder of the archive.";
            }

            return;
        }

        if (_folderError is not null)
        {
            EmptyTitle = "KaloZip can't show this folder";
            EmptyHint = _folderError;
            return;
        }

        EmptyTitle = "This folder is empty";
        EmptyHint = "There's nothing here yet.";
    }

    private void UpdateStatus()
    {
        var total = _allRows.Count;
        var shown = _items.Count;
        var filtering = _searchText.Trim().Length > 0;
        ItemsText = filtering && shown != total
            ? $"{shown:N0} of {total:N0} items"
            : Fmt.Count(total, "item");

        long size = 0;
        long packed = 0;
        foreach (var row in _allRows)
        {
            if (row.IsDirectory && !_isArchiveMode)
            {
                continue;
            }

            if (row.IsDirectory && row.PackedSize is null)
            {
                continue;
            }

            size += row.Size;
            packed += row.PackedSize ?? 0;
        }

        if (_isArchiveMode)
        {
            SizeText = size > 0
                ? $"{Fmt.Size(size)} · packed {Fmt.Size(packed)} ({packed * 100.0 / size:0}%)"
                : "";
        }
        else
        {
            SizeText = size > 0 ? Fmt.Size(size) : "";
        }
    }

    private string SortGlyph(SortColumn column) =>
        _sortColumn != column ? "" : _sortAscending ? "\uE70E" : "\uE70D";

    public string NameSortGlyph => SortGlyph(SortColumn.Name);

    public string SizeSortGlyph => SortGlyph(SortColumn.Size);

    public string PackedSortGlyph => SortGlyph(SortColumn.Packed);

    public string TypeSortGlyph => SortGlyph(SortColumn.Type);

    public string ModifiedSortGlyph => SortGlyph(SortColumn.Modified);

    public string CrcSortGlyph => SortGlyph(SortColumn.Crc);

    public string RatioSortGlyph => SortGlyph(SortColumn.Ratio);

    public string AttributesSortGlyph => SortGlyph(SortColumn.Attributes);

    private void RaiseSortGlyphs()
    {
        OnPropertyChanged(nameof(NameSortGlyph));
        OnPropertyChanged(nameof(SizeSortGlyph));
        OnPropertyChanged(nameof(PackedSortGlyph));
        OnPropertyChanged(nameof(TypeSortGlyph));
        OnPropertyChanged(nameof(ModifiedSortGlyph));
        OnPropertyChanged(nameof(CrcSortGlyph));
        OnPropertyChanged(nameof(RatioSortGlyph));
        OnPropertyChanged(nameof(AttributesSortGlyph));
    }

    // ---------------------------------------------------------------------
    // Selection
    // ---------------------------------------------------------------------

    /// <summary>Called by the view whenever the list selection changes.</summary>
    public void UpdateSelection(IReadOnlyList<EntryRow> rows)
    {
        _selectedRows = rows;
        _primarySelection = rows.Count == 1 ? rows[0] : rows.Count > 0 ? rows[0] : null;

        long size = 0;
        foreach (var row in rows)
        {
            size += row.Size;
        }

        SelectionText = rows.Count == 0
            ? ""
            : size > 0
                ? $"{rows.Count:N0} selected · {Fmt.Size(size)}"
                : $"{rows.Count:N0} selected";

        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(HasSingleSelection));
        OnPropertyChanged(nameof(PrimarySelection));

        RaiseCommandAvailability();
    }

    private void RaiseCommandAvailability()
    {
        OnPropertyChanged(nameof(AddToolTip));
        OnPropertyChanged(nameof(ExtractToolTip));
        OnPropertyChanged(nameof(ExtractToToolTip));
        OnPropertyChanged(nameof(TestToolTip));
        OnPropertyChanged(nameof(ViewToolTip));
        RaiseAllCommands();
    }

    private void RaiseAllCommands()
    {
        foreach (var command in _watchedCommands)
        {
            switch (command)
            {
                case RelayCommand relay:
                    relay.RaiseCanExecuteChanged();
                    break;
                case AsyncRelayCommand asyncRelay:
                    asyncRelay.RaiseCanExecuteChanged();
                    break;
            }
        }
    }

    private T Watch<T>(T command)
        where T : System.Windows.Input.ICommand
    {
        command.CanExecuteChanged += (_, _) => CommandsChanged?.Invoke(this, EventArgs.Empty);
        _watchedCommands.Add(command);
        return command;
    }

    // ---------------------------------------------------------------------
    // Folder tree
    // ---------------------------------------------------------------------

    private void BuildArchiveTree()
    {
        var roots = new ObservableCollection<TreeNode>();
        if (_archiveRoot is null || _listing is null)
        {
            TreeRoots = roots;
            return;
        }

        var root = new TreeNode
        {
            Name = _listing.FileName,
            LocationKey = "",
            Glyph = TreeNode.ArchiveGlyph,
            IsRoot = true,
            IsLoaded = true,
        };

        AddArchiveChildren(root, _archiveRoot);
        root.IsExpanded = true;
        roots.Add(root);
        TreeRoots = roots;
    }

    private static void AddArchiveChildren(TreeNode parent, ArchiveFolder folder)
    {
        foreach (var child in folder.Folders.Values.OrderBy(f => f.Name, NaturalStringComparer.Instance))
        {
            var node = new TreeNode
            {
                Name = child.Name,
                LocationKey = child.Key,
                Glyph = TreeNode.FolderGlyph,
                IsLoaded = true,
            };

            AddArchiveChildren(node, child);
            parent.AddChild(node);
        }
    }

    private void BuildFolderTree()
    {
        var roots = new ObservableCollection<TreeNode>();
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady)
                    {
                        continue;
                    }

                    var label = drive.DriveType == DriveType.Fixed ? "Local Disk" : drive.DriveType.ToString();
                    if (!string.IsNullOrWhiteSpace(drive.VolumeLabel))
                    {
                        label = drive.VolumeLabel;
                    }

                    var node = new TreeNode
                    {
                        Name = $"{label} ({drive.Name.TrimEnd('\\')})",
                        LocationKey = drive.RootDirectory.FullName,
                        Glyph = TreeNode.DriveGlyph,
                        IsRoot = true,
                        Loader = LoadFolderChildrenAsync,
                    };
                    node.AddChild(TreeNode.CreatePlaceholder());
                    roots.Add(node);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        TreeRoots = roots;
    }

    /// <summary>Upper bound of subfolders listed under one tree node; large folders (like Temp) load fast instead.</summary>
    private const int MaxTreeChildren = 200;

    private Task LoadFolderChildrenAsync(TreeNode node)
    {
        if (node.IsLoaded)
        {
            return Task.CompletedTask;
        }

        node.IsLoaded = true;
        try
        {
            var directory = new DirectoryInfo(node.LocationKey);
            var candidates = directory.EnumerateDirectories()
                .Where(d => !(d.Attributes.HasFlag(FileAttributes.System) && d.Attributes.HasFlag(FileAttributes.Hidden)))
                .OrderBy(d => d.Name, NaturalStringComparer.Instance)
                .ToList();

            // Skip hidden system junctions such as "Application Data" that only cause loops and clutter.
            var shown = candidates.Count > MaxTreeChildren ? candidates.Take(MaxTreeChildren).ToList() : candidates;
            if (candidates.Count > MaxTreeChildren && node.RequiredChildName is { Length: > 0 } required
                && shown.All(d => !string.Equals(d.Name, required, StringComparison.OrdinalIgnoreCase)))
            {
                var extra = candidates.FirstOrDefault(d => string.Equals(d.Name, required, StringComparison.OrdinalIgnoreCase));
                if (extra is not null)
                {
                    shown.Add(extra);
                }
            }

            node.Children.Clear();
            foreach (var subdirectory in shown)
            {
                var child = new TreeNode
                {
                    Name = subdirectory.Name,
                    LocationKey = subdirectory.FullName,
                    Glyph = TreeNode.FolderGlyph,
                    Loader = LoadFolderChildrenAsync,
                };
                child.AddChild(TreeNode.CreatePlaceholder());
                node.AddChild(child);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            node.Children.Clear();
        }

        return Task.CompletedTask;
    }

    /// <summary>Called when the user picks a node in the tree.</summary>
    public void HandleTreeSelection(TreeNode? node)
    {
        if (_syncingTree || node is null || node.IsPlaceholder)
        {
            return;
        }

        if (_isArchiveMode)
        {
            if (node.Loader is not null)
            {
                return;
            }

            if (!string.Equals(node.LocationKey, _location, StringComparison.Ordinal))
            {
                Navigate(new NavState(true, node.LocationKey));
            }

            return;
        }

        if (node.Loader is null)
        {
            return;
        }

        if (string.Equals(node.LocationKey, _location, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!Directory.Exists(node.LocationKey))
        {
            _dialogs.ShowInfo("KaloZip can't find that folder anymore.", "Folder not found");
            return;
        }

        Navigate(new NavState(false, node.LocationKey));
    }

    private void SyncTreeSelection()
    {
        if (TreeRoots.Count == 0)
        {
            return;
        }

        TreeNode? target = null;
        if (_isArchiveMode)
        {
            target = FindArchiveNode(TreeRoots, _location);
        }
        else
        {
            var rootKey = Path.GetPathRoot(_location) ?? "";
            var root = TreeRoots.FirstOrDefault(n => string.Equals(n.LocationKey, rootKey, StringComparison.OrdinalIgnoreCase));
            if (root is not null)
            {
                _syncingTree = true;
                try
                {
                    var full = _location.TrimEnd(Path.DirectorySeparatorChar);
                    var rootTrimmed = rootKey.TrimEnd(Path.DirectorySeparatorChar);
                    var relative = full.Length > rootTrimmed.Length ? full[rootTrimmed.Length..].TrimStart(Path.DirectorySeparatorChar) : "";
                    var segments = relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);

                    var current = root;
                    for (var i = 0; i < segments.Length; i++)
                    {
                        // Expanding loads children on demand; RequiredChildName keeps the path visible when capped.
                        current.RequiredChildName = segments[i];
                        current.IsExpanded = true;
                        var next = current.Children.FirstOrDefault(c => !c.IsPlaceholder && string.Equals(c.Name, segments[i], StringComparison.OrdinalIgnoreCase));
                        if (next is null)
                        {
                            break;
                        }

                        current = next;
                    }

                    target = current;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                }
                finally
                {
                    _syncingTree = false;
                }
            }
        }

        if (target is null)
        {
            return;
        }

        _syncingTree = true;
        try
        {
            // Expand every ancestor so the selected node is visible, then select it.
            var chain = new List<TreeNode>();
            for (var node = target.Parent; node is not null; node = node.Parent)
            {
                chain.Add(node);
            }

            chain.Reverse();
            foreach (var ancestor in chain)
            {
                ancestor.IsExpanded = true;
            }

            target.IsSelected = false;
            target.IsSelected = true;
        }
        finally
        {
            _syncingTree = false;
        }

        CurrentTreeSelection = target;
        TreeSelectionSynced?.Invoke(this, target);
    }

    private static TreeNode? FindArchiveNode(IEnumerable<TreeNode> nodes, string key)
    {
        foreach (var node in nodes)
        {
            if (node.Loader is null && string.Equals(node.LocationKey, key, StringComparison.Ordinal))
            {
                return node;
            }

            var found = FindArchiveNode(node.Children, key);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    // ---------------------------------------------------------------------
    // Opening / activating rows
    // ---------------------------------------------------------------------

    /// <summary>Double-click, Enter or "Open" on a row.</summary>
    public async Task ActivateRowAsync(EntryRow? row)
    {
        if (row is null)
        {
            return;
        }

        if (row.IsDirectory)
        {
            if (_isArchiveMode)
            {
                Navigate(new NavState(true, row.Key));
            }
            else if (Directory.Exists(row.Key))
            {
                Navigate(new NavState(false, row.Key));
            }
            else
            {
                _dialogs.ShowInfo("KaloZip can't find that folder anymore.", "Folder not found");
                await RefreshAsync();
            }

            return;
        }

        if (_isArchiveMode)
        {
            await ViewArchiveEntryAsync(row.Key);
            return;
        }

        if (!File.Exists(row.Key))
        {
            _dialogs.ShowInfo("KaloZip can't find this file anymore.", "Can't open");
            await RefreshAsync();
            return;
        }

        if (IsArchiveFilePath(row.Key))
        {
            await _shell.OpenArchiveAsync(row.Key);
            return;
        }

        if (!ShellHelper.Open(row.Key))
        {
            _dialogs.ShowInfo($"Windows doesn't know how to open this file type.\n\n{row.Key}", "Can't open file");
        }
    }

    private async Task ViewAsync()
    {
        var row = _primarySelection;
        if (row is null || row.IsDirectory || _selectedRows.Count != 1)
        {
            return;
        }

        if (_isArchiveMode)
        {
            await ViewArchiveEntryAsync(row.Key);
            return;
        }

        if (!File.Exists(row.Key))
        {
            _dialogs.ShowInfo("KaloZip can't find this file anymore.", "Can't open");
            await RefreshAsync();
            return;
        }

        if (!ShellHelper.Open(row.Key))
        {
            _dialogs.ShowInfo($"Windows doesn't know how to open this file type.\n\n{row.Key}", "Can't open file");
        }
    }

    private async Task ViewArchiveEntryAsync(string key)
    {
        if (_listing is null || _archivePath is null)
        {
            return;
        }

        var (proceed, password) = EnsureArchivePassword();
        if (!proceed)
        {
            return;
        }

        var viewDirectory = GetViewDirectory();
        var options = new ExtractOptions
        {
            DestinationDirectory = viewDirectory,
            Overwrite = OverwritePolicy.Overwrite,
            KeepPaths = true,
            Password = password,
        };

        var path = _archivePath;
        var listing = _listing;
        System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
        try
        {
            await Task.Run(() => _archive.ExtractAsync(path, listing, new[] { key }, options, null, CancellationToken.None));
        }
        catch (ArchiveException ex)
        {
            if (!string.IsNullOrEmpty(password) && IsPasswordError(ex.Message))
            {
                _password = null;
            }

            _dialogs.ShowError(ex.Message, "Can't open file");
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _dialogs.ShowError($"KaloZip couldn't open this file. ({ex.Message})", "Can't open file");
            return;
        }
        finally
        {
            System.Windows.Input.Mouse.OverrideCursor = null;
        }

        var target = Path.Combine(viewDirectory, key.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(target))
        {
            _dialogs.ShowError("KaloZip extracted the file but couldn't find it afterwards.", "Can't open file");
            return;
        }

        if (!ShellHelper.Open(target))
        {
            _dialogs.ShowInfo($"Windows doesn't know how to open this file type. The file was unpacked to:\n{target}", "Can't open file");
        }
    }

    private string GetViewDirectory()
    {
        var archive = _archivePath ?? "archive";
        var stem = Path.GetFileNameWithoutExtension(archive);
        if (string.IsNullOrWhiteSpace(stem))
        {
            stem = "archive";
        }

        var safeStem = string.Concat(stem.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(archive.ToLowerInvariant())))[..8];
        return Path.Combine(Path.GetTempPath(), "KaloZip", "view", $"{safeStem}_{hash}");
    }

    // ---------------------------------------------------------------------
    // Add
    // ---------------------------------------------------------------------

    private async Task AddAsync()
    {
        if (_isArchiveMode)
        {
            if (_listing is null || string.IsNullOrEmpty(_archivePath))
            {
                return;
            }

            if (_listing.Format is not (ArchiveFormat.Zip or ArchiveFormat.SevenZip))
            {
                _dialogs.ShowInfo($"Adding files to existing {ArchiveFormats.DisplayName(_listing.Format)} archives isn't supported yet.", "Add files");
                return;
            }

            if (_listing.IsEncrypted)
            {
                _dialogs.ShowError("This archive is password protected. Editing protected archives isn't supported yet.", "Can't edit archive");
                return;
            }

            var files = _dialogs.PickFiles("Add files to archive", "All files (*.*)|*.*", multiselect: true);
            if (files.Length == 0)
            {
                return;
            }

            var archivePath = _archivePath;
            var targetFolder = _currentArchiveFolder?.Key;
            var compression = Enum.TryParse<CompressionPreset>(_settings.Current.DefaultCompression, ignoreCase: true, out var parsed)
                ? parsed
                : CompressionPreset.Normal;

            var outcome = await ProgressWindow.RunAsync(
                Application.Current?.MainWindow,
                "Updating archive",
                "Adding",
                async (progress, ct) =>
                {
                    await _archive.AddEntriesAsync(archivePath, files, targetFolder, compression, _password, progress, ct);
                    return true;
                });

            if (outcome.WasCancelled)
            {
                _dialogs.ShowInfo("Adding was cancelled. The archive wasn't changed.", "Add files");
                return;
            }

            if (outcome.Error is ArchiveException archiveError)
            {
                _dialogs.ShowError(archiveError.Message, "Couldn't add files");
                return;
            }

            if (outcome.Error is not null)
            {
                _dialogs.ShowError($"KaloZip couldn't add those files: {outcome.Error.Message}", "Couldn't add files");
                return;
            }

            await RefreshAsync();
            return;
        }

        var sources = _selectedRows
            .Select(r => r.Key)
            .Where(p => File.Exists(p) || Directory.Exists(p))
            .ToList();
        if (sources.Count == 0)
        {
            return;
        }

        await _shell.CreateArchiveAsync(sources, quick: false);
    }

    private static readonly string DragStageRoot =
        Path.GetFullPath(Path.Combine(Path.GetTempPath(), "KaloZip", "Drag")).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

    /// <summary>Returns true if <paramref name="path"/> points into KaloZip's temporary drag-out staging folder.</summary>
    internal static bool IsDragStagePath(string path)
    {
        try
        {
            return Path.GetFullPath(path).StartsWith(DragStageRoot, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>
    /// Handles files/folders dropped onto the Browse window.
    /// In an editable ZIP or 7Z archive, adds them into the current folder; otherwise opens the Add dialog.
    /// </summary>
    public async Task HandleExternalDropAsync(IReadOnlyList<string> paths)
    {
        var valid = paths
            .Where(p => !IsDragStagePath(p) && (File.Exists(p) || Directory.Exists(p)))
            .ToList();
        if (valid.Count == 0)
        {
            return;
        }

        if (_isArchiveMode && _listing is not null && !string.IsNullOrEmpty(_archivePath))
        {
            if (_listing.Format is ArchiveFormat.Zip or ArchiveFormat.SevenZip && !_listing.IsEncrypted)
            {
                var archivePath = _archivePath;
                var targetFolder = _currentArchiveFolder?.Key;
                var compression = Enum.TryParse<CompressionPreset>(_settings.Current.DefaultCompression, ignoreCase: true, out var parsed)
                    ? parsed
                    : CompressionPreset.Normal;

                var outcome = await ProgressWindow.RunAsync(
                    Application.Current?.MainWindow,
                    "Updating archive",
                    "Adding",
                    async (progress, ct) =>
                    {
                        await _archive.AddEntriesAsync(archivePath, valid, targetFolder, compression, _password, progress, ct);
                        return true;
                    });

                if (outcome.WasCancelled)
                {
                    _dialogs.ShowInfo("Adding was cancelled. The archive wasn't changed.", "Add files");
                    return;
                }

                if (outcome.Error is ArchiveException archiveError)
                {
                    _dialogs.ShowError(archiveError.Message, "Couldn't add files");
                    return;
                }

                if (outcome.Error is not null)
                {
                    _dialogs.ShowError($"KaloZip couldn't add those files: {outcome.Error.Message}", "Couldn't add files");
                    return;
                }

                await RefreshAsync();
                return;
            }

            _dialogs.ShowInfo(
                $"This {ArchiveFormats.DisplayName(_listing.Format)} archive is read-only. You can drag items out of it to extract them, or drop files on an unencrypted ZIP or 7Z archive to add them.",
                "Drag and drop");
            return;
        }

        await _shell.CreateArchiveAsync(valid, quick: false);
    }

    public string DropOverlayMessage
    {
        get
        {
            if (_isArchiveMode && _listing is { Format: ArchiveFormat.Zip or ArchiveFormat.SevenZip, IsEncrypted: false })
            {
                var folder = string.IsNullOrEmpty(_currentArchiveFolder?.Key) ? _listing.FileName : _currentArchiveFolder!.Key;
                return $"Drop to add to {folder}";
            }

            return "Drop an archive to open, or files to create a new archive";
        }
    }

    /// <summary>
    /// Prepares file system paths for dragging selected rows out to Explorer / Desktop.
    /// In archive mode, extracts the selection to a temporary staging folder first.
    /// Files are staged flat (no internal archive subfolders); folders keep only their own subtree.
    /// </summary>
    public async Task<string[]> PrepareDragOutPathsAsync(IReadOnlyList<EntryRow> rows)
    {
        if (rows.Count == 0)
        {
            return Array.Empty<string>();
        }

        if (!_isArchiveMode)
        {
            return rows
                .Select(r => r.Key)
                .Where(p => File.Exists(p) || Directory.Exists(p))
                .ToArray();
        }

        if (_listing is null || string.IsNullOrEmpty(_archivePath))
        {
            return Array.Empty<string>();
        }

        var (proceed, password) = EnsureArchivePassword();
        if (!proceed)
        {
            return Array.Empty<string>();
        }

        var stageRoot = Path.Combine(Path.GetTempPath(), "KaloZip", "Drag", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stageRoot);

        try
        {
            var fileRows = rows.Where(r => !r.IsDirectory).ToList();
            var dirRows = rows.Where(r => r.IsDirectory).ToList();
            var resultPaths = new List<string>();

            if (fileRows.Count > 0)
            {
                var fileKeys = new HashSet<string>(fileRows.Select(r => r.Key), StringComparer.OrdinalIgnoreCase);
                await _archive.ExtractAsync(
                    _archivePath,
                    _listing,
                    fileKeys,
                    new ExtractOptions
                    {
                        DestinationDirectory = stageRoot,
                        Password = password,
                        Overwrite = OverwritePolicy.Overwrite,
                        KeepPaths = false,
                    });

                resultPaths.AddRange(Directory.GetFiles(stageRoot));
            }

            if (dirRows.Count > 0)
            {
                var dirStage = fileRows.Count > 0 ? Path.Combine(stageRoot, "_dirs") : stageRoot;
                Directory.CreateDirectory(dirStage);

                var dirKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var row in dirRows)
                {
                    var prefix = row.Key.TrimEnd('/') + "/";
                    foreach (var entry in _listing.Entries.Where(e => e.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                    {
                        dirKeys.Add(entry.Key);
                    }

                    dirKeys.Add(row.Key);
                }

                await _archive.ExtractAsync(
                    _archivePath,
                    _listing,
                    dirKeys,
                    new ExtractOptions
                    {
                        DestinationDirectory = dirStage,
                        Password = password,
                        Overwrite = OverwritePolicy.Overwrite,
                        KeepPaths = true,
                    });

                foreach (var row in dirRows)
                {
                    var relative = row.Key.Trim('/').Replace('/', Path.DirectorySeparatorChar);
                    var candidate = Path.Combine(dirStage, relative);
                    if (Directory.Exists(candidate))
                    {
                        resultPaths.Add(candidate);
                    }
                }

                if (resultPaths.Count == 0)
                {
                    resultPaths.AddRange(Directory.GetFileSystemEntries(dirStage));
                }
            }

            return resultPaths.ToArray();
        }
        catch (Exception ex)
        {
            _dialogs.ShowError($"Couldn't prepare files for drag-out: {ex.Message}", "Drag and drop");
        }

        return Array.Empty<string>();
    }

    /// <summary>Handles files/folders dropped onto a node in the left Folders tree pane.</summary>
    public async Task HandleTreeDropAsync(TreeNode? targetNode, IReadOnlyList<string> paths)
    {
        var valid = paths
            .Where(p => !IsDragStagePath(p) && (File.Exists(p) || Directory.Exists(p)))
            .ToList();
        if (valid.Count == 0)
        {
            return;
        }

        if (valid.Count == 1 && File.Exists(valid[0]) && ArchiveFormats.FromExtension(valid[0]) != ArchiveFormat.Unknown)
        {
            await _shell.OpenArchiveAsync(valid[0]);
            return;
        }

        if (_isArchiveMode && _listing is { Format: ArchiveFormat.Zip or ArchiveFormat.SevenZip, IsEncrypted: false } && !string.IsNullOrEmpty(_archivePath))
        {
            var targetFolder = targetNode is null || targetNode.IsRoot ? null : targetNode.LocationKey;
            var compression = Enum.TryParse<CompressionPreset>(_settings.Current.DefaultCompression, ignoreCase: true, out var parsed)
                ? parsed
                : CompressionPreset.Normal;

            var outcome = await ProgressWindow.RunAsync(
                Application.Current?.MainWindow,
                "Updating archive",
                "Adding",
                async (progress, ct) =>
                {
                    await _archive.AddEntriesAsync(_archivePath, valid, targetFolder, compression, _password, progress, ct);
                    return true;
                });

            if (outcome.WasCancelled)
            {
                _dialogs.ShowInfo("Adding was cancelled. The archive wasn't changed.", "Add files");
                return;
            }

            if (outcome.Error is ArchiveException archiveError)
            {
                _dialogs.ShowError(archiveError.Message, "Couldn't add files");
                return;
            }

            if (outcome.Error is not null)
            {
                _dialogs.ShowError($"KaloZip couldn't add those files: {outcome.Error.Message}", "Couldn't add files");
                return;
            }

            await RefreshAsync();
            return;
        }

        await HandleExternalDropAsync(valid);
    }

    /// <summary>Prepares file system paths when dragging a folder node out of the left Folders tree pane.</summary>
    public async Task<string[]> PrepareTreeDragOutPathsAsync(TreeNode node)
    {
        if (node.IsPlaceholder)
        {
            return Array.Empty<string>();
        }

        if (!_isArchiveMode)
        {
            return Directory.Exists(node.LocationKey) ? [node.LocationKey] : Array.Empty<string>();
        }

        if (_listing is null || string.IsNullOrEmpty(_archivePath))
        {
            return Array.Empty<string>();
        }

        var (proceed, password) = EnsureArchivePassword();
        if (!proceed)
        {
            return Array.Empty<string>();
        }

        var stageRoot = Path.Combine(Path.GetTempPath(), "KaloZip", "Drag", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stageRoot);

        HashSet<string>? selectedKeys = null;
        if (!node.IsRoot && !string.IsNullOrEmpty(node.LocationKey))
        {
            var prefix = node.LocationKey.TrimEnd('/') + "/";
            selectedKeys = new HashSet<string>(
                _listing.Entries
                    .Where(e => e.Key.Equals(node.LocationKey, StringComparison.OrdinalIgnoreCase) ||
                                e.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    .Select(e => e.Key),
                StringComparer.OrdinalIgnoreCase);
            if (selectedKeys.Count == 0)
            {
                return Array.Empty<string>();
            }
        }

        try
        {
            await _archive.ExtractAsync(
                _archivePath,
                _listing,
                selectedKeys,
                new ExtractOptions
                {
                    DestinationDirectory = stageRoot,
                    Password = password,
                    Overwrite = OverwritePolicy.Overwrite,
                    KeepPaths = true,
                });

            if (!node.IsRoot && !string.IsNullOrEmpty(node.LocationKey))
            {
                var relative = node.LocationKey.Trim('/').Replace('/', Path.DirectorySeparatorChar);
                var candidate = Path.Combine(stageRoot, relative);
                if (Directory.Exists(candidate))
                {
                    return [candidate];
                }
            }

            return Directory.GetFileSystemEntries(stageRoot);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError($"Couldn't prepare folder for drag-out: {ex.Message}", "Drag and drop");
            return Array.Empty<string>();
        }
    }

    // ---------------------------------------------------------------------
    // Extract
    // ---------------------------------------------------------------------

    private (bool Proceed, string? Password) EnsureArchivePassword()
    {
        if (_listing is null || !_listing.IsEncrypted)
        {
            return (true, null);
        }

        if (!string.IsNullOrEmpty(_password))
        {
            return (true, _password);
        }

        var entered = _dialogs.PromptPassword(
            $"Password for '{_listing.FileName}'",
            "This archive is password protected. Enter its password to continue.");
        if (entered is null)
        {
            return (false, null);
        }

        _password = entered;
        return (true, entered);
    }

    private static bool IsPasswordError(string message) =>
        message.Contains("password", StringComparison.OrdinalIgnoreCase);

    private string SuggestedExtractFolder()
    {
        var archive = _archivePath ?? "Archive";
        var directory = Path.GetDirectoryName(archive) ?? "";
        var stem = Path.GetFileNameWithoutExtension(archive);
        if (string.IsNullOrWhiteSpace(stem))
        {
            stem = "Extracted";
        }

        return Path.Combine(directory, stem);
    }

    private async Task ExtractQuickAsync()
    {
        if (!_isArchiveMode)
        {
            var archiveRow = SelectedArchiveFile;
            if (archiveRow is not null)
            {
                await _shell.OpenArchiveAsync(archiveRow.Key, openExtractDialog: true);
            }

            return;
        }

        if (_listing is null || _archivePath is null)
        {
            return;
        }

        var (proceed, password) = EnsureArchivePassword();
        if (!proceed)
        {
            return;
        }

        var keys = _selectedRows.Count > 0 ? _selectedRows.Select(r => r.Key).ToList() : null;
        var destination = SuggestedExtractFolder();
        var outcome = await RunExtractAsync(destination, keys, OverwritePolicy.Ask, keepPaths: true, password, "Extracting", "Extracting");
        FinishExtraction(outcome, destination, _settings.Current.OpenFolderAfterExtract);
    }

    private async Task ExtractWithDialogAsync()
    {
        if (!_isArchiveMode)
        {
            var archiveRow = SelectedArchiveFile;
            if (archiveRow is not null)
            {
                await _shell.OpenArchiveAsync(archiveRow.Key, openExtractDialog: true);
            }

            return;
        }

        if (_listing is null || _archivePath is null)
        {
            return;
        }

        var dialogViewModel = new ExtractDialogViewModel(
            _archivePath,
            _listing,
            SuggestedExtractFolder(),
            OverwritePolicy.Ask,
            _password,
            _settings.Current.OpenFolderAfterExtract,
            _selectedRows.Count);
        if (!_dialogs.ShowExtractDialog(dialogViewModel))
        {
            return;
        }

        var choice = dialogViewModel.BuildResult();
        var password = choice.Password;
        if (_listing.IsEncrypted && string.IsNullOrEmpty(password))
        {
            password = _dialogs.PromptPassword(
                $"Password for '{_listing.FileName}'",
                "This archive is password protected. Enter its password to continue.");
            if (password is null)
            {
                return;
            }
        }

        var keys = choice.SelectedOnly ? _selectedRows.Select(r => r.Key).ToList() : null;
        var outcome = await RunExtractAsync(choice.DestinationDirectory, keys, choice.Overwrite, choice.KeepPaths, password, "Extracting", "Extracting");
        if (outcome.IsSuccess && !string.IsNullOrEmpty(password))
        {
            _password = password;
        }

        FinishExtraction(outcome, choice.DestinationDirectory, choice.OpenAfterExtract);
    }

    private async Task<ProgressOutcome<ExtractResult>> RunExtractAsync(
        string destination,
        IReadOnlyCollection<string>? selectedKeys,
        OverwritePolicy policy,
        bool keepPaths,
        string? password,
        string title,
        string verb)
    {
        ConflictDecision? remembered = null;
        Func<string, ConflictDecision>? resolver = null;
        if (policy == OverwritePolicy.Ask)
        {
            resolver = target =>
            {
                var dispatcher = Application.Current?.Dispatcher;
                if (dispatcher is null)
                {
                    return ConflictDecision.Cancel;
                }

                return dispatcher.Invoke(() =>
                {
                    if (remembered is ConflictDecision applied)
                    {
                        return applied;
                    }

                    var folder = Path.GetDirectoryName(target) ?? destination;
                    var name = Path.GetFileName(target);
                    var choice = _dialogs.AskConflict(name, folder);
                    if (choice is null)
                    {
                        return ConflictDecision.Cancel;
                    }

                    if (choice.ApplyToAll)
                    {
                        remembered = choice.Decision;
                    }

                    return choice.Decision;
                });
            };
        }

        var options = new ExtractOptions
        {
            DestinationDirectory = destination,
            Overwrite = policy,
            KeepPaths = keepPaths,
            Password = password,
            ResolveConflict = resolver,
        };

        var path = _archivePath!;
        var listing = _listing!;
        return await ProgressWindow.RunAsync(
            Application.Current?.MainWindow,
            title,
            verb,
            (progress, ct) => _archive.ExtractAsync(path, listing, selectedKeys, options, progress, ct));
    }

    private void FinishExtraction(ProgressOutcome<ExtractResult> outcome, string destination, bool openFolder)
    {
        if (outcome.WasCancelled)
        {
            SessionLogService.Write("Extract", $"Cancelled: {_listing?.FileName ?? _archivePath}");
            _dialogs.ShowInfo("Extraction was cancelled. Files that were already extracted are kept.", "Extract");
            return;
        }

        if (outcome.Error is ArchiveException archiveError)
        {
            if (IsPasswordError(archiveError.Message))
            {
                _password = null;
            }

            SessionLogService.Write("Extract", $"Failed ({_listing?.FileName ?? _archivePath} -> {destination}): {archiveError.Message}");
            _dialogs.ShowExtractError(archiveError.Message, "Couldn't extract");
            return;
        }

        if (outcome.Error is not null)
        {
            SessionLogService.Write("Extract", $"Failed ({_listing?.FileName ?? _archivePath} -> {destination}): {outcome.Error.Message}");
            _dialogs.ShowExtractError($"KaloZip couldn't extract the files. ({outcome.Error.Message})", "Couldn't extract");
            return;
        }

        var result = outcome.Result!;
        SessionLogService.Write("Extract", $"OK ({_listing?.FileName ?? _archivePath} -> {destination}): {result.FilesExtracted} extracted, {result.FilesSkipped} skipped");
        if (result.FilesExtracted == 0 && result.FilesSkipped > 0)
        {
            _dialogs.ShowInfo(
                $"Nothing was extracted — {Fmt.Count(result.FilesSkipped, "existing file")} already {(result.FilesSkipped == 1 ? "exists" : "exist")} in:\n{destination}",
                "Nothing extracted");
            return;
        }

        if (openFolder && ShellHelper.OpenFolder(destination))
        {
            return;
        }

        var skipped = result.FilesSkipped > 0 ? $" ({result.FilesSkipped:N0} skipped)" : "";
        _dialogs.ShowInfo(
            $"Extracted {Fmt.Count(result.FilesExtracted, "file")}{skipped} to:\n{destination}",
            "Extraction complete");
    }

    // ---------------------------------------------------------------------
    // Test
    // ---------------------------------------------------------------------

    private async Task TestAsync()
    {
        if (!_isArchiveMode)
        {
            var targets = _selectedRows
                .Where(r => !r.IsDirectory && IsArchiveFilePath(r.Key))
                .Select(r => r.Key)
                .ToList();
            foreach (var file in targets)
            {
                await TestStandaloneFileAsync(file);
            }

            return;
        }

        if (_listing is null || _archivePath is null)
        {
            return;
        }

        var (proceed, password) = EnsureArchivePassword();
        if (!proceed)
        {
            return;
        }

        var path = _archivePath;
        var name = _listing.FileName;
        var outcome = await ProgressWindow.RunAsync(
            Application.Current?.MainWindow,
            "Testing archive",
            "Testing",
            (progress, ct) => _archive.TestAsync(path, password, progress, ct));

        if (outcome.WasCancelled)
        {
            _dialogs.ShowInfo("The test was cancelled.", "Test archive");
            return;
        }

        if (outcome.Error is ArchiveException archiveError)
        {
            if (!string.IsNullOrEmpty(password) && IsPasswordError(archiveError.Message))
            {
                _password = null;
            }

            _dialogs.ShowError(archiveError.Message, "Test failed");
            return;
        }

        if (outcome.Error is not null)
        {
            _dialogs.ShowError($"KaloZip couldn't test the archive. ({outcome.Error.Message})", "Test failed");
            return;
        }

        ReportTestResult(outcome.Result!, name);
    }

    private async Task TestStandaloneFileAsync(string path)
    {
        var name = Path.GetFileName(path);
        string? password = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var outcome = await ProgressWindow.RunAsync(
                Application.Current?.MainWindow,
                "Testing archive",
                "Testing",
                (progress, ct) => _archive.TestAsync(path, password, progress, ct));

            if (outcome.WasCancelled)
            {
                _dialogs.ShowInfo("The test was cancelled.", "Test archive");
                return;
            }

            if (outcome.Error is ArchiveException archiveError)
            {
                if (attempt == 0 && IsPasswordError(archiveError.Message))
                {
                    password = _dialogs.PromptPassword(
                        $"Password for '{name}'",
                        "This archive is password protected. Enter its password to continue.");
                    if (password is null)
                    {
                        return;
                    }

                    continue;
                }

                _dialogs.ShowError($"{name}: {archiveError.Message}", "Test failed");
                return;
            }

            if (outcome.Error is not null)
            {
                _dialogs.ShowError($"KaloZip couldn't test '{name}'. ({outcome.Error.Message})", "Test failed");
                return;
            }

            ReportTestResult(outcome.Result!, name);
            return;
        }
    }

    private void ReportTestResult(TestResult result, string name)
    {
        if (result.IsOk)
        {
            _dialogs.ShowInfo(
                $"No errors found.\n\n{Fmt.Count(result.FilesTested, "file")} checked · {Fmt.Size(result.BytesTested)}\n{name}",
                "Test complete");
            return;
        }

        var lines = result.Failures.Take(12).Select(f => $"• {f.Key}\n   {f.Error}").ToList();
        if (result.Failures.Count > 12)
        {
            lines.Add($"… and {result.Failures.Count - 12:N0} more");
        }

        _dialogs.ShowError(
            $"{Fmt.Count(result.Failures.Count, "problem")} found in '{name}':\n\n{string.Join("\n", lines)}\n\nExtract the files that are still intact and consider replacing this archive.",
            "Problems found");
    }

    // ---------------------------------------------------------------------
    // Delete
    // ---------------------------------------------------------------------

    private bool EnsureArchiveEditable()
    {
        if (_listing is null)
        {
            return false;
        }

        if (_listing.IsEncrypted)
        {
            _dialogs.ShowInfo(
                "This archive is password protected. Editing protected archives isn't supported yet.\n\nYou can still open it, extract files and test it.",
                "Can't edit this archive");
            return false;
        }

        return true;
    }

    private async Task DeleteAsync()
    {
        if (_selectedRows.Count == 0)
        {
            return;
        }

        if (_isArchiveMode)
        {
            await DeleteFromArchiveAsync();
            return;
        }

        await DeleteFromFolderAsync();
    }

    private async Task DeleteFromArchiveAsync()
    {
        if (!EnsureArchiveEditable() || _listing is null || _archivePath is null)
        {
            return;
        }

        var rows = _selectedRows.ToList();
        if (_settings.Current.ConfirmBeforeDelete)
        {
            string message;
            if (rows.Count == 1)
            {
                message = $"Delete '{rows[0].Name}' from '{_listing.FileName}'?"
                          + (rows[0].IsDirectory ? "\n\nEverything inside this folder is removed too." : "")
                          + "\n\nThis can't be undone.";
            }
            else
            {
                message = $"Delete {rows.Count:N0} selected items from '{_listing.FileName}'?\n\nThis can't be undone.";
            }

            if (!_dialogs.Confirm(message, "Delete items"))
            {
                return;
            }
        }

        var keys = rows.Select(r => r.Key).ToList();
        var path = _archivePath;
        var outcome = await ProgressWindow.RunAsync(
            Application.Current?.MainWindow,
            "Updating archive",
            "Deleting",
            async (progress, ct) =>
            {
                await _archive.DeleteEntriesAsync(path, keys, null, progress, ct);
                return true;
            });

        if (outcome.WasCancelled)
        {
            _dialogs.ShowInfo("Deleting was cancelled. The archive wasn't changed.", "Delete items");
            return;
        }

        if (outcome.Error is ArchiveException archiveError)
        {
            _dialogs.ShowError(archiveError.Message, "Couldn't delete items");
            return;
        }

        if (outcome.Error is not null)
        {
            _dialogs.ShowError($"KaloZip couldn't update the archive. ({outcome.Error.Message})", "Couldn't delete items");
            return;
        }

        await ReloadArchiveAsync(_location);
    }

    private async Task DeleteFromFolderAsync()
    {
        var targets = _selectedRows.ToList();
        if (_settings.Current.ConfirmBeforeDelete)
        {
            string message;
            if (targets.Count == 1)
            {
                message = targets[0].IsDirectory
                    ? $"Move folder '{targets[0].Name}' and everything inside it to the Recycle Bin?"
                    : $"Move '{targets[0].Name}' to the Recycle Bin?";
            }
            else
            {
                message = $"Move {targets.Count:N0} items to the Recycle Bin?";
            }

            if (!_dialogs.Confirm(message + "\n\nYou can restore them from the Recycle Bin if needed.", "Delete items"))
            {
                return;
            }
        }

        var failures = new List<string>();
        await Task.Run(() =>
        {
            foreach (var target in targets)
            {
                try
                {
                    RecycleBin.Delete(target.Key);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failures.Add($"{target.Name}: {ex.Message}");
                }
            }
        });

        if (failures.Count > 0)
        {
            var lines = failures.Take(8).Select(f => "• " + f).ToList();
            if (failures.Count > 8)
            {
                lines.Add($"… and {failures.Count - 8} more");
            }

            _dialogs.ShowError("Some items couldn't be deleted:\n\n" + string.Join("\n", lines), "Couldn't delete everything");
        }

        await RefreshAsync();
    }

    // ---------------------------------------------------------------------
    // Rename
    // ---------------------------------------------------------------------

    private async Task RenameAsync()
    {
        var row = _primarySelection;
        if (row is null || _selectedRows.Count != 1)
        {
            return;
        }

        if (_isArchiveMode)
        {
            await RenameInArchiveAsync(row);
        }
        else
        {
            await RenameOnDiskAsync(row);
        }
    }

    private async Task RenameInArchiveAsync(EntryRow row)
    {
        if (!EnsureArchiveEditable() || _listing is null || _archivePath is null)
        {
            return;
        }

        var entered = _dialogs.Prompt($"Rename {Kind(row)}", $"Enter a new name for '{row.Name}':", row.Name, multiline: false, okLabel: "Rename");
        if (entered is null)
        {
            return;
        }

        var newName = entered.Trim();
        if (newName == row.Name)
        {
            return;
        }

        if (!IsValidItemName(newName, out var reason))
        {
            _dialogs.ShowInfo(reason, "That name can't be used");
            return;
        }

        var slash = row.Key.LastIndexOf('/');
        var parent = slash >= 0 ? row.Key[..slash] : "";
        var newKey = parent.Length > 0 ? parent + "/" + newName : newName;

        var oldKey = row.Key;
        var path = _archivePath;
        var outcome = await ProgressWindow.RunAsync(
            Application.Current?.MainWindow,
            "Updating archive",
            "Renaming",
            async (progress, ct) =>
            {
                await _archive.RenameEntryAsync(path, oldKey, newKey, null, progress, ct);
                return true;
            });

        if (outcome.WasCancelled)
        {
            _dialogs.ShowInfo("Renaming was cancelled. The archive wasn't changed.", "Rename");
            return;
        }

        if (outcome.Error is ArchiveException archiveError)
        {
            _dialogs.ShowError(archiveError.Message, "Couldn't rename");
            return;
        }

        if (outcome.Error is not null)
        {
            _dialogs.ShowError($"KaloZip couldn't update the archive. ({outcome.Error.Message})", "Couldn't rename");
            return;
        }

        await ReloadArchiveAsync(_location);
    }

    private async Task RenameOnDiskAsync(EntryRow row)
    {
        if (!File.Exists(row.Key) && !Directory.Exists(row.Key))
        {
            _dialogs.ShowInfo("KaloZip can't find this item anymore.", "Rename");
            await RefreshAsync();
            return;
        }

        var entered = _dialogs.Prompt($"Rename {Kind(row)}", $"Enter a new name for '{row.Name}':", row.Name, multiline: false, okLabel: "Rename");
        if (entered is null)
        {
            return;
        }

        var newName = entered.Trim();
        if (newName == row.Name)
        {
            return;
        }

        if (!IsValidItemName(newName, out var reason))
        {
            _dialogs.ShowInfo(reason, "That name can't be used");
            return;
        }

        var directory = Path.GetDirectoryName(row.Key) ?? "";
        var target = Path.Combine(directory, newName);
        if (File.Exists(target) || Directory.Exists(target))
        {
            _dialogs.ShowInfo($"An item named '{newName}' already exists in this folder. Choose a different name.", "That name is already in use");
            return;
        }

        try
        {
            if (row.IsDirectory)
            {
                Directory.Move(row.Key, target);
            }
            else
            {
                File.Move(row.Key, target);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _dialogs.ShowError($"KaloZip couldn't rename this item. ({ex.Message})", "Couldn't rename");
            return;
        }

        await RefreshAsync();
    }

    private static string Kind(EntryRow row) => row.IsDirectory ? "folder" : "file";

    private static bool IsValidItemName(string name, out string reason)
    {
        if (name.Length == 0)
        {
            reason = "Enter a name.";
            return false;
        }

        if (name is "." or "..")
        {
            reason = "That name is reserved by Windows. Choose a different name.";
            return false;
        }

        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            reason = "A name can't contain any of these characters: \\ / : * ? \" < > |";
            return false;
        }

        if (name.EndsWith('.') || name.EndsWith(' '))
        {
            reason = "A name can't end with a dot or a space.";
            return false;
        }

        reason = "";
        return true;
    }

    // ---------------------------------------------------------------------
    // Info / properties
    // ---------------------------------------------------------------------

    private void ShowInfo()
    {
        var model = _isArchiveMode ? BuildArchiveInfo() : BuildFolderInfo();
        if (model is not null)
        {
            _dialogs.ShowInfoWindow(model);
        }
    }

    private InfoModel? BuildArchiveInfo()
    {
        if (_listing is null || _archivePath is null)
        {
            return null;
        }

        var directory = Path.GetDirectoryName(_archivePath) ?? "";
        var fileName = _listing.FileName;

        if (_selectedRows.Count == 0)
        {
            var total = _listing.TotalUncompressedSize;
            var packed = _listing.TotalCompressedSize;
            var ratio = total > 0 ? $" ({packed * 100.0 / total:0}%)" : "";
            var saved = total > 0 && packed <= total ? $" · saved {100 - (packed * 100.0 / total):0}%" : "";
            var rows = new List<InfoRow>
            {
                new("Type", "ZIP archive"),
                new("Location", directory),
                new("Size on disk", $"{Fmt.Size(_listing.FileSize)} ({_listing.FileSize:N0} bytes)"),
                new("Files", $"{_listing.FileCount:N0}"),
                new("Folders", $"{_listing.FolderCount:N0}"),
                new("Original size", $"{Fmt.Size(total)} ({total:N0} bytes)"),
                new("Compressed size", $"{Fmt.Size(packed)}{ratio}{saved}"),
                new("Encryption", _listing.IsEncrypted ? "Yes — files are password protected" : "No"),
                new("Modified", Fmt.Date(File.GetLastWriteTime(_archivePath))),
            };
            return new InfoModel
            {
                Title = "Archive properties",
                Heading = fileName,
                Subheading = directory,
                Rows = rows,
                Comment = _listing.Comment,
                Note = _listing.IsEncrypted
                    ? "Tip: run Test (Alt+T) to check every file. Editing password-protected archives isn't supported yet."
                    : "Tip: run Test (Alt+T) to check every file's CRC-32 for errors.",
            };
        }

        if (_selectedRows.Count == 1)
        {
            var row = _selectedRows[0];
            var parent = row.Key.Contains('/') ? row.Key[..row.Key.LastIndexOf('/')] : "";
            var parentLabel = parent.Length == 0 ? "Top level" : parent;

            if (row.IsDirectory)
            {
                var folder = _archiveRoot?.Find(row.Key);
                var fileCount = folder is null ? 0 : CountFiles(folder);
                var rows = new List<InfoRow>
                {
                    new("Type", "Folder"),
                    new("Archive", fileName),
                    new("Location", $"Inside the archive · {parentLabel}"),
                    new("Files inside", $"{fileCount:N0}"),
                    new("Size", Fmt.Size(row.Size)),
                    new("Packed", row.PackedSize is long p ? Fmt.Size(p) : "—"),
                    new("Modified", Fmt.Date(row.Modified)),
                    new("Attributes", row.AttributesText),
                };
                return new InfoModel
                {
                    Title = "Folder properties",
                    Heading = row.Name,
                    Subheading = $"Inside {fileName}",
                    Rows = rows,
                };
            }

            var entry = _listing.Entries.FirstOrDefault(e => string.Equals(e.Key, row.Key, StringComparison.Ordinal));
            var fileRows = new List<InfoRow>
            {
                new("Type", $"{row.TypeLabel} file"),
                new("Archive", fileName),
                new("Location", $"Inside the archive · {parentLabel}"),
                new("Size", $"{Fmt.Size(row.Size)} ({row.Size:N0} bytes)"),
                new("Packed", row.PackedSize is long packed ? $"{Fmt.Size(packed)} ({row.RatioText})" : "—"),
                new("Compression", string.IsNullOrEmpty(entry?.Method) ? "—" : entry!.Method),
                new("Modified", Fmt.Date(row.Modified)),
                new("CRC-32", row.CrcText),
                new("Encrypted", row.IsEncrypted ? "Yes" : "No"),
                new("Attributes", row.AttributesText),
            };
            return new InfoModel
            {
                Title = "File properties",
                Heading = row.Name,
                Subheading = $"Inside {fileName}",
                Rows = fileRows,
            };
        }

        var selectedSize = _selectedRows.Sum(r => r.Size);
        return new InfoModel
        {
            Title = "Selection properties",
            Heading = $"{_selectedRows.Count:N0} items selected",
            Subheading = $"Inside {fileName}",
            Rows = new List<InfoRow>
            {
                new("Archive", fileName),
                new("Selected", Fmt.Count(_selectedRows.Count, "item")),
                new("Total size", Fmt.Size(selectedSize)),
            },
        };
    }

    private static int CountFiles(ArchiveFolder folder) =>
        folder.Files.Count + folder.Folders.Values.Sum(CountFiles);

    private InfoModel? BuildFolderInfo()
    {
        if (_selectedRows.Count == 0)
        {
            var info = new DirectoryInfo(_location);
            if (!info.Exists)
            {
                return null;
            }

            long size = 0;
            int files = 0;
            int folders = 0;
            foreach (var row in _allRows)
            {
                if (row.IsDirectory)
                {
                    folders++;
                }
                else
                {
                    files++;
                    size += row.Size;
                }
            }

            var rows = new List<InfoRow>
            {
                new("Type", "Folder"),
                new("Location", info.FullName),
                new("Items", $"{Fmt.Count(files, "file")}, {Fmt.Count(folders, "folder")}"),
                new("Size", Fmt.Size(size)),
                new("Modified", Fmt.Date(info.LastWriteTime)),
                new("Created", Fmt.Date(info.CreationTime)),
                new("Attributes", EntryRow.AttributesFromFileSystem(info.Attributes)),
            };
            return new InfoModel
            {
                Title = "Folder properties",
                Heading = string.IsNullOrEmpty(info.Name) ? info.FullName : info.Name,
                Subheading = info.FullName,
                Rows = rows,
            };
        }

        if (_selectedRows.Count == 1)
        {
            var row = _selectedRows[0];
            var rows = new List<InfoRow>
            {
                new("Type", row.IsDirectory ? "Folder" : $"{row.TypeLabel} file"),
                new("Location", Path.GetDirectoryName(row.Key) ?? ""),
                new("Size", row.IsDirectory ? "Calculated when opened" : $"{Fmt.Size(row.Size)} ({row.Size:N0} bytes)"),
                new("Modified", Fmt.Date(row.Modified)),
                new("Attributes", row.AttributesText),
            };

            if (!row.IsDirectory && File.Exists(row.Key))
            {
                var file = new FileInfo(row.Key);
                rows.Insert(1, new InfoRow("File name", file.Name));
                rows.Add(new InfoRow("Created", Fmt.Date(file.CreationTime)));
            }
            else if (row.IsDirectory)
            {
                rows.Add(new InfoRow("Contains", "Open the folder to see its contents"));
            }

            return new InfoModel
            {
                Title = row.IsDirectory ? "Folder properties" : "File properties",
                Heading = row.Name,
                Subheading = Path.GetDirectoryName(row.Key) ?? "",
                Rows = rows,
            };
        }

        var selectedSize = _selectedRows.Sum(r => r.Size);
        return new InfoModel
        {
            Title = "Selection properties",
            Heading = $"{_selectedRows.Count:N0} items selected",
            Subheading = _location,
            Rows = new List<InfoRow>
            {
                new("Selected", Fmt.Count(_selectedRows.Count, "item")),
                new("Total size", $"{Fmt.Size(selectedSize)} (files only; folders not included)"),
            },
        };
    }

    // ---------------------------------------------------------------------
    // Comment
    // ---------------------------------------------------------------------

    private void ToggleComment()
    {
        if (!_isArchiveMode)
        {
            return;
        }

        _showCommentPane = !_showCommentPane;
        OnPropertyChanged(nameof(IsCommentPaneVisible));
    }

    private async Task EditCommentAsync()
    {
        if (!_isArchiveMode || !EnsureArchiveEditable() || _listing is null || _archivePath is null)
        {
            return;
        }

        var current = _listing.Comment ?? "";
        var entered = _dialogs.Prompt(
            "Archive comment",
            "Add a note about what's inside this archive. It's stored in the ZIP and shown by other archive tools too. Leave it empty to remove the comment.",
            current,
            multiline: true,
            okLabel: "Save comment");
        if (entered is null)
        {
            return;
        }

        var updated = entered.Replace("\r\n", "\n").Trim();
        if (string.Equals(updated, current.Trim(), StringComparison.Ordinal))
        {
            return;
        }

        var path = _archivePath;
        var outcome = await ProgressWindow.RunAsync(
            Application.Current?.MainWindow,
            "Updating archive",
            "Saving comment",
            async (progress, ct) =>
            {
                await _archive.SetCommentAsync(path, updated, null, progress, ct);
                return true;
            });

        if (outcome.WasCancelled)
        {
            _dialogs.ShowInfo("Saving the comment was cancelled. The archive wasn't changed.", "Comment");
            return;
        }

        if (outcome.Error is ArchiveException archiveError)
        {
            _dialogs.ShowError(archiveError.Message, "Couldn't save comment");
            return;
        }

        if (outcome.Error is not null)
        {
            _dialogs.ShowError($"KaloZip couldn't update the archive. ({outcome.Error.Message})", "Couldn't save comment");
            return;
        }

        _showCommentPane = true;
        await ReloadArchiveAsync(_location);
    }

    // ---------------------------------------------------------------------

    private static bool IsArchiveFilePath(string path) =>
        ArchiveFormats.FromExtension(path) != ArchiveFormat.Unknown;
}
