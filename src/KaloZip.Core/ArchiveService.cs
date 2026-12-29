using KaloZip.Core.Models;
using KaloZip.Core.Providers;
using KaloZip.Core.Zip;

namespace KaloZip.Core;

/// <summary>
/// Entry point for everything KaloZip does with archives. Detects the format and
/// dispatches to the right backend (ZIP, 7Z read/extract, TAR, GZ, BZ2, XZ).
/// </summary>
public sealed class ArchiveService
{
    private readonly Dictionary<ArchiveFormat, IArchiveProvider> _providers = new()
    {
        [ArchiveFormat.Zip] = new ZipArchiveProvider(),
        [ArchiveFormat.SevenZip] = new SevenZipArchiveProvider(),
        [ArchiveFormat.Tar] = new TarFamilyArchiveProvider(ArchiveFormat.Tar),
        [ArchiveFormat.GZip] = new TarFamilyArchiveProvider(ArchiveFormat.GZip),
        [ArchiveFormat.BZip2] = new TarFamilyArchiveProvider(ArchiveFormat.BZip2),
        [ArchiveFormat.Xz] = new TarFamilyArchiveProvider(ArchiveFormat.Xz),
        [ArchiveFormat.Rar] = new EngineReadOnlyArchiveProvider(ArchiveFormat.Rar),
        [ArchiveFormat.Rar5] = new EngineReadOnlyArchiveProvider(ArchiveFormat.Rar5),
        [ArchiveFormat.Cab] = new EngineReadOnlyArchiveProvider(ArchiveFormat.Cab),
        [ArchiveFormat.Iso] = new EngineReadOnlyArchiveProvider(ArchiveFormat.Iso),
        [ArchiveFormat.Wim] = new EngineReadOnlyArchiveProvider(ArchiveFormat.Wim),
        [ArchiveFormat.Arj] = new EngineReadOnlyArchiveProvider(ArchiveFormat.Arj),
        [ArchiveFormat.Lzh] = new EngineReadOnlyArchiveProvider(ArchiveFormat.Lzh),
        [ArchiveFormat.Split] = new EngineReadOnlyArchiveProvider(ArchiveFormat.Split),
        [ArchiveFormat.Other] = new EngineReadOnlyArchiveProvider(ArchiveFormat.Other),
    };

    /// <summary>Sniffs the format from the file signature first, then falls back to the extension.</summary>
    public static string? GetSingleRootFolder(ArchiveListing listing) => ArchivePathHelper.GetSingleRootFolder(listing);

    public static async Task<ArchiveFormat> DetectFormatAsync(string path, CancellationToken ct = default)
    {
        if (!File.Exists(path))
        {
            throw new ArchiveException($"KaloZip can't find this file: {path}");
        }

        try
        {
            var header = new byte[512];
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 512, FileOptions.Asynchronous);
            var read = await stream.ReadAsync(header, ct).ConfigureAwait(false);
            var sniffed = Sniff(header.AsSpan(0, read));
            if (sniffed != ArchiveFormat.Unknown)
            {
                return sniffed;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ArchiveException("KaloZip can't read this file. It may be in use by another program.", ex);
        }

        return ArchiveFormats.FromExtension(path);
    }

    public async Task<ArchiveListing> ListAsync(string archivePath, string? password = null, CancellationToken ct = default)
    {
        EnsureExists(archivePath);
        var provider = await GetProviderAsync(archivePath, ct).ConfigureAwait(false);
        return await provider.ListAsync(archivePath, password, ct).ConfigureAwait(false);
    }

    public async Task CreateAsync(
        string archivePath,
        IReadOnlyList<string> sourcePaths,
        AddOptions options,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(archivePath))
        {
            throw new ArchiveException("Choose a name and location for the archive.");
        }

        if (!_providers.TryGetValue(options.Format, out var provider))
        {
            throw new ArchiveException($"Creating {ArchiveFormats.DisplayName(options.Format)} archives isn't supported yet.");
        }

        if (sourcePaths.Count == 0)
        {
            throw new ArchiveException("There is nothing to archive. Add at least one file or folder.");
        }

