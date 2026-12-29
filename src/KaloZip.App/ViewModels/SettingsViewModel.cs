using KaloZip.App.Infrastructure;
using KaloZip.App.Services;
using KaloZip.Core.Models;

namespace KaloZip.App.ViewModels;

/// <summary>Backs the redesigned tabbed Settings window.</summary>
public sealed class SettingsViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private string? _recentMessage;

    private int _themeIndex;
    private int _compressionIndex;
    private bool _openFolderAfterExtract;
    private bool _confirmBeforeDelete;
    private bool _largeToolbarButtons;
    private bool _contextMenuEnabled;
    private bool _fileAssociationsEnabled;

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
        _themeIndex = settings.Current.Theme switch
        {
            "Dark" => 1,
            "System" => 2,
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
        _largeToolbarButtons = settings.Current.LargeToolbarButtons;
        _contextMenuEnabled = ShellIntegrationService.IsContextMenuEnabled;
        _fileAssociationsEnabled = ShellIntegrationService.AreFileAssociationsEnabled;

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
        ShowAllToolbarButtonsCommand = new RelayCommand(ShowAllToolbarButtons);
    }

    public IReadOnlyList<string> ThemeOptions { get; } = new[] { "Light", "Dark", "Follow Windows" };

    public IReadOnlyList<string> CompressionOptions { get; } = new[] { "Store", "Fast", "Normal", "Maximum" };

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

    public bool LargeToolbarButtons
    {
        get => _largeToolbarButtons;
        set => SetProperty(ref _largeToolbarButtons, value);
    }

    public bool ContextMenuEnabled
    {
        get => _contextMenuEnabled;
        set => SetProperty(ref _contextMenuEnabled, value);
    }

    public bool FileAssociationsEnabled
    {
        get => _fileAssociationsEnabled;
        set => SetProperty(ref _fileAssociationsEnabled, value);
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

    public string ThemePreviewNote => ThemeIndex == 2
        ? "KaloZip will follow the Windows app mode setting."
        : "The theme is applied when you click OK.";

    public RelayCommand ClearRecentCommand { get; }

    public RelayCommand ShowAllToolbarButtonsCommand { get; }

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

    private void ShowAllToolbarButtons()
    {
        ShowAdd = ShowExtract = ShowExtractTo = ShowTest = ShowView = ShowRename = ShowDelete = ShowInfo = ShowComment = ShowTools = true;
    }

    public void Save()
    {
        var current = _settings.Current;
        current.Theme = _themeIndex switch { 1 => "Dark", 2 => "System", _ => "Light" };
        current.DefaultCompression = _compressionIndex switch { 0 => "Store", 1 => "Fast", 3 => "Maximum", _ => "Normal" };
        current.OpenFolderAfterExtract = _openFolderAfterExtract;
        current.ConfirmBeforeDelete = _confirmBeforeDelete;
        current.LargeToolbarButtons = _largeToolbarButtons;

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
        ShellIntegrationService.SetContextMenu(_contextMenuEnabled);
        ShellIntegrationService.SetFileAssociations(_fileAssociationsEnabled);
    }

    public CompressionPreset SelectedCompression => _compressionIndex switch
    {
        0 => CompressionPreset.Store,
        1 => CompressionPreset.Fast,
        3 => CompressionPreset.Maximum,
        _ => CompressionPreset.Normal,
    };
}
