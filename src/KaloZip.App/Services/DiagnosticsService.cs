using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using KaloZip.Core;
using Microsoft.Win32;

namespace KaloZip.App.Services;

public enum DiagnosticSeverity
{
    Ok,
    Warning,
    Error,
}

public sealed record DiagnosticCheck(
    string Component,
    DiagnosticSeverity Severity,
    string StatusText,
    string Detail,
    string? Suggestion,
    bool IsRegistrationIssue = false)
{
    public string BadgeText => Severity switch
    {
        DiagnosticSeverity.Error => "ISSUE",
        DiagnosticSeverity.Warning => "WARN",
        _ => "OK",
    };

    public bool HasSuggestion => !string.IsNullOrWhiteSpace(Suggestion);

    public Brush BadgeBackground => GetBrush(Severity switch
    {
        DiagnosticSeverity.Error => "DangerSoftBrush",
        DiagnosticSeverity.Warning => "BadgeBrush",
        _ => "AccentSoftBrush",
    });

    public Brush BadgeForeground => GetBrush(Severity switch
    {
        DiagnosticSeverity.Error => "DangerBrush",
        DiagnosticSeverity.Warning => "WarningBrush",
        _ => "SuccessBrush",
    });

    private static Brush GetBrush(string key) =>
        Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
}

public sealed record DiagnosticsReport(
    IReadOnlyList<DiagnosticCheck> Checks,
    DateTimeOffset CheckedAt)
{
    public int ErrorCount => Checks.Count(c => c.Severity == DiagnosticSeverity.Error);

    public int WarningCount => Checks.Count(c => c.Severity == DiagnosticSeverity.Warning);

    public int OkCount => Checks.Count(c => c.Severity == DiagnosticSeverity.Ok);

    public bool CanRepairRegistration => Checks.Any(c => c.IsRegistrationIssue && c.Severity != DiagnosticSeverity.Ok);

    public string SummaryText
    {
        get
        {
            if (ErrorCount > 0)
            {
                return $"{ErrorCount} issue(s) and {WarningCount} warning(s) found across {Checks.Count} checks.";
            }

            if (WarningCount > 0)
            {
                return $"All required files present — {WarningCount} warning(s) to review.";
            }

            return $"All {Checks.Count} checks passed. Everything looks healthy.";
        }
    }

    public string ToPlainText()
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        sb.AppendLine(inv, $"KaloZip Diagnostics Report — {ProductInfo.FullTitle}");
        sb.AppendLine(inv, $"Checked: {CheckedAt:yyyy-MM-dd HH:mm:ss zzz}");
        sb.AppendLine(inv, $"OS: {Environment.OSVersion} | x64: {Environment.Is64BitOperatingSystem} | .NET: {Environment.Version}");
        sb.AppendLine(inv, $"App path: {AppContext.BaseDirectory}");
        sb.AppendLine(inv, $"Summary: {SummaryText}");
        sb.AppendLine();

        foreach (var check in Checks)
        {
            sb.AppendLine(inv, $"[{check.BadgeText}] {check.Component} — {check.StatusText}");
            sb.AppendLine(inv, $"    {check.Detail}");
            if (!string.IsNullOrWhiteSpace(check.Suggestion))
            {
                sb.AppendLine(inv, $"    Suggestion: {check.Suggestion}");
            }
        }

        return sb.ToString().TrimEnd();
    }
}

/// <summary>
/// On-demand, 100% local diagnostics for KaloZip's bundled libraries, engine, help file,
/// and Explorer shell integration. Suggests clear solutions when issues are detected.
/// </summary>
public static class DiagnosticsService
{
    private const string DropHandlerClsidKey = @"Software\Classes\CLSID\{B6D4E5B2-7D3A-4C9E-9A51-6E8F2C1D4A77}";
    private const string ProgIdKey = @"Software\Classes\KaloZip.Archive";

