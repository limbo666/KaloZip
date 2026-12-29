using System.Globalization;

namespace KaloZip.App.Infrastructure;

/// <summary>Shared display formatting helpers.</summary>
public static class Fmt
{
    private static readonly string[] Units = { "B", "KB", "MB", "GB", "TB" };

    /// <summary>Formats a byte count like Explorer does: 12 KB, 4.2 MB, 340 MB, 1.5 GB.</summary>
    public static string Size(long bytes)
    {
        if (bytes < 0)
        {
            return "—";
        }

        if (bytes < 1024)
        {
            return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        }

        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        var format = value >= 100 ? "0" : value >= 10 ? "0.#" : "0.##";
        return value.ToString(format, CultureInfo.InvariantCulture) + " " + Units[unit];
    }

    public static string Date(DateTime? value) =>
        value is DateTime date ? date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "—";

    public static string Crc(uint? crc) => crc is uint value ? value.ToString("X8", CultureInfo.InvariantCulture) : "—";

    public static string RelativeDate(DateTimeOffset when)
    {
        var local = when.ToLocalTime().DateTime;
        var today = DateTime.Today;
        var days = (today - local.Date).Days;
        return days switch
        {
            0 => "Today",
            1 => "Yesterday",
            > 1 and < 7 => $"{days} days ago",
            _ => local.ToString("MMM d, yyyy", CultureInfo.InvariantCulture),
        };
    }

    /// <summary>Formats "N items" with correct singular/plural.</summary>
    public static string Count(int count, string singular, string? plural = null) =>
        count == 1 ? $"1 {singular}" : $"{count:N0} {plural ?? singular + "s"}";
}
