using System.IO;
using KaloZip.App.Infrastructure;
using KaloZip.App.Views;
using KaloZip.Core.Models;
using KaloZip.Core.Providers;

namespace KaloZip.App.ViewModels;

/// <summary>Backs the Add to Archive dialog (Basic and Advanced tabs).</summary>
public sealed class AddToArchiveViewModel : ObservableObject
{
    private readonly IReadOnlyList<string> _sources;
    private string _archiveName;
    private string _location;
    private int _formatIndex;
    private int _compressionIndex;
    private string _comment = "";
    private string _password = "";
    private bool _encryptHeaders;
    private bool _solid = true;
    private string _volumeSize = "";
    private bool _createSfx;
    private bool _openAfterCreate = true;
    private bool _testAfterCreate;
    private bool _deleteSourcesAfterCreate;
    private string? _errorMessage;

    public AddToArchiveViewModel(
        IReadOnlyList<string> sources,
        string suggestedName,
        string suggestedLocation,
        CompressionPreset defaultCompression,
        ArchiveFormat defaultFormat = ArchiveFormat.Zip)
    {
        _sources = sources;
        _archiveName = suggestedName;
        _location = suggestedLocation;
        _formatIndex = defaultFormat switch
        {
            ArchiveFormat.SevenZip => 1,
            ArchiveFormat.Tar => 2,
            ArchiveFormat.GZip => 3,
            ArchiveFormat.BZip2 => 4,
            _ => 0,
        };
        _compressionIndex = defaultCompression switch
        {
            CompressionPreset.Store => 0,
            CompressionPreset.Fast => 1,
            CompressionPreset.Maximum => 3,
            _ => 2,
        };

        SourceCount = sources.Count;
        SourcesSummary = sources.Count == 1
            ? "1 item to archive"
            : $"{sources.Count} items to archive";
        SourcesPreview = string.Join("\n", sources.Take(5)) + (sources.Count > 5 ? $"\n… and {sources.Count - 5} more" : "");
        RefreshPreview();
    }

    public IReadOnlyList<string> Sources => _sources;

    public int SourceCount { get; }

    public string SourcesSummary { get; }

    public string SourcesPreview { get; }

    public IReadOnlyList<string> CompressionOptions { get; } = new[] { "Store", "Fast", "Normal", "Maximum" };

    public IReadOnlyList<string> FormatOptions { get; } = new[]
    {
        "ZIP (*.zip)",
        "7Z (*.7z)",
        "TAR (*.tar)",
        "GZIP (*.tar.gz)",
        "BZIP2 (*.tar.bz2)",
    };

    public int FormatIndex
    {
        get => _formatIndex;
        set
        {
            if (SetProperty(ref _formatIndex, value))
            {
                OnPropertyChanged(nameof(FormatHint));
                OnPropertyChanged(nameof(IsSevenZipSelected));
                OnPropertyChanged(nameof(IsZipSelected));
                OnPropertyChanged(nameof(CanCreateSfx));
                if (!IsSevenZipSelected && _createSfx)
                {
                    _createSfx = false;
                    OnPropertyChanged(nameof(CreateSfx));
                }

                ErrorMessage = null;
                RefreshPreview();
            }
        }
    }

    public bool IsSevenZipSelected => SelectedFormat == ArchiveFormat.SevenZip;

    public bool IsZipSelected => SelectedFormat == ArchiveFormat.Zip;

    public bool CanCreateSfx => IsSevenZipSelected && SfxMakerWindow.FindDefaultStub() is not null;

    public bool CreateSfx
    {
        get => _createSfx;
        set
        {
            if (SetProperty(ref _createSfx, value))
            {
                ErrorMessage = null;
                RefreshPreview();
            }
        }
    }

    public static bool HasSevenZipEngine => SevenZipEngineBridge.IsAvailable;

    public ArchiveFormat SelectedFormat => _formatIndex switch
    {
        1 => ArchiveFormat.SevenZip,
        2 => ArchiveFormat.Tar,
        3 => ArchiveFormat.GZip,
        4 => ArchiveFormat.BZip2,
        _ => ArchiveFormat.Zip,
    };

    private string SelectedExtension => _formatIndex switch
    {
        1 => _createSfx ? ".exe" : ".7z",
        2 => ".tar",
        3 => ".tar.gz",
        4 => ".tar.bz2",
        _ => ".zip",
    };

    public string FormatHint => _formatIndex switch
    {
        1 => SevenZipEngineBridge.IsAvailable
            ? "7Z offers the strongest compression, solid blocks and AES-256 header encryption (built-in engine)."
            : "KaloZip's bundled engine (engine\\7z.exe) is missing.",
        2 => "TAR bundles files without compression — fast and standard on Linux/macOS.",
        3 => "GZIP-compressed TAR archive (.tar.gz) — compact and widely supported.",
        4 => "BZIP2-compressed TAR archive (.tar.bz2) — stronger compression than GZIP.",
        _ => "ZIP works everywhere and supports archive comments and editing.",
    };

    public string ArchiveName
    {
        get => _archiveName;
        set
        {
            if (SetProperty(ref _archiveName, value))
            {
                ErrorMessage = null;
                RefreshPreview();
            }
        }
    }

    public string Location
    {
        get => _location;
        set
        {
            if (SetProperty(ref _location, value))
            {
                ErrorMessage = null;
                RefreshPreview();
            }
        }
    }

    public int CompressionIndex
    {
        get => _compressionIndex;
        set
        {
            if (SetProperty(ref _compressionIndex, value))
            {
                OnPropertyChanged(nameof(CompressionHint));
            }
        }
    }

