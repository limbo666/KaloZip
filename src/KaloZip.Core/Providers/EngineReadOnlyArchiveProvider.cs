using System.Diagnostics;
using System.Globalization;
using System.Text;
using KaloZip.Core.Models;

namespace KaloZip.Core.Providers;

/// <summary>
/// Read-only archive backend powered by KaloZip's bundled replaceable <c>engine\7z.exe</c>.
/// Supports RAR/RAR5, CAB, ISO/UDF, WIM, ARJ, LZH, CPIO, DEB, RPM, CHM, Z, DMG, VHD
/// and split multi-volume archives (.001).
/// </summary>
internal sealed class EngineReadOnlyArchiveProvider : IArchiveProvider
{
    public EngineReadOnlyArchiveProvider(ArchiveFormat format)
    {
        Format = format;
    }

    public ArchiveFormat Format { get; }

    public async Task<ArchiveListing> ListAsync(string archivePath, string? password, CancellationToken ct)
    {
        var exe = RequireEngine();
        var fullPath = Path.GetFullPath(archivePath);

        var startInfo = CreateStartInfo(exe);
        startInfo.ArgumentList.Add("l");
        startInfo.ArgumentList.Add("-slt");
        startInfo.ArgumentList.Add("-y");
        if (!string.IsNullOrEmpty(password))
        {
            startInfo.ArgumentList.Add($"-p{password}");
        }
        else
        {
            // Prevent interactive password prompts from hanging headless processes.
            startInfo.ArgumentList.Add("-p");
        }

        startInfo.ArgumentList.Add(fullPath);

        var (exitCode, stdout, stderr) = await RunProcessAsync(startInfo, progress: null, totalBytes: 0, ct).ConfigureAwait(false);
        if (exitCode != 0)
        {
            throw TranslateError(stdout, stderr, password, exitCode);
        }

        var entries = ParseSltEntries(stdout);
        return new ArchiveListing
        {
            FilePath = fullPath,
            Format = Format,
            FileSize = new FileInfo(fullPath).Length,
            Entries = entries,
            IsEncrypted = entries.Any(e => e.IsEncrypted),
        };
    }

    public async Task<ExtractResult> ExtractAsync(
        string archivePath,
        ArchiveListing listing,
        IReadOnlyCollection<string>? selectedKeys,
        ExtractOptions options,
        IProgress<OperationProgress>? progress,
        CancellationToken ct)
    {
        var exe = RequireEngine();
        var fullPath = Path.GetFullPath(archivePath);
        var destRoot = Path.GetFullPath(options.DestinationDirectory);
        Directory.CreateDirectory(destRoot);

        var startInfo = CreateStartInfo(exe);
        startInfo.ArgumentList.Add(options.KeepPaths ? "x" : "e");
        startInfo.ArgumentList.Add("-y");
        startInfo.ArgumentList.Add("-bsp1");
        startInfo.ArgumentList.Add($"-o{destRoot}");
        startInfo.ArgumentList.Add(options.Overwrite switch
        {
            OverwritePolicy.Skip => "-aos",
            OverwritePolicy.AutoRename => "-aou",
            _ => "-aoa",
        });
        if (!string.IsNullOrEmpty(options.Password))
        {
            startInfo.ArgumentList.Add($"-p{options.Password}");
        }
        else
        {
            startInfo.ArgumentList.Add("-p");
        }

        startInfo.ArgumentList.Add(fullPath);
        if (selectedKeys is { Count: > 0 })
        {
            foreach (var key in selectedKeys)
            {
                startInfo.ArgumentList.Add(key);
            }
        }

        var totalBytes = listing.Entries.Where(e => !e.IsDirectory).Sum(e => e.Size);
        var (exitCode, stdout, stderr) = await RunProcessAsync(startInfo, progress, totalBytes, ct).ConfigureAwait(false);
        if (exitCode != 0)
        {
            throw TranslateError(stdout, stderr, options.Password, exitCode);
        }

        var filesCount = selectedKeys?.Count ?? listing.Entries.Count(e => !e.IsDirectory);
        return new ExtractResult
        {
            FilesExtracted = filesCount,
            FilesSkipped = 0,
            BytesWritten = totalBytes,
            ExtractedFiles = Array.Empty<string>(),
        };
    }

