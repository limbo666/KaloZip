using System.IO;

namespace KaloZip.App.Services;

/// <summary>
/// Combines multiple simultaneous Windows Explorer right-click invocations
/// (for example selecting 5 files and clicking "Add to archive…" or "Add to ZIP (instant)")
/// into a single KaloZip action with all selected paths.
/// </summary>
public static class MultiSelectBatcher
{
    private const int CollectWindowMs = 300;

    /// <summary>
    /// Registers <paramref name="path"/> for the given launch <paramref name="mode"/>
    /// (<c>--add</c> or <c>--quick-zip</c>). Returns the full deduplicated list of paths for
    /// the coordinator instance, or <c>null</c> for secondary instances that should exit.
    /// </summary>
    public static string[]? CollectOrEnqueue(string mode, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var safeMode = string.Concat(mode.Where(char.IsLetterOrDigit)).ToLowerInvariant();
        if (safeMode.Length == 0)
        {
            return [path];
        }

        var mutexName = $@"Local\KaloZip.Batch.{safeMode}";
        var lockMutexName = $@"Local\KaloZip.BatchLock.{safeMode}";
        var batchDir = Path.Combine(Path.GetTempPath(), "KaloZip", "Batch");
        var queueFile = Path.Combine(batchDir, $"{safeMode}.queue");

        using var lockMutex = new Mutex(false, lockMutexName);
        var leaderMutex = new Mutex(false, mutexName);
        var isLeader = false;

        try
        {
            isLeader = leaderMutex.WaitOne(0, false);

            // Safely append our path under the short-lived lock mutex.
            lockMutex.WaitOne(TimeSpan.FromSeconds(3));
            try
            {
                Directory.CreateDirectory(batchDir);
                File.AppendAllLines(queueFile, [path.Trim().Trim('"')]);
            }
            finally
            {
                lockMutex.ReleaseMutex();
            }

            if (!isLeader)
            {
                leaderMutex.Dispose();
                return null;
            }

            // Wait briefly so sibling Explorer processes finish appending their selected items.
            Thread.Sleep(CollectWindowMs);

            string[] collected;
            lockMutex.WaitOne(TimeSpan.FromSeconds(3));
            try
            {
                if (File.Exists(queueFile))
                {
                    collected = File.ReadAllLines(queueFile)
                        .Select(l => l.Trim().Trim('"'))
                        .Where(l => !string.IsNullOrEmpty(l) && (File.Exists(l) || Directory.Exists(l)))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToArray();
                    File.Delete(queueFile);
                }
                else
                {
                    collected = [path.Trim().Trim('"')];
                }
            }
            finally
            {
                lockMutex.ReleaseMutex();
            }

            return collected.Length > 0 ? collected : null;
        }
        catch
        {
            // Fallback: handle at least our own path so the user is never stranded.
            return [path.Trim().Trim('"')];
        }
        finally
        {
            if (isLeader)
            {
                leaderMutex.ReleaseMutex();
                leaderMutex.Dispose();
            }
        }
    }
}
