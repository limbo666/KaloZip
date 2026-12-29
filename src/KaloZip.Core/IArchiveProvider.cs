using KaloZip.Core.Models;

namespace KaloZip.Core;

/// <summary>Backend that knows how to read and write one archive family.</summary>
internal interface IArchiveProvider
{
    ArchiveFormat Format { get; }

    Task<ArchiveListing> ListAsync(string archivePath, string? password, CancellationToken ct);

    Task CreateAsync(
        string archivePath,
        IReadOnlyList<string> sourcePaths,
        AddOptions options,
        IProgress<OperationProgress>? progress,
        CancellationToken ct);

    Task<ExtractResult> ExtractAsync(
        string archivePath,
        ArchiveListing listing,
        IReadOnlyCollection<string>? selectedKeys,
        ExtractOptions options,
        IProgress<OperationProgress>? progress,
        CancellationToken ct);

    Task<TestResult> TestAsync(
        string archivePath,
        string? password,
        IProgress<OperationProgress>? progress,
        CancellationToken ct);

    Task DeleteEntriesAsync(
        string archivePath,
        IReadOnlyCollection<string> entryKeys,
        string? password,
        IProgress<OperationProgress>? progress,
        CancellationToken ct);

    Task RenameEntryAsync(
        string archivePath,
        string oldKey,
        string newKey,
        string? password,
        IProgress<OperationProgress>? progress,
        CancellationToken ct);

    Task SetCommentAsync(
        string archivePath,
        string comment,
        string? password,
        IProgress<OperationProgress>? progress,
        CancellationToken ct);

    Task AddEntriesAsync(
        string archivePath,
        IReadOnlyList<string> sourcePaths,
        string? targetFolder,
        CompressionPreset compression,
        string? password,
        IProgress<OperationProgress>? progress,
        CancellationToken ct);
}
