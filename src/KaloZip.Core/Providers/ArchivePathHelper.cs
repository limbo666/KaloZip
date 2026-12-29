using System.Diagnostics;
using KaloZip.Core.Models;

namespace KaloZip.Core.Providers;

/// <summary>
/// Shared path, conflict-resolution, source-collection and progress helpers
/// used by the non-ZIP archive providers (TAR/GZIP/BZIP2/XZ and 7Z).
/// </summary>
internal static class ArchivePathHelper
{
    public static string NormalizeKey(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var normalized = raw.Replace('\\', '/').Trim();
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        while (normalized.StartsWith('/'))
        {
            normalized = normalized[1..];
        }

        return normalized;
    }

    public static string GetLeafName(string key)
    {
        var trimmed = key.TrimEnd('/');
        var slash = trimmed.LastIndexOf('/');
        return slash >= 0 ? trimmed[(slash + 1)..] : trimmed;
    }

    public static string? ResolveSafeDestinationPath(string destinationRoot, string entryKey, bool keepPaths)
    {
        var fullRoot = Path.GetFullPath(destinationRoot);
        if (!fullRoot.EndsWith(Path.DirectorySeparatorChar))
        {
            fullRoot += Path.DirectorySeparatorChar;
        }

        var normalized = NormalizeKey(entryKey);
        if (normalized.Length == 0)
        {
            return null;
        }

        string relative;
        if (keepPaths)
        {
            var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var safe = new List<string>(segments.Length);
            foreach (var segment in segments)
            {
                if (segment == ".")
                {
                    continue;
                }

                if (segment == "..")
                {
                    return null;
                }

                var cleaned = SanitizeSegment(segment);
                if (cleaned.Length == 0)
                {
                    return null;
                }

                safe.Add(cleaned);
            }

            if (safe.Count == 0)
            {
                return null;
            }

            relative = Path.Combine(safe.ToArray());
        }
        else
        {
            var leaf = SanitizeSegment(GetLeafName(normalized));
            if (leaf.Length == 0 || leaf is "." or "..")
            {
                return null;
            }

            relative = leaf;
        }

        var combined = Path.GetFullPath(Path.Combine(fullRoot, relative));
        if (!combined.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return combined;
    }

    private static string SanitizeSegment(string segment)
    {
        // Reject Windows drive-letter prefixes such as "C:" inside archive entries.
        if (segment.Length >= 2 && segment[1] == ':' && char.IsAsciiLetter(segment[0]))
        {
            return string.Empty;
        }

        var invalid = Path.GetInvalidFileNameChars();
        var chars = segment.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (Array.IndexOf(invalid, chars[i]) >= 0)
            {
                chars[i] = '_';
            }
        }

        return new string(chars).TrimEnd(' ', '.');
    }

    public static string? ResolveConflictTarget(string targetPath, ExtractOptions options, out bool skip, out bool cancel)
    {
        skip = false;
        cancel = false;

        if (!File.Exists(targetPath))
        {
            return targetPath;
        }

        switch (options.Overwrite)
        {
            case OverwritePolicy.Overwrite:
                return targetPath;
            case OverwritePolicy.Skip:
                skip = true;
                return null;
            case OverwritePolicy.AutoRename:
                return FindUniquePath(targetPath);
            case OverwritePolicy.Ask:
            default:
                var decision = options.ResolveConflict?.Invoke(targetPath) ?? ConflictDecision.Cancel;
                return decision switch
                {
                    ConflictDecision.Overwrite => targetPath,
                    ConflictDecision.Skip => SkipResult(out skip),
                    ConflictDecision.AutoRename => FindUniquePath(targetPath),
                    _ => CancelResult(out cancel),
                };
        }
    }

    private static string? SkipResult(out bool skip)
    {
        skip = true;
        return null;
    }

    private static string? CancelResult(out bool cancel)
    {
        cancel = true;
        return null;
    }

    public static string FindUniquePath(string path)
    {
        var dir = Path.GetDirectoryName(path) ?? ".";
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);

        for (var i = 1; i < 10_000; i++)
        {
            var candidate = Path.Combine(dir, $"{stem}_{i}{ext}");
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(dir, $"{stem}_{Guid.NewGuid():N}{ext}");
    }

    public sealed record SourceItem(string EntryKey, string? DiskPath, bool IsDirectory, long Size);

    public static List<SourceItem> CollectSources(IReadOnlyList<string> sourcePaths, string outputArchivePath)
    {
        var items = new List<SourceItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in sourcePaths)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var full = Path.GetFullPath(raw);
            if (Directory.Exists(full))
            {
                var rootName = new DirectoryInfo(full).Name;
                if (string.IsNullOrEmpty(rootName))
                {
                    rootName = "archive";
                }

                AddDirectoryRecursive(full, rootName, outputArchivePath, items, seen);
            }
            else if (File.Exists(full))
            {
                if (string.Equals(full, outputArchivePath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var key = Path.GetFileName(full);
                if (seen.Add(key))
                {
                    items.Add(new SourceItem(key, full, false, new FileInfo(full).Length));
                }
            }
            else
            {
                throw new ArchiveException($"KaloZip can't find '{raw}'.");
            }
        }

        if (items.Count == 0)
        {
            throw new ArchiveException("There is nothing to archive. Add at least one file or folder.");
        }

        return items;
    }

