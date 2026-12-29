using System.IO;
using KaloZip.App.Infrastructure;
using KaloZip.Core.Models;

namespace KaloZip.App.ViewModels;

/// <summary>One row in the details list (a file or folder inside an archive, or on disk).</summary>
public sealed class EntryRow
{
    private const string FolderGlyph = "\uE8B7";
    private const string FileGlyph = "\uE7C3";
    private const string ArchiveGlyph = "\uE7B8";

    /// <summary>Archive key or full filesystem path; unique within the current list.</summary>
    public required string Key { get; init; }

    public required string Name { get; init; }

    public bool IsDirectory { get; init; }

    public long Size { get; init; }

    /// <summary>Packed size when known (archive rows); null for filesystem rows.</summary>
    public long? PackedSize { get; init; }

    public string TypeLabel { get; init; } = "";

    public DateTime? Modified { get; init; }

    public uint? Crc32 { get; init; }

    public string Attributes { get; init; } = "";

    public bool IsEncrypted { get; init; }

    public string Glyph
    {
        get
        {
            if (IsDirectory)
            {
                return FolderGlyph;
            }

            return IsArchiveName(Name) ? ArchiveGlyph : FileGlyph;
        }
    }

    /// <summary>Icon colour shared by both themes (warm amber for folders/archives, cool slate for files).</summary>
    public string GlyphColor
    {
        get
        {
            if (IsDirectory)
            {
                return "#E3A21A";
            }

            return IsArchiveName(Name) ? "#D98A12" : "#7F8EA3";
        }
    }

    public string SizeText => Fmt.Size(Size);

    public string PackedText => PackedSize is long packed ? Fmt.Size(packed) : "—";

    public string ModifiedText => Fmt.Date(Modified);

    public string CrcText => Fmt.Crc(Crc32);

    public string RatioText => !IsDirectory && PackedSize is long p && Size > 0
        ? $"{Math.Round(p * 100.0 / Size, MidpointRounding.AwayFromZero):0}%"
        : "—";

    public string AttributesText => string.IsNullOrEmpty(Attributes) ? "—" : Attributes;

    public static EntryRow FromArchive(ArchiveEntry entry) => new()
    {
        Key = entry.Key,
        Name = entry.Name,
        IsDirectory = entry.IsDirectory,
        Size = entry.IsDirectory ? 0 : entry.Size,
        PackedSize = entry.IsDirectory ? null : entry.CompressedSize,
        TypeLabel = entry.IsDirectory ? "Folder" : TypeFromName(entry.Name),
        Modified = entry.IsDirectory ? null : entry.LastModified,
        Crc32 = entry.IsDirectory ? null : entry.Crc32,
        Attributes = entry.IsDirectory ? (string.IsNullOrEmpty(entry.Attributes) ? "D" : entry.Attributes) : entry.Attributes,
        IsEncrypted = entry.IsEncrypted,
    };

    public static EntryRow FromArchiveFolder(string folderKey, string name, long size, long packed, DateTime? modified, string? attributes = null) => new()
    {
        Key = folderKey,
        Name = name,
        IsDirectory = true,
        Size = size,
        PackedSize = packed,
        TypeLabel = "Folder",
        Modified = modified,
        Crc32 = null,
        Attributes = string.IsNullOrEmpty(attributes) ? "D" : attributes,
    };

    public static EntryRow FromFileSystem(FileSystemInfo info, long? folderSize = null)
    {
        var isDirectory = info is DirectoryInfo;
        return new EntryRow
        {
            Key = info.FullName,
            Name = info.Name,
            IsDirectory = isDirectory,
            Size = isDirectory ? folderSize ?? 0 : ((FileInfo)info).Length,
            PackedSize = null,
            TypeLabel = isDirectory ? "Folder" : TypeFromName(info.Name),
            Modified = info.LastWriteTime,
            Crc32 = null,
            Attributes = AttributesFromFileSystem(info.Attributes),
        };
    }

    public static string TypeFromName(string name)
    {
        var extension = Path.GetExtension(name);
        if (string.IsNullOrEmpty(extension) || extension.Length <= 1)
        {
            return "File";
        }

        return extension[1..].ToUpperInvariant();
    }

    public static string AttributesFromFileSystem(FileAttributes attributes)
    {
        var parts = new List<string>(5);
        if (attributes.HasFlag(FileAttributes.Directory))
        {
            parts.Add("D");
        }

        if (attributes.HasFlag(FileAttributes.ReadOnly))
        {
            parts.Add("R");
        }

        if (attributes.HasFlag(FileAttributes.Hidden))
        {
            parts.Add("H");
        }

        if (attributes.HasFlag(FileAttributes.System))
        {
            parts.Add("S");
        }

        if (attributes.HasFlag(FileAttributes.Archive))
        {
            parts.Add("A");
        }

        return string.Concat(parts);
    }

    public static bool IsArchiveName(string name)
    {
        var extension = Path.GetExtension(name).ToLowerInvariant();
        return extension is ".zip" or ".zipx" or ".jar" or ".7z" or ".rar" or ".tar" or ".gz" or ".tgz" or ".bz2" or ".xz" or ".rev";
    }
}
