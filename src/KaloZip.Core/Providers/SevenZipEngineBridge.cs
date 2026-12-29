using System.Diagnostics;
using System.Text;
using KaloZip.Core.Models;

namespace KaloZip.Core.Providers;

/// <summary>
/// Bridge to the bundled, replaceable LGPL-2.1+ 7-Zip engine located in KaloZip's
/// own <c>engine\</c> folder (no separate 7-Zip installation required).
/// Powers 7z/XZ archive creation, AES-256 password + header encryption,
/// solid/dictionary/thread tuning, and split volumes.
/// </summary>
public static class SevenZipEngineBridge
{
    private static readonly string[] DefaultCandidates =
    {
        @"C:\Program Files\7-Zip\7z.exe",
        @"C:\Program Files (x86)\7-Zip\7z.exe",
    };

    /// <summary>Optional user-configured path to 7z.exe.</summary>
    public static string? CustomPath { get; set; }

    /// <summary>True when KaloZip is running from its own bundled <c>engine\7z.exe</c>.</summary>
    public static bool IsBundled => FindBundledExecutable() is not null;

    private static string? FindBundledExecutable()
    {
        var baseDir = AppContext.BaseDirectory;
        var bundled = Path.Combine(baseDir, "engine", "7z.exe");
        if (File.Exists(bundled))
        {
            return bundled;
        }

        var sideBySide = Path.Combine(baseDir, "7z.exe");
        return File.Exists(sideBySide) ? sideBySide : null;
    }

    public static string? FindExecutable()
    {
        if (!string.IsNullOrWhiteSpace(CustomPath) && File.Exists(CustomPath))
        {
            return Path.GetFullPath(CustomPath);
        }

        // Always prefer KaloZip's own bundled replaceable engine so the app works standalone.
        var bundled = FindBundledExecutable();
        if (bundled is not null)
        {
            return bundled;
        }

        foreach (var candidate in DefaultCandidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    var candidate = Path.Combine(dir.Trim(), "7z.exe");
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
                catch
                {
                    // Ignore malformed PATH entries.
                }
            }
        }

