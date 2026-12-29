using System.Reflection;

namespace KaloZip.Core;

/// <summary>
/// Product identity and version shared by the GUI, the CLI and the tests.
/// The version is a four-part number (Major.Minor.Patch.Build) defined once in Directory.Build.props.
/// </summary>
public static class ProductInfo
{
    public const string Name = "KaloZip";

    public const string Creator = "Nikos Georgousis";

    public const string Company = "Hand Water Pump";

    public const string WebsiteUrl = "http://www.georgousis.info";

    public const string RepositoryUrl = "https://github.com/limbo666/KaloZip";

    /// <summary>Four-part version, for example 0.1.1.1 (Major.Minor.Patch.Build).</summary>
    public static string Version { get; } = ReadVersion();

    /// <summary>The same version parsed into its numeric parts.</summary>
    public static Version ParsedVersion { get; } = Parse(Version);

    /// <summary>Short label shown next to the logo, for example v0.1.1.1.</summary>
    public static string VersionTag => "v" + Version;

    /// <summary>Milestone label derived from the minor part (minor 1 = M1, 2 = M2 ...).</summary>
    public static string MilestoneLabel => "M" + ParsedVersion.Minor;

    /// <summary>"KaloZip 0.1.1.1".</summary>
    public static string FullTitle => $"{Name} {Version}";

    /// <summary>"KaloZip 0.1.1.1 — M1 preview".</summary>
    public static string TitleWithMilestone => $"{FullTitle} — {MilestoneLabel} preview";

    private static string ReadVersion()
    {
        var assembly = typeof(ProductInfo).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            // Drop build metadata ("+sha") and any pre-release suffix; keep the numeric core.
            var core = informational.Split('+', '-')[0].Trim();
            if (System.Version.TryParse(core, out var parsed) && parsed.Build >= 0 && parsed.Revision >= 0)
            {
                return $"{parsed.Major}.{parsed.Minor}.{parsed.Build}.{parsed.Revision}";
            }
        }

        var fallback = assembly.GetName().Version ?? new Version(0, 0, 0, 0);
        return $"{fallback.Major}.{Math.Max(fallback.Minor, 0)}.{Math.Max(fallback.Build, 0)}.{Math.Max(fallback.Revision, 0)}";
    }

    private static Version Parse(string text) =>
        System.Version.TryParse(text, out var parsed) ? parsed : new Version(0, 0, 0, 0);
}
