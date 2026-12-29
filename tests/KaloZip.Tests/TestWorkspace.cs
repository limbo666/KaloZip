using System.Diagnostics;
using System.Text;
using KaloZip.Core;
using KaloZip.Core.Models;

namespace KaloZip.Tests;

internal sealed class TempWorkspace : IDisposable
{
    public string Root { get; }

    public TempWorkspace()
    {
        Root = Path.Combine(Path.GetTempPath(), "KaloZipTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string PathOf(params string[] parts) => Path.Combine(new[] { Root }.Concat(parts).ToArray());

    public string WriteFile(string relativePath, string content)
    {
        var path = PathOf("src", relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    public string WriteBytes(string relativePath, byte[] content)
    {
        var path = PathOf("src", relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return path;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup of temp files.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup of temp files.
        }
    }
}

internal static class SevenZip
{
    private static readonly string[] Candidates =
    {
        System.IO.Path.Combine(AppContext.BaseDirectory, "engine", "7z.exe"),
        @"C:\Program Files\7-Zip\7z.exe",
        @"C:\Program Files (x86)\7-Zip\7z.exe",
    };

    public static string? Path => Candidates.FirstOrDefault(File.Exists);

    public static bool Available => Path is not null;

    public static (int ExitCode, string Output) Run(string arguments, string? workingDirectory = null)
    {
        var exe = Path ?? throw new InvalidOperationException("7z.exe not found");
        var info = new ProcessStartInfo(exe, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = workingDirectory ?? Environment.CurrentDirectory,
        };

        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit(120_000);
        return (process.ExitCode, output);
    }
}

internal sealed class SyncProgress<T> : IProgress<T>
{
    private readonly Action<T> _handler;

    public SyncProgress(Action<T> handler) => _handler = handler;

    public void Report(T value) => _handler(value);
}

/// <summary>Marks a test that needs the local 7-Zip install for cross-checks.</summary>
public sealed class SevenZipFactAttribute : FactAttribute
{
    public SevenZipFactAttribute()
    {
        if (!SevenZip.Available)
        {
            Skip = "7z.exe isn't installed on this machine.";
        }
    }
}
