using System.IO;
using Microsoft.Win32;

namespace KaloZip.App.Services;

/// <summary>
/// Opt-in, per-user (HKCU) Windows Explorer context menu and archive file association
/// manager. Never requires administrator privileges and cleanly removes every key it creates.
/// </summary>
public static class ShellIntegrationService
{
    private const string LegacyFileMenuKey = @"Software\Classes\*\shell\KaloZip";
    private const string LegacyFolderMenuKey = @"Software\Classes\Directory\shell\KaloZip";
    private const string ArchiveMenuSubKey = @"shell\KaloZip";
    private const string ArchiveExtractSubKey = @"shell\KaloZipExtract";
    private const string ProgId = "KaloZip.Archive";
    private const string ProgIdKey = @"Software\Classes\" + ProgId;

    private static readonly string[] AssociatedExtensions =
    {
        ".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".cab", ".iso", ".001",
    };

    private static string ExePath => Environment.ProcessPath
                                     ?? Path.Combine(AppContext.BaseDirectory, "KaloZip.App.exe");

    public static bool IsContextMenuEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\SystemFileAssociations\.zip\{ArchiveMenuSubKey}");
            return key is not null;
        }
    }

    public static bool AreFileAssociationsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(ProgIdKey);
            return key is not null;
        }
    }

    public static void SetContextMenu(bool enabled)
    {
        // Always clean up legacy wildcard file/folder keys so "Open folder in KaloZip" is removed.
        Registry.CurrentUser.DeleteSubKeyTree(LegacyFileMenuKey, throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree(LegacyFolderMenuKey, throwOnMissingSubKey: false);

        if (!enabled)
        {
            foreach (var ext in AssociatedExtensions)
            {
                Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\SystemFileAssociations\{ext}\{ArchiveMenuSubKey}", throwOnMissingSubKey: false);
                Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\SystemFileAssociations\{ext}\{ArchiveExtractSubKey}", throwOnMissingSubKey: false);
            }

            return;
        }

        var exe = ExePath;
        foreach (var ext in AssociatedExtensions)
        {
            using (var extKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\SystemFileAssociations\{ext}\{ArchiveMenuSubKey}"))
            {
                extKey.SetValue(null, "Open with KaloZip");
                extKey.SetValue("Icon", $"\"{exe}\",0");
                using var cmd = extKey.CreateSubKey("command");
                cmd.SetValue(null, $"\"{exe}\" \"%1\"");
            }

            using (var extractKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\SystemFileAssociations\{ext}\{ArchiveExtractSubKey}"))
            {
                extractKey.SetValue(null, "Extract to… (KaloZip)");
                extractKey.SetValue("Icon", $"\"{exe}\",0");
                using var cmd = extractKey.CreateSubKey("command");
                cmd.SetValue(null, $"\"{exe}\" --extract \"%1\"");
            }
        }
    }

    public static void SetFileAssociations(bool enabled)
    {
        if (!enabled)
        {
            foreach (var ext in AssociatedExtensions)
            {
                using var extKey = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ext}", writable: true);
                if (extKey?.GetValue(null) as string == ProgId)
                {
                    extKey.DeleteValue(string.Empty, throwOnMissingValue: false);
                }
            }

            Registry.CurrentUser.DeleteSubKeyTree(ProgIdKey, throwOnMissingSubKey: false);
            return;
        }

        var exe = ExePath;
        using (var progKey = Registry.CurrentUser.CreateSubKey(ProgIdKey))
        {
            progKey.SetValue(null, "KaloZip Archive");
            using (var iconKey = progKey.CreateSubKey("DefaultIcon"))
            {
                iconKey.SetValue(null, $"\"{exe}\",0");
            }

            using var cmdKey = progKey.CreateSubKey(@"shell\open\command");
            cmdKey.SetValue(null, $"\"{exe}\" \"%1\"");
        }

        foreach (var ext in AssociatedExtensions)
        {
            using var extKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ext}");
            extKey.SetValue(null, ProgId);
        }
    }
}