    public async Task<TestResult> TestAsync(string archivePath, string? password, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        var exe = RequireEngine();
        var fullPath = Path.GetFullPath(archivePath);

        var startInfo = CreateStartInfo(exe);
        startInfo.ArgumentList.Add("t");
        startInfo.ArgumentList.Add("-y");
        if (!string.IsNullOrEmpty(password))
        {
            startInfo.ArgumentList.Add($"-p{password}");
        }
        else
        {
            startInfo.ArgumentList.Add("-p");
        }

        startInfo.ArgumentList.Add(fullPath);

        var (exitCode, stdout, stderr) = await RunProcessAsync(startInfo, progress, totalBytes: 0, ct).ConfigureAwait(false);
        if (exitCode == 0)
        {
            return new TestResult { FilesTested = 1, BytesTested = 0, Failures = Array.Empty<TestFailure>() };
        }

        var detail = string.IsNullOrWhiteSpace(stderr) ? stdout.Trim() : stderr.Trim();
        return new TestResult
        {
            FilesTested = 0,
            BytesTested = 0,
            Failures = [new TestFailure(Path.GetFileName(fullPath), detail)],
        };
    }

    public Task CreateAsync(string archivePath, IReadOnlyList<string> sourcePaths, AddOptions options, IProgress<OperationProgress>? progress, CancellationToken ct) =>
        throw new ArchiveException($"Creating {ArchiveFormats.DisplayName(Format)} archives isn't supported yet. Supported formats: ZIP, 7Z, TAR, GZ, BZ2 and XZ.");

    public Task DeleteEntriesAsync(string archivePath, IReadOnlyCollection<string> entryKeys, string? password, IProgress<OperationProgress>? progress, CancellationToken ct) =>
        throw new ArchiveException($"{ArchiveFormats.DisplayName(Format)} archives are read-only in KaloZip.");

    public Task RenameEntryAsync(string archivePath, string oldKey, string newKey, string? password, IProgress<OperationProgress>? progress, CancellationToken ct) =>
        throw new ArchiveException($"{ArchiveFormats.DisplayName(Format)} archives are read-only in KaloZip.");

    public Task SetCommentAsync(string archivePath, string comment, string? password, IProgress<OperationProgress>? progress, CancellationToken ct) =>
        throw new ArchiveException($"{ArchiveFormats.DisplayName(Format)} archives are read-only in KaloZip.");

    public Task AddEntriesAsync(string archivePath, IReadOnlyList<string> sourcePaths, string? targetFolder, CompressionPreset compression, string? password, IProgress<OperationProgress>? progress, CancellationToken ct) =>
        throw new ArchiveException($"{ArchiveFormats.DisplayName(Format)} archives are read-only in KaloZip.");

    private static string RequireEngine() =>
        SevenZipEngineBridge.FindExecutable()
        ?? throw new ArchiveException("KaloZip's bundled engine (engine\\7z.exe) is missing.");

