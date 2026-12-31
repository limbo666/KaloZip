using KaloZip.App.Infrastructure;
using KaloZip.App.Services;
using KaloZip.Core.Models;

namespace KaloZip.App.ViewModels;

/// <summary>Selectable swatch item shown in the Settings archive-icon picker.</summary>
public sealed class ArchiveIconItemViewModel : ObservableObject
{
    private bool _isSelected;

    public ArchiveIconItemViewModel(ArchiveIconOption option)
    {
        Key = option.Key;
        Label = option.Label;
        PreviewUri = option.PreviewUri;
    }

    public string Key { get; }

    public string Label { get; }

    public string PreviewUri { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}

/// <summary>Backs the redesigned 4-tab Settings window.</summary>
public sealed class SettingsViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private string? _recentMessage;

    private int _themeIndex;
    private int _formatIndex;
    private int _compressionIndex;
    private bool _openFolderAfterExtract;
    private bool _confirmBeforeDelete;
    private bool _openAfterQuickZip;
    private bool _muteSuccessMessages;
    private bool _enableSessionLog;
    private bool _largeToolbarButtons;

    // Individual Windows Explorer integration options.
    private bool _menuOpenWith;
    private bool _menuExtractHere;
    private bool _menuExtractTo;
    private bool _menuAddToArchive;
    private bool _menuQuickZip;
    private bool _menuDragDropExtract;
    private bool _fileAssociationsEnabled;
    private string _selectedArchiveIcon;

    // Customizable Browse toolbar buttons.
    private bool _showAdd;
    private bool _showExtract;
    private bool _showExtractTo;
    private bool _showTest;
    private bool _showView;
    private bool _showRename;
    private bool _showDelete;
    private bool _showInfo;
    private bool _showComment;
    private bool _showTools;

