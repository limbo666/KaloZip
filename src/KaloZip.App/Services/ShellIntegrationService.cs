using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using KaloZip.Core;
using Microsoft.Win32;

namespace KaloZip.App.Services;

/// <summary>Describes a selectable archive file icon (program icon stays kalozip.ico).</summary>
public sealed record ArchiveIconOption(string Key, string Label, string PreviewUri, string? EmbeddedIcoName);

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

    private const uint ShcneAssocChanged = 0x08000000;
    private const uint ShcnfIdList = 0x0000;

    private static readonly string[] AssociatedExtensions =
    {
        ".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".cab", ".iso", ".001",
    };

    public static IReadOnlyList<ArchiveIconOption> ArchiveIconChoices { get; } =
    [
        new("berry", "Berry", "/Assets/ArchiveIcons/archive-berry.png", "archive-berry.ico"),
        new("red", "Red", "/Assets/ArchiveIcons/archive-red.png", "archive-red.ico"),
        new("graphite", "Graphite", "/Assets/ArchiveIcons/archive-graphite.png", "archive-graphite.ico"),
        new("azure", "Azure", "/Assets/ArchiveIcons/archive-azure.png", "archive-azure.ico"),
        new("sage", "Sage", "/Assets/ArchiveIcons/archive-sage.png", "archive-sage.ico"),
        new("taupe", "Taupe", "/Assets/ArchiveIcons/archive-taupe.png", "archive-taupe.ico"),
        new("cobalt", "Cobalt", "/Assets/ArchiveIcons/archive-cobalt.png", "archive-cobalt.ico"),
    ];

    private static string ExePath => Environment.ProcessPath
                                     ?? Path.Combine(AppContext.BaseDirectory, "KaloZip.App.exe");

    private static string ShellExtDllPath =>
        Path.Combine(Path.GetDirectoryName(ExePath) ?? AppContext.BaseDirectory, "KaloZipShellExt.dll");

    private static string IconsCacheDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KaloZip", "icons");

    private static string ShellExtCacheRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KaloZip", "shellext");

    private static string ExpectedStagedShellExtPath
    {
        get
        {
            var safeVersion = SanitizePathSegment(ProductInfo.Version, "current");
            return Path.Combine(ShellExtCacheRoot, safeVersion, "KaloZipShellExt.dll");
        }
    }

    /// <summary>Ensures an archive icon key always matches an allow-listed built-in icon.</summary>
    public static string SanitizeArchiveIconKey(string? key) =>
        ArchiveIconChoices.Any(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase))
            ? ArchiveIconChoices.First(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase)).Key
            : "berry";

    public static bool IsOpenWithEnabled => SubKeyExists($@"Software\Classes\SystemFileAssociations\.zip\{ArchiveMenuSubKey}");

    public static bool IsExtractHereEnabled => SubKeyExists($@"Software\Classes\SystemFileAssociations\.zip\{ArchiveExtractHereSubKey}");

    public static bool IsExtractToEnabled => SubKeyExists($@"Software\Classes\SystemFileAssociations\.zip\{ArchiveExtractSubKey}");

    public static bool IsAddToArchiveEnabled => SubKeyExists($@"{FolderCascadeKey}\shell\01_Add");

    public static bool IsQuickZipEnabled => SubKeyExists($@"{FolderCascadeKey}\shell\02_QuickZip");

    public static bool IsDragDropExtractEnabled => SubKeyExists(DropHandlerClsidKey);

    public static bool IsContextMenuEnabled =>
        IsOpenWithEnabled || IsExtractHereEnabled || IsExtractToEnabled || IsAddToArchiveEnabled || IsQuickZipEnabled || IsDragDropExtractEnabled;

    public static bool AreFileAssociationsEnabled => SubKeyExists(ProgIdKey);

    /// <summary>
    /// Portable self-healing: if the user enabled Explorer integration or file associations
    /// and later moved the KaloZip folder, silently rewrites any stale HKCU paths to match
    /// the current executable location (and restores the chosen archive icon file if missing).
    /// </summary>
    public static void RefreshRegisteredPaths(string? archiveIconKey = null)
    {
        try
        {
            var expectedPrefix = $"\"{ExePath}\"";
            var openWith = IsOpenWithEnabled;
            var extractHere = IsExtractHereEnabled;
            var extractTo = IsExtractToEnabled;
            var addToArchive = IsAddToArchiveEnabled;
            var quickZip = IsQuickZipEnabled;
            var dragDrop = IsDragDropExtractEnabled;

            if (openWith || extractHere || extractTo || addToArchive || quickZip || dragDrop)
            {
                var needsRefresh = false;

                if (addToArchive && !CommandStartsWith($@"{FolderCascadeKey}\shell\01_Add\command", expectedPrefix))
                {
                    needsRefresh = true;
                }

                if (quickZip && !CommandStartsWith($@"{FolderCascadeKey}\shell\02_QuickZip\command", expectedPrefix))
                {
                    needsRefresh = true;
                }

                if (openWith && !CommandStartsWith($@"Software\Classes\SystemFileAssociations\.zip\{ArchiveMenuSubKey}\command", expectedPrefix))
                {
                    needsRefresh = true;
                }

                if (extractHere && !CommandStartsWith($@"Software\Classes\SystemFileAssociations\.zip\{ArchiveExtractHereSubKey}\command", expectedPrefix))
                {
                    needsRefresh = true;
                }

                if (extractTo && !CommandStartsWith($@"Software\Classes\SystemFileAssociations\.zip\{ArchiveExtractSubKey}\command", expectedPrefix))
                {
                    needsRefresh = true;
                }

                if (dragDrop && File.Exists(ShellExtDllPath))
                {
                    var expectedDll = ExpectedStagedShellExtPath;
                    using var clsidKey = Registry.CurrentUser.OpenSubKey(DropHandlerClsidKey);
                    var currentAppExe = clsidKey?.GetValue("AppExePath") as string;
                    using var inproc = Registry.CurrentUser.OpenSubKey($@"{DropHandlerClsidKey}\InprocServer32");
                    var currentDll = inproc?.GetValue(null) as string;
                    if (!string.Equals(currentDll, expectedDll, StringComparison.OrdinalIgnoreCase) ||
                        !File.Exists(expectedDll) ||
                        !string.Equals(currentAppExe, ExePath, StringComparison.OrdinalIgnoreCase))
                    {
                        needsRefresh = true;
                    }
                    else
                    {
                        CleanupOldStagedShellExtDlls(Path.GetDirectoryName(expectedDll));
                    }
                }

                if (needsRefresh)
                {
                    ApplyContextMenu(openWith, extractHere, extractTo, addToArchive, quickZip, dragDrop);
                }
            }

            if (AreFileAssociationsEnabled)
            {
                var safeIconKey = SanitizeArchiveIconKey(archiveIconKey);
                var expectedIcon = ResolveDefaultIconValue(safeIconKey, ExePath);
                var cmdOk = CommandStartsWith($@"{ProgIdKey}\shell\open\command", expectedPrefix);
                using var iconKey = Registry.CurrentUser.OpenSubKey($@"{ProgIdKey}\DefaultIcon");
                var iconOk = string.Equals(iconKey?.GetValue(null) as string, expectedIcon, StringComparison.OrdinalIgnoreCase);

                if (!cmdOk || !iconOk)
                {
                    SetFileAssociations(true, safeIconKey);
                }
            }
        }
        catch
        {
            // Never block application startup on registry inspection/repair.
        }
    }

    public static void SetContextMenu(bool enabled) =>
        ApplyContextMenu(enabled, enabled, enabled, enabled, enabled, enabled);

    /// <summary>
    /// Independently registers or cleanly removes each KaloZip Windows Explorer context menu item.
    /// Never leaves behind empty submenus or orphaned COM entries.
    /// </summary>
    public static void ApplyContextMenu(
        bool openWith,
        bool extractHere,
        bool extractTo,
        bool addToArchive,
        bool quickZip,
        bool dragDropExtract)
    {
        try
        {
            // Always clean up legacy wildcard keys and reset our own keys safely.
            Registry.CurrentUser.DeleteSubKeyTree(LegacyFileMenuKey, throwOnMissingSubKey: false);
            Registry.CurrentUser.DeleteSubKeyTree(LegacyFolderMenuKey, throwOnMissingSubKey: false);
            Registry.CurrentUser.DeleteSubKeyTree(FileCascadeKey, throwOnMissingSubKey: false);
            Registry.CurrentUser.DeleteSubKeyTree(FolderCascadeKey, throwOnMissingSubKey: false);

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

            var exe = ExePath;

            // WinRAR-style cascading "KaloZip" submenu (only registered if at least one sub-item is checked).
            if (addToArchive || quickZip)
            {
                RegisterCompressCascade(FolderCascadeKey, exe, addToArchive, quickZip);
                RegisterCompressCascade(FileCascadeKey, exe, addToArchive, quickZip);
            }

            // Native COM right-drag extraction handler (staged to %LocalAppData% so portable folders stay unlocked).
            if (dragDropExtract && File.Exists(ShellExtDllPath))
            {
                var stagedDll = StageShellExtDll();
                if (stagedDll is not null)
                {
                    using var clsid = Registry.CurrentUser.CreateSubKey(DropHandlerClsidKey);
                    clsid.SetValue(null, "KaloZip Drag & Drop Extract Handler");
                    clsid.SetValue("AppExePath", exe);
                    using (var inproc = clsid.CreateSubKey("InprocServer32"))
                    {
                        inproc.SetValue(null, stagedDll);
                        inproc.SetValue("ThreadingModel", "Apartment");
                    }

                    foreach (var keyPath in new[] { DropHandlerDirKey, DropHandlerFolderKey, DropHandlerBgKey })
                    {
                        using var handlerKey = Registry.CurrentUser.CreateSubKey(keyPath);
                        handlerKey.SetValue(null, DropHandlerClsid);
                    }

                    CleanupOldStagedShellExtDlls(Path.GetDirectoryName(stagedDll));
                }
            }
            else if (!dragDropExtract)
            {
                CleanupOldStagedShellExtDlls(null);
            }

            // Archive file context menu entries.
            if (openWith || extractHere || extractTo)
            {
                foreach (var ext in AssociatedExtensions)
                {
                    if (openWith)
                    {
                        using var extKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\SystemFileAssociations\{ext}\{ArchiveMenuSubKey}");
                        extKey.SetValue(null, "Open with KaloZip");
                        extKey.SetValue("Icon", $"\"{exe}\",0");
                        using var cmd = extKey.CreateSubKey("command");
                        cmd.SetValue(null, $"\"{exe}\" \"%1\"");
                    }

                    if (extractHere)
                    {
                        using var extractHereKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\SystemFileAssociations\{ext}\{ArchiveExtractHereSubKey}");
                        extractHereKey.SetValue(null, "Extract here (KaloZip)");
                        extractHereKey.SetValue("Icon", $"\"{exe}\",0");
                        using var cmd = extractHereKey.CreateSubKey("command");
                        cmd.SetValue(null, $"\"{exe}\" --extract-here \"%1\"");
                    }

                    if (extractTo)
                    {
                        using var extractKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\SystemFileAssociations\{ext}\{ArchiveExtractSubKey}");
                        extractKey.SetValue(null, "Extract to… (KaloZip)");
                        extractKey.SetValue("Icon", $"\"{exe}\",0");
                        using var cmd = extractKey.CreateSubKey("command");
                        cmd.SetValue(null, $"\"{exe}\" --extract \"%1\"");
                    }
                }
            }

            NotifyShellChanged();
        }
        catch
        {
            // Never crash on restricted registry environments.
        }
    }

    private static void RegisterCompressCascade(string rootKeyPath, string exe, bool addToArchive, bool quickZip)
    {
        using var root = Registry.CurrentUser.CreateSubKey(rootKeyPath);
        root.SetValue("MUIVerb", "KaloZip");
        root.SetValue("Icon", $"\"{exe}\",0");
        root.SetValue("SubCommands", string.Empty);

        if (addToArchive)
        {
            using var add = root.CreateSubKey(@"shell\01_Add");
            add.SetValue("MUIVerb", "Add to archive…");
            add.SetValue("Icon", $"\"{exe}\",0");
            using var cmd = add.CreateSubKey("command");
            cmd.SetValue(null, $"\"{exe}\" --add \"%1\"");
        }

        if (quickZip)
        {
            using var quick = root.CreateSubKey(@"shell\02_QuickZip");
            quick.SetValue("MUIVerb", "Add to ZIP (instant)");
            quick.SetValue("Icon", $"\"{exe}\",0");
            using var cmd = quick.CreateSubKey("command");
            cmd.SetValue(null, $"\"{exe}\" --quick-zip \"%1\"");
        }
    }

    public static void SetFileAssociations(bool enabled, string? archiveIconKey = null)
    {
        try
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
                NotifyShellChanged();
                return;
            }

            var exe = ExePath;
            var iconValue = ResolveDefaultIconValue(SanitizeArchiveIconKey(archiveIconKey), exe);
            using (var progKey = Registry.CurrentUser.CreateSubKey(ProgIdKey))
            {
                progKey.SetValue(null, "KaloZip Archive");
                using (var iconKey = progKey.CreateSubKey("DefaultIcon"))
                {
                    iconKey.SetValue(null, iconValue);
                }

                using var cmdKey = progKey.CreateSubKey(@"shell\open\command");
                cmdKey.SetValue(null, $"\"{exe}\" \"%1\"");
            }

            foreach (var ext in AssociatedExtensions)
            {
                using var extKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ext}");
                extKey.SetValue(null, ProgId);
            }

            NotifyShellChanged();
        }
        catch
        {
            // Never crash on restricted registry environments.
        }
    }

    /// <summary>
    /// Extracts the chosen embedded archive .ico to %LocalAppData%\KaloZip\icons\ so Explorer
    /// can always read it reliably (even if KaloZip is moved or run portably).
    /// Returns the DefaultIcon registry value string.
    /// </summary>
    private static string ResolveDefaultIconValue(string safeKey, string exePath)
    {
        var option = ArchiveIconChoices.FirstOrDefault(c => string.Equals(c.Key, safeKey, StringComparison.OrdinalIgnoreCase));
        if (option?.EmbeddedIcoName is null)
        {
            return $"\"{exePath}\",0";
        }

        try
        {
            var dir = IconsCacheDirectory;
            Directory.CreateDirectory(dir);
            var targetPath = Path.Combine(dir, option.EmbeddedIcoName);

            if (!File.Exists(targetPath))
            {
                var asm = typeof(ShellIntegrationService).Assembly;
                var resourceName = asm.GetManifestResourceNames()
                    .FirstOrDefault(n => n.EndsWith($".{option.EmbeddedIcoName}", StringComparison.OrdinalIgnoreCase));
                if (resourceName is null)
                {
                    return $"\"{exePath}\",0";
                }

                using var stream = asm.GetManifestResourceStream(resourceName);
                if (stream is null)
                {
                    return $"\"{exePath}\",0";
                }

                using var output = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.Read);
                stream.CopyTo(output);
            }

            return $"\"{targetPath}\",0";
        }
        catch
        {
            return $"\"{exePath}\",0";
        }
    }

    /// <summary>
    /// Copies KaloZipShellExt.dll into a versioned per-user folder under %LocalAppData%\KaloZip\shellext\&lt;version&gt;\
    /// so Windows Explorer never locks the user's portable folder, USB drive, or installation directory.
    /// </summary>
    private static string? StageShellExtDll()
    {
        var sourcePath = ShellExtDllPath;
        if (!File.Exists(sourcePath))
        {
            return null;
        }

        var targetPath = ExpectedStagedShellExtPath;
        try
        {
            var targetDir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(targetDir))
            {
                Directory.CreateDirectory(targetDir);
            }

            var srcInfo = new FileInfo(sourcePath);
            var needsCopy = !File.Exists(targetPath);
            if (!needsCopy)
            {
                var dstInfo = new FileInfo(targetPath);
                needsCopy = srcInfo.Length != dstInfo.Length || srcInfo.LastWriteTimeUtc > dstInfo.LastWriteTimeUtc;
            }

            if (needsCopy)
            {
                try
                {
                    File.Copy(sourcePath, targetPath, overwrite: true);
                }
                catch (IOException) when (File.Exists(targetPath))
                {
                    // Already loaded by Explorer for this version — keep using the staged copy safely.
                }
            }

            return targetPath;
        }
        catch
        {
            return sourcePath;
        }
    }

    private static void CleanupOldStagedShellExtDlls(string? keepDirectory)
    {
        try
        {
            if (!Directory.Exists(ShellExtCacheRoot))
            {
                return;
            }

            foreach (var dir in Directory.GetDirectories(ShellExtCacheRoot))
            {
                if (keepDirectory is not null && string.Equals(dir, keepDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    Directory.Delete(dir, recursive: true);
                }
                catch
                {
                    // Still locked by Explorer — will be removed automatically on a future startup.
                }
            }
        }
        catch
        {
        }
    }

    private static string SanitizePathSegment(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        var cleaned = new string(raw.Where(ch => char.IsLetterOrDigit(ch) || ch is '.' or '_' or '-').ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? fallback : cleaned;
    }

    private static bool SubKeyExists(string path)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        return key is not null;
    }

    private static bool CommandStartsWith(string path, string expectedPrefix)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        var current = key?.GetValue(null) as string;
        return !string.IsNullOrEmpty(current) && current.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase);
    }

    private static void NotifyShellChanged()
    {
        try
        {
            SHChangeNotify(ShcneAssocChanged, ShcnfIdList, IntPtr.Zero, IntPtr.Zero);
        }
        catch
        {
        }
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
}
