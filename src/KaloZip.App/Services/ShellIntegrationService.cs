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
    private const string FileCascadeKey = @"Software\Classes\*\shell\KaloZipMenu";
    private const string FolderCascadeKey = @"Software\Classes\Directory\shell\KaloZipMenu";
    private const string ArchiveMenuSubKey = @"shell\KaloZip";
    private const string ArchiveExtractHereSubKey = @"shell\KaloZipExtractHere";
    private const string ArchiveExtractSubKey = @"shell\KaloZipExtract";
    private const string ProgId = "KaloZip.Archive";
    private const string ProgIdKey = @"Software\Classes\" + ProgId;
    private const string DropHandlerClsid = "{B6D4E5B2-7D3A-4C9E-9A51-6E8F2C1D4A77}";
    private const string DropHandlerClsidKey = @"Software\Classes\CLSID\" + DropHandlerClsid;
    private const string DropHandlerDirKey = @"Software\Classes\Directory\shellex\DragDropHandlers\KaloZipDrop";
    private const string DropHandlerFolderKey = @"Software\Classes\Folder\shellex\DragDropHandlers\KaloZipDrop";
    private const string DropHandlerBgKey = @"Software\Classes\Directory\Background\shellex\DragDropHandlers\KaloZipDrop";

    private static readonly string[] AssociatedExtensions =
    {
        ".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".cab", ".iso", ".001",
    };

    private static string ExePath => Environment.ProcessPath
                                     ?? Path.Combine(AppContext.BaseDirectory, "KaloZip.App.exe");

    private static string ShellExtDllPath =>
        Path.Combine(Path.GetDirectoryName(ExePath) ?? AppContext.BaseDirectory, "KaloZipShellExt.dll");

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

    /// <summary>
    /// Portable self-healing: if the user enabled Explorer integration or file associations
    /// and later moved the KaloZip folder, silently rewrites any stale HKCU paths to match
    /// the current executable location. Does nothing when neither feature is opted in.
    /// </summary>
    public static void RefreshRegisteredPaths()
    {
        try
        {
            var expectedPrefix = $"\"{ExePath}\"";

            if (IsContextMenuEnabled)
            {
                using var cmdKey = Registry.CurrentUser.OpenSubKey($@"{FolderCascadeKey}\shell\01_Add\command");
                var current = cmdKey?.GetValue(null) as string;
                var dllOk = true;
                if (File.Exists(ShellExtDllPath))
                {
                    using var inproc = Registry.CurrentUser.OpenSubKey($@"{DropHandlerClsidKey}\InprocServer32");
                    dllOk = string.Equals(inproc?.GetValue(null) as string, ShellExtDllPath, StringComparison.OrdinalIgnoreCase);
                }

                if (string.IsNullOrEmpty(current) || !current.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase) || !dllOk)
                {
                    SetContextMenu(true);
                }
            }

            if (AreFileAssociationsEnabled)
            {
                using var cmdKey = Registry.CurrentUser.OpenSubKey($@"{ProgIdKey}\shell\open\command");
                var current = cmdKey?.GetValue(null) as string;
                if (string.IsNullOrEmpty(current) || !current.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    SetFileAssociations(true);
                }
            }
        }
        catch
        {
            // Never block application startup on registry inspection/repair.
        }
    }

    public static void SetContextMenu(bool enabled)
    {
        // Always clean up legacy wildcard file/folder keys.
        Registry.CurrentUser.DeleteSubKeyTree(LegacyFileMenuKey, throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree(LegacyFolderMenuKey, throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree(FileCascadeKey, throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree(FolderCascadeKey, throwOnMissingSubKey: false);

        if (!enabled)
        {
            foreach (var ext in AssociatedExtensions)
            {
                Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\SystemFileAssociations\{ext}\{ArchiveMenuSubKey}", throwOnMissingSubKey: false);
                Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\SystemFileAssociations\{ext}\{ArchiveExtractHereSubKey}", throwOnMissingSubKey: false);
                Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\SystemFileAssociations\{ext}\{ArchiveExtractSubKey}", throwOnMissingSubKey: false);
            }

            Registry.CurrentUser.DeleteSubKeyTree(DropHandlerDirKey, throwOnMissingSubKey: false);
            Registry.CurrentUser.DeleteSubKeyTree(DropHandlerFolderKey, throwOnMissingSubKey: false);
            Registry.CurrentUser.DeleteSubKeyTree(DropHandlerBgKey, throwOnMissingSubKey: false);
            Registry.CurrentUser.DeleteSubKeyTree(DropHandlerClsidKey, throwOnMissingSubKey: false);
            return;
        }

        var exe = ExePath;

        // WinRAR-style cascading "KaloZip" submenu on folders and files (no email items).
        RegisterCompressCascade(FolderCascadeKey, exe);
        RegisterCompressCascade(FileCascadeKey, exe);

        // Register native COM right-click Drag & Drop handler (if KaloZipShellExt.dll is present beside the exe).
        if (File.Exists(ShellExtDllPath))
        {
            using var clsid = Registry.CurrentUser.CreateSubKey(DropHandlerClsidKey);
            clsid.SetValue(null, "KaloZip Drag & Drop Extract Handler");
            using (var inproc = clsid.CreateSubKey("InprocServer32"))
            {
                inproc.SetValue(null, ShellExtDllPath);
                inproc.SetValue("ThreadingModel", "Apartment");
            }

            foreach (var keyPath in new[] { DropHandlerDirKey, DropHandlerFolderKey, DropHandlerBgKey })
            {
                using var handlerKey = Registry.CurrentUser.CreateSubKey(keyPath);
                handlerKey.SetValue(null, DropHandlerClsid);
            }
        }

        foreach (var ext in AssociatedExtensions)
        {
            using (var extKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\SystemFileAssociations\{ext}\{ArchiveMenuSubKey}"))
            {
                extKey.SetValue(null, "Open with KaloZip");
                extKey.SetValue("Icon", $"\"{exe}\",0");
                using var cmd = extKey.CreateSubKey("command");
                cmd.SetValue(null, $"\"{exe}\" \"%1\"");
            }

            using (var extractHereKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\SystemFileAssociations\{ext}\{ArchiveExtractHereSubKey}"))
            {
                extractHereKey.SetValue(null, "Extract here (KaloZip)");
                extractHereKey.SetValue("Icon", $"\"{exe}\",0");
                using var cmd = extractHereKey.CreateSubKey("command");
                cmd.SetValue(null, $"\"{exe}\" --extract-here \"%1\"");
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

    private static void RegisterCompressCascade(string rootKeyPath, string exe)
    {
        using var root = Registry.CurrentUser.CreateSubKey(rootKeyPath);
        root.SetValue("MUIVerb", "KaloZip");
        root.SetValue("Icon", $"\"{exe}\",0");
        root.SetValue("SubCommands", string.Empty);

        using (var add = root.CreateSubKey(@"shell\01_Add"))
        {
            add.SetValue("MUIVerb", "Add to archive…");
            add.SetValue("Icon", $"\"{exe}\",0");
            using var cmd = add.CreateSubKey("command");
            cmd.SetValue(null, $"\"{exe}\" --add \"%1\"");
        }

        using (var quick = root.CreateSubKey(@"shell\02_QuickZip"))
        {
            quick.SetValue("MUIVerb", "Add to ZIP (instant)");
            quick.SetValue("Icon", $"\"{exe}\",0");
            using var cmd = quick.CreateSubKey("command");
            cmd.SetValue(null, $"\"{exe}\" --quick-zip \"%1\"");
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
