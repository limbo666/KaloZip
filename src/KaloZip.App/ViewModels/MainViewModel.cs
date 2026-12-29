using System.IO;
using System.Windows;
using System.Windows.Input;
using KaloZip.App.Infrastructure;
using KaloZip.App.Services;
using KaloZip.App.Views;
using KaloZip.Core;
using KaloZip.Core.Models;

namespace KaloZip.App.ViewModels;

/// <summary>
/// Application shell: owns the current view (Home or Browse), the recent list and
/// window-level commands (keyboard shortcuts, drag &amp; drop, startup arguments).
/// </summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly ArchiveService _archive = new();
    private readonly SettingsService _settings;
    private readonly DialogService _dialogs;
    private readonly HomeViewModel _home;
    private readonly List<RelayCommand> _browseRelays = new();
    private BrowseViewModel? _browse;
    private object _currentView;

    public MainViewModel(SettingsService settings, DialogService dialogs)
    {
        _settings = settings;
        _dialogs = dialogs;
        _home = new HomeViewModel(this, settings, dialogs);
        _currentView = _home;

        GoHomeCommand = new RelayCommand(GoHome, () => !IsHome);
        SettingsCommand = new RelayCommand(OpenSettings);
        AboutCommand = new RelayCommand(OpenAbout);

        // Window-level shortcuts forward to the Browse view when one is open.
        BackCommand = ForwardToBrowse(b => b.BackCommand);
        ForwardCommand = ForwardToBrowse(b => b.ForwardCommand);
        UpCommand = ForwardToBrowse(b => b.UpCommand);
        RefreshCommand = ForwardToBrowse(b => b.RefreshCommand);
        AddCommand = ForwardToBrowse(b => b.AddCommand);
        ExtractCommand = ForwardToBrowse(b => b.ExtractCommand);
        TestCommand = ForwardToBrowse(b => b.TestCommand);
        ViewCommand = ForwardToBrowse(b => b.ViewCommand);
        DeleteCommand = ForwardToBrowse(b => b.DeleteCommand);
        RenameCommand = ForwardToBrowse(b => b.RenameCommand);
        InfoCommand = ForwardToBrowse(b => b.InfoCommand);
        FocusSearchCommand = ForwardToBrowse(b => b.FocusSearchCommand);
    }

    public HomeViewModel Home => _home;

    public BrowseViewModel? Browse => _browse;

    public object CurrentView
    {
        get => _currentView;
        private set
        {
            if (SetProperty(ref _currentView, value))
            {
                OnPropertyChanged(nameof(IsHome));
                OnPropertyChanged(nameof(IsBrowse));
                OnPropertyChanged(nameof(WindowTitle));
                GoHomeCommand.RaiseCanExecuteChanged();
                SettingsCommand.RaiseCanExecuteChanged();
                RaiseBrowseRelays();
            }
        }
    }

    public bool IsHome => ReferenceEquals(_currentView, _home);

    public bool IsBrowse => _browse is not null && ReferenceEquals(_currentView, _browse);

    public string WindowTitle => IsHome || _browse is null ? ProductInfo.FullTitle : _browse.WindowTitle;

    public RelayCommand GoHomeCommand { get; }

    public RelayCommand SettingsCommand { get; }

    public RelayCommand AboutCommand { get; }

    public RelayCommand BackCommand { get; }

    public RelayCommand ForwardCommand { get; }

    public RelayCommand UpCommand { get; }

    public RelayCommand RefreshCommand { get; }

    public RelayCommand AddCommand { get; }

    public RelayCommand ExtractCommand { get; }

    public RelayCommand TestCommand { get; }

    public RelayCommand ViewCommand { get; }

    public RelayCommand DeleteCommand { get; }

    public RelayCommand RenameCommand { get; }

    public RelayCommand InfoCommand { get; }

    public RelayCommand FocusSearchCommand { get; }

    // ---------------------------------------------------------------------
    // Navigation / startup
    // ---------------------------------------------------------------------

    public void GoHome()
    {
        if (IsHome)
        {
            return;
        }

        _home.RefreshRecents();
        CurrentView = _home;
    }

    public async Task HandleLaunchAsync(string[] args)
    {
        if (args.Length == 0)
        {
            return;
        }

        var openExtract = false;
        var rawTarget = args[0];
        if (args.Length >= 2 && string.Equals(args[0], "--extract", StringComparison.OrdinalIgnoreCase))
        {
            openExtract = true;
            rawTarget = args[1];
        }

        var target = rawTarget.Trim().Trim('"');
        if (Directory.Exists(target))
        {
            await OpenFolderAsync(target);
        }
        else if (File.Exists(target))
        {
            await OpenArchiveAsync(target, openExtractDialog: openExtract);
        }
        else
        {
            _dialogs.ShowError($"KaloZip can't find this file or folder:\n{target}", "Can't open");
        }
    }

    public async Task OpenArchiveAsync(string path, bool openExtractDialog = false)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path.Trim().Trim('"'));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            _dialogs.ShowError("That archive path isn't valid.", "Can't open archive");
            return;
        }

        if (!File.Exists(fullPath))
        {
            _dialogs.ShowError($"KaloZip can't find this file:\n{fullPath}", "Can't open archive");
            return;
        }

        var browse = new BrowseViewModel(this, _settings, _dialogs);
        try
        {
            await browse.LoadArchiveAsync(fullPath);
        }
        catch (ArchiveException ex)
        {
            _dialogs.ShowError(ex.Message, "Can't open archive");
            return;
        }
        catch (Exception ex)
        {
            _dialogs.ShowError($"KaloZip couldn't open this archive. ({ex.Message})", "Can't open archive");
            return;
        }

        SetBrowse(browse);
        _settings.AddRecent(fullPath);
        _home.RefreshRecents();

        if (openExtractDialog && browse.ExtractToCommand.CanExecute(null))
        {
            browse.ExtractToCommand.Execute(null);
        }
    }

    public async Task OpenFolderAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var browse = new BrowseViewModel(this, _settings, _dialogs);
        try
        {
            await browse.LoadFolderAsync(path);
        }
        catch (ArchiveException ex)
        {
            _dialogs.ShowError(ex.Message, "Can't open folder");
            return;
        }
        catch (Exception ex)
        {
            _dialogs.ShowError($"KaloZip couldn't open this folder. ({ex.Message})", "Can't open folder");
            return;
        }

        SetBrowse(browse);
    }

    /// <summary>
    /// Creates a ZIP from the given files/folders. When <paramref name="quick"/> is true the archive is
    /// written right away with smart defaults (one-step "Add to 'name.zip'"); otherwise the Add dialog is shown.
    /// </summary>
    public async Task CreateArchiveAsync(IReadOnlyList<string> sources, bool quick)
    {
        if (sources.Count == 0)
        {
            return;
        }

        var (name, location) = SuggestArchiveTarget(sources);
        var defaultPreset = ParsePreset(_settings.Current.DefaultCompression);

        string archivePath;
        AddOptions options;
        bool openAfter;
        if (quick)
        {
            archivePath = MakeUniqueArchivePath(location, name);
            options = new AddOptions { Format = ArchiveFormat.Zip, Compression = defaultPreset };
            openAfter = true;
        }
        else
        {
            var dialogViewModel = new AddToArchiveViewModel(sources, name, location, defaultPreset);
            if (!_dialogs.ShowAddDialog(dialogViewModel))
            {
                return;
            }

            archivePath = dialogViewModel.ResultArchivePath;
            options = dialogViewModel.ResultOptions;
            openAfter = dialogViewModel.OpenAfterCreate;
        }

        var outcome = await ProgressWindow.RunAsync(
            Application.Current?.MainWindow,
            "Creating archive",
            "Compressing",
            async (progress, ct) =>
            {
                await _archive.CreateAsync(archivePath, sources, options, progress, ct);
                return true;
            });

        if (outcome.WasCancelled)
        {
            _dialogs.ShowInfo("Creating the archive was cancelled. Nothing was saved.", "Archive not created");
            return;
        }

        if (outcome.Error is ArchiveException archiveError)
        {
            _dialogs.ShowError(archiveError.Message, "Couldn't create archive");
            return;
        }

        if (outcome.Error is not null)
        {
            _dialogs.ShowError($"KaloZip couldn't create the archive. ({outcome.Error.Message})", "Couldn't create archive");
            return;
        }

        _settings.AddRecent(archivePath);
        _home.RefreshRecents();

        if (openAfter)
        {
            await OpenArchiveAsync(archivePath);
        }
    }

    public async Task HandleDropAsync(string[] paths)
    {
        var existing = paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
        if (existing.Count == 0)
        {
            return;
        }

        if (existing.Count == 1)
        {
            var single = existing[0];
            if (File.Exists(single) && ArchiveFormats.FromExtension(single) != ArchiveFormat.Unknown)
            {
                await OpenArchiveAsync(single);
                return;
            }
        }

        if (IsBrowse && _browse is not null)
        {
            await _browse.HandleExternalDropAsync(existing);
            return;
        }

        if (IsHome)
        {
            await CreateArchiveAsync(existing, quick: true);
        }
    }

    public static void OpenAbout()
    {
        var window = new AboutWindow { Owner = Application.Current?.MainWindow };
        window.ShowDialog();
    }

    public void OpenSettings()
    {
        var viewModel = new SettingsViewModel(_settings);
        if (!_dialogs.ShowSettingsDialog(viewModel))
        {
            return;
        }

        ThemeService.Apply(_settings.Current.Theme);
        _home.RefreshRecents();
        _browse?.NotifyToolbarSettingsChanged();
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    private void SetBrowse(BrowseViewModel browse)
    {
        _browse = browse;
        browse.CommandsChanged += (_, _) => RaiseBrowseRelays();
        CurrentView = browse;
    }

    private RelayCommand ForwardToBrowse(Func<BrowseViewModel, ICommand> selector)
    {
        RelayCommand? relay = null;
        relay = new RelayCommand(
            () =>
            {
                if (_browse is not null)
                {
                    selector(_browse).Execute(null);
                }
            },
            () => _browse is not null && selector(_browse).CanExecute(null));
        _browseRelays.Add(relay);
        return relay;
    }

    private void RaiseBrowseRelays()
    {
        foreach (var relay in _browseRelays)
        {
            relay.RaiseCanExecuteChanged();
        }
    }

    private static (string Name, string Location) SuggestArchiveTarget(IReadOnlyList<string> sources)
    {
        var fallback = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        try
        {
            if (sources.Count > 1)
            {
                // Several items selected: name the archive after the folder that holds them
                // (e.g. two files picked in "demo-src" become "demo-src.zip" next to that folder).
                string? commonParent = null;
                var sameParent = true;
                foreach (var raw in sources)
                {
                    var parent = Path.GetDirectoryName(Path.GetFullPath(raw).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    if (string.IsNullOrEmpty(parent))
                    {
                        sameParent = false;
                        break;
                    }

                    if (commonParent is null)
                    {
                        commonParent = parent;
                    }
                    else if (!string.Equals(commonParent, parent, StringComparison.OrdinalIgnoreCase))
                    {
                        sameParent = false;
                        break;
                    }
                }

                if (sameParent && !string.IsNullOrEmpty(commonParent))
                {
                    var leaf = new DirectoryInfo(commonParent).Name;
                    var grandParent = Path.GetDirectoryName(commonParent);
                    if (!string.IsNullOrEmpty(leaf) && !string.IsNullOrEmpty(grandParent))
                    {
                        return (leaf, grandParent);
                    }
                }
            }

            var first = Path.GetFullPath(sources[0]).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (Directory.Exists(first))
            {
                var leaf = new DirectoryInfo(first).Name;
                var parent = Path.GetDirectoryName(first);
                if (!string.IsNullOrEmpty(leaf) && !string.IsNullOrEmpty(parent))
                {
                    return (leaf, parent);
                }

                if (first.Length >= 2 && first[1] == ':')
                {
                    return ("Drive_" + char.ToUpperInvariant(first[0]), first + Path.DirectorySeparatorChar);
                }
            }
            else
            {
                var name = Path.GetFileNameWithoutExtension(first);
                var parent = Path.GetDirectoryName(first);
                if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(parent))
                {
                    return (name, parent);
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
        }

        return ("Archive", fallback);
    }

    private static string MakeUniqueArchivePath(string location, string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            name = "Archive";
        }

        var candidate = Path.Combine(location, name + ".zip");
        var counter = 2;
        while (File.Exists(candidate) || Directory.Exists(candidate))
        {
            candidate = Path.Combine(location, $"{name}_{counter}.zip");
            counter++;
        }

        return candidate;
    }

    private static CompressionPreset ParsePreset(string? value) => value switch
    {
        "Store" => CompressionPreset.Store,
        "Fast" => CompressionPreset.Fast,
        "Maximum" => CompressionPreset.Maximum,
        _ => CompressionPreset.Normal,
    };
}
