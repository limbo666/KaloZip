using System.Globalization;
using System.Text;
using KaloZip.Core;
using KaloZip.Core.Models;

namespace KaloZip.Cli;

/// <summary>
/// Small console front end for the Core library (M1 scope: ZIP archives).
/// Commands: a (add/create), l (list), x (extract), t (test).
/// </summary>
internal static class Program
{
    private static string Version => $"{ProductInfo.Version} ({ProductInfo.MilestoneLabel})";

    private static async Task<int> Main(string[] args)
    {
        // Keep console output stable across machines (decimal point, thousands separators).
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        TryUseUtf8();

        if (args.Length == 0)
        {
            PrintUsage();
            return 2;
        }

        var command = args[0].ToLowerInvariant();
        if (IsHelp(command))
        {
            PrintUsage();
            return 0;
        }

        var parsed = ParseArguments(args.Skip(1).ToArray());
        if (parsed.Error is not null)
        {
            Console.Error.WriteLine("Error: " + parsed.Error);
            return 2;
        }

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            if (!cts.IsCancellationRequested)
            {
                Console.WriteLine();
                Console.WriteLine("Cancelling...");
                cts.Cancel();
            }
        };

        try
        {
            return command switch
            {
                "a" or "add" => await AddAsync(parsed, cts.Token),
                "u" or "update" => await UpdateAsync(parsed, cts.Token),
                "d" or "delete" => await DeleteAsync(parsed, cts.Token),
                "l" or "list" => await ListAsync(parsed, cts.Token),
                "x" or "extract" => await ExtractAsync(parsed, cts.Token),
                "t" or "test" => await TestAsync(parsed, cts.Token),
                _ => UnknownCommand(command),
            };
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Cancelled.");
            return 1;
        }
        catch (ArchiveException ex)
        {
            Console.Error.WriteLine("Error: " + ex.Message);
            return 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("Error: " + ex.Message);
            return 1;
        }
    }

    // ---------------------------------------------------------------------
    // Commands
    // ---------------------------------------------------------------------

    private static async Task<int> ListAsync(ParsedArguments args, CancellationToken ct)
    {
        if (args.Positionals.Count < 1)
        {
            return MissingArgument("l <archive.zip>");
        }

        var service = new ArchiveService();
        var listing = await service.ListAsync(Path.GetFullPath(args.Positionals[0]), args.Password, ct);

        Console.WriteLine($"KaloZip {Version} - {ArchiveFormats.TypeLabel(listing.Format)} listing");
        Console.WriteLine($"Archive: {listing.FilePath}");
        Console.WriteLine($"Size: {listing.FileSize:N0} bytes{(listing.IsEncrypted ? " (password protected)" : "")}");
        Console.WriteLine();
        Console.WriteLine($"{"Modified",-18} {"Attr",-6} {"Size",14} {"Packed",14}  Name");
        Console.WriteLine(new string('-', 78));

        foreach (var entry in listing.Entries)
        {
            var modified = entry.LastModified is DateTime date
                ? date.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                : "";
            var attrs = entry.IsDirectory ? (entry.Attributes.Length > 0 ? entry.Attributes : "D") : entry.Attributes;
            var name = entry.Key + (entry.IsDirectory ? "/" : "");
            Console.WriteLine(
                $"{modified,-18} {attrs,-6} {entry.Size,14:N0} {entry.CompressedSize,14:N0}  {name}{(entry.IsEncrypted ? "  [encrypted]" : "")}");
        }

        Console.WriteLine(new string('-', 78));
        Console.WriteLine(
            $"{listing.FileCount:N0} file(s), {listing.FolderCount:N0} folder(s), {listing.TotalUncompressedSize:N0} bytes ({HumanSize(listing.TotalUncompressedSize)})");
        if (listing.TotalUncompressedSize > 0)
        {
            var percent = listing.TotalCompressedSize * 100.0 / listing.TotalUncompressedSize;
            Console.WriteLine($"Compressed to {listing.TotalCompressedSize:N0} bytes ({HumanSize(listing.TotalCompressedSize)}, {percent:0}%)");
        }

        if (!string.IsNullOrWhiteSpace(listing.Comment))
        {
            Console.WriteLine();
            Console.WriteLine("Comment: " + listing.Comment.Replace("\r", "").Replace("\n", "\n         "));
        }

        return 0;
    }

    private static async Task<int> TestAsync(ParsedArguments args, CancellationToken ct)
    {
        if (args.Positionals.Count < 1)
        {
            return MissingArgument("t <archive.zip>");
        }

        var service = new ArchiveService();
        var path = Path.GetFullPath(args.Positionals[0]);
        Console.WriteLine($"Testing {path}");
        var result = await service.TestAsync(path, args.Password, null, ct);

        if (result.IsOk)
        {
            Console.WriteLine($"Everything is OK ({result.FilesTested:N0} file(s), {HumanSize(result.BytesTested)})");
            return 0;
        }

        Console.Error.WriteLine($"{result.Failures.Count:N0} problem(s) found in {result.FilesTested:N0} checked file(s):");
        foreach (var failure in result.Failures)
        {
            Console.Error.WriteLine($"  {failure.Key}: {failure.Error}");
        }

        return 1;
    }

    private static async Task<int> ExtractAsync(ParsedArguments args, CancellationToken ct)
    {
        if (args.Positionals.Count < 1)
        {
            return MissingArgument("x <archive.zip> [destination] [-o destination] [-p password] [-y]");
        }

        var service = new ArchiveService();
        var archive = Path.GetFullPath(args.Positionals[0]);
        var destination = args.Destination
                          ?? (args.Positionals.Count >= 2 ? args.Positionals[1] : null)
                          ?? DefaultExtractFolder(archive);
        destination = Path.GetFullPath(destination);

        var listing = await service.ListAsync(archive, args.Password, ct);
        Console.WriteLine($"Extracting {listing.FileName} to {destination}");

        ConflictDecision? remembered = null;
        var overwrite = args.OverwritePolicy ?? (args.OverwriteAll ? OverwritePolicy.Overwrite : OverwritePolicy.Ask);
        var options = new ExtractOptions
        {
            DestinationDirectory = destination,
            Password = args.Password,
            Overwrite = overwrite,
            KeepPaths = true,
            ResolveConflict = target =>
            {
                if (remembered is ConflictDecision applied)
                {
                    return applied;
                }

                var (decision, remember) = PromptConflict(Path.GetFileName(target), Path.GetDirectoryName(target) ?? destination);
                if (remember)
                {
                    remembered = decision;
                }

                return decision;
            },
        };

        var result = await service.ExtractAsync(archive, listing, null, options, null, ct);
        var skipped = result.FilesSkipped > 0 ? $", {result.FilesSkipped:N0} skipped" : "";
        Console.WriteLine($"Extracted {result.FilesExtracted:N0} file(s){skipped} ({HumanSize(result.BytesWritten)}) to {destination}");
        return 0;
    }

    private static async Task<int> AddAsync(ParsedArguments args, CancellationToken ct)
    {
        if (args.Positionals.Count < 2)
        {
            return MissingArgument("a <archive> <files or folders...> [-t zip|tar|gz|bz2] [-mx store|fast|normal|maximum] [-c comment]");
        }

        if (args.Password is not null)
        {
            Console.Error.WriteLine("Error: Creating password-protected archives isn't supported yet. Create an unencrypted archive for now.");
            return 1;
        }

        var archive = Path.GetFullPath(args.Positionals[0]);
        var format = args.Format ?? ArchiveFormats.FromExtension(archive);
        if (format == ArchiveFormat.Unknown)
        {
            format = ArchiveFormat.Zip;
            if (string.IsNullOrEmpty(Path.GetExtension(archive)))
            {
                archive += ".zip";
            }
        }
        else if (string.IsNullOrEmpty(Path.GetExtension(archive)))
        {
            archive += ArchiveFormats.Extension(format);
        }

        if (!ArchiveFormats.CanCreate(format))
        {
            Console.Error.WriteLine($"Error: Creating {ArchiveFormats.DisplayName(format)} archives isn't supported yet. Supported: zip, tar, gz, bz2.");
            return 1;
        }

        var sources = new List<string>();
        foreach (var raw in args.Positionals.Skip(1))
        {
            var full = Path.GetFullPath(raw);
            if (!File.Exists(full) && !Directory.Exists(full))
            {
                Console.Error.WriteLine($"Error: KaloZip can't find this file or folder: {raw}");
                return 1;
            }

            sources.Add(full);
        }

        var preset = args.Compression ?? CompressionPreset.Normal;
        var service = new ArchiveService();
        Console.WriteLine($"Creating {archive}");
        await service.CreateAsync(
            archive,
            sources,
            new AddOptions { Format = format, Compression = preset, Comment = args.Comment },
            null,
            ct);

        var info = new FileInfo(archive);
        Console.WriteLine($"Created {info.Name} ({HumanSize(info.Length)}) [{ArchiveFormats.DisplayName(format)}] with {preset.ToString().ToLowerInvariant()} compression.");
        return 0;
    }

    private static async Task<int> UpdateAsync(ParsedArguments args, CancellationToken ct)
    {
        if (args.Positionals.Count < 2)
        {
            return MissingArgument("u <archive.zip> <files or folders...> [-mx store|fast|normal|maximum]");
        }

        var archive = Path.GetFullPath(args.Positionals[0]);
        var sources = new List<string>();
        foreach (var raw in args.Positionals.Skip(1))
        {
            var full = Path.GetFullPath(raw);
            if (!File.Exists(full) && !Directory.Exists(full))
            {
                Console.Error.WriteLine($"Error: KaloZip can't find this file or folder: {raw}");
                return 1;
            }

            sources.Add(full);
        }

        var preset = args.Compression ?? CompressionPreset.Normal;
        var service = new ArchiveService();
        await service.AddEntriesAsync(archive, sources, targetFolder: null, preset, args.Password, null, ct);
        Console.WriteLine($"Updated {Path.GetFileName(archive)} with {sources.Count:N0} item(s).");
        return 0;
    }

    private static async Task<int> DeleteAsync(ParsedArguments args, CancellationToken ct)
    {
        if (args.Positionals.Count < 2)
        {
            return MissingArgument("d <archive.zip> <entry keys...>");
        }

        var archive = Path.GetFullPath(args.Positionals[0]);
        var keys = args.Positionals.Skip(1).ToList();
        var service = new ArchiveService();
        await service.DeleteEntriesAsync(archive, keys, args.Password, null, ct);
        Console.WriteLine($"Deleted {keys.Count:N0} entry reference(s) from {Path.GetFileName(archive)}.");
        return 0;
    }

    private static (ConflictDecision Decision, bool Remember) PromptConflict(string name, string folder)
    {
        Console.WriteLine();
        Console.WriteLine($"The file already exists: {Path.Combine(folder, name)}");
        while (true)
        {
            Console.Write("Overwrite? [Y]es / [N]o (skip) / [A]ll / [R]ename / [C]ancel: ");
            var line = Console.ReadLine();
            if (line is null)
            {
                return (ConflictDecision.Cancel, false);
            }

            switch (line.Trim().ToLowerInvariant())
            {
                case "y" or "yes":
                    return (ConflictDecision.Overwrite, false);
                case "n" or "no":
                    return (ConflictDecision.Skip, false);
                case "a" or "all":
                    return (ConflictDecision.Overwrite, true);
                case "r" or "rename":
                    return (ConflictDecision.AutoRename, false);
                case "c" or "cancel":
                case "q" or "quit":
                    return (ConflictDecision.Cancel, false);
                default:
                    Console.WriteLine("Please type Y, N, A, R or C.");
                    break;
            }
        }
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    private static bool IsHelp(string command) =>
        command is "h" or "help" or "--help" or "-h" or "/?" or "-?";

    private static int UnknownCommand(string command)
    {
        Console.Error.WriteLine($"Error: Unknown command '{command}'.");
        Console.Error.WriteLine();
        PrintUsage();
        return 2;
    }

    private static int MissingArgument(string usage)
    {
        Console.Error.WriteLine("Error: Missing argument.");
        Console.Error.WriteLine("Usage: kalozip " + usage);
        return 2;
    }

    private static string DefaultExtractFolder(string archivePath)
    {
        var directory = Path.GetDirectoryName(archivePath) ?? Directory.GetCurrentDirectory();
        var stem = Path.GetFileNameWithoutExtension(archivePath);
        if (string.IsNullOrWhiteSpace(stem))
        {
            stem = "Extracted";
        }

        return Path.Combine(directory, stem);
    }

    private static string HumanSize(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double value = Math.Abs(bytes);
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        var sign = bytes < 0 ? "-" : "";
        return unit == 0
            ? $"{sign}{value:0} {units[unit]}"
            : $"{sign}{value:0.##} {units[unit]}";
    }

    private static void TryUseUtf8()
    {
        try
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch (IOException)
        {
        }
        catch (PlatformNotSupportedException)
        {
        }
    }

    private static void PrintUsage()
    {
        Console.WriteLine($"KaloZip {Version} - command line");
        Console.WriteLine();
        Console.WriteLine("Usage: kalozip <command> <archive.zip> [options]");
        Console.WriteLine();
        Console.WriteLine("Commands:");
        Console.WriteLine("  a, add      Create a new archive (zip, tar, gz, bz2)");
        Console.WriteLine("  u, update   Add/update files inside an existing ZIP archive");
        Console.WriteLine("  d, delete   Delete entries from an existing ZIP archive");
        Console.WriteLine("  l, list     List what is inside an archive");
        Console.WriteLine("  x, extract  Extract an archive");
        Console.WriteLine("  t, test     Check every file in an archive for errors");
        Console.WriteLine("  h, help     Show this help");
        Console.WriteLine();
        Console.WriteLine("Options:");
        Console.WriteLine("  -t <type>     Archive format for add: zip, tar, gz, bz2");
        Console.WriteLine("  -o <folder>   Where to extract (default: a folder named after the archive, beside it)");
        Console.WriteLine("  -p <password> Password for a protected archive");
        Console.WriteLine("  -y            Overwrite existing files without asking (extract)");
        Console.WriteLine("  -ao<mode>     Overwrite mode for extract: a (all), s (skip), u (auto-rename)");
        Console.WriteLine("  -mx <level>   Compression for add/update: store, fast, normal, maximum or 0-9 (default: normal)");
        Console.WriteLine("  -c <text>     Add a comment when creating a ZIP archive");
        Console.WriteLine();
        Console.WriteLine("Exit codes: 0 = success, 1 = error or damaged archive, 2 = wrong usage.");
        Console.WriteLine();
        Console.WriteLine("M2 opens ZIP, 7Z, TAR, GZ, BZ2 and XZ; creates ZIP, TAR, GZ and BZ2; updates/deletes ZIP.");
        Console.WriteLine();
        Console.WriteLine("Examples:");
        Console.WriteLine("  kalozip a backup.tar.gz C:\\Users\\me\\Documents");
        Console.WriteLine("  kalozip u backup.zip notes.txt");
        Console.WriteLine("  kalozip d backup.zip old.txt");
        Console.WriteLine("  kalozip l archive.7z");
        Console.WriteLine("  kalozip t backup.zip");
        Console.WriteLine("  kalozip x archive.7z -o D:\\Restore -aoa");
    }

    // ---------------------------------------------------------------------
    // Argument parsing
    // ---------------------------------------------------------------------

    private sealed class ParsedArguments
    {
        public List<string> Positionals { get; } = new();

        public string? Password { get; set; }

        public string? Destination { get; set; }

        public bool OverwriteAll { get; set; }

        public OverwritePolicy? OverwritePolicy { get; set; }

        public ArchiveFormat? Format { get; set; }

        public CompressionPreset? Compression { get; set; }

        public string? Comment { get; set; }

        public string? Error { get; set; }
    }

    private static ParsedArguments ParseArguments(string[] tokens)
    {
        var result = new ParsedArguments();
        for (var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];
            if (token.Length == 0)
            {
                continue;
            }

            if (token is "--")
            {
                for (i++; i < tokens.Length; i++)
                {
                    result.Positionals.Add(tokens[i]);
                }

                break;
            }

            if (token[0] != '-' || token.Length == 1)
            {
                result.Positionals.Add(token);
                continue;
            }

            var name = token.ToLowerInvariant();
            switch (name)
            {
                case "-y" or "--yes":
                    result.OverwriteAll = true;
                    break;
                case "-aoa":
                    result.OverwritePolicy = Core.Models.OverwritePolicy.Overwrite;
                    break;
                case "-aos":
                    result.OverwritePolicy = Core.Models.OverwritePolicy.Skip;
                    break;
                case "-aou":
                    result.OverwritePolicy = Core.Models.OverwritePolicy.AutoRename;
                    break;
                case "-t":
                case "-t=":
                case "--type":
                    var fmt = NextValue(tokens, ref i, result, token);
                    if (fmt is not null)
                    {
                        result.Format = fmt.ToLowerInvariant() switch
                        {
                            "zip" => ArchiveFormat.Zip,
                            "tar" => ArchiveFormat.Tar,
                            "gz" or "gzip" or "tgz" or "tar.gz" => ArchiveFormat.GZip,
                            "bz2" or "bzip2" or "tbz2" or "tar.bz2" => ArchiveFormat.BZip2,
                            "xz" => ArchiveFormat.Xz,
                            "7z" => ArchiveFormat.SevenZip,
                            _ => ArchiveFormat.Unknown,
                        };
                        if (result.Format == ArchiveFormat.Unknown)
                        {
                            result.Error = $"-t expects zip, tar, gz or bz2 (got '{fmt}').";
                            return result;
                        }
                    }

                    break;
                case "-p":
                case "-p=":
                case "--password":
                    result.Password = NextValue(tokens, ref i, result, token);
                    break;
                case "-o":
                case "-o=":
                case "--output":
                    result.Destination = NextValue(tokens, ref i, result, token);
                    break;
                case "-c":
                case "-c=":
                case "--comment":
                    result.Comment = NextValue(tokens, ref i, result, token);
                    break;
                case "-mx":
                case "-mx=":
                case "--compression":
                    var level = NextValue(tokens, ref i, result, token);
                    if (level is not null)
                    {
                        if (!TryParseCompression(level, out var preset))
                        {
                            result.Error = "-mx expects store, fast, normal, maximum or a number from 0 to 9.";
                            return result;
                        }

                        result.Compression = preset;
                    }

                    break;
                default:
                    if (name.StartsWith("-p", StringComparison.Ordinal) && name.Length > 2 && name[2] != '-')
                    {
                        result.Password = token[2..].TrimStart('=');
                    }
                    else if (name.StartsWith("-o", StringComparison.Ordinal) && name.Length > 2 && name[2] != '-')
                    {
                        result.Destination = token[2..].TrimStart('=');
                    }
                    else if (name.StartsWith("-c", StringComparison.Ordinal) && name.Length > 2 && name[2] != '-')
                    {
                        result.Comment = token[2..].TrimStart('=');
                    }
                    else
                    {
                        result.Error = $"Unknown option '{token}'.";
                        return result;
                    }

                    break;
            }

            if (result.Error is not null)
            {
                return result;
            }
        }

        return result;
    }

    private static string? NextValue(string[] tokens, ref int index, ParsedArguments result, string option)
    {
        if (index + 1 >= tokens.Length)
        {
            result.Error = $"Option '{option}' needs a value.";
            return null;
        }

        index++;
        return tokens[index];
    }

    private static bool TryParseCompression(string value, out CompressionPreset preset)
    {
        switch (value.ToLowerInvariant())
        {
            case "store" or "none" or "0":
                preset = CompressionPreset.Store;
                return true;
            case "fast" or "1" or "2" or "3":
                preset = CompressionPreset.Fast;
                return true;
            case "normal" or "4" or "5" or "6":
                preset = CompressionPreset.Normal;
                return true;
            case "maximum" or "max" or "7" or "8" or "9":
                preset = CompressionPreset.Maximum;
                return true;
            default:
                preset = CompressionPreset.Normal;
                return false;
        }
    }
}
