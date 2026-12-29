namespace KaloZip.Core.Models;

/// <summary>User-facing compression presets. Mapped by each provider to its own level scale.</summary>
public enum CompressionPreset
{
    Store = 0,
    Fast = 1,
    Normal = 2,
    Maximum = 3,
}

public sealed class AddOptions
{
    public ArchiveFormat Format { get; init; } = ArchiveFormat.Zip;

    public CompressionPreset Compression { get; init; } = CompressionPreset.Normal;

    /// <summary>Optional archive comment (ZIP).</summary>
    public string? Comment { get; init; }

    /// <summary>Optional encryption password (AES-256 for 7z and ZIP when 7-Zip engine is available).</summary>
    public string? Password { get; init; }

    /// <summary>When true on 7z archives, also encrypts file names (requires Password).</summary>
    public bool EncryptHeaders { get; init; }

    /// <summary>When true on 7z archives, uses a solid compression block (better ratio, slower updates).</summary>
    public bool Solid { get; init; } = true;

    /// <summary>Optional dictionary size hint for 7z/XZ (for example "16m", "64m").</summary>
    public string? DictionarySize { get; init; }

    /// <summary>Optional thread count override (null = automatic).</summary>
    public int? Threads { get; init; }

    /// <summary>Optional split volume size (for example "10m", "100m", "700m").</summary>
    public string? VolumeSize { get; init; }
}

/// <summary>What to do when an extracted file already exists on disk.</summary>
public enum OverwritePolicy
{
    /// <summary>Ask the caller through <see cref="ExtractOptions.ResolveConflict"/>.</summary>
    Ask = 0,
    Overwrite = 1,
    Skip = 2,
    AutoRename = 3,
}

public enum ConflictDecision
{
    Overwrite = 0,
    Skip = 1,
    AutoRename = 2,
    Cancel = 3,
}

public sealed class ExtractOptions
{
    /// <summary>Folder that receives the extracted files. Created when missing.</summary>
    public required string DestinationDirectory { get; init; }

    public string? Password { get; init; }

    public OverwritePolicy Overwrite { get; init; } = OverwritePolicy.Ask;

    /// <summary>Called for each conflict when <see cref="Overwrite"/> is <see cref="OverwritePolicy.Ask"/>.</summary>
    public Func<string, ConflictDecision>? ResolveConflict { get; init; }

    /// <summary>When false, all files are written directly into the destination (no folders).</summary>
    public bool KeepPaths { get; init; } = true;
}

public sealed class ExtractResult
{
    public int FilesExtracted { get; init; }

    public int FilesSkipped { get; init; }

    public long BytesWritten { get; init; }

    public IReadOnlyList<string> ExtractedFiles { get; init; } = Array.Empty<string>();
}

public sealed record TestFailure(string Key, string Error);

public sealed class TestResult
{
    public int FilesTested { get; init; }

    public long BytesTested { get; init; }

    public IReadOnlyList<TestFailure> Failures { get; init; } = Array.Empty<TestFailure>();

    public bool IsOk => Failures.Count == 0;
}

/// <summary>Progress snapshot reported by long-running Core operations.</summary>
public sealed record OperationProgress
{
    public string? CurrentItem { get; init; }

    public int ItemsDone { get; init; }

    public int ItemsTotal { get; init; }

    public long BytesDone { get; init; }

    public long BytesTotal { get; init; }

    /// <summary>0–100, or null when the total is unknown (indeterminate).</summary>
    public double? Percent
    {
        get
        {
            if (BytesTotal > 0)
            {
                return Math.Clamp(BytesDone * 100.0 / BytesTotal, 0, 100);
            }

            if (ItemsTotal > 0)
            {
                return Math.Clamp(ItemsDone * 100.0 / ItemsTotal, 0, 100);
            }

            return null;
        }
    }
}
