namespace KaloZip.Core.Models;

/// <summary>Archive container formats known to KaloZip.</summary>
public enum ArchiveFormat
{
    Unknown = 0,
    Zip,
    SevenZip,
    Tar,
    GZip,
    BZip2,
    Xz,
    Rar,
    Rar5,
    Cab,
    Iso,
    Wim,
    Arj,
    Lzh,
    Split,
    Other,
}

public static class ArchiveFormats
{
    public static string DisplayName(ArchiveFormat format) => format switch
    {
        ArchiveFormat.Zip => "ZIP",
        ArchiveFormat.SevenZip => "7Z",
        ArchiveFormat.Tar => "TAR",
        ArchiveFormat.GZip => "GZ",
        ArchiveFormat.BZip2 => "BZ2",
        ArchiveFormat.Xz => "XZ",
        ArchiveFormat.Rar => "RAR",
        ArchiveFormat.Rar5 => "RAR5",
        ArchiveFormat.Cab => "CAB",
        ArchiveFormat.Iso => "ISO",
        ArchiveFormat.Wim => "WIM",
        ArchiveFormat.Arj => "ARJ",
        ArchiveFormat.Lzh => "LZH",
        ArchiveFormat.Split => "Split",
        _ => "Archive",
    };

    public static string Extension(ArchiveFormat format) => format switch
    {
        ArchiveFormat.Zip => ".zip",
        ArchiveFormat.SevenZip => ".7z",
        ArchiveFormat.Tar => ".tar",
        ArchiveFormat.GZip => ".gz",
        ArchiveFormat.BZip2 => ".bz2",
        ArchiveFormat.Xz => ".xz",
        ArchiveFormat.Rar => ".rar",
        ArchiveFormat.Rar5 => ".rar",
        ArchiveFormat.Cab => ".cab",
        ArchiveFormat.Iso => ".iso",
        ArchiveFormat.Wim => ".wim",
        ArchiveFormat.Arj => ".arj",
        ArchiveFormat.Lzh => ".lzh",
        ArchiveFormat.Split => ".001",
        _ => "",
    };

    /// <summary>Formats KaloZip can open in the current milestone.</summary>
    public static bool CanOpen(ArchiveFormat format) => format switch
    {
        ArchiveFormat.Zip or ArchiveFormat.SevenZip or ArchiveFormat.Tar or ArchiveFormat.GZip or ArchiveFormat.BZip2 or ArchiveFormat.Xz => true,
        ArchiveFormat.Rar or ArchiveFormat.Rar5 or ArchiveFormat.Cab or ArchiveFormat.Iso or ArchiveFormat.Wim or ArchiveFormat.Arj or ArchiveFormat.Lzh or ArchiveFormat.Split or ArchiveFormat.Other => Providers.SevenZipEngineBridge.IsAvailable,
        _ => false,
    };

    /// <summary>Formats KaloZip can create in the current milestone.</summary>
    public static bool CanCreate(ArchiveFormat format) => format switch
    {
        ArchiveFormat.Zip or ArchiveFormat.Tar or ArchiveFormat.GZip or ArchiveFormat.BZip2 => true,
        ArchiveFormat.SevenZip or ArchiveFormat.Xz => Providers.SevenZipEngineBridge.IsAvailable,
        _ => false,
    };

    public static ArchiveFormat FromExtension(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return ArchiveFormat.Unknown;
        }

        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".zip" or ".zipx" or ".jar" or ".xpi" => ArchiveFormat.Zip,
            ".7z" => ArchiveFormat.SevenZip,
            ".tar" => ArchiveFormat.Tar,
            ".gz" or ".tgz" => ArchiveFormat.GZip,
            ".bz2" or ".tbz" or ".tbz2" => ArchiveFormat.BZip2,
            ".xz" or ".txz" => ArchiveFormat.Xz,
            ".rar" or ".rev" => ArchiveFormat.Rar,
            ".cab" => ArchiveFormat.Cab,
            ".iso" or ".udf" => ArchiveFormat.Iso,
            ".wim" or ".swm" or ".esd" => ArchiveFormat.Wim,
            ".arj" => ArchiveFormat.Arj,
            ".lzh" or ".lha" => ArchiveFormat.Lzh,
            ".001" => ArchiveFormat.Split,
            ".cpio" or ".deb" or ".rpm" or ".chm" or ".z" or ".dmg" or ".vhd" or ".vhdx" => ArchiveFormat.Other,
            _ => ArchiveFormat.Unknown,
        };
    }

    /// <summary>Human readable type label used in the file list ("ZIP archive", "7Z archive", …).</summary>
    public static string TypeLabel(ArchiveFormat format)
    {
        var name = DisplayName(format);
        return format is ArchiveFormat.Rar or ArchiveFormat.Rar5 ? "RAR archive" : $"{name} archive";
    }
}