    public SettingsViewModel(SettingsService settings)
    {
        _settings = settings;
        _themeIndex = Array.IndexOf(ThemeService.ValidThemes, settings.Current.Theme);
        if (_themeIndex < 0)
        {
            _themeIndex = 0;
        }

        _formatIndex = settings.Current.DefaultFormat switch
        {
            "SevenZip" => 1,
            "Tar" => 2,
            "GZip" => 3,
            "BZip2" => 4,
            _ => 0,
        };
        _compressionIndex = settings.Current.DefaultCompression switch
        {
            "Store" => 0,
            "Fast" => 1,
            "Maximum" => 3,
            _ => 2,
        };
        _openFolderAfterExtract = settings.Current.OpenFolderAfterExtract;
        _confirmBeforeDelete = settings.Current.ConfirmBeforeDelete;
        _openAfterQuickZip = settings.Current.OpenAfterQuickZip;
        _muteSuccessMessages = settings.Current.MuteSuccessMessages;
        _enableSessionLog = settings.Current.EnableSessionLog;
        _largeToolbarButtons = settings.Current.LargeToolbarButtons;

        // Read actual live HKCU registration state so Settings always reflects reality.
        _menuOpenWith = ShellIntegrationService.IsOpenWithEnabled;
        _menuExtractHere = ShellIntegrationService.IsExtractHereEnabled;
        _menuExtractTo = ShellIntegrationService.IsExtractToEnabled;
        _menuAddToArchive = ShellIntegrationService.IsAddToArchiveEnabled;
        _menuQuickZip = ShellIntegrationService.IsQuickZipEnabled;
        _menuDragDropExtract = ShellIntegrationService.IsDragDropExtractEnabled;
        _fileAssociationsEnabled = ShellIntegrationService.AreFileAssociationsEnabled;
        _selectedArchiveIcon = ShellIntegrationService.SanitizeArchiveIconKey(settings.Current.ArchiveIcon);

        ArchiveIcons = ShellIntegrationService.ArchiveIconChoices
            .Select(opt => new ArchiveIconItemViewModel(opt)
            {
                IsSelected = string.Equals(opt.Key, _selectedArchiveIcon, StringComparison.OrdinalIgnoreCase),
            })
            .ToList();

        var hidden = new HashSet<string>(settings.Current.HiddenToolbarButtons ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
        _showAdd = !hidden.Contains("Add");
        _showExtract = !hidden.Contains("Extract");
        _showExtractTo = !hidden.Contains("ExtractTo");
        _showTest = !hidden.Contains("Test");
        _showView = !hidden.Contains("View");
        _showRename = !hidden.Contains("Rename");
        _showDelete = !hidden.Contains("Delete");
        _showInfo = !hidden.Contains("Info");
        _showComment = !hidden.Contains("Comment");
        _showTools = !hidden.Contains("Tools");

        ClearRecentCommand = new RelayCommand(ClearRecent);
        OpenLogCommand = new RelayCommand(OpenLog);
        ShowAllToolbarButtonsCommand = new RelayCommand(ShowAllToolbarButtons);
        SelectAllContextMenusCommand = new RelayCommand(SelectAllContextMenus);
        ClearAllContextMenusCommand = new RelayCommand(ClearAllContextMenus);
        SelectArchiveIconCommand = new RelayCommand(p => SelectArchiveIcon(p as string));
    }

    public IReadOnlyList<string> ThemeOptions { get; } = new[]
    {
        "Light — Classic Crimson",
        "Light — Cool Slate",
        "Light — Warm Paper",
        "Dark — Charcoal Crimson",
        "Dark — Midnight Navy",
        "Dark — Graphite Emerald",
        "System — Follow Windows",
    };

    public IReadOnlyList<string> FormatOptions { get; } = new[]
    {
        "ZIP (*.zip)",
        "7Z (*.7z)",
        "TAR (*.tar)",
        "GZIP (*.tar.gz)",
        "BZIP2 (*.tar.bz2)",
    };

    public IReadOnlyList<string> CompressionOptions { get; } = new[] { "Store", "Fast", "Normal", "Maximum" };

    public IReadOnlyList<ArchiveIconItemViewModel> ArchiveIcons { get; }

    public int ThemeIndex
    {
        get => _themeIndex;
        set
        {
            if (SetProperty(ref _themeIndex, value))
            {
                OnPropertyChanged(nameof(ThemePreviewNote));
            }
        }
    }

    public int FormatIndex
    {
        get => _formatIndex;
        set => SetProperty(ref _formatIndex, value);
    }

    public int CompressionIndex
    {
        get => _compressionIndex;
        set => SetProperty(ref _compressionIndex, value);
    }

    public bool OpenFolderAfterExtract
    {
        get => _openFolderAfterExtract;
        set => SetProperty(ref _openFolderAfterExtract, value);
    }

    public bool ConfirmBeforeDelete
    {
        get => _confirmBeforeDelete;
        set => SetProperty(ref _confirmBeforeDelete, value);
    }

    public bool OpenAfterQuickZip
    {
        get => _openAfterQuickZip;
        set => SetProperty(ref _openAfterQuickZip, value);
    }

    public bool MuteSuccessMessages
    {
        get => _muteSuccessMessages;
        set => SetProperty(ref _muteSuccessMessages, value);
    }

    public bool EnableSessionLog
    {
        get => _enableSessionLog;
        set => SetProperty(ref _enableSessionLog, value);
    }

    public bool LargeToolbarButtons
    {
        get => _largeToolbarButtons;
        set => SetProperty(ref _largeToolbarButtons, value);
    }

    public bool MenuOpenWith { get => _menuOpenWith; set => SetProperty(ref _menuOpenWith, value); }

    public bool MenuExtractHere { get => _menuExtractHere; set => SetProperty(ref _menuExtractHere, value); }

    public bool MenuExtractTo { get => _menuExtractTo; set => SetProperty(ref _menuExtractTo, value); }

    public bool MenuAddToArchive { get => _menuAddToArchive; set => SetProperty(ref _menuAddToArchive, value); }

    public bool MenuQuickZip { get => _menuQuickZip; set => SetProperty(ref _menuQuickZip, value); }

    public bool MenuDragDropExtract { get => _menuDragDropExtract; set => SetProperty(ref _menuDragDropExtract, value); }

    public bool FileAssociationsEnabled
    {
        get => _fileAssociationsEnabled;
        set => SetProperty(ref _fileAssociationsEnabled, value);
    }

    public string SelectedArchiveIcon
    {
        get => _selectedArchiveIcon;
        set => SetProperty(ref _selectedArchiveIcon, value);
    }

    public bool ShowAdd { get => _showAdd; set => SetProperty(ref _showAdd, value); }

    public bool ShowExtract { get => _showExtract; set => SetProperty(ref _showExtract, value); }

    public bool ShowExtractTo { get => _showExtractTo; set => SetProperty(ref _showExtractTo, value); }

    public bool ShowTest { get => _showTest; set => SetProperty(ref _showTest, value); }

    public bool ShowView { get => _showView; set => SetProperty(ref _showView, value); }

    public bool ShowRename { get => _showRename; set => SetProperty(ref _showRename, value); }

    public bool ShowDelete { get => _showDelete; set => SetProperty(ref _showDelete, value); }

    public bool ShowInfo { get => _showInfo; set => SetProperty(ref _showInfo, value); }

    public bool ShowComment { get => _showComment; set => SetProperty(ref _showComment, value); }

    public bool ShowTools { get => _showTools; set => SetProperty(ref _showTools, value); }

    public string ThemePreviewNote => _themeIndex == 6
        ? "KaloZip will follow the Windows app mode setting."
        : "The theme is applied when you click OK.";

    public RelayCommand ClearRecentCommand { get; }

    public RelayCommand OpenLogCommand { get; }

    public RelayCommand ShowAllToolbarButtonsCommand { get; }

    public RelayCommand SelectAllContextMenusCommand { get; }

    public RelayCommand ClearAllContextMenusCommand { get; }

    public RelayCommand SelectArchiveIconCommand { get; }

    public string? RecentMessage
    {
        get => _recentMessage;
        private set
        {
            if (SetProperty(ref _recentMessage, value))
            {
                OnPropertyChanged(nameof(HasRecentMessage));
            }
        }
    }

    public bool HasRecentMessage => !string.IsNullOrEmpty(RecentMessage);

    public string SettingsFilePath => _settings.SettingsPath;

    public bool RecentWasCleared { get; private set; }

    private void ClearRecent()
    {
        _settings.ClearRecent();
        RecentWasCleared = true;
        RecentMessage = "Recent archives were cleared.";
    }

    private void OpenLog()
    {
        if (!SessionLogService.TryOpenLog())
        {
            RecentMessage = "No session log file exists yet.";
        }
    }

    private void ShowAllToolbarButtons()
    {
        ShowAdd = ShowExtract = ShowExtractTo = ShowTest = ShowView = ShowRename = ShowDelete = ShowInfo = ShowComment = ShowTools = true;
    }

    private void SelectAllContextMenus()
    {
        MenuOpenWith = MenuExtractHere = MenuExtractTo = MenuAddToArchive = MenuQuickZip = MenuDragDropExtract = true;
    }

    private void ClearAllContextMenus()
    {
        MenuOpenWith = MenuExtractHere = MenuExtractTo = MenuAddToArchive = MenuQuickZip = MenuDragDropExtract = false;
    }

    private void SelectArchiveIcon(string? key)
    {
        var safe = ShellIntegrationService.SanitizeArchiveIconKey(key);
        SelectedArchiveIcon = safe;
        foreach (var item in ArchiveIcons)
        {
            item.IsSelected = string.Equals(item.Key, safe, StringComparison.OrdinalIgnoreCase);
        }
    }

    public void Save()
    {
        var current = _settings.Current;
        current.Theme = _themeIndex >= 0 && _themeIndex < ThemeService.ValidThemes.Length
            ? ThemeService.ValidThemes[_themeIndex]
            : "Light";
        current.DefaultFormat = _formatIndex switch { 1 => "SevenZip", 2 => "Tar", 3 => "GZip", 4 => "BZip2", _ => "Zip" };
        current.DefaultCompression = _compressionIndex switch { 0 => "Store", 1 => "Fast", 3 => "Maximum", _ => "Normal" };
        current.OpenFolderAfterExtract = _openFolderAfterExtract;
        current.ConfirmBeforeDelete = _confirmBeforeDelete;
        current.OpenAfterQuickZip = _openAfterQuickZip;
        current.MuteSuccessMessages = _muteSuccessMessages;
        current.EnableSessionLog = _enableSessionLog;
        current.LargeToolbarButtons = _largeToolbarButtons;
        current.ArchiveIcon = ShellIntegrationService.SanitizeArchiveIconKey(_selectedArchiveIcon);

        var hidden = new List<string>();
        if (!_showAdd) hidden.Add("Add");
        if (!_showExtract) hidden.Add("Extract");
        if (!_showExtractTo) hidden.Add("ExtractTo");
        if (!_showTest) hidden.Add("Test");
        if (!_showView) hidden.Add("View");
        if (!_showRename) hidden.Add("Rename");
        if (!_showDelete) hidden.Add("Delete");
        if (!_showInfo) hidden.Add("Info");
        if (!_showComment) hidden.Add("Comment");
        if (!_showTools) hidden.Add("Tools");
        current.HiddenToolbarButtons = hidden;

        _settings.Save();
        SessionLogService.SetEnabled(_enableSessionLog);
        ShellIntegrationService.ApplyContextMenu(
            _menuOpenWith,
            _menuExtractHere,
            _menuExtractTo,
            _menuAddToArchive,
            _menuQuickZip,
            _menuDragDropExtract);
        ShellIntegrationService.SetFileAssociations(_fileAssociationsEnabled, current.ArchiveIcon);
    }

    public CompressionPreset SelectedCompression => _compressionIndex switch
    {
        0 => CompressionPreset.Store,
        1 => CompressionPreset.Fast,
        3 => CompressionPreset.Maximum,
        _ => CompressionPreset.Normal,
    };
}
