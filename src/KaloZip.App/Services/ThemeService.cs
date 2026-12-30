using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace KaloZip.App.Services;

/// <summary>
/// Swaps the palette resource dictionary (Light / Dark) and keeps native title bars in sync.
/// "System" follows the Windows "app mode" setting.
/// </summary>
public static class ThemeService
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;

    public static event EventHandler? ThemeChanged;

    public static string CurrentTheme { get; private set; } = "Light";

    public static bool IsDark { get; private set; }

    public static readonly string[] ValidThemes =
    [
        "Light",
        "LightSlate",
        "LightSand",
        "Dark",
        "DarkMidnight",
        "DarkForest",
        "System",
    ];

    public static void Apply(string? theme)
    {
        CurrentTheme = theme is not null && ValidThemes.Contains(theme, StringComparer.Ordinal)
            ? theme
            : "Light";

        var dictionaryPath = CurrentTheme switch
        {
            "LightSlate" => "Themes/LightSlate.xaml",
            "LightSand" => "Themes/LightSand.xaml",
            "Dark" => "Themes/Dark.xaml",
            "DarkMidnight" => "Themes/DarkMidnight.xaml",
            "DarkForest" => "Themes/DarkForest.xaml",
            "System" => IsSystemDark() ? "Themes/Dark.xaml" : "Themes/Light.xaml",
            _ => "Themes/Light.xaml",
        };

        IsDark = CurrentTheme switch
        {
            "Dark" or "DarkMidnight" or "DarkForest" => true,
            "Light" or "LightSlate" or "LightSand" => false,
            _ => IsSystemDark(),
        };

        var app = Application.Current;
        if (app is not null)
        {
            var dictionary = new ResourceDictionary
            {
                Source = new Uri(dictionaryPath, UriKind.Relative),
            };

            var merged = app.Resources.MergedDictionaries;
            var existing = merged.FirstOrDefault(d =>
                d.Source is not null &&
                d.Source.OriginalString.StartsWith("Themes/", StringComparison.OrdinalIgnoreCase) &&
                !d.Source.OriginalString.EndsWith("Themes/Controls.xaml", StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
            {
                merged[merged.IndexOf(existing)] = dictionary;
            }
            else
            {
                merged.Insert(0, dictionary);
            }
        }

        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Keeps a window's native title bar in the current light/dark mode.</summary>
    public static void FollowTheme(this Window window)
    {
        void Refresh() => ApplyTitleBar(window);
        window.SourceInitialized += (_, _) => Refresh();
        window.Loaded += (_, _) => Refresh();
        ThemeChanged += OnThemeChanged;
        window.Closed += (_, _) => ThemeChanged -= OnThemeChanged;

        void OnThemeChanged(object? sender, EventArgs e) => Refresh();
    }

    public static void ApplyTitleBar(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var value = IsDark ? 1 : 0;
        try
        {
            if (DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref value, sizeof(int)) != 0)
            {
                // Windows 10 builds before 20H1 only understand the older attribute number.
                var fallback = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkModeBefore20H1, ref value, sizeof(int));
                _ = fallback;
            }
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }
    }

    private static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