    public string CompressionHint => _compressionIndex switch
    {
        0 => "Store — no compression. Fastest, largest archives.",
        1 => "Fast — quick compression with a small size trade-off.",
        3 => "Maximum — smallest archive, slowest to create.",
        _ => "Normal — balanced. Recommended for everyday use.",
    };

    public string Comment
    {
        get => _comment;
        set => SetProperty(ref _comment, value);
    }

    public string Password
    {
        get => _password;
        set => SetProperty(ref _password, value);
    }

    public bool EncryptHeaders
    {
        get => _encryptHeaders;
        set => SetProperty(ref _encryptHeaders, value);
    }

    public bool Solid
    {
        get => _solid;
        set => SetProperty(ref _solid, value);
    }

    public string VolumeSize
    {
        get => _volumeSize;
        set => SetProperty(ref _volumeSize, value);
    }

    public bool OpenAfterCreate
    {
        get => _openAfterCreate;
        set => SetProperty(ref _openAfterCreate, value);
    }

    public bool TestAfterCreate
    {
        get => _testAfterCreate;
        set => SetProperty(ref _testAfterCreate, value);
    }

    public bool DeleteSourcesAfterCreate
    {
        get => _deleteSourcesAfterCreate;
        set => SetProperty(ref _deleteSourcesAfterCreate, value);
    }

    public string ArchivePreview { get; private set; } = "";

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    // Filled by TryCommit when validation succeeds.
    public string ResultArchivePath { get; private set; } = "";

    public AddOptions ResultOptions { get; private set; } = new();

    public bool ResultCreateSfx { get; private set; }

    public CompressionPreset SelectedCompression => _compressionIndex switch
    {
        0 => CompressionPreset.Store,
        1 => CompressionPreset.Fast,
        3 => CompressionPreset.Maximum,
        _ => CompressionPreset.Normal,
    };

    /// <summary>Validates the inputs. Returns false and sets ErrorMessage when something needs fixing.</summary>
    public bool TryCommit()
    {
        ErrorMessage = null;

        var ext = SelectedExtension;
        var name = StripKnownExtension((_archiveName ?? "").Trim());
        if (name.Length == 0)
        {
            ErrorMessage = "Enter a name for the archive.";
            return false;
        }

        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            ErrorMessage = "The archive name contains characters that aren't allowed: \\ / : * ? \" < > |";
            return false;
        }

        var location = (_location ?? "").Trim().Trim('"');
        if (location.Length == 0)
        {
            ErrorMessage = "Choose a folder for the archive.";
            return false;
        }

        string fullLocation;
        try
        {
            fullLocation = Path.GetFullPath(location);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            ErrorMessage = "That folder path isn't valid.";
            return false;
        }

        var archivePath = Path.Combine(fullLocation, name + ext);
        if (File.Exists(archivePath) || Directory.Exists(archivePath))
        {
            ErrorMessage = $"'{name}{ext}' already exists in that folder. Choose a different name or location.";
            return false;
        }

        try
        {
            Directory.CreateDirectory(fullLocation);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            ErrorMessage = "KaloZip can't create that folder. Choose another location.";
            return false;
        }

        if (SelectedFormat == ArchiveFormat.SevenZip && !SevenZipEngineBridge.IsAvailable)
        {
            ErrorMessage = "KaloZip's bundled compression engine (engine\\7z.exe) is missing.";
            return false;
        }

        if (!string.IsNullOrEmpty(_password) && !SevenZipEngineBridge.IsAvailable)
        {
            ErrorMessage = "KaloZip's bundled compression engine (engine\\7z.exe) is missing.";
            return false;
        }

        if (SelectedFormat == ArchiveFormat.SevenZip && _createSfx)
        {
            if (SfxMakerWindow.FindDefaultStub() is null)
            {
                ErrorMessage = "KaloZip's bundled SFX stub (engine\\7z.sfx) is missing.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(_volumeSize))
            {
                ErrorMessage = "Self-extracting archives can't be split into volumes. Clear 'Split volume' or uncheck 'Create SFX archive'.";
                return false;
            }
        }

        ResultArchivePath = archivePath;
        ResultCreateSfx = SelectedFormat == ArchiveFormat.SevenZip && _createSfx;
        ResultOptions = new AddOptions
        {
            Format = SelectedFormat,
            Compression = SelectedCompression,
            Comment = SelectedFormat == ArchiveFormat.Zip && !string.IsNullOrEmpty(_comment) ? _comment : null,
            Password = string.IsNullOrEmpty(_password) ? null : _password,
            EncryptHeaders = SelectedFormat == ArchiveFormat.SevenZip && !string.IsNullOrEmpty(_password) && _encryptHeaders,
            Solid = _solid,
            VolumeSize = string.IsNullOrWhiteSpace(_volumeSize) ? null : _volumeSize.Trim(),
        };
        return true;
    }

    private void RefreshPreview()
    {
        var name = StripKnownExtension((_archiveName ?? "").Trim());
        var location = (_location ?? "").Trim();
        ArchivePreview = name.Length == 0 || location.Length == 0
            ? ""
            : Path.Combine(location, name + SelectedExtension);
        OnPropertyChanged(nameof(ArchivePreview));
    }

    private static string StripKnownExtension(string name)
    {
        foreach (var suffix in new[] { ".tar.gz", ".tar.bz2", ".tar.xz", ".zip", ".tar", ".tgz", ".tbz2", ".gz", ".bz2", ".7z", ".xz" })
        {
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return name[..^suffix.Length].TrimEnd();
            }
        }

        return name;
    }
}