    public static DiagnosticsReport Run()
    {
        var baseDir = AppContext.BaseDirectory;
        var exePath = Environment.ProcessPath ?? Path.Combine(baseDir, "KaloZip.App.exe");
        var checks = new List<DiagnosticCheck>
        {
            CheckInstallLocation(exePath),
            CheckCoreAssembly(baseDir),
            CheckCliExecutable(baseDir),
            CheckSharpCompress(baseDir),
            CheckSevenZipEngine(baseDir),
            CheckSfxStubs(baseDir),
            CheckLicenseFile(baseDir),
            CheckShellExtension(baseDir, exePath),
            CheckArchiveContextMenus(exePath),
            CheckCompressSubmenu(exePath),
            CheckFileAssociations(exePath),
            CheckArchiveIconCache(),
            CheckSettingsFile(),
            CheckUserGuide(baseDir),
        };

        return new DiagnosticsReport(checks, DateTimeOffset.Now);
    }

    /// <summary>
    /// Safely refreshes all currently active per-user (HKCU) Explorer menus, right-drag DLL staging,
    /// AppExePath, file associations, and cached archive icon to match the running executable.
    /// </summary>
    public static void RepairRegistration()
    {
        var settings = new SettingsService();
        settings.Load();

        var openWith = ShellIntegrationService.IsOpenWithEnabled;
        var extractHere = ShellIntegrationService.IsExtractHereEnabled;
        var extractTo = ShellIntegrationService.IsExtractToEnabled;
        var addToArchive = ShellIntegrationService.IsAddToArchiveEnabled;
        var quickZip = ShellIntegrationService.IsQuickZipEnabled;
        var dragDrop = ShellIntegrationService.IsDragDropExtractEnabled;
        var assoc = ShellIntegrationService.AreFileAssociationsEnabled;

        if (openWith || extractHere || extractTo || addToArchive || quickZip || dragDrop)
        {
            ShellIntegrationService.ApplyContextMenu(openWith, extractHere, extractTo, addToArchive, quickZip, dragDrop);
        }

        if (assoc)
        {
            ShellIntegrationService.SetFileAssociations(true, settings.Current.ArchiveIcon);
        }

        SessionLogService.Write("Diagnostics repair", "Refreshed active HKCU Explorer registrations and icon cache");
    }

