using System.Security.Cryptography;
using KaloZip.Core.Models;
using SharpCompress.Archives.SevenZip;
using SharpCompress.Common;
using SharpCompress.Readers;
using SCArchiveException = SharpCompress.Common.ArchiveException;

namespace KaloZip.Core.Providers;

/// <summary>
/// Read-only 7z backend built on SharpCompress (LZMA/LZMA2/PPMd/BCJ2, solid archives,
/// password-protected archives). Creating/updating 7z archives arrives with the 7z.dll bridge.
/// </summary>
internal sealed class SevenZipArchiveProvider : IArchiveProvider
{
    public ArchiveFormat Format => ArchiveFormat.SevenZip;

    public Task<ArchiveListing> ListAsync(string archivePath, string? password, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                var fullPath = Path.GetFullPath(archivePath);
                using var archive = SevenZipArchive.Open(fullPath, CreateReaderOptions(password));
                var entries = new List<ArchiveEntry>();

                foreach (var entry in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();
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
                        Crc32 = isDir || entry.Crc == 0 ? null : unchecked((uint)entry.Crc),
                        IsEncrypted = entry.IsEncrypted,
                        Method = TryGetMethod(entry),
                        Attributes = isDir ? "D" : string.Empty,
                    });
                }

                return new ArchiveListing
                {
                    FilePath = fullPath,
                    Format = ArchiveFormat.SevenZip,
                    FileSize = new FileInfo(fullPath).Length,
                    Entries = entries,
                    IsEncrypted = entries.Any(e => e.IsEncrypted),
                };
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw Translate(ex, password);
            }
        }, ct);
    }

    public Task CreateAsync(
        string archivePath,
        IReadOnlyList<string> sourcePaths,
        AddOptions options,
        IProgress<OperationProgress>? progress,
        CancellationToken ct) =>
        SevenZipEngineBridge.CreateAsync(archivePath, sourcePaths, options, progress, ct);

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
                using var archive = SevenZipArchive.Open(fullPath, CreateReaderOptions(options.Password));
                var buffer = new byte[65536];

                foreach (var entry in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();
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

                    try
                    {
                        using var input = entry.OpenEntryStream();
                        using var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 65536);
                        int read;
                        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            ct.ThrowIfCancellationRequested();
                            output.Write(buffer, 0, read);
                            bytesWritten += read;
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
                    catch (OperationCanceledException)
                    {
                        ArchivePathHelper.TryDelete(target);
                        throw;
                    }

                    if (entry.LastModifiedTime.HasValue)
                    {
                        try
                        {
                            File.SetLastWriteTime(target, entry.LastModifiedTime.Value);
                        }
                        catch
                        {
                            // Non-fatal metadata error.
                        }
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
                throw Translate(ex, options.Password);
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
                using var archive = SevenZipArchive.Open(fullPath, CreateReaderOptions(password));
                var totalItems = archive.Entries.Count(e => !e.IsDirectory);

                foreach (var entry in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    if (entry.IsDirectory)
                    {
                        continue;
                    }

                    var key = ArchivePathHelper.NormalizeKey(entry.Key);
                    try
                    {
                        using var stream = entry.OpenEntryStream();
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
                            ItemsTotal = totalItems,
                            BytesDone = bytesTested,
                            BytesTotal = 0,
                        });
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
                failures.Add(new TestFailure(Path.GetFileName(fullPath), Translate(ex, password).Message));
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
        SevenZipEngineBridge.DeleteEntriesAsync(archivePath, entryKeys, password, progress, ct);

    public Task RenameEntryAsync(string archivePath, string oldKey, string newKey, string? password, IProgress<OperationProgress>? progress, CancellationToken ct) =>
        throw new ArchiveException("Renaming inside 7Z archives isn't supported yet.");

    public Task SetCommentAsync(string archivePath, string comment, string? password, IProgress<OperationProgress>? progress, CancellationToken ct) =>
        throw new ArchiveException("7Z archives don't support comments.");

    public Task AddEntriesAsync(string archivePath, IReadOnlyList<string> sourcePaths, string? targetFolder, CompressionPreset compression, string? password, IProgress<OperationProgress>? progress, CancellationToken ct) =>
        SevenZipEngineBridge.AddEntriesAsync(archivePath, sourcePaths, compression, password, progress, ct);

    private static string TryGetMethod(SevenZipArchiveEntry entry)
    {
        try
        {
            return entry.CompressionType == CompressionType.None ? "Store" : entry.CompressionType.ToString();
        }
        catch
        {
            return entry.IsEncrypted ? "7zAES" : "7z";
        }
    }

    private static ReaderOptions CreateReaderOptions(string? password) => new()
    {
        Password = string.IsNullOrEmpty(password) ? null : password,
        LeaveStreamOpen = false,
    };

    private static ArchiveException Translate(Exception ex, string? password)
    {
        if (ex is ArchiveException ae)
        {
            return ae;
        }

        var message = ex.Message ?? string.Empty;
        if (message.Contains("password", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("decrypt", StringComparison.OrdinalIgnoreCase) ||
            ex is SharpCompress.Common.CryptographicException or System.Security.Cryptography.CryptographicException)
        {
            return new ArchiveException(
                string.IsNullOrEmpty(password)
                    ? "This archive is password-protected. Enter the password to continue."
                    : "The password is incorrect, or the archive is damaged.",
                ex);
        }

        if (ex is SCArchiveException)
        {
            return new ArchiveException("This 7Z archive appears to be damaged or uses an unsupported feature.", ex);
        }

        return new ArchiveException($"KaloZip couldn't read this 7Z archive: {message}", ex);
    }
}
