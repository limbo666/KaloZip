using System.Diagnostics;
using System.IO.Enumeration;
using KaloZip.Core.Models;
using SharpCompress.Archives;
using SharpCompress.Archives.Zip;
using SharpCompress.Common;
using SharpCompress.Common.Zip;
using SharpCompress.Compressors.Deflate;
using SharpCompress.Readers;
using SharpCompress.Writers.Zip;
using SCArchiveException = SharpCompress.Common.ArchiveException;
using SCIArchive = SharpCompress.Archives.IArchive;

namespace KaloZip.Core.Zip;

/// <summary>
/// ZIP backend built on SharpCompress. Handles listing, creation, extraction, integrity
/// testing and entry edits (delete / rename / comment) for ZIP archives.
/// </summary>
internal sealed class ZipArchiveProvider : IArchiveProvider
{
    public ArchiveFormat Format => ArchiveFormat.Zip;

    // ---------------------------------------------------------------------
    // Listing
    // ---------------------------------------------------------------------

    public Task<ArchiveListing> ListAsync(string archivePath, string? password, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                using var archive = ZipArchive.Open(archivePath, CreateReaderOptions(password));
                var entries = new List<ArchiveEntry>();
                foreach (var entry in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    var key = NormalizeKey(entry.Key);
                    if (key.Length == 0)
                    {
                        continue;
                    }

                    var isDirectory = entry.IsDirectory;
                    entries.Add(new ArchiveEntry
                    {
                        Key = key,
                        Name = GetLeafName(key),
                        IsDirectory = isDirectory,
                        Size = isDirectory ? 0 : Math.Max(0, entry.Size),
                        CompressedSize = isDirectory ? 0 : Math.Max(0, entry.CompressedSize),
                        LastModified = entry.LastModifiedTime,
                        // WinZip AES archives may store a zero CRC (the HMAC covers integrity instead).
                        Crc32 = isDirectory || (entry.IsEncrypted && entry.Crc == 0) ? null : unchecked((uint)entry.Crc),
                        IsEncrypted = entry.IsEncrypted,
                        Method = MethodLabel(entry.CompressionType, isDirectory),
                        Attributes = FormatAttributes(entry.Attrib),
                    });
                }

                var comment = archive.Volumes.OfType<ZipVolume>().FirstOrDefault()?.Comment;
                return new ArchiveListing
                {
                    FilePath = Path.GetFullPath(archivePath),
                    Format = ArchiveFormat.Zip,
                    FileSize = new FileInfo(archivePath).Length,
                    Entries = entries,
                    Comment = string.IsNullOrWhiteSpace(comment) ? null : comment,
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

    // ---------------------------------------------------------------------
    // Creation
    // ---------------------------------------------------------------------

    public async Task CreateAsync(
        string archivePath,
        IReadOnlyList<string> sourcePaths,
        AddOptions options,
        IProgress<OperationProgress>? progress,
        CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(options.Password) || !string.IsNullOrWhiteSpace(options.VolumeSize))
        {
            await Providers.SevenZipEngineBridge.CreateAsync(archivePath, sourcePaths, options, progress, ct).ConfigureAwait(false);
            return;
        }

        if (!ArchiveFormats.CanCreate(options.Format))
        {
            throw new ArchiveException($"Creating {ArchiveFormats.DisplayName(options.Format)} archives isn't supported yet.");
        }

        var fullPath = Path.GetFullPath(archivePath);
        var items = CollectSources(sourcePaths, fullPath);
        var totalBytes = items.Where(i => !i.IsDirectory).Sum(i => i.Size);
        var totalItems = items.Count;
        var folder = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(folder))
        {
            throw new ArchiveException("Choose a file name for the archive.");
        }

        var tempPath = MakeTempPath(fullPath);
        var reporter = new ThrottledProgress(progress);

        await Task.Run(async () =>
        {
            var bytesDone = 0L;
            var itemsDone = 0;
            try
            {
                Directory.CreateDirectory(folder);
                var (compressionType, level) = ToZipCompression(options.Compression);
                await using (var fileStream = new FileStream(
                                 tempPath,
                                 FileMode.CreateNew,
                                 FileAccess.ReadWrite,
                                 FileShare.None,
                                 128 * 1024,
                                 FileOptions.Asynchronous | FileOptions.SequentialScan))
                using (var writer = new ZipWriter(fileStream, new ZipWriterOptions(compressionType, level)
                             {
                                 ArchiveComment = string.IsNullOrEmpty(options.Comment) ? null : options.Comment,
                                 LeaveStreamOpen = true,
                             }))
                {
                    foreach (var item in items)
                    {
                        ct.ThrowIfCancellationRequested();
                        reporter.Report(new OperationProgress
                        {
                            CurrentItem = item.EntryKey,
                            ItemsDone = itemsDone,
                            ItemsTotal = totalItems,
                            BytesDone = bytesDone,
                            BytesTotal = totalBytes,
                        });

                        if (item.IsDirectory)
                        {
                            await writer.WriteDirectoryAsync(item.EntryKey + "/", item.Modified, ct).ConfigureAwait(false);
                            itemsDone++;
                            continue;
                        }

                        await using var source = new FileStream(
                            item.FullPath,
                            FileMode.Open,
                            FileAccess.Read,
                            FileShare.ReadWrite | FileShare.Delete,
                            128 * 1024,
                            FileOptions.Asynchronous | FileOptions.SequentialScan);
                        await using var tracked = new ProgressReadStream(source, item.Size, bytesDone, read =>
                        {
                            reporter.Report(new OperationProgress
                            {
                                CurrentItem = item.EntryKey,
                                ItemsDone = itemsDone,
                                ItemsTotal = totalItems,
                                BytesDone = bytesDone + read,
                                BytesTotal = totalBytes,
                            });
                        }, ct);

                        await writer.WriteAsync(item.EntryKey, tracked, item.Modified, ct).ConfigureAwait(false);
                        bytesDone += item.Size;
                        itemsDone++;
                        reporter.Report(new OperationProgress
                        {
                            CurrentItem = item.EntryKey,
                            ItemsDone = itemsDone,
                            ItemsTotal = totalItems,
                            BytesDone = bytesDone,
                            BytesTotal = totalBytes,
                        }, force: true);
                    }
                }

                ct.ThrowIfCancellationRequested();
                ZipPostProcessor.FixDirectoryEntries(tempPath);
                File.Move(tempPath, fullPath, overwrite: true);
            }
            catch (OperationCanceledException)
            {
                TryDeleteFile(tempPath);
                throw;
            }
            catch (ArchiveException)
            {
                TryDeleteFile(tempPath);
                throw;
            }
            catch (Exception ex)
            {
                TryDeleteFile(tempPath);
                throw new ArchiveException(
                    "KaloZip couldn't create the archive. Make sure the destination isn't read-only or open in another program, then try again.",
                    ex);
            }
        }, ct).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------------
    // Extraction
    // ---------------------------------------------------------------------

    public async Task<ExtractResult> ExtractAsync(
        string archivePath,
        ArchiveListing listing,
        IReadOnlyCollection<string>? selectedKeys,
        ExtractOptions options,
        IProgress<OperationProgress>? progress,
        CancellationToken ct)
    {
        var reporter = new ThrottledProgress(progress);

        return await Task.Run(async () =>
        {
            var buffer = new byte[128 * 1024];
            try
            {
                var destinationRoot = Path.GetFullPath(options.DestinationDirectory);
                Directory.CreateDirectory(destinationRoot);

                using var archive = ZipArchive.Open(archivePath, CreateReaderOptions(options.Password));

                var entries = new List<ArchiveEntry>();
                foreach (var entry in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    var key = NormalizeKey(entry.Key);
                    if (key.Length == 0)
                    {
                        continue;
                    }

                    entries.Add(new ArchiveEntry
                    {
                        Key = key,
                        Name = GetLeafName(key),
                        IsDirectory = entry.IsDirectory,
                        Size = entry.IsDirectory ? 0 : Math.Max(0, entry.Size),
                        IsEncrypted = entry.IsEncrypted,
                        Crc32 = entry.IsDirectory || (entry.IsEncrypted && entry.Crc == 0)
                            ? null
                            : unchecked((uint)entry.Crc),
                    });
                }

                var selected = entries.Where(e => IsSelected(e.Key, selectedKeys)).ToList();
                var totalItems = selected.Count;
                var totalBytes = selected.Where(e => !e.IsDirectory).Sum(e => e.Size);

                var filesExtracted = 0;
                var filesSkipped = 0;
                var bytesDone = 0L;
                var itemsDone = 0;
                var extractedFiles = new List<string>();

                var liveEntries = archive.Entries.ToList();
                var liveByKey = new Dictionary<string, IArchiveEntry>(StringComparer.Ordinal);
                foreach (var entry in liveEntries)
                {
                    var key = NormalizeKey(entry.Key);
                    if (key.Length > 0)
                    {
                        liveByKey.TryAdd(key, entry);
                    }
                }

                foreach (var item in selected)
                {
                    ct.ThrowIfCancellationRequested();

                    reporter.Report(new OperationProgress
                    {
                        CurrentItem = item.Key,
                        ItemsDone = itemsDone,
                        ItemsTotal = totalItems,
                        BytesDone = bytesDone,
                        BytesTotal = totalBytes,
                    });

                    var targetPath = ResolveSafeTarget(destinationRoot, item.Key, options.KeepPaths);
                    if (targetPath is null)
                    {
                        // Path traversal attempt or unusable name: never write outside the destination.
                        filesSkipped++;
                        itemsDone++;
                        reporter.Report(new OperationProgress
                        {
                            CurrentItem = item.Key,
                            ItemsDone = itemsDone,
                            ItemsTotal = totalItems,
                            BytesDone = bytesDone,
                            BytesTotal = totalBytes,
                        }, force: true);
                        continue;
                    }

                    if (item.IsDirectory)
                    {
                        Directory.CreateDirectory(targetPath);
                        itemsDone++;
                        continue;
                    }

                    var finalPath = targetPath;
                    if (File.Exists(targetPath) || Directory.Exists(targetPath))
                    {
                        var decision = DecideConflict(item.Key, targetPath, options);
                        if (decision == ConflictDecision.Cancel)
                        {
                            throw new OperationCanceledException("Extraction was cancelled.");
                        }

                        if (decision == ConflictDecision.Skip)
                        {
                            filesSkipped++;
                            itemsDone++;
                            reporter.Report(new OperationProgress
                            {
                                CurrentItem = item.Key,
                                ItemsDone = itemsDone,
                                ItemsTotal = totalItems,
                                BytesDone = bytesDone,
                                BytesTotal = totalBytes,
                            }, force: true);
                            continue;
                        }

                        if (decision == ConflictDecision.AutoRename)
                        {
                            finalPath = MakeUniquePath(targetPath);
                        }
                        else if (Directory.Exists(targetPath))
                        {
                            throw new ArchiveException(
                                $"Can't extract '{item.Key}' because a folder with the same name already exists: {targetPath}");
                        }
                    }

                    if (!liveByKey.TryGetValue(item.Key, out var liveEntry))
                    {
                        throw new ArchiveException($"The archive is damaged: the entry '{item.Key}' is missing.");
                    }

                    var parent = Path.GetDirectoryName(finalPath);
                    if (!string.IsNullOrEmpty(parent))
                    {
                        Directory.CreateDirectory(parent);
                    }

                    var crc = new Crc32();
                    var keepFile = false;
                    try
                    {
                        // The streams are scoped to this block so they are closed before the
                        // finally block below tries to delete a partial file on failure.
                        await using (var source = liveEntry.OpenEntryStream())
                        await using (var destination = new FileStream(
                                         finalPath,
                                         FileMode.Create,
                                         FileAccess.Write,
                                         FileShare.None,
                                         buffer.Length,
                                         FileOptions.Asynchronous | FileOptions.SequentialScan))
                        {
                            int read;
                            while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                            {
                                await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                                crc.Append(buffer.AsSpan(0, read));
                                bytesDone += read;
                                reporter.Report(new OperationProgress
                                {
                                    CurrentItem = item.Key,
                                    ItemsDone = itemsDone,
                                    ItemsTotal = totalItems,
                                    BytesDone = bytesDone,
                                    BytesTotal = totalBytes,
                                });
                            }

                            await destination.FlushAsync(ct).ConfigureAwait(false);
                        }

                        // Cancellation can be requested by a progress listener during the final read;
                        // make sure a file whose extraction was cancelled isn't left in the destination.
                        ct.ThrowIfCancellationRequested();

                        if (item.Crc32 is uint expected && crc.Value != expected)
                        {
                            throw new ArchiveException(
                                $"The archive is damaged: '{item.Key}' failed its integrity check.");
                        }

                        keepFile = true;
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
                    finally
                    {
                        if (!keepFile)
                        {
                            TryDeleteFile(finalPath);
                        }
                    }

                    filesExtracted++;
                    extractedFiles.Add(finalPath);
                    itemsDone++;
                    reporter.Report(new OperationProgress
                    {
                        CurrentItem = item.Key,
                        ItemsDone = itemsDone,
                        ItemsTotal = totalItems,
                        BytesDone = bytesDone,
                        BytesTotal = totalBytes,
                    }, force: true);
                }

                return new ExtractResult
                {
                    FilesExtracted = filesExtracted,
                    FilesSkipped = filesSkipped,
                    BytesWritten = bytesDone,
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
        }, ct).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------------
    // Integrity test
    // ---------------------------------------------------------------------

    public async Task<TestResult> TestAsync(
        string archivePath,
        string? password,
        IProgress<OperationProgress>? progress,
        CancellationToken ct)
    {
        var reporter = new ThrottledProgress(progress);

        return await Task.Run(async () =>
        {
            var buffer = new byte[128 * 1024];
            try
            {
                using var archive = ZipArchive.Open(archivePath, CreateReaderOptions(password));

                var entries = new List<(ArchiveEntry Info, IArchiveEntry Live)>();
                long totalBytes = 0;
                foreach (var entry in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    var key = NormalizeKey(entry.Key);
                    if (key.Length == 0 || entry.IsDirectory)
                    {
                        continue;
                    }

                    var size = Math.Max(0, entry.Size);
                    totalBytes += size;
                    entries.Add((new ArchiveEntry
                    {
                        Key = key,
                        Name = GetLeafName(key),
                        Size = size,
                        IsEncrypted = entry.IsEncrypted,
                        Crc32 = entry.IsEncrypted && entry.Crc == 0 ? null : unchecked((uint)entry.Crc),
                    }, entry));
                }

                var failures = new List<TestFailure>();
                var bytesDone = 0L;
                var itemsDone = 0;
                var filesTested = 0;

                foreach (var (info, live) in entries)
                {
                    ct.ThrowIfCancellationRequested();
                    reporter.Report(new OperationProgress
                    {
                        CurrentItem = info.Key,
                        ItemsDone = itemsDone,
                        ItemsTotal = entries.Count,
                        BytesDone = bytesDone,
                        BytesTotal = totalBytes,
                    });

                    try
                    {
                        var crc = new Crc32();
                        long entryBytes = 0;
                        await using (var source = live.OpenEntryStream())
                        {
                            int read;
                            while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                            {
                                crc.Append(buffer.AsSpan(0, read));
                                entryBytes += read;
                                bytesDone += read;
                                reporter.Report(new OperationProgress
                                {
                                    CurrentItem = info.Key,
                                    ItemsDone = itemsDone,
                                    ItemsTotal = entries.Count,
                                    BytesDone = bytesDone,
                                    BytesTotal = totalBytes,
                                });
                            }
                        }

                        if (entryBytes != info.Size)
                        {
                            failures.Add(new TestFailure(info.Key, "The file size doesn't match the archive record."));
                        }
                        else if (info.Crc32 is uint expected && crc.Value != expected)
                        {
                            failures.Add(new TestFailure(info.Key, "CRC mismatch — the data is corrupted."));
                        }
                        else
                        {
                            filesTested++;
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex) when (IsPasswordFailure(ex, password))
                    {
                        throw WrongPasswordOrMissing(password, ex);
                    }
                    catch (Exception ex)
                    {
                        failures.Add(new TestFailure(info.Key, ShortMessage(ex)));
                    }

                    itemsDone++;
                    reporter.Report(new OperationProgress
                    {
                        CurrentItem = info.Key,
                        ItemsDone = itemsDone,
                        ItemsTotal = entries.Count,
                        BytesDone = bytesDone,
                        BytesTotal = Math.Max(totalBytes, bytesDone),
                    }, force: true);
                }

                return new TestResult
                {
                    FilesTested = filesTested,
                    BytesTested = bytesDone,
                    Failures = failures,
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
            catch (Exception ex) when (IsPasswordFailure(ex, password))
            {
                throw WrongPasswordOrMissing(password, ex);
            }
            catch (Exception ex)
            {
                throw Translate(ex, password);
            }
        }, ct).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------------
    // Entry edits (delete / rename / comment) — implemented by rebuilding the archive
    // ---------------------------------------------------------------------

    public Task DeleteEntriesAsync(
        string archivePath,
        IReadOnlyCollection<string> entryKeys,
        string? password,
        IProgress<OperationProgress>? progress,
        CancellationToken ct)
    {
        var targets = entryKeys
            .Select(NormalizeKey)
            .Where(k => k.Length > 0)
            .ToList();

        if (targets.Count == 0)
        {
            return Task.CompletedTask;
        }

        return RewriteAsync(
            archivePath,
            password,
            key => targets.Any(t =>
                string.Equals(key, t, StringComparison.Ordinal) ||
                key.StartsWith(t + "/", StringComparison.Ordinal))
                ? null
                : key,
            newComment: null,
            setComment: false,
            progress,
            ct);
    }

    public Task RenameEntryAsync(
        string archivePath,
        string oldKey,
        string newKey,
        string? password,
        IProgress<OperationProgress>? progress,
        CancellationToken ct)
    {
        oldKey = NormalizeKey(oldKey);
        newKey = NormalizeKey(newKey);

        if (oldKey.Length == 0 || newKey.Length == 0)
        {
            throw new ArchiveException("Enter a new name.");
        }

        if (string.Equals(oldKey, newKey, StringComparison.Ordinal))
        {
            return Task.CompletedTask;
        }

        ValidateEntryKey(newKey);

        return RewriteAsync(
            archivePath,
            password,
            key =>
            {
                if (string.Equals(key, oldKey, StringComparison.Ordinal))
                {
                    return newKey;
                }

                if (key.StartsWith(oldKey + "/", StringComparison.Ordinal))
                {
                    return newKey + key[oldKey.Length..];
                }

                return key;
            },
            newComment: null,
            setComment: false,
            progress,
            ct);
    }

    public Task SetCommentAsync(
        string archivePath,
        string comment,
        string? password,
        IProgress<OperationProgress>? progress,
        CancellationToken ct)
    {
        comment ??= "";
        if (comment.Length > 65535)
        {
            throw new ArchiveException("The archive comment is too long (65,535 characters maximum).");
        }

        return RewriteAsync(
            archivePath,
            password,
            key => key,
            newComment: comment.Length == 0 ? null : comment,
            setComment: true,
            progress,
            ct);
    }

    public async Task AddEntriesAsync(
        string archivePath,
        IReadOnlyList<string> sourcePaths,
        string? targetFolder,
        CompressionPreset compression,
        string? password,
        IProgress<OperationProgress>? progress,
        CancellationToken ct)
    {
        var fullPath = Path.GetFullPath(archivePath);
        var reporter = new ThrottledProgress(progress);

        var listing = await ListAsync(fullPath, password, ct).ConfigureAwait(false);
        if (listing.IsEncrypted)
        {
            throw new ArchiveException(
                "This archive is password protected. Editing protected archives isn't supported yet.");
        }

        var prefix = NormalizeKey(targetFolder);
        var rawItems = CollectSources(sourcePaths, fullPath);
        var newItems = rawItems
            .Select(item =>
            {
                var key = prefix.Length == 0 ? item.EntryKey : NormalizeKey($"{prefix}/{item.EntryKey}");
                return item with { EntryKey = key };
            })
            .ToList();

        var replacedKeys = new HashSet<string>(newItems.Select(i => i.EntryKey), StringComparer.OrdinalIgnoreCase);
        var keptEntries = listing.Entries.Where(e => !replacedKeys.Contains(e.Key)).ToList();

        var totalBytes = keptEntries.Where(e => !e.IsDirectory).Sum(e => e.Size) +
                         newItems.Where(i => !i.IsDirectory).Sum(i => i.Size);
        var totalItems = keptEntries.Count + newItems.Count;
        var tempPath = MakeTempPath(fullPath);

        var (compressionType, level) = compression switch
        {
            CompressionPreset.Store => (CompressionType.None, CompressionLevel.Level0),
            CompressionPreset.Fast => (CompressionType.Deflate, CompressionLevel.Level1),
            CompressionPreset.Maximum => (CompressionType.Deflate, CompressionLevel.Level9),
            _ => (CompressionType.Deflate, CompressionLevel.Level5),
        };

        await Task.Run(async () =>
        {
            var bytesDone = 0L;
            var itemsDone = 0;
            try
            {
                await using (var output = new FileStream(
                                 tempPath,
                                 FileMode.CreateNew,
                                 FileAccess.ReadWrite,
                                 FileShare.None,
                                 128 * 1024,
                                 FileOptions.Asynchronous | FileOptions.SequentialScan))
                using (var writer = new ZipWriter(output, new ZipWriterOptions(compressionType, level)
                             {
                                 ArchiveComment = listing.Comment,
                                 LeaveStreamOpen = true,
                             }))
                using (var sourceArchive = ZipArchive.Open(fullPath, CreateReaderOptions(password)))
                {
                    var liveByKey = new Dictionary<string, IArchiveEntry>(StringComparer.Ordinal);
                    foreach (var entry in sourceArchive.Entries)
                    {
                        var key = NormalizeKey(entry.Key);
                        if (key.Length > 0)
                        {
                            liveByKey.TryAdd(key, entry);
                        }
                    }

                    foreach (var entry in keptEntries)
                    {
                        ct.ThrowIfCancellationRequested();
                        reporter.Report(new OperationProgress
                        {
                            CurrentItem = entry.Key,
                            ItemsDone = itemsDone,
                            ItemsTotal = totalItems,
                            BytesDone = bytesDone,
                            BytesTotal = totalBytes,
                        });

                        if (entry.IsDirectory)
                        {
                            await writer.WriteDirectoryAsync(entry.Key + "/", entry.LastModified, ct).ConfigureAwait(false);
                        }
                        else if (liveByKey.TryGetValue(entry.Key, out var live))
                        {
                            await using var source = live.OpenEntryStream();
                            await writer.WriteAsync(entry.Key, source, entry.LastModified, ct).ConfigureAwait(false);
                        }

                        itemsDone++;
                        bytesDone += entry.Size;
                    }

                    foreach (var item in newItems)
                    {
                        ct.ThrowIfCancellationRequested();
                        reporter.Report(new OperationProgress
                        {
                            CurrentItem = item.EntryKey,
                            ItemsDone = itemsDone,
                            ItemsTotal = totalItems,
                            BytesDone = bytesDone,
                            BytesTotal = totalBytes,
                        });

                        if (item.IsDirectory)
                        {
                            await writer.WriteDirectoryAsync(item.EntryKey + "/", item.Modified, ct).ConfigureAwait(false);
                        }
                        else
                        {
                            await using var source = new FileStream(
                                item.FullPath,
                                FileMode.Open,
                                FileAccess.Read,
                                FileShare.ReadWrite | FileShare.Delete,
                                128 * 1024,
                                FileOptions.Asynchronous | FileOptions.SequentialScan);
                            await using var tracked = new ProgressReadStream(source, item.Size, bytesDone, read =>
                            {
                                reporter.Report(new OperationProgress
                                {
                                    CurrentItem = item.EntryKey,
                                    ItemsDone = itemsDone,
                                    ItemsTotal = totalItems,
                                    BytesDone = bytesDone + read,
                                    BytesTotal = totalBytes,
                                });
                            }, ct);
                            await writer.WriteAsync(item.EntryKey, tracked, item.Modified, ct).ConfigureAwait(false);
                        }

                        itemsDone++;
                        bytesDone += item.Size;
                        reporter.Report(new OperationProgress
                        {
                            CurrentItem = item.EntryKey,
                            ItemsDone = itemsDone,
                            ItemsTotal = totalItems,
                            BytesDone = bytesDone,
                            BytesTotal = totalBytes,
                        }, force: true);
                    }
                }

                ct.ThrowIfCancellationRequested();
                ZipPostProcessor.FixDirectoryEntries(tempPath);
                File.Move(tempPath, fullPath, overwrite: true);
            }
            catch (OperationCanceledException)
            {
                TryDeleteFile(tempPath);
                throw;
            }
            catch (ArchiveException)
            {
                TryDeleteFile(tempPath);
                throw;
            }
            catch (Exception ex)
            {
                TryDeleteFile(tempPath);
                throw Translate(ex, password);
            }
        }, ct).ConfigureAwait(false);
    }

    private async Task RewriteAsync(
        string archivePath,
        string? password,
        Func<string, string?> mapKey,
        string? newComment,
        bool setComment,
        IProgress<OperationProgress>? progress,
        CancellationToken ct)
    {
        var fullPath = Path.GetFullPath(archivePath);
        var reporter = new ThrottledProgress(progress);

        ArchiveListing listing;
        try
        {
            listing = await ListAsync(fullPath, password, ct).ConfigureAwait(false);
        }
        catch (ArchiveException)
        {
            throw;
        }

        if (listing.IsEncrypted)
        {
            throw new ArchiveException(
                "This archive is password protected. Editing protected archives isn't supported yet.");
        }

        var plan = new List<(ArchiveEntry Entry, string NewKey)>();
        foreach (var entry in listing.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var mapped = mapKey(entry.Key);
            if (mapped is null)
            {
                continue;
            }

            plan.Add((entry, NormalizeKey(mapped)));
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (_, newKey) in plan)
        {
            if (!seen.Add(newKey))
            {
                throw new ArchiveException($"An item named '{newKey}' already exists in the archive. Choose a different name.");
            }
        }

        var totalBytes = plan.Where(p => !p.Entry.IsDirectory).Sum(p => p.Entry.Size);
        var totalItems = plan.Count;
        var tempPath = MakeTempPath(fullPath);

        await Task.Run(async () =>
        {
            var bytesDone = 0L;
            var itemsDone = 0;
            try
            {
                await using (var output = new FileStream(
                                 tempPath,
                                 FileMode.CreateNew,
                                 FileAccess.ReadWrite,
                                 FileShare.None,
                                 128 * 1024,
                                 FileOptions.Asynchronous | FileOptions.SequentialScan))
                using (var writer = new ZipWriter(output, new ZipWriterOptions(CompressionType.Deflate, CompressionLevel.Level5)
                             {
                                 ArchiveComment = setComment ? newComment : listing.Comment,
                                 LeaveStreamOpen = true,
                             }))
                using (var sourceArchive = ZipArchive.Open(fullPath, CreateReaderOptions(password)))
                {
                    var liveByKey = new Dictionary<string, IArchiveEntry>(StringComparer.Ordinal);
                    foreach (var entry in sourceArchive.Entries)
                    {
                        var key = NormalizeKey(entry.Key);
                        if (key.Length > 0)
                        {
                            liveByKey.TryAdd(key, entry);
                        }
                    }

                    foreach (var (entry, newKey) in plan)
                    {
                        ct.ThrowIfCancellationRequested();
                        reporter.Report(new OperationProgress
                        {
                            CurrentItem = entry.Key,
                            ItemsDone = itemsDone,
                            ItemsTotal = totalItems,
                            BytesDone = bytesDone,
                            BytesTotal = totalBytes,
                        });

                        if (entry.IsDirectory)
                        {
                            await writer.WriteDirectoryAsync(newKey + "/", entry.LastModified, ct).ConfigureAwait(false);
                        }
                        else
                        {
                            if (!liveByKey.TryGetValue(entry.Key, out var live))
                            {
                                throw new ArchiveException($"The archive is damaged: the entry '{entry.Key}' is missing.");
                            }

                            await using var source = live.OpenEntryStream();
                            await writer.WriteAsync(newKey, source, entry.LastModified, ct).ConfigureAwait(false);
                        }

                        itemsDone++;
                        bytesDone += entry.Size;
                        reporter.Report(new OperationProgress
                        {
                            CurrentItem = entry.Key,
                            ItemsDone = itemsDone,
                            ItemsTotal = totalItems,
                            BytesDone = bytesDone,
                            BytesTotal = totalBytes,
                        }, force: true);
                    }
                }

                ct.ThrowIfCancellationRequested();
                ZipPostProcessor.FixDirectoryEntries(tempPath);
                File.Move(tempPath, fullPath, overwrite: true);
            }
            catch (OperationCanceledException)
            {
                TryDeleteFile(tempPath);
                throw;
            }
            catch (ArchiveException)
            {
                TryDeleteFile(tempPath);
                throw;
            }
            catch (Exception ex)
            {
                TryDeleteFile(tempPath);
                throw Translate(ex, password);
            }
        }, ct).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    private static ReaderOptions CreateReaderOptions(string? password) => new()
    {
        Password = string.IsNullOrEmpty(password) ? null : password,
        LeaveStreamOpen = false,
    };

    private static (CompressionType Type, CompressionLevel Level) ToZipCompression(CompressionPreset preset) => preset switch
    {
        CompressionPreset.Store => (CompressionType.None, CompressionLevel.None),
        CompressionPreset.Fast => (CompressionType.Deflate, CompressionLevel.Level1),
        CompressionPreset.Normal => (CompressionType.Deflate, CompressionLevel.Level5),
        CompressionPreset.Maximum => (CompressionType.Deflate, CompressionLevel.Level9),
        _ => (CompressionType.Deflate, CompressionLevel.Level5),
    };

    private static string MethodLabel(CompressionType type, bool isDirectory) => isDirectory
        ? ""
        : type switch
        {
            CompressionType.None => "Store",
            CompressionType.Deflate => "Deflate",
            CompressionType.Deflate64 => "Deflate64",
            CompressionType.BZip2 => "BZip2",
            CompressionType.LZMA => "LZMA",
            CompressionType.PPMd => "PPMd",
            CompressionType.Shrink => "Shrink",
            CompressionType.Reduce1 or CompressionType.Reduce2 or CompressionType.Reduce3 or CompressionType.Reduce4 => "Reduce",
            CompressionType.Explode => "Implode",
            CompressionType.Squeezed or CompressionType.Packed or CompressionType.Crunched or CompressionType.Squashed
                or CompressionType.Crushed or CompressionType.Distilled => "Legacy",
            CompressionType.Xz => "XZ",
            CompressionType.ZStandard => "Zstandard",
            _ => "Unknown",
        };

    /// <summary>Turns the archive attribute bits into the short flags shown in the Attributes column.</summary>
    internal static string FormatAttributes(int? attrib)
    {
        if (attrib is not int value)
        {
            return "";
        }

        var flags = (FileAttributes)value;
        var parts = new List<string>(5);
        if (flags.HasFlag(FileAttributes.Directory))
        {
            parts.Add("D");
        }

        if (flags.HasFlag(FileAttributes.ReadOnly))
        {
            parts.Add("R");
        }

        if (flags.HasFlag(FileAttributes.Hidden))
        {
            parts.Add("H");
        }

        if (flags.HasFlag(FileAttributes.System))
        {
            parts.Add("S");
        }

        if (flags.HasFlag(FileAttributes.Archive))
        {
            parts.Add("A");
        }

        return parts.Count == 0 ? "" : string.Concat(parts);
    }

    private static string ShortMessage(Exception ex)
    {
        var message = ex.Message;
        return string.IsNullOrWhiteSpace(message) ? "The entry couldn't be read." : message;
    }

    private static ArchiveException WrongPasswordOrMissing(string? password, Exception inner)
    {
        return string.IsNullOrEmpty(password)
            ? new ArchiveException("This file is password protected. Enter its password and try again.", inner)
            : new ArchiveException("The password is incorrect, or the archive is damaged.", inner);
    }

    /// <summary>
    /// True when an exception means "a password is required or the supplied one is wrong".
    /// SharpCompress reports a wrong AES password as an InvalidFormatException("bad password"),
    /// and ZipCrypto problems as a CryptographicException.
    /// </summary>
    private static bool IsPasswordFailure(Exception ex, string? password)
    {
        if (ex is CryptographicException)
        {
            return true;
        }

        if (string.IsNullOrEmpty(password))
        {
            return false;
        }

        if (ex is InvalidFormatException)
        {
            return ContainsPasswordHint(ex.Message) || ContainsPasswordHint(ex.InnerException?.Message);
        }

        return false;
    }

    private static bool ContainsPasswordHint(string? message) =>
        message is not null && message.Contains("password", StringComparison.OrdinalIgnoreCase);

    private static ArchiveException Translate(Exception ex, string? password)
    {
        if (ex is ArchiveException archiveException)
        {
            return archiveException;
        }

        if (ex is CryptographicException or InvalidFormatException && !string.IsNullOrEmpty(password))
        {
            return WrongPasswordOrMissing(password, ex);
        }

        if (ex is CryptographicException)
        {
            return WrongPasswordOrMissing(password, ex);
        }

        if (ex is InvalidFormatException or SCArchiveException or IncompleteArchiveException or ExtractionException)
        {
            return new ArchiveException("This file is damaged or isn't a valid ZIP archive. Try testing it with another tool.", ex);
        }

        if (ex is UnauthorizedAccessException)
        {
            return new ArchiveException("KaloZip doesn't have permission to read or write this file or folder.", ex);
        }

        if (ex is IOException or NotSupportedException)
        {
            return new ArchiveException(
                "The file is in use by another program, or it can't be read. Close any program using it and try again. " +
                $"({ex.Message})",
                ex);
        }

        return new ArchiveException($"Something went wrong while working with the archive. ({ex.Message})", ex);
    }

    internal static string NormalizeKey(string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return string.Empty;
        }

        var normalized = key.Replace('\\', '/').TrimStart('/');
        while (normalized.Contains("//", StringComparison.Ordinal))
        {
            normalized = normalized.Replace("//", "/", StringComparison.Ordinal);
        }

        return normalized.TrimEnd('/');
    }

    private static string GetLeafName(string key)
    {
        var index = key.LastIndexOf('/');
        return index < 0 ? key : key[(index + 1)..];
    }

    private static bool IsSelected(string key, IReadOnlyCollection<string>? selectedKeys)
    {
        if (selectedKeys is null)
        {
            return true;
        }

        foreach (var raw in selectedKeys)
        {
            var selected = NormalizeKey(raw);
            if (selected.Length == 0)
            {
                return true;
            }

            if (string.Equals(key, selected, StringComparison.Ordinal) ||
                key.StartsWith(selected + "/", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static void ValidateEntryKey(string newKey)
    {
        foreach (var segment in newKey.Split('/'))
        {
            if (segment.Length == 0 || segment is "." or "..")
            {
                throw new ArchiveException("Enter a valid name (it can't be empty or contain '..').");
            }

            if (segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                throw new ArchiveException("The name contains characters that aren't allowed: \\ / : * ? \" < > |");
            }
        }
    }

    private static ConflictDecision DecideConflict(string key, string targetPath, ExtractOptions options)
    {
        switch (options.Overwrite)
        {
            case OverwritePolicy.Overwrite:
                return ConflictDecision.Overwrite;
            case OverwritePolicy.Skip:
                return ConflictDecision.Skip;
            case OverwritePolicy.AutoRename:
                return ConflictDecision.AutoRename;
        }

        if (options.ResolveConflict is null)
        {
            return ConflictDecision.Skip;
        }

        try
        {
            return options.ResolveConflict(targetPath);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new ArchiveException("KaloZip couldn't decide how to handle a file that already exists.", ex);
        }
    }

    private static string MakeUniquePath(string path)
    {
        var directory = Path.GetDirectoryName(path) ?? "";
        var stem = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);
        for (var i = 1; i < 100_000; i++)
        {
            var candidate = Path.Combine(directory, $"{stem}_{i}{extension}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new ArchiveException("KaloZip couldn't find a free file name for a file that already exists.");
    }

    /// <summary>
    /// Maps an archive entry key to a path inside <paramref name="destinationRoot"/>.
    /// Returns null when the entry would escape the destination (zip-slip) or has an unusable name.
    /// </summary>
    internal static string? ResolveSafeTarget(string destinationRoot, string entryKey, bool keepPaths)
    {
        var rootFull = Path.GetFullPath(destinationRoot);
        var rootWithSeparator = Path.EndsInDirectorySeparator(rootFull)
            ? rootFull
            : rootFull + Path.DirectorySeparatorChar;

        var rawSegments = entryKey.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (rawSegments.Length == 0)
        {
            return null;
        }

        var segments = new List<string>();
        if (!keepPaths)
        {
            var leaf = rawSegments[^1];
            var cleanLeaf = SanitizeSegment(leaf);
            if (cleanLeaf is null)
            {
                return null;
            }

            segments.Add(cleanLeaf);
        }
        else
        {
            foreach (var raw in rawSegments)
            {
                var clean = SanitizeSegment(raw);
                if (clean is null)
                {
                    return null;
                }

                segments.Add(clean);
            }
        }

        var relative = Path.Combine(segments.ToArray());
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(Path.Combine(rootFull, relative));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        if (!fullPath.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return fullPath;
    }

    private static string? SanitizeSegment(string segment)
    {
        if (segment.Length == 0 || segment == ".")
        {
            return null;
        }

        if (segment == "..")
        {
            return null;
        }

        if (segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return null;
        }

        var trimmed = segment.TrimEnd(' ', '.');
        if (trimmed.Length == 0)
        {
            return null;
        }

        if (IsReservedDeviceName(trimmed))
        {
            trimmed = "_" + trimmed;
        }

        return trimmed;
    }

    private static bool IsReservedDeviceName(string name)
    {
        var stem = name;
        var dot = stem.IndexOf('.');
        if (dot >= 0)
        {
            stem = stem[..dot];
        }

        stem = stem.TrimEnd();
        if (stem.Equals("CON", StringComparison.OrdinalIgnoreCase) ||
            stem.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
            stem.Equals("AUX", StringComparison.OrdinalIgnoreCase) ||
            stem.Equals("NUL", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (stem.Length == 4 &&
            (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) &&
            stem[3] is >= '1' and <= '9')
        {
            return true;
        }

        return false;
    }

    private static List<SourceItem> CollectSources(IReadOnlyList<string> sourcePaths, string archiveFullPath)
    {
        var items = new List<SourceItem>();
        var usedRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in sourcePaths)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            string full;
            try
            {
                full = Path.GetFullPath(raw);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                throw new ArchiveException($"This path isn't valid: {raw}", ex);
            }

            full = TrimEndSeparator(full);

            if (File.Exists(full))
            {
                if (string.Equals(full, archiveFullPath, StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArchiveException("The archive can't include itself. Choose a different name or location.");
                }

                var root = UniqueRoot(Path.GetFileName(full), usedRoots, keepExtension: true);
                var info = new FileInfo(full);
                items.Add(new SourceItem(root, full, false, info.Length, info.LastWriteTime));
            }
            else if (Directory.Exists(full))
            {
                if (IsSameOrInside(archiveFullPath, full))
                {
                    throw new ArchiveException(
                        "The archive can't be saved inside a folder it is archiving. Choose a location outside the folders you're adding.");
                }

                var leaf = new DirectoryInfo(full).Name;
                if (string.IsNullOrEmpty(leaf))
                {
                    leaf = "Drive_" + full[0];
                }

                var root = UniqueRoot(leaf, usedRoots, keepExtension: false);

                // Explicit entry for the folder itself so empty folders survive and listing tools show it.
                items.Add(new SourceItem(root, full, true, 0, Directory.GetLastWriteTime(full)));
                var enumeration = new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint,
                    ReturnSpecialDirectories = false,
                };

                var directories = Directory.EnumerateDirectories(full, "*", enumeration).ToList();
                directories.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (var directory in directories)
                {
                    var relative = Path.GetRelativePath(full, directory).Replace('\\', '/');
                    items.Add(new SourceItem($"{root}/{relative}", directory, true, 0, Directory.GetLastWriteTime(directory)));
                }

                var files = Directory.EnumerateFiles(full, "*", enumeration).ToList();
                files.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (var file in files)
                {
                    var relative = Path.GetRelativePath(full, file).Replace('\\', '/');
                    var info = new FileInfo(file);
                    items.Add(new SourceItem($"{root}/{relative}", file, false, info.Length, info.LastWriteTime));
                }
            }
            else
            {
                throw new ArchiveException($"KaloZip can't find this file or folder: {raw}");
            }
        }

        if (items.Count == 0)
        {
            throw new ArchiveException("There is nothing to archive. Add at least one file or folder.");
        }

        items.Sort((a, b) => string.CompareOrdinal(a.EntryKey, b.EntryKey));
        return items;
    }

    private static string TrimEndSeparator(string path)
    {
        var root = Path.GetPathRoot(path) ?? "";
        while (path.Length > root.Length && Path.EndsInDirectorySeparator(path))
        {
            path = path[..^1];
        }

        return path;
    }

    private static bool IsSameOrInside(string candidate, string folder)
    {
        var normalizedFolder = TrimEndSeparator(Path.GetFullPath(folder));
        var normalizedCandidate = Path.GetFullPath(candidate);
        return normalizedCandidate.StartsWith(normalizedFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(normalizedCandidate, normalizedFolder, StringComparison.OrdinalIgnoreCase);
    }

    private static string UniqueRoot(string root, HashSet<string> usedRoots, bool keepExtension)
    {
        if (string.IsNullOrEmpty(root))
        {
            root = "files";
        }

        var candidate = root;
        var counter = 2;
        while (!usedRoots.Add(candidate))
        {
            if (keepExtension)
            {
                var stem = Path.GetFileNameWithoutExtension(root);
                var extension = Path.GetExtension(root);
                candidate = stem.Length == 0
                    ? $"{root}_{counter}"
                    : $"{stem}_{counter}{extension}";
            }
            else
            {
                candidate = $"{root}_{counter}";
            }

            counter++;
        }

        return candidate;
    }

    private static string MakeTempPath(string archiveFullPath)
    {
        var directory = Path.GetDirectoryName(archiveFullPath) ?? ".";
        var name = Path.GetFileName(archiveFullPath);
        return Path.Combine(directory, $".{name}.kalo-{Guid.NewGuid():N}.tmp");
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Best effort cleanup only.
        }
        catch (UnauthorizedAccessException)
        {
            // Best effort cleanup only.
        }
    }

    private sealed record SourceItem(string EntryKey, string FullPath, bool IsDirectory, long Size, DateTime Modified);

    /// <summary>Throttles progress reports so the UI thread isn't flooded.</summary>
    private sealed class ThrottledProgress
    {
        private readonly IProgress<OperationProgress>? _sink;
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private long _lastReportMs = -1_000;

        public ThrottledProgress(IProgress<OperationProgress>? sink) => _sink = sink;

        public void Report(OperationProgress progress, bool force = false)
        {
            if (_sink is null)
            {
                return;
            }

            var now = _watch.ElapsedMilliseconds;
            if (!force && now - _lastReportMs < 70)
            {
                return;
            }

            _lastReportMs = now;
            _sink.Report(progress);
        }
    }

    /// <summary>Read-only pass-through stream that reports how many bytes have been read.</summary>
    private sealed class ProgressReadStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _expectedLength;
        private readonly long _baseBytes;
        private readonly Action<long> _onRead;
        private readonly CancellationToken _ct;
        private long _readTotal;

        public ProgressReadStream(Stream inner, long expectedLength, long baseBytes, Action<long> onRead, CancellationToken ct)
        {
            _inner = inner;
            _expectedLength = expectedLength;
            _baseBytes = baseBytes;
            _onRead = onRead;
            _ct = ct;
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => _expectedLength;

        public override long Position
        {
            get => _readTotal;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            _ct.ThrowIfCancellationRequested();
            var read = _inner.Read(buffer, offset, count);
            if (read > 0)
            {
                _readTotal += read;
                _onRead(_readTotal);
            }

            return read;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            _ct.ThrowIfCancellationRequested();
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(_ct, cancellationToken);
            var read = await _inner.ReadAsync(buffer, linked.Token).ConfigureAwait(false);
            if (read > 0)
            {
                _readTotal += read;
                _onRead(_readTotal);
            }

            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await _inner.DisposeAsync().ConfigureAwait(false);
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }
}