    private static DiagnosticCheck CheckInstallLocation(string exePath)
    {
        var actualDir = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory;
        var expectedExe = TryGetExpectedRegisteredExe();

        if (string.IsNullOrWhiteSpace(expectedExe))
        {
            return new DiagnosticCheck(
                "Program folder check",
                DiagnosticSeverity.Ok,
                "Not registered",
                $"Running from: {actualDir}\nSystem expects: (not registered — portable mode)",
                null);
        }

        var expectedDir = Path.GetDirectoryName(expectedExe) ?? expectedExe;
        if (string.Equals(
                actualDir.TrimEnd(Path.DirectorySeparatorChar),
                expectedDir.TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
        {
            return new DiagnosticCheck(
                "Program folder check",
                DiagnosticSeverity.Ok,
                "Confirmed match",
                $"Running from: {actualDir}\nSystem expects: {expectedDir}",
                null);
        }

        return new DiagnosticCheck(
            "Program folder check",
            DiagnosticSeverity.Warning,
            "Folder mismatch",
            $"Running from: {actualDir}\nSystem expects: {expectedDir}",
            "Click 'Fix registration' above to point Windows Explorer to this folder.",
            IsRegistrationIssue: true);
    }

    private static string? TryGetExpectedRegisteredExe()
    {
        try
        {
            using var clsid = Registry.CurrentUser.OpenSubKey(DropHandlerClsidKey);
            var appExe = clsid?.GetValue("AppExePath") as string;
            if (!string.IsNullOrWhiteSpace(appExe))
            {
                return appExe.Trim().Trim('"');
            }

            foreach (var cmdKeyPath in new[]
                     {
                         $@"{ProgIdKey}\shell\open\command",
                         @"Software\Classes\Directory\shell\KaloZipMenu\shell\01_Add\command",
                         @"Software\Classes\SystemFileAssociations\.zip\shell\KaloZip\command",
                         @"Software\Classes\SystemFileAssociations\.zip\shell\KaloZipExtractHere\command",
                     })
            {
                using var cmdKey = Registry.CurrentUser.OpenSubKey(cmdKeyPath);
                var raw = cmdKey?.GetValue(null) as string;
                var parsed = ExtractExeFromCommand(raw);
                if (!string.IsNullOrWhiteSpace(parsed))
                {
                    return parsed;
                }
            }
        }
        catch
        {
        }

        return null;
    }

    private static string? ExtractExeFromCommand(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return null;
        }

        var trimmed = command.Trim();
        if (trimmed.StartsWith('"'))
        {
            var endQuote = trimmed.IndexOf('"', 1);
            return endQuote > 1 ? trimmed[1..endQuote] : null;
        }

        var firstSpace = trimmed.IndexOf(' ');
        return firstSpace > 0 ? trimmed[..firstSpace] : trimmed;
    }

    private static DiagnosticCheck CheckCoreAssembly(string baseDir)
    {
        var corePath = Path.Combine(baseDir, "KaloZip.Core.dll");
        if (!File.Exists(corePath))
        {
            return new DiagnosticCheck(
                "KaloZip.Core.dll",
                DiagnosticSeverity.Error,
                "Missing",
                "Core library was not found beside KaloZip.App.exe.",
                "Reinstall KaloZip or extract a complete portable package.");
        }

        var coreVer = GetCleanFileVersion(corePath);
        var expected = ProductInfo.Version;
        if (!VersionsMatch(coreVer, expected))
        {
            return new DiagnosticCheck(
                "KaloZip.Core.dll",
                DiagnosticSeverity.Warning,
                $"v{coreVer ?? "unknown"} (expected v{expected})",
                "Version does not match KaloZip.App.exe.",
                "Copy all files from the same release package so app and core versions match.");
        }

        return new DiagnosticCheck(
            "KaloZip.Core.dll",
            DiagnosticSeverity.Ok,
            $"v{coreVer}",
            "Matches the running application version.",
            null);
    }

    private static DiagnosticCheck CheckCliExecutable(string baseDir)
    {
        var cliExe = Path.Combine(baseDir, "KaloZip.Cli.exe");
        var cliDll = Path.Combine(baseDir, "KaloZip.Cli.dll");
        if (!File.Exists(cliExe) || !File.Exists(cliDll))
        {
            return new DiagnosticCheck(
                "CLI tool (KaloZip.Cli)",
                DiagnosticSeverity.Warning,
                "Not found",
                "Command-line executable or DLL is missing beside KaloZip.App.exe.",
                "The GUI still works normally. Extract the full package if you need KaloZip.Cli.exe.");
        }

        var cliVer = GetCleanFileVersion(cliDll);
        var expected = ProductInfo.Version;
        if (!VersionsMatch(cliVer, expected))
        {
            return new DiagnosticCheck(
                "CLI tool (KaloZip.Cli)",
                DiagnosticSeverity.Warning,
                $"v{cliVer ?? "unknown"} (expected v{expected})",
                "CLI version does not match the desktop app.",
                "Update KaloZip.Cli files from the same release package.");
        }

        return new DiagnosticCheck(
            "CLI tool (KaloZip.Cli)",
            DiagnosticSeverity.Ok,
            $"v{cliVer}",
            "Present and matches KaloZip.App.exe.",
            null);
    }

    private static DiagnosticCheck CheckSharpCompress(string baseDir)
    {
        var path = Path.Combine(baseDir, "SharpCompress.dll");
        if (!File.Exists(path))
        {
            return new DiagnosticCheck(
                "SharpCompress.dll",
                DiagnosticSeverity.Error,
                "Missing",
                "Built-in ZIP/TAR/GZ/BZ2 library is missing.",
                "Reinstall KaloZip or extract a complete portable release.");
        }

        var ver = GetCleanFileVersion(path) ?? TryGetAssemblyVersion(path) ?? "unknown";
        return new DiagnosticCheck(
            "SharpCompress.dll",
            DiagnosticSeverity.Ok,
            $"v{ver}",
            "MIT-licensed compression library loaded.",
            null);
    }

    private static DiagnosticCheck CheckSevenZipEngine(string baseDir)
    {
        var exe = Path.Combine(baseDir, "engine", "7z.exe");
        var dll = Path.Combine(baseDir, "engine", "7z.dll");
        var hasExe = File.Exists(exe);
        var hasDll = File.Exists(dll);

        if (!hasExe || !hasDll)
        {
            var missing = !hasExe && !hasDll ? "7z.exe and 7z.dll" : !hasExe ? "7z.exe" : "7z.dll";
            return new DiagnosticCheck(
                "7-Zip Engine (engine\\)",
                DiagnosticSeverity.Error,
                $"Missing {missing}",
                "Required for 7Z, RAR, ISO, encrypted ZIP, and benchmark features.",
                "Restore engine\\7z.exe and engine\\7z.dll from the KaloZip release package.");
        }

        var exeVer = GetRawFileVersion(exe);
        var dllVer = GetRawFileVersion(dll);
        if (!string.IsNullOrEmpty(exeVer) && !string.IsNullOrEmpty(dllVer) &&
            !string.Equals(exeVer, dllVer, StringComparison.OrdinalIgnoreCase))
        {
            return new DiagnosticCheck(
                "7-Zip Engine (engine\\)",
                DiagnosticSeverity.Warning,
                $"Mismatch ({exeVer} vs {dllVer})",
                $"7z.exe is {exeVer} while 7z.dll is {dllVer}.",
                "Replace both files in engine\\ from the same 7-Zip version to avoid errors.");
        }

        return new DiagnosticCheck(
            "7-Zip Engine (engine\\)",
            DiagnosticSeverity.Ok,
            exeVer ?? dllVer ?? "Present",
            "Both 7z.exe and 7z.dll exist and match.",
            null);
    }

    private static DiagnosticCheck CheckSfxStubs(string baseDir)
    {
        var gui = Path.Combine(baseDir, "engine", "7z.sfx");
        var con = Path.Combine(baseDir, "engine", "7zCon.sfx");
        var hasGui = File.Exists(gui);
        var hasCon = File.Exists(con);

        if (!hasGui)
        {
            return new DiagnosticCheck(
                "SFX stubs (engine\\)",
                DiagnosticSeverity.Warning,
                "7z.sfx missing",
                "Self-extracting (.exe) creation needs engine\\7z.sfx.",
                "Restore engine\\7z.sfx from the KaloZip release package.");
        }

        var detail = hasCon
            ? "Both GUI (7z.sfx) and console (7zCon.sfx) stubs are available."
            : "GUI stub (7z.sfx) is available; optional console stub (7zCon.sfx) is missing.";
        return new DiagnosticCheck(
            "SFX stubs (engine\\)",
            DiagnosticSeverity.Ok,
            hasCon ? "2 stubs ready" : "GUI stub ready",
            detail,
            null);
    }

    private static DiagnosticCheck CheckLicenseFile(string baseDir)
    {
        var path = Path.Combine(baseDir, "engine", "7-Zip-License.txt");
        if (!File.Exists(path))
        {
            return new DiagnosticCheck(
                "Engine license text",
                DiagnosticSeverity.Warning,
                "Missing",
                "engine\\7-Zip-License.txt was not found.",
                "Include engine\\7-Zip-License.txt when redistributing KaloZip.");
        }

        return new DiagnosticCheck(
            "Engine license text",
            DiagnosticSeverity.Ok,
            "Present",
            "engine\\7-Zip-License.txt found (LGPL-2.1+ notice).",
            null);
    }

    private static DiagnosticCheck CheckShellExtension(string baseDir, string exePath)
    {
        var localDll = Path.Combine(baseDir, "KaloZipShellExt.dll");
        var hasLocal = File.Exists(localDll);
        var registered = ShellIntegrationService.IsDragDropExtractEnabled;

        if (!hasLocal && !registered)
        {
            return new DiagnosticCheck(
                "Right-drag DLL",
                DiagnosticSeverity.Warning,
                "Not bundled",
                "KaloZipShellExt.dll is not beside KaloZip.App.exe.",
                "Restore KaloZipShellExt.dll if you want the Explorer right-drag extract menu.");
        }

        if (!registered)
        {
            return new DiagnosticCheck(
                "Right-drag DLL",
                DiagnosticSeverity.Ok,
                "Ready (disabled)",
                "KaloZipShellExt.dll is present. Right-drag extract menu is currently turned off.",
                null);
        }

        try
        {
            using var clsid = Registry.CurrentUser.OpenSubKey(DropHandlerClsidKey);
            var appExe = clsid?.GetValue("AppExePath") as string;
            using var inproc = Registry.CurrentUser.OpenSubKey($@"{DropHandlerClsidKey}\InprocServer32");
            var regDll = inproc?.GetValue(null) as string;

            if (string.IsNullOrEmpty(regDll) || !File.Exists(regDll))
            {
                return new DiagnosticCheck(
                    "Right-drag DLL",
                    DiagnosticSeverity.Error,
                    "Broken path",
                    "The registered KaloZipShellExt.dll file could not be found.",
                    "Click 'Fix registration' above to re-stage and repair it.",
                    IsRegistrationIssue: true);
            }

            if (string.IsNullOrEmpty(appExe) || !string.Equals(appExe, exePath, StringComparison.OrdinalIgnoreCase))
            {
                return new DiagnosticCheck(
                    "Right-drag DLL",
                    DiagnosticSeverity.Warning,
                    "Outdated AppExePath",
                    "The right-drag handler points to a different or older KaloZip.App.exe path.",
                    "Click 'Fix registration' above to link it to this executable.",
                    IsRegistrationIssue: true);
            }

            if (hasLocal && new FileInfo(localDll).Length != new FileInfo(regDll).Length)
            {
                return new DiagnosticCheck(
                    "Right-drag DLL",
                    DiagnosticSeverity.Warning,
                    "Staged copy differs",
                    "The active staged DLL differs in size from the DLL beside KaloZip.App.exe.",
                    "Click 'Fix registration' above, then restart Windows Explorer.",
                    IsRegistrationIssue: true);
            }

            var staleFolders = CountStaleShellExtFolders(Path.GetDirectoryName(regDll));
            var detail = staleFolders > 0
                ? $"Staged cleanly in %LocalAppData%. {staleFolders} old unused version folder(s) will auto-clean after Explorer restarts."
                : "Staged cleanly in %LocalAppData% and linked to this KaloZip.App.exe.";

            return new DiagnosticCheck(
                "Right-drag DLL",
                DiagnosticSeverity.Ok,
                "Registered & linked",
                detail,
                null);
        }
        catch (Exception ex)
        {
            return new DiagnosticCheck(
                "Right-drag DLL",
                DiagnosticSeverity.Warning,
                "Couldn't inspect",
                ex.Message,
                "Click 'Fix registration' above to refresh registration.",
                IsRegistrationIssue: true);
        }
    }

    private static DiagnosticCheck CheckArchiveContextMenus(string exePath)
    {
        var openWith = ShellIntegrationService.IsOpenWithEnabled;
        var extractHere = ShellIntegrationService.IsExtractHereEnabled;
        var extractTo = ShellIntegrationService.IsExtractToEnabled;

        if (!openWith && !extractHere && !extractTo)
        {
            return new DiagnosticCheck(
                "Archive right-click menus",
                DiagnosticSeverity.Ok,
                "Disabled",
                "Open with / Extract here / Extract to… are currently turned off.",
                null);
        }

        var active = new List<string>();
        var stale = new List<string>();
        var expected = $"\"{exePath}\"";

        if (openWith)
        {
            active.Add("Open with");
            if (!CommandMatches(@"Software\Classes\SystemFileAssociations\.zip\shell\KaloZip\command", expected))
            {
                stale.Add("Open with");
            }
        }

        if (extractHere)
        {
            active.Add("Extract here");
            if (!CommandMatches(@"Software\Classes\SystemFileAssociations\.zip\shell\KaloZipExtractHere\command", expected))
            {
                stale.Add("Extract here");
            }
        }

        if (extractTo)
        {
            active.Add("Extract to…");
            if (!CommandMatches(@"Software\Classes\SystemFileAssociations\.zip\shell\KaloZipExtract\command", expected))
            {
                stale.Add("Extract to…");
            }
        }

        if (stale.Count > 0)
        {
            return new DiagnosticCheck(
                "Archive right-click menus",
                DiagnosticSeverity.Warning,
                $"Stale ({stale.Count})",
                $"Registered path mismatch for: {string.Join(", ", stale)}.",
                "Click 'Fix registration' above to re-point them to this KaloZip.App.exe.",
                IsRegistrationIssue: true);
        }

        return new DiagnosticCheck(
            "Archive right-click menus",
            DiagnosticSeverity.Ok,
            $"{active.Count} active & ready",
            $"Ready to launch: {string.Join(", ", active)}.",
            null);
    }

    private static DiagnosticCheck CheckCompressSubmenu(string exePath)
    {
        var addToArchive = ShellIntegrationService.IsAddToArchiveEnabled;
        var quickZip = ShellIntegrationService.IsQuickZipEnabled;

        if (!addToArchive && !quickZip)
        {
            return new DiagnosticCheck(
                "KaloZip compress submenu",
                DiagnosticSeverity.Ok,
                "Disabled",
                "Add to archive… and Add to ZIP (instant) are currently turned off.",
                null);
        }

        var active = new List<string>();
        var stale = new List<string>();
        var expected = $"\"{exePath}\"";

        if (addToArchive)
        {
            active.Add("Add to archive…");
            if (!CommandMatches(@"Software\Classes\Directory\shell\KaloZipMenu\shell\01_Add\command", expected) ||
                !CommandMatches(@"Software\Classes\*\shell\KaloZipMenu\shell\01_Add\command", expected))
            {
                stale.Add("Add to archive…");
            }
        }

        if (quickZip)
        {
            active.Add("Add to ZIP (instant)");
            if (!CommandMatches(@"Software\Classes\Directory\shell\KaloZipMenu\shell\02_QuickZip\command", expected) ||
                !CommandMatches(@"Software\Classes\*\shell\KaloZipMenu\shell\02_QuickZip\command", expected))
            {
                stale.Add("Add to ZIP (instant)");
            }
        }

        if (stale.Count > 0)
        {
            return new DiagnosticCheck(
                "KaloZip compress submenu",
                DiagnosticSeverity.Warning,
                $"Stale ({stale.Count})",
                $"Missing or outdated command path for: {string.Join(", ", stale)}.",
                "Click 'Fix registration' above to rebuild the submenu entries.",
                IsRegistrationIssue: true);
        }

        return new DiagnosticCheck(
            "KaloZip compress submenu",
            DiagnosticSeverity.Ok,
            $"{active.Count} active & ready",
            $"Ready on files & folders: {string.Join(", ", active)}.",
            null);
    }

    private static DiagnosticCheck CheckFileAssociations(string exePath)
    {
        if (!ShellIntegrationService.AreFileAssociationsEnabled)
        {
            return new DiagnosticCheck(
                "File associations",
                DiagnosticSeverity.Ok,
                "Disabled",
                "KaloZip is not set as the default handler for archive extensions.",
                null);
        }

        var expected = $"\"{exePath}\"";
        if (!CommandMatches($@"{ProgIdKey}\shell\open\command", expected))
        {
            return new DiagnosticCheck(
                "File associations",
                DiagnosticSeverity.Warning,
                "Path mismatch",
                "KaloZip.Archive open command points to a different or older folder.",
                "Click 'Fix registration' above to update file associations.",
                IsRegistrationIssue: true);
        }

        return new DiagnosticCheck(
            "File associations",
            DiagnosticSeverity.Ok,
            "Active & ready",
            "Per-user (HKCU) archive handler points to this KaloZip.App.exe.",
            null);
    }

    private static bool CommandMatches(string subKeyPath, string expectedPrefix)
    {
        try
        {
            using var cmd = Registry.CurrentUser.OpenSubKey(subKeyPath);
            var val = cmd?.GetValue(null) as string;
            return !string.IsNullOrEmpty(val) && val.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static DiagnosticCheck CheckArchiveIconCache()
    {
        if (!ShellIntegrationService.AreFileAssociationsEnabled)
        {
            return new DiagnosticCheck(
                "Archive file icon",
                DiagnosticSeverity.Ok,
                "Not active",
                "File associations are off, so no custom archive icon is needed.",
                null);
        }

        try
        {
            using var iconKey = Registry.CurrentUser.OpenSubKey($@"{ProgIdKey}\DefaultIcon");
            var raw = iconKey?.GetValue(null) as string ?? "";
            var cleaned = raw.Trim();
            if (cleaned.StartsWith('"'))
            {
                var end = cleaned.IndexOf('"', 1);
                if (end > 1)
                {
                    cleaned = cleaned[1..end];
                }
            }
            else if (cleaned.Contains(','))
            {
                cleaned = cleaned[..cleaned.LastIndexOf(',')].Trim();
            }

            if (string.IsNullOrEmpty(cleaned) || !File.Exists(cleaned))
            {
                return new DiagnosticCheck(
                    "Archive file icon",
                    DiagnosticSeverity.Warning,
                    "Missing icon file",
                    $"Registered icon path was not found: {cleaned}",
                    "Click 'Fix registration' above to restore the cached icon file.",
                    IsRegistrationIssue: true);
            }

            return new DiagnosticCheck(
                "Archive file icon",
                DiagnosticSeverity.Ok,
                Path.GetFileName(cleaned),
                "Cached archive icon exists and is readable by Explorer.",
                null);
        }
        catch (Exception ex)
        {
            return new DiagnosticCheck(
                "Archive file icon",
                DiagnosticSeverity.Warning,
                "Couldn't inspect",
                ex.Message,
                "Open Settings → Windows and click OK to rewrite the icon cache.");
        }
    }

    private static DiagnosticCheck CheckSettingsFile()
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "KaloZip",
            "settings.json");

        if (!File.Exists(path))
        {
            return new DiagnosticCheck(
                "Settings file",
                DiagnosticSeverity.Ok,
                "Using defaults",
                "settings.json has not been created yet (normal on first run).",
                null);
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            _ = doc.RootElement.ValueKind;
            return new DiagnosticCheck(
                "Settings file",
                DiagnosticSeverity.Ok,
                "Valid JSON",
                path,
                null);
        }
        catch
        {
            return new DiagnosticCheck(
                "Settings file",
                DiagnosticSeverity.Warning,
                "Damaged JSON",
                "settings.json could not be parsed cleanly.",
                "Open Settings and click OK to overwrite it with clean settings.");
        }
    }

    private static DiagnosticCheck CheckUserGuide(string baseDir)
    {
        var searchDirs = new List<string>
        {
            Path.Combine(baseDir, "docs"),
            baseDir,
        };

        var parent = Directory.GetParent(baseDir.TrimEnd(Path.DirectorySeparatorChar));
        if (parent is not null)
        {
            searchDirs.Add(Path.Combine(parent.FullName, "docs"));
        }

        string? found = null;
        foreach (var dir in searchDirs)
        {
            if (!Directory.Exists(dir))
            {
                continue;
            }

            found = Directory.GetFiles(dir, "KaloZip_User_Guide*.pdf")
                .OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (found is not null)
            {
                break;
            }
        }

        if (found is null)
        {
            return new DiagnosticCheck(
                "Help / User Guide PDF",
                DiagnosticSeverity.Ok,
                "Not bundled locally",
                "No local KaloZip_User_Guide*.pdf was found (optional in portable builds).",
                "Download the latest guide from the GitHub repository if needed.");
        }

        var fileName = Path.GetFileName(found);
        if (!fileName.Contains(ProductInfo.Version, StringComparison.OrdinalIgnoreCase))
        {
            return new DiagnosticCheck(
                "Help / User Guide PDF",
                DiagnosticSeverity.Warning,
                "Older version",
                $"Found {fileName}, which may be older than v{ProductInfo.Version}.",
                "Check the GitHub repository for a guide matching your version.");
        }

        return new DiagnosticCheck(
            "Help / User Guide PDF",
            DiagnosticSeverity.Ok,
            $"Matches v{ProductInfo.Version}",
            fileName,
            null);
    }

    private static int CountStaleShellExtFolders(string? keepDir)
    {
        try
        {
            var root = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "KaloZip",
                "shellext");
            if (!Directory.Exists(root))
            {
                return 0;
            }

            return Directory.GetDirectories(root)
                .Count(d => keepDir is null || !string.Equals(d, keepDir, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return 0;
        }
    }

    private static bool VersionsMatch(string? actual, string expected)
    {
        if (string.IsNullOrWhiteSpace(actual))
        {
            return false;
        }

        return string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase) ||
               actual.StartsWith(expected + "+", StringComparison.OrdinalIgnoreCase);
    }

    private static string? GetCleanFileVersion(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            var product = info.ProductVersion;
            if (!string.IsNullOrWhiteSpace(product))
            {
                var plus = product.IndexOf('+');
                return plus > 0 ? product[..plus] : product;
            }

            return info.FileVersion;
        }
        catch
        {
            return null;
        }
    }

    private static string? GetRawFileVersion(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return !string.IsNullOrWhiteSpace(info.FileVersion) ? info.FileVersion : info.ProductVersion;
        }
        catch
        {
            return null;
        }
    }

    private static string? TryGetAssemblyVersion(string path)
    {
        try
        {
            return AssemblyName.GetAssemblyName(path).Version?.ToString();
        }
        catch
        {
            return null;
        }
    }
}
