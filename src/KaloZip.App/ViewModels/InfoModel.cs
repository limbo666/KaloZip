namespace KaloZip.App.ViewModels;

/// <summary>Content shown by the Info / Properties window.</summary>
public sealed class InfoModel
{
    public string Title { get; init; } = "Properties";

    public string Heading { get; init; } = "";

    public string Subheading { get; init; } = "";

    public IReadOnlyList<InfoRow> Rows { get; init; } = Array.Empty<InfoRow>();

    public string? Comment { get; init; }

    public string? Note { get; init; }
}

public sealed record InfoRow(string Label, string Value);
