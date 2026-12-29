using System.IO;
using KaloZip.App.Infrastructure;
using KaloZip.Core.Models;

namespace KaloZip.App.ViewModels;

/// <summary>Backs the Extract dialog: destination, overwrite policy, paths, password, selection scope.</summary>
public sealed class ExtractDialogViewModel : ObservableObject
{
    private string _destination;
    private int _overwriteIndex;
    private bool _keepPaths = true;
    private bool _createSubfolder;
    private bool _openAfterExtract;
    private string _password = "";
    private bool _selectedOnly;
    private string? _errorMessage;

    public ExtractDialogViewModel(
        string archivePath,
        ArchiveListing listing,
        string suggestedDestination,
        OverwritePolicy initialPolicy,
        string? password,
        bool openAfterExtract,
        int selectionCount)
    {
        ArchivePath = archivePath;
        ArchiveStem = StripArchiveExtension(Path.GetFileName(archivePath));
        ArchiveSummary = $"{listing.FileName} — {Fmt.Count(listing.FileCount, "file")}, {Fmt.Size(listing.TotalUncompressedSize)}";
        ArchiveComment = listing.Comment;
        IsEncrypted = listing.IsEncrypted;
        _destination = suggestedDestination;
        _overwriteIndex = initialPolicy switch
        {
            OverwritePolicy.Overwrite => 1,
            OverwritePolicy.Skip => 2,
            OverwritePolicy.AutoRename => 3,
            _ => 0,
        };
        _openAfterExtract = openAfterExtract;
        _password = password ?? "";
        SelectionCount = selectionCount;
        _selectedOnly = selectionCount > 0;
    }

    public string ArchivePath { get; }

    public string ArchiveStem { get; }

    public string CreateSubfolderLabel => $"Create a folder named '{ArchiveStem}'";

    public string ArchiveSummary { get; }

    public string? ArchiveComment { get; }

    public bool HasComment => !string.IsNullOrEmpty(ArchiveComment);

    public bool IsEncrypted { get; }

    public IReadOnlyList<string> OverwriteOptions { get; } = new[]
    {
        "Ask for each file",
        "Overwrite existing files",
        "Skip existing files",
        "Keep both (auto-rename)",
    };

    public string Destination
    {
        get => _destination;
        set
        {
            if (SetProperty(ref _destination, value))
            {
                ErrorMessage = null;
                OnPropertyChanged(nameof(EffectiveDestination));
            }
        }
    }

    public int OverwriteIndex
    {
        get => _overwriteIndex;
        set
        {
            if (SetProperty(ref _overwriteIndex, value))
            {
                OnPropertyChanged(nameof(OverwriteHint));
            }
        }
    }

    public string OverwriteHint => _overwriteIndex switch
    {
        1 => "Existing files are replaced without asking.",
        2 => "Existing files are left untouched.",
        3 => "Existing files are kept; extra copies get a _1, _2… suffix.",
        _ => "You choose Replace, Keep both, Skip or Cancel for each file that already exists.",
    };

    public bool KeepPaths
    {
        get => _keepPaths;
        set => SetProperty(ref _keepPaths, value);
    }

    public bool CreateSubfolder
    {
        get => _createSubfolder;
        set
        {
            if (SetProperty(ref _createSubfolder, value))
            {
                OnPropertyChanged(nameof(EffectiveDestination));
            }
        }
    }

    public string EffectiveDestination
    {
        get
        {
            var baseDir = (_destination ?? "").Trim().Trim('"');
            if (!_createSubfolder || string.IsNullOrEmpty(baseDir) || string.IsNullOrEmpty(ArchiveStem))
            {
                return baseDir;
            }

            return Path.Combine(baseDir, ArchiveStem);
        }
    }

    private static string StripArchiveExtension(string fileName)
    {
        foreach (var suffix in new[] { ".tar.gz", ".tar.bz2", ".tar.xz" })
        {
            if (fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return fileName[..^suffix.Length];
            }
        }

        return Path.GetFileNameWithoutExtension(fileName);
    }

    public bool OpenAfterExtract
    {
        get => _openAfterExtract;
        set => SetProperty(ref _openAfterExtract, value);
    }

    public string Password
    {
        get => _password;
        set => SetProperty(ref _password, value);
    }

    public int SelectionCount { get; }

    public bool HasSelection => SelectionCount > 0;

    public string SelectionLabel => $"Only the selected items ({SelectionCount})";

    public bool SelectedOnly
    {
        get => _selectedOnly;
        set => SetProperty(ref _selectedOnly, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    public bool TryCommit()
    {
        ErrorMessage = null;
        var destination = EffectiveDestination;
        if (destination.Length == 0)
        {
            ErrorMessage = "Choose a folder to extract to.";
            return false;
        }

        try
        {
            var full = Path.GetFullPath(destination);
            if (File.Exists(full))
            {
                ErrorMessage = "That destination is a file. Choose a folder instead.";
                return false;
            }

            Directory.CreateDirectory(full);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException)
        {
            ErrorMessage = "KaloZip can't use that folder. Choose another destination.";
            return false;
        }

        return true;
    }

    public ExtractDialogResult BuildResult() => new()
    {
        DestinationDirectory = Path.GetFullPath(EffectiveDestination),
        Overwrite = _overwriteIndex switch
        {
            1 => OverwritePolicy.Overwrite,
            2 => OverwritePolicy.Skip,
            3 => OverwritePolicy.AutoRename,
            _ => OverwritePolicy.Ask,
        },
        KeepPaths = KeepPaths,
        Password = string.IsNullOrEmpty(Password) ? null : Password,
        SelectedOnly = HasSelection && SelectedOnly,
        OpenAfterExtract = OpenAfterExtract,
    };
}

public sealed class ExtractDialogResult
{
    public required string DestinationDirectory { get; init; }

    public OverwritePolicy Overwrite { get; init; }

    public bool KeepPaths { get; init; }

    public string? Password { get; init; }

    public bool SelectedOnly { get; init; }

    public bool OpenAfterExtract { get; init; }
}
