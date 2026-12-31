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

        var flag = args[0];
        if (args.Length >= 2 && string.Equals(flag, "--add", StringComparison.OrdinalIgnoreCase))
        {
            var addTarget = args[1].Trim().Trim('"');
            if (File.Exists(addTarget) || Directory.Exists(addTarget))
            {
                await CreateArchiveAsync([addTarget], quick: false);
            }
            else
            {
                _dialogs.ShowError($"KaloZip can't find this file or folder:\n{addTarget}", "Can't archive");
            }

            return;
        }

        if (args.Length >= 2 && string.Equals(flag, "--quick-zip", StringComparison.OrdinalIgnoreCase))
        {
            var zipTarget = args[1].Trim().Trim('"');
            if (File.Exists(zipTarget) || Directory.Exists(zipTarget))
            {
                await CreateArchiveAsync([zipTarget], quick: true);
            }
            else
            {
                _dialogs.ShowError($"KaloZip can't find this file or folder:\n{zipTarget}", "Can't archive");
            }

            return;
        }

        if (args.Length >= 3 &&
            (string.Equals(flag, "--extract-to", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(flag, "--extract-to-sub", StringComparison.OrdinalIgnoreCase)))
        {
            var extractArchive = args[1].Trim().Trim('"');
            var dropFolder = args[2].Trim().Trim('"');
            var forceSub = string.Equals(flag, "--extract-to-sub", StringComparison.OrdinalIgnoreCase);
            if (File.Exists(extractArchive) && Directory.Exists(dropFolder))
            {
                await ExtractHereAsync(extractArchive, dropFolder, forceSub);
            }
            else
            {
                _dialogs.ShowError($"KaloZip can't find the archive or destination folder:\n{extractArchive}\n{dropFolder}", "Can't extract");
            }

            return;
        }

        if (args.Length >= 2 && string.Equals(flag, "--extract-here", StringComparison.OrdinalIgnoreCase))
        {
            var extractTarget = args[1].Trim().Trim('"');
            if (File.Exists(extractTarget))
            {
                await ExtractHereAsync(extractTarget);
            }
            else
            {
                _dialogs.ShowError($"KaloZip can't find this archive:\n{extractTarget}", "Can't extract");
            }

            return;
        }

        var openExtract = false;
        var rawTarget = args[0];
        if (args.Length >= 2 && string.Equals(flag, "--extract", StringComparison.OrdinalIgnoreCase))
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
        var defaultFormat = ParseFormat(_settings.Current.DefaultFormat);

        string archivePath;
        AddOptions options;
        bool openAfter;
        bool testAfter = false;
        bool deleteSourcesAfter = false;
        bool createSfx = false;
        if (quick)
        {
            archivePath = MakeUniqueArchivePath(location, name, FormatExtension(defaultFormat));
            options = new AddOptions { Format = defaultFormat, Compression = defaultPreset };
            openAfter = _settings.Current.OpenAfterQuickZip;
        }
        else
        {
            var dialogViewModel = new AddToArchiveViewModel(sources, name, location, defaultPreset, defaultFormat);
            if (!_dialogs.ShowAddDialog(dialogViewModel))
            {
                return;
            }

            archivePath = dialogViewModel.ResultArchivePath;
            options = dialogViewModel.ResultOptions;
            openAfter = dialogViewModel.OpenAfterCreate;
            testAfter = dialogViewModel.TestAfterCreate;
            deleteSourcesAfter = dialogViewModel.DeleteSourcesAfterCreate;
            createSfx = dialogViewModel.ResultCreateSfx;
        }

        var workingArchivePath = createSfx
            ? archivePath + ".kztmp.7z"
            : archivePath;

        var outcome = await ProgressWindow.RunAsync(
            Application.Current?.MainWindow,
            createSfx ? "Creating SFX archive" : "Creating archive",
            "Compressing",
            async (progress, ct) =>
            {
                try
                {
                    await _archive.CreateAsync(workingArchivePath, sources, options, progress, ct);
                    if (createSfx)
                    {
                        var stubPath = SfxMakerWindow.FindDefaultStub()
                            ?? throw new ArchiveException("KaloZip's bundled SFX stub (engine\\7z.sfx) is missing.");
                        using var target = new FileStream(archivePath, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024);
                        using (var stubStream = File.OpenRead(stubPath))
                        {
                            await stubStream.CopyToAsync(target, ct);
                        }

                        using (var archiveStream = File.OpenRead(workingArchivePath))
                        {
                            await archiveStream.CopyToAsync(target, ct);
                        }
                    }

                    return true;
                }
                finally
                {
                    if (createSfx)
                    {
                        try
                        {
                            if (File.Exists(workingArchivePath))
                            {
                                File.Delete(workingArchivePath);
                            }
                        }
                        catch (IOException)
                        {
                        }
                        catch (UnauthorizedAccessException)
                        {
                        }
                    }
                }
            });

        if (outcome.WasCancelled)
        {
            SessionLogService.Write(createSfx ? "Create SFX" : "Create archive", $"Cancelled: {Path.GetFileName(archivePath)}");
            _dialogs.ShowInfo("Creating the archive was cancelled. Nothing was saved.", "Archive not created");
            return;
        }

        if (outcome.Error is ArchiveException archiveError)
        {
            SessionLogService.Write(createSfx ? "Create SFX" : "Create archive", $"Failed ({Path.GetFileName(archivePath)}): {archiveError.Message}");
            _dialogs.ShowError(archiveError.Message, "Couldn't create archive");
            return;
        }

        if (outcome.Error is not null)
        {
            SessionLogService.Write(createSfx ? "Create SFX" : "Create archive", $"Failed ({Path.GetFileName(archivePath)}): {outcome.Error.Message}");
            _dialogs.ShowError($"KaloZip couldn't create the archive. ({outcome.Error.Message})", "Couldn't create archive");
            return;
        }

        SessionLogService.Write(createSfx ? "Create SFX" : "Create archive", $"OK: {archivePath}");

        // Always verify integrity before deleting source files, even if the user only checked Delete.
        var verifiedArchivePath = !string.IsNullOrWhiteSpace(options.VolumeSize) && File.Exists(archivePath + ".001")
            ? archivePath + ".001"
            : archivePath;
        if (testAfter || deleteSourcesAfter)
        {
            var testOutcome = await ProgressWindow.RunAsync(
                Application.Current?.MainWindow,
                "Testing archive",
                "Verifying",
                async (progress, ct) => await _archive.TestAsync(verifiedArchivePath, options.Password, progress, ct));

            if (testOutcome.WasCancelled || testOutcome.Error is not null || testOutcome.Result is not { IsOk: true })
            {
                var detail = testOutcome.WasCancelled
                    ? "Verification was cancelled."
                    : testOutcome.Error?.Message ?? "Integrity check reported errors.";
                _dialogs.ShowError(
                    $"The archive was created, but verification failed:\n{detail}\n\nSource files were kept safe.",
                    "Verification failed");
                return;
            }

            if (testAfter && !deleteSourcesAfter && !_settings.Current.MuteSuccessMessages)
            {
                _dialogs.ShowInfo($"No errors found in '{Path.GetFileName(verifiedArchivePath)}'.", "Archive verified");
            }
        }

        if (deleteSourcesAfter)
        {
            var deleted = 0;
            var skipped = 0;
            foreach (var src in sources)
            {
                try
                {
                    if (File.Exists(src) || Directory.Exists(src))
                    {
                        RecycleBin.Delete(src);
                        deleted++;
                    }
                }
                catch
                {
                    skipped++;
                }
            }

            if (skipped > 0 || !_settings.Current.MuteSuccessMessages)
            {
                var note = skipped > 0
                    ? $"Moved {deleted:N0} source item(s) to Recycle Bin ({skipped:N0} couldn't be removed)."
                    : $"Archive verified OK. Moved {deleted:N0} source item(s) to Recycle Bin.";
                _dialogs.ShowInfo(note, "Sources moved");
            }
        }

        _settings.AddRecent(verifiedArchivePath);
        _home.RefreshRecents();

        if (openAfter)
        {
            if (createSfx)
            {
                if (!_settings.Current.MuteSuccessMessages)
                {
                    _dialogs.ShowInfo($"Created self-extracting archive:\n{verifiedArchivePath}", "SFX created");
                }

                var folder = Path.GetDirectoryName(verifiedArchivePath);
                if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                {
                    ShellHelper.OpenFolder(folder);
                }
            }
            else
            {
                await OpenArchiveAsync(verifiedArchivePath);
            }
        }
    }

    /// <summary>Instant Explorer "Extract here" / right-drag drop extraction with smart single-root-folder handling.</summary>
    public async Task ExtractHereAsync(string archivePath, string? targetFolderOverride = null, bool forceSubfolder = false)
    {
        var fullPath = Path.GetFullPath(archivePath);
        var parentDir = !string.IsNullOrWhiteSpace(targetFolderOverride) && Directory.Exists(targetFolderOverride)
            ? Path.GetFullPath(targetFolderOverride)
            : (Path.GetDirectoryName(fullPath) ?? Environment.CurrentDirectory);
        string? password = null;

        ArchiveListing listing;
        try
        {
            listing = await _archive.ListAsync(fullPath);
            if (listing.IsEncrypted)
            {
                password = _dialogs.PromptPassword(
                    $"Password for '{listing.FileName}'",
                    "This archive is password protected. Enter its password to extract here.");
                if (password is null)
                {
                    return;
                }
            }
        }
        catch (ArchiveException ex)
        {
            password = _dialogs.PromptPassword(
                $"Password for '{Path.GetFileName(fullPath)}'",
                ex.Message);
            if (password is null)
            {
                return;
            }

            listing = await _archive.ListAsync(fullPath, password);
        }

        // Smart extraction: if all entries share a single root folder, extract directly into parentDir;
        // otherwise extract into a clean folder named after the archive so files don't scatter everywhere.
        var singleRoot = ArchiveService.GetSingleRootFolder(listing);
        var stem = Path.GetFileNameWithoutExtension(fullPath);
        if (stem.EndsWith(".tar", StringComparison.OrdinalIgnoreCase))
        {
            stem = stem[..^4];
        }

        string destination;
        if (forceSubfolder)
        {
            destination = Path.Combine(parentDir, string.IsNullOrWhiteSpace(stem) ? "Extracted" : stem);
        }
        else if (!string.IsNullOrWhiteSpace(targetFolderOverride))
        {
            // Right-drag "Extract here": extract straight into the target folder.
            destination = parentDir;
        }
        else
        {
            // Smart extraction: if all entries share a single root folder, extract directly into parentDir;
            // otherwise extract into a clean folder named after the archive so files don't scatter everywhere.
            destination = singleRoot is not null
                ? parentDir
                : Path.Combine(parentDir, string.IsNullOrWhiteSpace(stem) ? "Extracted" : stem);
        }

        var outcome = await ProgressWindow.RunAsync(
            Application.Current?.MainWindow,
            "Extracting archive",
            "Extracting",
            async (progress, ct) => await _archive.ExtractAsync(
                fullPath,
                listing,
                null,
                new ExtractOptions
                {
                    DestinationDirectory = destination,
                    Password = password,
                    Overwrite = OverwritePolicy.AutoRename,
                    KeepPaths = true,
                },
                progress,
                ct));

        if (outcome.WasCancelled)
        {
            SessionLogService.Write("Extract here", $"Cancelled: {Path.GetFileName(fullPath)}");
            _dialogs.ShowInfo("Extraction was cancelled.", "Extract here");
            return;
        }

        if (outcome.Error is not null)
        {
            SessionLogService.Write("Extract here", $"Failed ({Path.GetFileName(fullPath)} -> {destination}): {outcome.Error.Message}");
            _dialogs.ShowExtractError(outcome.Error.Message, "Couldn't extract");
            return;
        }

        SessionLogService.Write("Extract here", $"OK: {Path.GetFileName(fullPath)} -> {destination}");

        if (_settings.Current.OpenFolderAfterExtract)
        {
            var openTarget = forceSubfolder
                ? destination
                : (singleRoot is not null ? Path.Combine(parentDir, singleRoot) : destination);
            if (Directory.Exists(openTarget))
            {
                ShellHelper.OpenFolder(openTarget);
            }
        }
    }

    public async Task HandleDropAsync(string[] paths)
    {
        var existing = paths
            .Where(p => !BrowseViewModel.IsDragStagePath(p) && (File.Exists(p) || Directory.Exists(p)))
            .ToList();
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
                    var trimmed = commonParent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (trimmed.Length == 2 && trimmed[1] == ':')
                    {
                        return ($"Drive_{char.ToUpperInvariant(trimmed[0])}", trimmed + Path.DirectorySeparatorChar);
                    }

                    var leaf = new DirectoryInfo(commonParent).Name;
                    if (!string.IsNullOrEmpty(leaf))
                    {
                        return (leaf, commonParent);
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

    private static string MakeUniqueArchivePath(string location, string name, string extension = ".zip")
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            name = "Archive";
        }

        var candidate = Path.Combine(location, name + extension);
        var counter = 2;
        while (File.Exists(candidate) || Directory.Exists(candidate))
        {
            candidate = Path.Combine(location, $"{name}_{counter}{extension}");
            counter++;
        }

        return candidate;
    }

    private static ArchiveFormat ParseFormat(string? value) => value switch
    {
        "SevenZip" => ArchiveFormat.SevenZip,
        "Tar" => ArchiveFormat.Tar,
        "GZip" => ArchiveFormat.GZip,
        "BZip2" => ArchiveFormat.BZip2,
        _ => ArchiveFormat.Zip,
    };

    private static string FormatExtension(ArchiveFormat format) => format switch
    {
        ArchiveFormat.SevenZip => ".7z",
        ArchiveFormat.Tar => ".tar",
        ArchiveFormat.GZip => ".tar.gz",
        ArchiveFormat.BZip2 => ".tar.bz2",
        _ => ".zip",
    };

    private static CompressionPreset ParsePreset(string? value) => value switch
    {
        "Store" => CompressionPreset.Store,
        "Fast" => CompressionPreset.Fast,
        "Maximum" => CompressionPreset.Maximum,
        _ => CompressionPreset.Normal,
    };
}