    private static void AddDirectoryRecursive(
        string directory,
        string prefix,
        string outputArchivePath,
        List<SourceItem> items,
        HashSet<string> seen)
    {
        var dirKey = NormalizeKey(prefix) + "/";
        if (seen.Add(dirKey))
        {
            items.Add(new SourceItem(dirKey, null, true, 0));
        }

        foreach (var subDir in Directory.EnumerateDirectories(directory).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(subDir);
            AddDirectoryRecursive(subDir, $"{prefix}/{name}", outputArchivePath, items, seen);
        }

        foreach (var file in Directory.EnumerateFiles(directory).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            if (string.Equals(Path.GetFullPath(file), outputArchivePath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var name = Path.GetFileName(file);
            var fileKey = NormalizeKey($"{prefix}/{name}");
            if (seen.Add(fileKey))
            {
                items.Add(new SourceItem(fileKey, file, false, new FileInfo(file).Length));
            }
        }
    }

    public static string MakeTempPath(string targetPath) =>
        Path.Combine(Path.GetDirectoryName(targetPath) ?? ".", $".kalozip-{Guid.NewGuid():N}.tmp");

    public static void ReplaceFile(string tempPath, string targetPath)
    {
        if (File.Exists(targetPath))
        {
            File.Move(tempPath, targetPath, overwrite: true);
        }
        else
        {
            File.Move(tempPath, targetPath);
        }
    }

    public static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup of temp/partial files.
        }
    }

    /// <summary>
    /// Returns the single safe top-level folder name when every archive entry lives inside
    /// that same folder (so Extract Here avoids creating a duplicate Folder\Folder\ wrapper).
    /// Returns null for multi-root archives or any unsafe/traversal segment.
    /// </summary>
    public static string? GetSingleRootFolder(ArchiveListing listing)
    {
        string? root = null;
        foreach (var entry in listing.Entries)
        {
            var normalized = NormalizeKey(entry.Key);
            if (normalized.Length == 0)
            {
                continue;
            }

            var slash = normalized.IndexOf('/');
            if (slash <= 0)
            {
                // A file exists directly at the archive root.
                return null;
            }

            var top = normalized[..slash];
            if (top is "." or ".." || (top.Length >= 2 && top[1] == ':' && char.IsAsciiLetter(top[0])))
            {
                return null;
            }

            if (root is null)
            {
                root = top;
            }
            else if (!string.Equals(root, top, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }

        return root;
    }

    public static bool HasUstarHeader(ReadOnlySpan<byte> header) =>
        header.Length >= 263 &&
        header[257] == (byte)'u' &&
        header[258] == (byte)'s' &&
        header[259] == (byte)'t' &&
        header[260] == (byte)'a' &&
        header[261] == (byte)'r';

    public static bool IsCompoundTarExtension(string path)
    {
        var lower = path.ToLowerInvariant();
        return lower.EndsWith(".tar.gz", StringComparison.Ordinal) ||
               lower.EndsWith(".tgz", StringComparison.Ordinal) ||
               lower.EndsWith(".tar.bz2", StringComparison.Ordinal) ||
               lower.EndsWith(".tbz", StringComparison.Ordinal) ||
               lower.EndsWith(".tbz2", StringComparison.Ordinal) ||
               lower.EndsWith(".tar.xz", StringComparison.Ordinal) ||
               lower.EndsWith(".txz", StringComparison.Ordinal);
    }

    public static string SingleCompressedEntryName(string archivePath, ArchiveFormat format)
    {
        var fileName = Path.GetFileName(archivePath);
        var lower = fileName.ToLowerInvariant();
        var ext = format switch
        {
            ArchiveFormat.GZip => ".gz",
            ArchiveFormat.BZip2 => ".bz2",
            ArchiveFormat.Xz => ".xz",
            _ => string.Empty,
        };

        if (ext.Length > 0 && lower.EndsWith(ext, StringComparison.Ordinal) && fileName.Length > ext.Length)
        {
            return fileName[..^ext.Length];
        }

        return fileName + ".out";
    }

    public sealed class ThrottledProgress
    {
        private readonly IProgress<OperationProgress>? _progress;
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private long _lastMs = -100;

        public ThrottledProgress(IProgress<OperationProgress>? progress) => _progress = progress;

        public void Report(OperationProgress snapshot, bool force = false)
        {
            if (_progress is null)
            {
                return;
            }

            var now = _watch.ElapsedMilliseconds;
            if (force || now - _lastMs >= 60)
            {
                _lastMs = now;
                _progress.Report(snapshot);
            }
        }
    }
}