    private static ProcessStartInfo CreateStartInfo(string exe) => new(exe)
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
        CreateNoWindow = true,
        StandardOutputEncoding = Encoding.UTF8,
        StandardErrorEncoding = Encoding.UTF8,
    };

    private static readonly string[] ParagraphSeparators = { "\r\n\r\n", "\n\n" };
    private static readonly string[] LineSeparators = { "\r\n", "\n" };

    private static List<ArchiveEntry> ParseSltEntries(string stdout)
    {
        var entries = new List<ArchiveEntry>();
        var marker = stdout.IndexOf("----------", StringComparison.Ordinal);
        if (marker < 0)
        {
            return entries;
        }

        var body = stdout[(marker + 10)..];
        var blocks = body.Split(ParagraphSeparators, StringSplitOptions.RemoveEmptyEntries);
        foreach (var block in blocks)
        {
            string? path = null;
            var isFolder = false;
            long size = 0;
            long packed = 0;
            DateTime? modified = null;
            uint? crc = null;
            var encrypted = false;
            string? method = null;
            string? attributes = null;

            foreach (var rawLine in block.Split(LineSeparators, StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = rawLine.IndexOf(" = ", StringComparison.Ordinal);
                if (eq < 0)
                {
                    continue;
                }

                var key = rawLine[..eq].Trim();
                var value = rawLine[(eq + 3)..].Trim();
                switch (key)
                {
                    case "Path":
                        path = ArchivePathHelper.NormalizeKey(value);
                        break;
                    case "Folder":
                        isFolder = value == "+";
                        break;
                    case "Size":
                        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out size);
                        break;
                    case "Packed Size":
                        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out packed);
                        break;
                    case "Modified":
                        if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var dt))
                        {
                            modified = dt;
                        }

                        break;
                    case "CRC":
                        if (uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsedCrc))
                        {
                            crc = parsedCrc;
                        }

                        break;
                    case "Encrypted":
                        encrypted = value == "+";
                        break;
                    case "Method":
                        method = value;
                        break;
                    case "Attributes":
                        attributes = value;
                        break;
                }
            }

            if (string.IsNullOrEmpty(path))
            {
                continue;
            }

            entries.Add(new ArchiveEntry
            {
                Key = path,
                Name = ArchivePathHelper.GetLeafName(path),
                IsDirectory = isFolder,
                Size = isFolder ? 0 : Math.Max(0, size),
                CompressedSize = isFolder ? 0 : Math.Max(0, packed),
                LastModified = modified,
                Crc32 = isFolder ? null : crc,
                IsEncrypted = encrypted,
                Method = string.IsNullOrWhiteSpace(method) ? string.Empty : method,
                Attributes = string.IsNullOrWhiteSpace(attributes) ? (isFolder ? "D" : string.Empty) : attributes,
            });
        }

        return entries;
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunProcessAsync(
        ProcessStartInfo startInfo,
        IProgress<OperationProgress>? progress,
        long totalBytes,
        CancellationToken ct)
    {
        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new ArchiveException("KaloZip couldn't start the bundled archive engine.");
        }

        using var reg = ct.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Already exited.
            }
        });

        var stderrTask = process.StandardError.ReadToEndAsync(ct);
        var stdout = await process.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        await process.WaitForExitAsync(ct).ConfigureAwait(false);

        if (progress is not null && process.ExitCode == 0)
        {
            progress.Report(new OperationProgress
            {
                CurrentItem = string.Empty,
                ItemsDone = 100,
                ItemsTotal = 100,
                BytesDone = totalBytes,
                BytesTotal = totalBytes,
            });
        }

        return (process.ExitCode, stdout, stderr);
    }

    private ArchiveException TranslateError(string stdout, string stderr, string? password, int exitCode)
    {
        var combined = (stderr + "\n" + stdout).Trim();
        if (combined.Contains("Wrong password", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("password", StringComparison.OrdinalIgnoreCase))
        {
            return new ArchiveException(
                string.IsNullOrEmpty(password)
                    ? "This archive is password-protected. Enter the password to continue."
                    : "The password is incorrect, or the archive is damaged.");
        }

        if (combined.Contains("Cannot open the file as archive", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("Can not open file as archive", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("Unexpected end of archive", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("Headers Error", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("Data Error", StringComparison.OrdinalIgnoreCase))
        {
            return new ArchiveException($"This {ArchiveFormats.DisplayName(Format)} archive appears to be damaged or unsupported.");
        }

        return new ArchiveException(
            string.IsNullOrWhiteSpace(stderr)
                ? $"KaloZip couldn't read this {ArchiveFormats.DisplayName(Format)} archive (engine exit {exitCode})."
                : $"KaloZip couldn't read this {ArchiveFormats.DisplayName(Format)} archive: {stderr.Trim()}");
    }
}
