using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using KaloZip.App.Infrastructure;
using KaloZip.App.Services;
using KaloZip.Core.Models;

namespace KaloZip.App.ViewModels;

/// <summary>Home / start view: drop zone, three primary actions, recents and quick tools.</summary>
public sealed class HomeViewModel : ObservableObject
{
    private readonly MainViewModel _shell;
    private readonly SettingsService _settings;
    private readonly DialogService _dialogs;

    public HomeViewModel(MainViewModel shell, SettingsService settings, DialogService dialogs)
    {
        _shell = shell;
        _settings = settings;
        _dialogs = dialogs;

        CreateArchiveCommand = new AsyncRelayCommand(CreateArchiveAsync);
        ExtractArchiveCommand = new AsyncRelayCommand(ExtractArchiveAsync);
        OpenArchiveCommand = new AsyncRelayCommand(OpenArchiveAsync);
        OpenRecentCommand = new AsyncRelayCommand(p => OpenRecentAsync(p as RecentItemViewModel));
        RemoveRecentCommand = new RelayCommand(p => RemoveRecent(p as RecentItemViewModel));
        ClearRecentCommand = new RelayCommand(ClearRecent);
        ToolCommand = new RelayCommand(p => ShowToolInfo(p as string ?? "This tool"));

        RefreshRecents();
    }

    public ObservableCollection<RecentItemViewModel> RecentItems { get; } = new();

    public bool HasRecent => RecentItems.Count > 0;

    public bool HasNoRecent => RecentItems.Count == 0;

    public AsyncRelayCommand CreateArchiveCommand { get; }

    public AsyncRelayCommand ExtractArchiveCommand { get; }

    public AsyncRelayCommand OpenArchiveCommand { get; }

    public AsyncRelayCommand OpenRecentCommand { get; }

    public RelayCommand RemoveRecentCommand { get; }

    public RelayCommand ClearRecentCommand { get; }

    public RelayCommand ToolCommand { get; }

    public void RefreshRecents()
    {
        RecentItems.Clear();
        foreach (var entry in _settings.Current.Recent)
        {
            if (!string.IsNullOrWhiteSpace(entry.Path))
            {
                RecentItems.Add(new RecentItemViewModel(entry.Path, entry.OpenedAt));
            }
        }

        OnPropertyChanged(nameof(HasRecent));
        OnPropertyChanged(nameof(HasNoRecent));
    }

    /// <summary>Handles files dropped on the Home view: an archive is opened, anything else is zipped in one step.</summary>
    public async Task HandleDropAsync(string[] paths)
    {
        var existing = paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
        if (existing.Count == 0)
        {
            return;
        }

        if (existing.Count == 1 && File.Exists(existing[0]) && ArchiveFormats.FromExtension(existing[0]) != ArchiveFormat.Unknown)
        {
            await _shell.OpenArchiveAsync(existing[0]);
            return;
        }

        await _shell.CreateArchiveAsync(existing, quick: true);
    }

    private async Task CreateArchiveAsync()
    {
        var files = _dialogs.PickFiles(
            "Choose files to archive (to archive a folder, drag it onto the Home window)",
            "All files (*.*)|*.*",
            multiselect: true);
        if (files.Length == 0)
        {
            return;
        }

        await _shell.CreateArchiveAsync(files, quick: false);
    }

    private async Task ExtractArchiveAsync()
    {
        var path = _dialogs.PickFile("Choose an archive to extract", DialogService.ArchiveFilter);
        if (path is null)
        {
            return;
        }

        await _shell.OpenArchiveAsync(path, openExtractDialog: true);
    }

    private async Task OpenArchiveAsync()
    {
        var path = _dialogs.PickFile("Open archive", DialogService.ArchiveFilter);
        if (path is null)
        {
            return;
        }

        await _shell.OpenArchiveAsync(path);
    }

    private async Task OpenRecentAsync(RecentItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        if (!File.Exists(item.FullPath))
        {
            _dialogs.ShowError(
                $"KaloZip can't find this archive anymore:\n{item.FullPath}\n\nIt may have been moved, renamed or deleted. Use the × button to remove it from the list.",
                "Archive not found");
            return;
        }

        await _shell.OpenArchiveAsync(item.FullPath);
    }

    private void RemoveRecent(RecentItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        _settings.RemoveRecent(item.FullPath);
        RefreshRecents();
    }

    private void ClearRecent()
    {
        _settings.ClearRecent();
        RefreshRecents();
    }

    private void ShowToolInfo(string tool)
    {
        if (string.Equals(tool, "Protect with password", StringComparison.OrdinalIgnoreCase))
        {
            var window = new Views.ProtectArchiveWindow { Owner = System.Windows.Application.Current?.MainWindow };
            window.ShowDialog();
            return;
        }

        if (string.Equals(tool, "Benchmark", StringComparison.OrdinalIgnoreCase))
        {
            var window = new Views.BenchmarkWindow { Owner = System.Windows.Application.Current?.MainWindow };
            window.ShowDialog();
            return;
        }

        if (string.Equals(tool, "Checksum", StringComparison.OrdinalIgnoreCase))
        {
            var window = new Views.ChecksumWindow { Owner = System.Windows.Application.Current?.MainWindow };
            window.ShowDialog();
            return;
        }

        if (string.Equals(tool, "Convert archive", StringComparison.OrdinalIgnoreCase))
        {
            var window = new Views.ConvertArchiveWindow { Owner = System.Windows.Application.Current?.MainWindow };
            window.ShowDialog();
            return;
        }

        if (string.Equals(tool, "Batch rename", StringComparison.OrdinalIgnoreCase))
        {
            var window = new Views.BatchRenameWindow { Owner = System.Windows.Application.Current?.MainWindow };
            window.ShowDialog();
            return;
        }

        if (string.Equals(tool, "Repair archive", StringComparison.OrdinalIgnoreCase))
        {
            var window = new Views.RepairArchiveWindow { Owner = System.Windows.Application.Current?.MainWindow };
            window.ShowDialog();
            return;
        }

        if (string.Equals(tool, "SFX maker", StringComparison.OrdinalIgnoreCase))
        {
            var window = new Views.SfxMakerWindow { Owner = System.Windows.Application.Current?.MainWindow };
            window.ShowDialog();
            return;
        }

        _dialogs.ShowInfo(
            $"{tool} is planned for a later milestone.",
            $"{tool} — coming later");
    }
}