        await provider.CreateAsync(archivePath, sourcePaths, options, progress, ct).ConfigureAwait(false);
    }

    /// <summary>Extracts the selected entries (null = every entry) from an archive.</summary>
    public async Task<ExtractResult> ExtractAsync(
        string archivePath,
        ArchiveListing listing,
        IReadOnlyCollection<string>? selectedKeys,
        ExtractOptions options,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        EnsureExists(archivePath);
        var provider = await GetProviderForListingAsync(listing, ct).ConfigureAwait(false);
        return await provider.ExtractAsync(archivePath, listing, selectedKeys, options, progress, ct).ConfigureAwait(false);
    }

    /// <summary>Lists the archive and extracts all of its entries.</summary>
    public async Task<ExtractResult> ExtractAllAsync(
        string archivePath,
        ExtractOptions options,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        var listing = await ListAsync(archivePath, options.Password, ct).ConfigureAwait(false);
        return await ExtractAsync(archivePath, listing, null, options, progress, ct).ConfigureAwait(false);
    }

    public async Task<TestResult> TestAsync(
        string archivePath,
        string? password = null,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        EnsureExists(archivePath);
        var provider = await GetProviderAsync(archivePath, ct).ConfigureAwait(false);
        return await provider.TestAsync(archivePath, password, progress, ct).ConfigureAwait(false);
    }

    public async Task DeleteEntriesAsync(
        string archivePath,
        IReadOnlyCollection<string> entryKeys,
        string? password = null,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        EnsureExists(archivePath);
        var provider = await GetProviderAsync(archivePath, ct).ConfigureAwait(false);
        await provider.DeleteEntriesAsync(archivePath, entryKeys, password, progress, ct).ConfigureAwait(false);
    }

    public async Task RenameEntryAsync(
        string archivePath,
        string oldKey,
        string newKey,
        string? password = null,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        EnsureExists(archivePath);
        var provider = await GetProviderAsync(archivePath, ct).ConfigureAwait(false);
        await provider.RenameEntryAsync(archivePath, oldKey, newKey, password, progress, ct).ConfigureAwait(false);
    }

    public async Task SetCommentAsync(
        string archivePath,
        string comment,
        string? password = null,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        EnsureExists(archivePath);
        var provider = await GetProviderAsync(archivePath, ct).ConfigureAwait(false);
        await provider.SetCommentAsync(archivePath, comment, password, progress, ct).ConfigureAwait(false);
    }

    public async Task AddEntriesAsync(
        string archivePath,
        IReadOnlyList<string> sourcePaths,
        string? targetFolder = null,
        CompressionPreset compression = CompressionPreset.Normal,
        string? password = null,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        EnsureExists(archivePath);
        if (sourcePaths.Count == 0)
        {
            throw new ArchiveException("There is nothing to add. Pick at least one file or folder.");
        }

        var provider = await GetProviderAsync(archivePath, ct).ConfigureAwait(false);
        await provider.AddEntriesAsync(archivePath, sourcePaths, targetFolder, compression, password, progress, ct).ConfigureAwait(false);
    }

    private static void EnsureExists(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            throw new ArchiveException($"KaloZip can't find this file: {path}");
        }
    }

    private async Task<IArchiveProvider> GetProviderAsync(string archivePath, CancellationToken ct)
    {
        var format = await DetectFormatAsync(archivePath, ct).ConfigureAwait(false);
        return GetProvider(format);
    }

    private async Task<IArchiveProvider> GetProviderForListingAsync(ArchiveListing listing, CancellationToken ct)
    {
        if (_providers.TryGetValue(listing.Format, out var provider))
        {
            return provider;
        }

        return GetProvider(await DetectFormatAsync(listing.FilePath, ct).ConfigureAwait(false));
    }

    private IArchiveProvider GetProvider(ArchiveFormat format)
    {
        if (_providers.TryGetValue(format, out var provider))
        {
            return provider;
        }

        if (format == ArchiveFormat.Unknown)
        {
            throw new ArchiveException(
                "This file doesn't look like an archive KaloZip can open. Supported today: ZIP, 7Z, TAR, GZ, BZ2 and XZ archives.");
        }

        throw new ArchiveException(
            $"{ArchiveFormats.DisplayName(format)} archives aren't supported yet. KaloZip currently opens ZIP, 7Z, TAR, GZ, BZ2 and XZ; RAR and more are planned for M3.");
    }

    private static ArchiveFormat Sniff(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 4)
        {
            // ZIP: local file header, empty archive, or spanned signature.
            if (data[0] == 0x50 && data[1] == 0x4B &&
                ((data[2] == 0x03 && data[3] == 0x04) ||
                 (data[2] == 0x05 && data[3] == 0x06) ||
                 (data[2] == 0x07 && data[3] == 0x08)))
            {
                return ArchiveFormat.Zip;
            }

            // 7z
            if (data[0] == 0x37 && data[1] == 0x7A && data[2] == 0xBC && data[3] == 0xAF)
            {
                return ArchiveFormat.SevenZip;
            }

            // GZip
            if (data[0] == 0x1F && data[1] == 0x8B)
            {
                return ArchiveFormat.GZip;
            }

            // BZip2
            if (data[0] == 0x42 && data[1] == 0x5A && data[2] == 0x68)
            {
                return ArchiveFormat.BZip2;
            }
        }

        if (data.Length >= 6 && data[0] == 0xFD && data[1] == 0x37 && data[2] == 0x7A && data[3] == 0x58 && data[4] == 0x5A && data[5] == 0x00)
        {
            return ArchiveFormat.Xz;
        }

        if (data.Length >= 8 && data[0] == 0x52 && data[1] == 0x61 && data[2] == 0x72 && data[3] == 0x21 && data[4] == 0x1A && data[5] == 0x07)
        {
            return data[6] == 0x01 && data[7] == 0x00 ? ArchiveFormat.Rar5 : ArchiveFormat.Rar;
        }

        if (data.Length >= 265 && data[257] == (byte)'u' && data[258] == (byte)'s' && data[259] == (byte)'t' && data[260] == (byte)'a' && data[261] == (byte)'r')
        {
            return ArchiveFormat.Tar;
        }

        return ArchiveFormat.Unknown;
    }
}
