using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using KaloZip.Core;

namespace KaloZip.App.Services;

/// <summary>
/// Optional, bounded rolling session log stored in %LocalAppData%\KaloZip\logs\.
/// Rotates across runs (max 3 files, 512 KB each) so it never bloats the disk.
/// Every I/O operation is sanitized: if the log cannot be created or written,
/// logging disables itself silently without disrupting the user.
/// </summary>
public static class SessionLogService
{
    private const int MaxBytesPerFile = 512 * 1024;
    private const int MaxRotatedFiles = 2; // session.log + session.1.log + session.2.log = 3 files total.

    private static readonly object Sync = new();
    private static bool _enabled;
    private static bool _available = true;
    private static bool _initialized;

    public static string LogDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KaloZip", "logs");

    public static string CurrentLogPath => Path.Combine(LogDirectory, "session.log");

    public static bool IsEnabled => _enabled && _available;

    public static bool HasLogFile
    {
        get
        {
            try
            {
                return File.Exists(CurrentLogPath);
            }
            catch
            {
                return false;
            }
        }
    }

    public static void Initialize(bool enabled)
    {
        lock (Sync)
        {
            _enabled = enabled;
            if (!enabled)
            {
                _initialized = true;
                return;
            }

            try
            {
                Directory.CreateDirectory(LogDirectory);
                RotateFiles();

                var header = $"[{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}] Session started | {ProductInfo.FullTitle}{Environment.NewLine}";
                File.WriteAllText(CurrentLogPath, header, Encoding.UTF8);
                _available = true;
                _initialized = true;
            }
            catch
            {
                // Sanitized fallback: disable logging silently if disk/permissions prevent writing.
                _available = false;
                _initialized = true;
            }
        }
    }

    public static void SetEnabled(bool enabled)
    {
        lock (Sync)
        {
            if (enabled && !_initialized)
            {
                Initialize(true);
                return;
            }

            _enabled = enabled;
            if (enabled && !HasLogFile)
            {
                Initialize(true);
            }
            else if (enabled && _available)
            {
                WriteUnlocked("Session log", "Enabled by user");
            }
        }
    }

    public static void Write(string action, string result)
    {
        if (!_enabled || !_available)
        {
            return;
        }

        lock (Sync)
        {
            WriteUnlocked(action, result);
        }
    }

    public static bool TryOpenLog()
    {
        try
        {
            if (!File.Exists(CurrentLogPath))
            {
                return false;
            }

            Process.Start(new ProcessStartInfo(CurrentLogPath) { UseShellExecute = true });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void WriteUnlocked(string action, string result)
    {
        if (!_enabled || !_available)
        {
            return;
        }

        try
        {
            if (File.Exists(CurrentLogPath) && new FileInfo(CurrentLogPath).Length >= MaxBytesPerFile)
            {
                RotateFiles();
            }

            var safeAction = CleanLine(action);
            var safeResult = CleanLine(result);
            var line = $"[{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}] {safeAction} | {safeResult}{Environment.NewLine}";
            File.AppendAllText(CurrentLogPath, line, Encoding.UTF8);
        }
        catch
        {
            _available = false;
        }
    }

    private static void RotateFiles()
    {
        // Delete oldest rotated file, then shift session.1.log -> session.2.log, session.log -> session.1.log.
        var oldest = Path.Combine(LogDirectory, $"session.{MaxRotatedFiles}.log");
        TryDelete(oldest);

        for (var i = MaxRotatedFiles - 1; i >= 1; i--)
        {
            var src = Path.Combine(LogDirectory, $"session.{i}.log");
            var dst = Path.Combine(LogDirectory, $"session.{i + 1}.log");
            TryMove(src, dst);
        }

        TryMove(CurrentLogPath, Path.Combine(LogDirectory, "session.1.log"));
    }

    private static void TryMove(string src, string dst)
    {
        try
        {
            if (File.Exists(src))
            {
                File.Move(src, dst, overwrite: true);
            }
        }
        catch
        {
        }
    }

    private static void TryDelete(string path)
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
        }
    }

    private static string CleanLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "";
        }

        return text.Replace("\r", " ", StringComparison.Ordinal)
                   .Replace("\n", " ", StringComparison.Ordinal)
                   .Trim();
    }
}
