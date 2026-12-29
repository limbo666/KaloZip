using System.IO.Compression;
using KaloZip.Core.Models;
using SharpCompress.Common;
using SharpCompress.Common.Tar.Headers;
using SharpCompress.Compressors;
using SharpCompress.Compressors.BZip2;
using SharpCompress.Compressors.Xz;
using SharpCompress.Readers;
using SharpCompress.Readers.Tar;
using SharpCompress.Writers;
using SharpCompress.Writers.Tar;

namespace KaloZip.Core.Providers;

/// <summary>
/// Provider for TAR and compressed stream formats (GZIP, BZIP2, XZ) as well as
/// compound tarballs (.tar.gz / .tgz, .tar.bz2 / .tbz2, .tar.xz / .txz).
/// Creation is supported for TAR, GZIP and BZIP2. XZ is read-only via SharpCompress.
/// </summary>
internal sealed class TarFamilyArchiveProvider : IArchiveProvider
{
    public TarFamilyArchiveProvider(ArchiveFormat format)
    {
        Format = format;
    }

    public ArchiveFormat Format { get; }

    public Task<ArchiveListing> ListAsync(string archivePath, string? password, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                var fullPath = Path.GetFullPath(archivePath);
                var fileInfo = new FileInfo(fullPath);

                if (Format == ArchiveFormat.Tar || LooksLikeTarball(fullPath, ct))
                {
                    var entries = new List<ArchiveEntry>();
                    using var fileStream = OpenReadStream(fullPath);
                    using var reader = TarReader.Open(fileStream, new ReaderOptions { LeaveStreamOpen = true });
                    while (reader.MoveToNextEntry())
                    {
                        ct.ThrowIfCancellationRequested();
                        var entry = reader.Entry;
                        var key = ArchivePathHelper.NormalizeKey(entry.Key);
                        if (key.Length == 0)
                        {
                            continue;
                        }

                        var isDir = entry.IsDirectory;
                        entries.Add(new ArchiveEntry
                        {
                            Key = key,
                            Name = ArchivePathHelper.GetLeafName(key),
                            IsDirectory = isDir,
                            Size = isDir ? 0 : Math.Max(0, entry.Size),
                            CompressedSize = isDir ? 0 : Math.Max(0, entry.CompressedSize),
                            LastModified = entry.LastModifiedTime,
                            Crc32 = null,
                            IsEncrypted = false,
                            Method = MethodLabel(),
                            Attributes = isDir ? "D" : string.Empty,
                        });
                    }

                    return new ArchiveListing
                    {
                        FilePath = fullPath,
                        Format = Format,
                        FileSize = fileInfo.Length,
                        Entries = entries,
                        IsEncrypted = false,
                    };
                }

                // Single-stream .gz / .bz2 / .xz file.
                var innerName = ArchivePathHelper.SingleCompressedEntryName(fullPath, Format);
                var unpackedSize = MeasureStreamSize(fullPath, ct);
                return new ArchiveListing
                {
                    FilePath = fullPath,
                    Format = Format,
                    FileSize = fileInfo.Length,
                    Entries =
                    [
                        new ArchiveEntry
                        {
                            Key = innerName,
                            Name = innerName,
                            IsDirectory = false,
                            Size = unpackedSize,
                            CompressedSize = fileInfo.Length,
                            LastModified = fileInfo.LastWriteTime,
                            Crc32 = null,
                            IsEncrypted = false,
                            Method = MethodLabel(),
                            Attributes = string.Empty,
                        }
                    ],
                    IsEncrypted = false,
                };
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (ArchiveException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new ArchiveException($"KaloZip couldn't read this {ArchiveFormats.DisplayName(Format)} archive: {ex.Message}", ex);
            }
        }, ct);
    }

    public Task CreateAsync(
        string archivePath,
        IReadOnlyList<string> sourcePaths,
        AddOptions options,
        IProgress<OperationProgress>? progress,
        CancellationToken ct)
    {
        if (Format == ArchiveFormat.Xz)
        {
            return SevenZipEngineBridge.CreateAsync(archivePath, sourcePaths, options, progress, ct);
        }

        return Task.Run(() =>
        {
            var fullPath = Path.GetFullPath(archivePath);
            var folder = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(folder))
            {
                throw new ArchiveException("Choose a file name for the archive.");
            }

            var items = ArchivePathHelper.CollectSources(sourcePaths, fullPath);
            var totalBytes = items.Where(i => !i.IsDirectory).Sum(i => i.Size);
            var totalItems = items.Count;
            var tempPath = ArchivePathHelper.MakeTempPath(fullPath);
            var reporter = new ArchivePathHelper.ThrottledProgress(progress);

            try
            {
                Directory.CreateDirectory(folder);
                var files = items.Where(i => !i.IsDirectory).ToList();

                // Single-file GZ / BZ2 (when not named .tar.gz / .tgz / .tar.bz2 / .tbz2 and only one file).
                var writeSingleStream = Format is ArchiveFormat.GZip or ArchiveFormat.BZip2 &&
                                        !ArchivePathHelper.IsCompoundTarExtension(fullPath) &&
                                        files.Count == 1 &&
                                        items.Count == 1;

                using (var outFile = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
                {
                    if (writeSingleStream)
                    {
                        var file = files[0];
                        using var comp = OpenCompressStream(outFile, options.Compression);
                        using var input = new FileStream(file.DiskPath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        CopyWithProgress(input, comp, file.EntryKey, 0, totalBytes, 0, 1, reporter, ct);
                    }
                    else
                    {
                        // Write a TAR archive (optionally wrapped in GZip or BZip2).
                        using var outer = Format switch
                        {
                            ArchiveFormat.GZip => OpenCompressStream(outFile, options.Compression),
                            ArchiveFormat.BZip2 => OpenCompressStream(outFile, options.Compression),
                            _ => outFile,
                        };
                        var tarOptions = new TarWriterOptions(CompressionType.None, finalizeArchiveOnClose: true, TarHeaderWriteFormat.GNU_TAR_LONG_LINK);
                        using var writer = new TarWriter(outer, tarOptions);

                        long bytesDone = 0;
                        var itemsDone = 0;
                        foreach (var item in items)
                        {
                            ct.ThrowIfCancellationRequested();
                            if (item.IsDirectory)
                            {
                                itemsDone++;
                                continue;
                            }

                            var info = new FileInfo(item.DiskPath!);
                            using var input = new FileStream(item.DiskPath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                            writer.Write(item.EntryKey, input, info.LastWriteTimeUtc);
                            bytesDone += info.Length;
                            itemsDone++;
                            reporter.Report(new OperationProgress
                            {
                                CurrentItem = item.EntryKey,
                                ItemsDone = itemsDone,
                                ItemsTotal = totalItems,
                                BytesDone = bytesDone,
                                BytesTotal = totalBytes,
                            });
                        }
                    }
                }

                ArchivePathHelper.ReplaceFile(tempPath, fullPath);
                reporter.Report(new OperationProgress
                {
                    CurrentItem = Path.GetFileName(fullPath),
                    ItemsDone = totalItems,
                    ItemsTotal = totalItems,
                    BytesDone = totalBytes,
                    BytesTotal = totalBytes,
                }, force: true);
            }
            catch (OperationCanceledException)
            {
                ArchivePathHelper.TryDelete(tempPath);
                throw;
            }
            catch (ArchiveException)
            {
                ArchivePathHelper.TryDelete(tempPath);
                throw;
            }
            catch (Exception ex)
            {
                ArchivePathHelper.TryDelete(tempPath);
                throw new ArchiveException($"KaloZip couldn't create the {ArchiveFormats.DisplayName(Format)} archive: {ex.Message}", ex);
            }
        }, ct);
    }

    public Task<ExtractResult> ExtractAsync(
        string archivePath,
        ArchiveListing listing,
        IReadOnlyCollection<string>? selectedKeys,
        ExtractOptions options,
        IProgress<OperationProgress>? progress,
        CancellationToken ct)
    {
        return Task.Run(() =>
        {
            var fullPath = Path.GetFullPath(archivePath);
            var destRoot = Path.GetFullPath(options.DestinationDirectory);
            Directory.CreateDirectory(destRoot);

            var filter = selectedKeys is null ? null : new HashSet<string>(selectedKeys.Select(ArchivePathHelper.NormalizeKey), StringComparer.OrdinalIgnoreCase);
            var reporter = new ArchivePathHelper.ThrottledProgress(progress);
            var extractedFiles = new List<string>();
            var filesExtracted = 0;
            var filesSkipped = 0;
            long bytesWritten = 0;
            var totalItems = listing.Entries.Count(e => !e.IsDirectory && (filter is null || filter.Contains(e.Key)));
            var totalBytes = listing.Entries.Where(e => !e.IsDirectory && (filter is null || filter.Contains(e.Key))).Sum(e => e.Size);

            try
            {
                if (Format == ArchiveFormat.Tar || LooksLikeTarball(fullPath, ct))
                {
                    using var fileStream = OpenReadStream(fullPath);
                    using var reader = TarReader.Open(fileStream, new ReaderOptions { LeaveStreamOpen = true });

                    while (reader.MoveToNextEntry())
                    {
                        ct.ThrowIfCancellationRequested();
                        var entry = reader.Entry;
                        var key = ArchivePathHelper.NormalizeKey(entry.Key);
                        if (key.Length == 0 || (filter is not null && !filter.Contains(key)))
                        {
                            continue;
                        }

                        var safePath = ArchivePathHelper.ResolveSafeDestinationPath(destRoot, key, options.KeepPaths);
                        if (safePath is null)
                        {
                            filesSkipped++;
                            continue;
                        }

                        if (entry.IsDirectory)
                        {
                            if (options.KeepPaths)
                            {
                                Directory.CreateDirectory(safePath);
                            }

                            continue;
                        }

                        var target = ArchivePathHelper.ResolveConflictTarget(safePath, options, out var skip, out var cancel);
                        if (cancel)
                        {
                            throw new OperationCanceledException("Extraction was cancelled.");
                        }

                        if (skip || target is null)
                        {
                            filesSkipped++;
                            continue;
                        }

                        var parent = Path.GetDirectoryName(target);
                        if (!string.IsNullOrEmpty(parent))
                        {
                            Directory.CreateDirectory(parent);
                        }

                        using (var entryStream = reader.OpenEntryStream())
                        using (var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
                        {
                            var written = CopyEntry(entryStream, output, key, ref bytesWritten, totalBytes, filesExtracted, totalItems, reporter, ct);
                            _ = written;
                        }

                        if (entry.LastModifiedTime.HasValue)
                        {
                            TrySetTimestamp(target, entry.LastModifiedTime.Value);
                        }

                        extractedFiles.Add(target);
                        filesExtracted++;
                        reporter.Report(new OperationProgress
                        {
                            CurrentItem = key,
                            ItemsDone = filesExtracted + filesSkipped,
                            ItemsTotal = totalItems,
                            BytesDone = bytesWritten,
                            BytesTotal = totalBytes,
                        });
                    }
                }
                else
                {
                    var innerName = ArchivePathHelper.SingleCompressedEntryName(fullPath, Format);
                    if (filter is null || filter.Contains(innerName))
                    {
                        var safePath = ArchivePathHelper.ResolveSafeDestinationPath(destRoot, innerName, options.KeepPaths);
                        if (safePath is not null)
                        {
                            var target = ArchivePathHelper.ResolveConflictTarget(safePath, options, out var skip, out var cancel);
                            if (cancel)
                            {
                                throw new OperationCanceledException("Extraction was cancelled.");
                            }

                            if (skip || target is null)
                            {
                                filesSkipped++;
                            }
                            else
                            {
                                using var fileStream = OpenReadStream(fullPath);
                                using var decoded = OpenDecompressStream(fileStream);
                                using var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 65536);
                                CopyEntry(decoded, output, innerName, ref bytesWritten, totalBytes, 0, 1, reporter, ct);
                                extractedFiles.Add(target);
                                filesExtracted++;
                            }
                        }
                    }
                }

                reporter.Report(new OperationProgress
                {
                    CurrentItem = string.Empty,
                    ItemsDone = totalItems,
                    ItemsTotal = totalItems,
                    BytesDone = bytesWritten,
                    BytesTotal = Math.Max(bytesWritten, totalBytes),
                }, force: true);

                return new ExtractResult
                {
                    FilesExtracted = filesExtracted,
                    FilesSkipped = filesSkipped,
                    BytesWritten = bytesWritten,
                    ExtractedFiles = extractedFiles,
                };
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (ArchiveException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new ArchiveException($"KaloZip couldn't extract this {ArchiveFormats.DisplayName(Format)} archive: {ex.Message}", ex);
            }
        }, ct);
    }

    public Task<TestResult> TestAsync(string archivePath, string? password, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            var fullPath = Path.GetFullPath(archivePath);
            var failures = new List<TestFailure>();
            var filesTested = 0;
            long bytesTested = 0;
            var buffer = new byte[65536];
            var reporter = new ArchivePathHelper.ThrottledProgress(progress);

            try
            {
                if (Format == ArchiveFormat.Tar || LooksLikeTarball(fullPath, ct))
                {
                    using var fileStream = OpenReadStream(fullPath);
                    using var reader = TarReader.Open(fileStream, new ReaderOptions { LeaveStreamOpen = true });

                    while (reader.MoveToNextEntry())
                    {
                        ct.ThrowIfCancellationRequested();
                        var entry = reader.Entry;
                        if (entry.IsDirectory)
                        {
                            continue;
                        }

                        var key = ArchivePathHelper.NormalizeKey(entry.Key);
                        try
                        {
                            using var stream = reader.OpenEntryStream();
                            int read;
                            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                ct.ThrowIfCancellationRequested();
                                bytesTested += read;
                            }

                            filesTested++;
                            reporter.Report(new OperationProgress
                            {
                                CurrentItem = key,
                                ItemsDone = filesTested,
                                ItemsTotal = 0,
                                BytesDone = bytesTested,
                                BytesTotal = 0,
                            });
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            failures.Add(new TestFailure(key, ex.Message));
                        }
                    }
                }
                else
                {
                    var key = ArchivePathHelper.SingleCompressedEntryName(fullPath, Format);
                    try
                    {
                        using var fileStream = OpenReadStream(fullPath);
                        using var decoded = OpenDecompressStream(fileStream);
                        int read;
                        while ((read = decoded.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            ct.ThrowIfCancellationRequested();
                            bytesTested += read;
                        }

                        filesTested = 1;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        failures.Add(new TestFailure(key, ex.Message));
                    }
                }

                return new TestResult
                {
                    FilesTested = filesTested,
                    BytesTested = bytesTested,
                    Failures = failures,
                };
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                failures.Add(new TestFailure(Path.GetFileName(fullPath), ex.Message));
                return new TestResult
                {
                    FilesTested = filesTested,
                    BytesTested = bytesTested,
                    Failures = failures,
                };
            }
        }, ct);
    }

    public Task DeleteEntriesAsync(string archivePath, IReadOnlyCollection<string> entryKeys, string? password, IProgress<OperationProgress>? progress, CancellationToken ct) =>
        throw new ArchiveException($"Editing {ArchiveFormats.DisplayName(Format)} archives isn't supported yet.");

    public Task RenameEntryAsync(string archivePath, string oldKey, string newKey, string? password, IProgress<OperationProgress>? progress, CancellationToken ct) =>
        throw new ArchiveException($"Editing {ArchiveFormats.DisplayName(Format)} archives isn't supported yet.");

    public Task SetCommentAsync(string archivePath, string comment, string? password, IProgress<OperationProgress>? progress, CancellationToken ct) =>
        throw new ArchiveException($"{ArchiveFormats.DisplayName(Format)} archives don't support comments.");

    public Task AddEntriesAsync(string archivePath, IReadOnlyList<string> sourcePaths, string? targetFolder, CompressionPreset compression, string? password, IProgress<OperationProgress>? progress, CancellationToken ct) =>
        throw new ArchiveException($"Adding files to existing {ArchiveFormats.DisplayName(Format)} archives isn't supported yet.");

    private bool LooksLikeTarball(string fullPath, CancellationToken ct)
    {
        if (Format == ArchiveFormat.Tar)
        {
            return true;
        }

        if (ArchivePathHelper.IsCompoundTarExtension(fullPath))
        {
            return true;
        }

        try
        {
            using var fileStream = OpenReadStream(fullPath);
            using var decoded = OpenDecompressStream(fileStream);
            var header = new byte[512];
            var total = 0;
            while (total < header.Length)
            {
                ct.ThrowIfCancellationRequested();
                var read = decoded.Read(header, total, header.Length - total);
                if (read <= 0)
                {
                    break;
                }

                total += read;
            }

            return ArchivePathHelper.HasUstarHeader(header.AsSpan(0, total));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    private long MeasureStreamSize(string fullPath, CancellationToken ct)
    {
        using var fileStream = OpenReadStream(fullPath);
        using var decoded = OpenDecompressStream(fileStream);
        var buffer = new byte[65536];
        long total = 0;
        int read;
        while ((read = decoded.Read(buffer, 0, buffer.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            total += read;
        }

        return total;
    }

    private static FileStream OpenReadStream(string fullPath) =>
        new(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536);

    private Stream OpenDecompressStream(Stream fileStream) => Format switch
    {
        ArchiveFormat.GZip => new GZipStream(fileStream, System.IO.Compression.CompressionMode.Decompress, leaveOpen: true),
        ArchiveFormat.BZip2 => new BZip2Stream(fileStream, SharpCompress.Compressors.CompressionMode.Decompress, decompressConcatenated: false),
        ArchiveFormat.Xz => new XZStream(fileStream),
        _ => fileStream,
    };

    private Stream OpenCompressStream(Stream outputStream, CompressionPreset preset) => Format switch
    {
        ArchiveFormat.GZip => new GZipStream(outputStream, MapGZipLevel(preset), leaveOpen: true),
        ArchiveFormat.BZip2 => new BZip2Stream(outputStream, SharpCompress.Compressors.CompressionMode.Compress, decompressConcatenated: false),
        _ => outputStream,
    };

    private static CompressionLevel MapGZipLevel(CompressionPreset preset) => preset switch
    {
        CompressionPreset.Store => CompressionLevel.NoCompression,
        CompressionPreset.Fast => CompressionLevel.Fastest,
        CompressionPreset.Maximum => CompressionLevel.SmallestSize,
        _ => CompressionLevel.Optimal,
    };

    private string MethodLabel() => Format switch
    {
        ArchiveFormat.Tar => "TAR",
        ArchiveFormat.GZip => "GZip",
        ArchiveFormat.BZip2 => "BZip2",
        ArchiveFormat.Xz => "XZ",
        _ => ArchiveFormats.DisplayName(Format),
    };

    private static long CopyEntry(
        Stream input,
        Stream output,
        string key,
        ref long bytesDone,
        long bytesTotal,
        int itemsDone,
        int itemsTotal,
        ArchivePathHelper.ThrottledProgress reporter,
        CancellationToken ct)
    {
        var buffer = new byte[65536];
        long written = 0;
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            output.Write(buffer, 0, read);
            written += read;
            bytesDone += read;
            reporter.Report(new OperationProgress
            {
                CurrentItem = key,
                ItemsDone = itemsDone,
                ItemsTotal = itemsTotal,
                BytesDone = bytesDone,
                BytesTotal = bytesTotal,
            });
        }

        return written;
    }

    private static void CopyWithProgress(
        Stream input,
        Stream output,
        string key,
        long bytesDone,
        long bytesTotal,
        int itemsDone,
        int itemsTotal,
        ArchivePathHelper.ThrottledProgress reporter,
        CancellationToken ct)
    {
        var buffer = new byte[65536];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            output.Write(buffer, 0, read);
            bytesDone += read;
            reporter.Report(new OperationProgress
            {
                CurrentItem = key,
                ItemsDone = itemsDone,
                ItemsTotal = itemsTotal,
                BytesDone = bytesDone,
                BytesTotal = bytesTotal,
            });
        }
    }

    private static void TrySetTimestamp(string path, DateTime timestamp)
    {
        try
        {
            File.SetLastWriteTime(path, timestamp);
        }
        catch
        {
            // Non-fatal metadata error.
        }
    }
}
