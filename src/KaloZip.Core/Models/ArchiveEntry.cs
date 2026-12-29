namespace KaloZip.Core.Models;

/// <summary>One entry (file or folder) inside an archive.</summary>
public sealed record ArchiveEntry
{
    /// <summary>Normalised path inside the archive: '/' separators, no leading slash, no trailing slash.</summary>
    public required string Key { get; init; }

    /// <summary>Display name (last path segment).</summary>
    public required string Name { get; init; }

    public bool IsDirectory { get; init; }

    /// <summary>Uncompressed size in bytes.</summary>
    public long Size { get; init; }

    /// <summary>Compressed size in bytes.</summary>
    public long CompressedSize { get; init; }

    public DateTime? LastModified { get; init; }

    /// <summary>CRC-32 stored in the archive, if any.</summary>
    public uint? Crc32 { get; init; }

    public bool IsEncrypted { get; init; }

    /// <summary>Compression method label, e.g. "Deflate", "Store", "LZMA".</summary>
    public string Method { get; init; } = "";

    /// <summary>Short attribute flags shown in the list, e.g. "D" for folders, "A" for files, "RA" for read-only + archive.</summary>
    public string Attributes { get; init; } = "";

    /// <summary>True when the archive has an explicit record for this item; false for folder rows built from file paths.</summary>
    public bool HasExplicitEntry { get; init; } = true;

    /// <summary>Compression / storage ratio as a percentage (100 = stored, smaller = better). Null for folders/empty files.</summary>
    public double? Ratio
    {
        get
        {
            if (IsDirectory || Size <= 0 || CompressedSize < 0)
            {
                return null;
            }

            return Math.Round(CompressedSize * 100.0 / Size, 0);
        }
    }
}

/// <summary>Result of listing an archive.</summary>
public sealed class ArchiveListing
{
    public required string FilePath { get; init; }

    public required ArchiveFormat Format { get; init; }

    public long FileSize { get; init; }

    public IReadOnlyList<ArchiveEntry> Entries { get; init; } = Array.Empty<ArchiveEntry>();

    public string? Comment { get; init; }

    /// <summary>True when at least one entry (or the archive itself) is password protected.</summary>
    public bool IsEncrypted { get; init; }

    public string FileName => Path.GetFileName(FilePath);

    public int FileCount => Entries.Count(e => !e.IsDirectory);

    public int FolderCount => Entries.Count(e => e.IsDirectory);

    public long TotalUncompressedSize => Entries.Where(e => !e.IsDirectory).Sum(e => e.Size);

    public long TotalCompressedSize => Entries.Where(e => !e.IsDirectory).Sum(e => e.CompressedSize);
}
