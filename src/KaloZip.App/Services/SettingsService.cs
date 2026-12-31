using System.IO;
using System.Text.Json;

namespace KaloZip.App.Services;

/// <summary>User settings persisted to %AppData%\KaloZip\settings.json.</summary>
public sealed class AppSettings
{
    public string Theme { get; set; } = "Light";

    public string DefaultCompression { get; set; } = "Normal";

    public string DefaultFormat { get; set; } = "Zip";

    public bool OpenFolderAfterExtract { get; set; } = true;

    public bool ConfirmBeforeDelete { get; set; } = true;

    /// <summary>When true, Explorer "Add to ZIP (instant)" opens the finished archive in KaloZip.</summary>
    public bool OpenAfterQuickZip { get; set; }

    /// <summary>When true, hides informational success popups after creating archives or SFX files.</summary>
    public bool MuteSuccessMessages { get; set; }

    /// <summary>When true, keeps a bounded rolling session log in %LocalAppData%\KaloZip\logs\.</summary>
    public bool EnableSessionLog { get; set; } = true;

    /// <summary>Key of the icon used for associated archive files (program icon stays kalozip.ico).</summary>
    public string ArchiveIcon { get; set; } = "berry";

    /// <summary>When true, Browse toolbar uses double-height stacked icon buttons (HaoZip / WinRAR style).</summary>
    public bool LargeToolbarButtons { get; set; }

    /// <summary>Keys of Browse toolbar buttons hidden by the user (e.g. "Test", "View", "Comment").</summary>
    public List<string> HiddenToolbarButtons { get; set; } = new();

    public List<RecentEntry> Recent { get; set; } = new();
}

public sealed class RecentEntry
{
    public string Path { get; set; } = "";

    public DateTimeOffset OpenedAt { get; set; }
}

public sealed class SettingsService
{
    private const int MaxRecent = 10;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public string SettingsDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KaloZip");

    public string SettingsPath => Path.Combine(SettingsDirectory, "settings.json");

    public AppSettings Current { get; private set; } = new();

    public void Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                Current = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // A damaged settings file falls back to defaults instead of blocking startup.
            Current = new AppSettings();
        }

        Current.Recent ??= new List<RecentEntry>();
        Current.HiddenToolbarButtons ??= new List<string>();
        Current.Theme = ThemeService.ValidThemes.Contains(Current.Theme, StringComparer.Ordinal)
            ? Current.Theme
            : "Light";
        Current.DefaultCompression = Current.DefaultCompression is "Store" or "Fast" or "Normal" or "Maximum"
            ? Current.DefaultCompression
            : "Normal";
        Current.DefaultFormat = Current.DefaultFormat is "Zip" or "SevenZip" or "Tar" or "GZip" or "BZip2"
            ? Current.DefaultFormat
            : "Zip";
        Current.ArchiveIcon = ShellIntegrationService.SanitizeArchiveIconKey(Current.ArchiveIcon);
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsDirectory);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(Current, JsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: settings are a convenience, never a reason to crash.
        }
    }

    public void AddRecent(string path)
    {
        try
        {
            path = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return;
        }

        Current.Recent.RemoveAll(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));
        Current.Recent.Insert(0, new RecentEntry { Path = path, OpenedAt = DateTimeOffset.Now });
        if (Current.Recent.Count > MaxRecent)
        {
            Current.Recent.RemoveRange(MaxRecent, Current.Recent.Count - MaxRecent);
        }

        Save();
    }

    public void RemoveRecent(string path)
    {
        Current.Recent.RemoveAll(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));
        Save();
    }

    public void ClearRecent()
    {
        Current.Recent.Clear();
        Save();
    }
}