        return null;
    }

    public static bool IsAvailable => FindExecutable() is not null;

    public static string? GetVersion()
    {
        var exe = FindExecutable();
        if (exe is null)
        {
            return null;
        }

        try
        {
            var info = FileVersionInfo.GetVersionInfo(exe);
            return info.FileVersion;
        }
        catch
        {
            return null;
        }
    }

    internal static async Task CreateAsync(
        string archivePath,
        IReadOnlyList<string> sourcePaths,
        AddOptions options,
        IProgress<OperationProgress>? progress,
        CancellationToken ct)
    {
        var exe = FindExecutable()
                  ?? throw new ArchiveException(
                      $"KaloZip's bundled compression engine (engine\\7z.exe) is missing, so creating {ArchiveFormats.DisplayName(options.Format)} archives isn't available.");

        var fullPath = Path.GetFullPath(archivePath);
        var folder = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(folder))
        {
            throw new ArchiveException("Choose a file name for the archive.");
        }

        Directory.CreateDirectory(folder);
        var sources = sourcePaths
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(Path.GetFullPath)
            .ToList();
        if (sources.Count == 0)
        {
            throw new ArchiveException("There is nothing to archive. Add at least one file or folder.");
        }

        foreach (var src in sources)
        {
            if (!File.Exists(src) && !Directory.Exists(src))
            {
                throw new ArchiveException($"KaloZip can't find '{src}'.");
            }
        }

        var isSplit = !string.IsNullOrWhiteSpace(options.VolumeSize);
        var writeTarget = isSplit ? fullPath : ArchivePathHelper.MakeTempPath(fullPath);

        var startInfo = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        startInfo.ArgumentList.Add("a");
        startInfo.ArgumentList.Add(options.Format switch
        {
            ArchiveFormat.SevenZip => "-t7z",
            ArchiveFormat.Xz => "-txz",
            ArchiveFormat.Tar => "-ttar",
            ArchiveFormat.GZip => "-tgzip",
            ArchiveFormat.BZip2 => "-tbzip2",
            _ => "-tzip",
        });

        startInfo.ArgumentList.Add($"-mx={MapLevel(options.Compression)}");
        startInfo.ArgumentList.Add("-y");
        startInfo.ArgumentList.Add("-bso0");
        startInfo.ArgumentList.Add("-bsp1");

        if (options.Format == ArchiveFormat.SevenZip)
        {
            startInfo.ArgumentList.Add(options.Solid ? "-ms=on" : "-ms=off");
            if (!string.IsNullOrWhiteSpace(options.DictionarySize))
            {
                startInfo.ArgumentList.Add($"-md={options.DictionarySize.Trim()}");
            }
        }

        if (options.Threads is int threads && threads > 0)
        {
            startInfo.ArgumentList.Add($"-mmt={threads}");
        }

        if (!string.IsNullOrEmpty(options.Password))
        {
            startInfo.ArgumentList.Add($"-p{options.Password}");
            if (options.Format == ArchiveFormat.SevenZip && options.EncryptHeaders)
            {
                startInfo.ArgumentList.Add("-mhe=on");
            }
            else if (options.Format == ArchiveFormat.Zip)
            {
                startInfo.ArgumentList.Add("-mem=AES256");
            }
        }

        if (isSplit)
        {
            startInfo.ArgumentList.Add($"-v{options.VolumeSize!.Trim()}");
        }

        startInfo.ArgumentList.Add(writeTarget);
        foreach (var src in sources)
        {
            startInfo.ArgumentList.Add(src);
        }

        var errorBuilder = new StringBuilder();
        using var process = new Process { StartInfo = startInfo };

        try
        {
            if (!process.Start())
            {
                throw new ArchiveException("KaloZip couldn't start the 7-Zip engine.");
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
                    // Process already exited.
                }
            });

            var stderrTask = Task.Run(async () =>
            {
                var line = await process.StandardError.ReadToEndAsync(ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(line))
                {
                    errorBuilder.Append(line);
                }
            }, ct);

            // Parse 7z percentage progress lines written to stdout with -bsp1.
            var buffer = new char[256];
            var chunk = new StringBuilder();
            while (true)
            {
                var read = await process.StandardOutput.ReadAsync(buffer, ct).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                chunk.Append(buffer, 0, read);
                var text = chunk.ToString();
                var pctIdx = text.LastIndexOf('%');
                if (pctIdx > 0)
                {
                    var start = pctIdx - 1;
                    while (start >= 0 && char.IsDigit(text[start]))
                    {
                        start--;
                    }

                    var digits = text[(start + 1)..pctIdx];
                    if (int.TryParse(digits, out var pct))
                    {
                        progress?.Report(new OperationProgress
                        {
                            CurrentItem = Path.GetFileName(fullPath),
                            ItemsDone = Math.Clamp(pct, 0, 100),
                            ItemsTotal = 100,
                        });
                    }

                    chunk.Clear();
                }
                else if (chunk.Length > 512)
                {
                    chunk.Clear();
                }
            }

            await stderrTask.ConfigureAwait(false);
            await process.WaitForExitAsync(ct).ConfigureAwait(false);

            if (process.ExitCode != 0)
            {
                if (!isSplit)
                {
                    ArchivePathHelper.TryDelete(writeTarget);
                }

                var msg = errorBuilder.ToString().Trim();
                throw new ArchiveException(
                    string.IsNullOrEmpty(msg)
                        ? $"The 7-Zip engine failed with exit code {process.ExitCode}."
                        : $"The 7-Zip engine reported an error: {msg}");
            }

            if (!isSplit)
            {
                ArchivePathHelper.ReplaceFile(writeTarget, fullPath);
            }

            progress?.Report(new OperationProgress
            {
                CurrentItem = Path.GetFileName(fullPath),
                ItemsDone = 100,
                ItemsTotal = 100,
            });
        }
        catch (OperationCanceledException)
        {
            if (!isSplit)
            {
                ArchivePathHelper.TryDelete(writeTarget);
            }

            throw;
        }
        catch (ArchiveException)
        {
            if (!isSplit)
            {
                ArchivePathHelper.TryDelete(writeTarget);
            }

            throw;
        }
        catch (Exception ex)
        {
            if (!isSplit)
            {
                ArchivePathHelper.TryDelete(writeTarget);
            }

            throw new ArchiveException($"KaloZip couldn't run the 7-Zip engine: {ex.Message}", ex);
        }
    }

    public static async Task<string> RunBenchmarkAsync(int passes = 1, CancellationToken ct = default)
    {
        var exe = FindExecutable()
                  ?? throw new ArchiveException("KaloZip's bundled compression engine (engine\\7z.exe) is missing.");

        var startInfo = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("b");
        startInfo.ArgumentList.Add(Math.Clamp(passes, 1, 5).ToString(System.Globalization.CultureInfo.InvariantCulture));

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new ArchiveException("KaloZip couldn't start the benchmark engine.");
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
                // Process already exited.
            }
        });

        var stdout = await process.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
        var stderr = await process.StandardError.ReadToEndAsync(ct).ConfigureAwait(false);
        await process.WaitForExitAsync(ct).ConfigureAwait(false);

        if (process.ExitCode != 0 && string.IsNullOrWhiteSpace(stdout))
        {
            throw new ArchiveException(string.IsNullOrWhiteSpace(stderr)
                ? $"Benchmark failed with exit code {process.ExitCode}."
                : stderr.Trim());
        }

        return stdout.Trim();
    }

    internal static async Task AddEntriesAsync(
        string archivePath,
        IReadOnlyList<string> sourcePaths,
        CompressionPreset compression,
        string? password,
        IProgress<OperationProgress>? progress,
        CancellationToken ct)
    {
        var exe = FindExecutable()
                  ?? throw new ArchiveException("KaloZip's bundled compression engine (engine\\7z.exe) is missing.");

        var fullPath = Path.GetFullPath(archivePath);
        var sources = sourcePaths
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(Path.GetFullPath)
            .ToList();
        if (sources.Count == 0)
        {
            throw new ArchiveException("There is nothing to add. Pick at least one file or folder.");
        }

        foreach (var src in sources)
        {
            if (!File.Exists(src) && !Directory.Exists(src))
            {
                throw new ArchiveException($"KaloZip can't find '{src}'.");
            }
        }

        var startInfo = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("a");
        startInfo.ArgumentList.Add($"-mx={MapLevel(compression)}");
        startInfo.ArgumentList.Add("-y");
        if (!string.IsNullOrEmpty(password))
        {
            startInfo.ArgumentList.Add($"-p{password}");
        }

        startInfo.ArgumentList.Add(fullPath);
        foreach (var src in sources)
        {
            startInfo.ArgumentList.Add(src);
        }

        await RunSimpleAsync(startInfo, "add files to", fullPath, progress, ct).ConfigureAwait(false);
    }

    internal static async Task DeleteEntriesAsync(
        string archivePath,
        IReadOnlyCollection<string> entryKeys,
        string? password,
        IProgress<OperationProgress>? progress,
        CancellationToken ct)
    {
        var exe = FindExecutable()
                  ?? throw new ArchiveException("KaloZip's bundled compression engine (engine\\7z.exe) is missing.");

        var fullPath = Path.GetFullPath(archivePath);
        var keys = entryKeys
            .Select(ArchivePathHelper.NormalizeKey)
            .Where(k => k.Length > 0)
            .ToList();
        if (keys.Count == 0)
        {
            return;
        }

        var startInfo = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("d");
        startInfo.ArgumentList.Add("-y");
        if (!string.IsNullOrEmpty(password))
        {
            startInfo.ArgumentList.Add($"-p{password}");
        }

        startInfo.ArgumentList.Add(fullPath);
        foreach (var key in keys)
        {
            startInfo.ArgumentList.Add(key);
        }

        await RunSimpleAsync(startInfo, "delete entries from", fullPath, progress, ct).ConfigureAwait(false);
    }

    private static async Task RunSimpleAsync(
        ProcessStartInfo startInfo,
        string action,
        string fullPath,
        IProgress<OperationProgress>? progress,
        CancellationToken ct)
    {
        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new ArchiveException($"KaloZip couldn't start the engine to {action} this archive.");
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
        _ = await process.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        await process.WaitForExitAsync(ct).ConfigureAwait(false);

        if (process.ExitCode != 0)
        {
            var msg = stderr.Trim();
            throw new ArchiveException(string.IsNullOrEmpty(msg)
                ? $"Couldn't {action} '{Path.GetFileName(fullPath)}' (engine exit {process.ExitCode})."
                : $"Couldn't {action} '{Path.GetFileName(fullPath)}': {msg}");
        }

        progress?.Report(new OperationProgress
        {
            CurrentItem = Path.GetFileName(fullPath),
            ItemsDone = 100,
            ItemsTotal = 100,
        });
    }

    private static int MapLevel(CompressionPreset preset) => preset switch
    {
        CompressionPreset.Store => 0,
        CompressionPreset.Fast => 1,
        CompressionPreset.Maximum => 9,
        _ => 5,
    };
}
