using System.IO;
using KaloZip.App.Infrastructure;
using KaloZip.Core.Models;

namespace KaloZip.App.ViewModels;

/// <summary>One row in the Home view's Recent list.</summary>
public sealed class RecentItemViewModel
{
    public RecentItemViewModel(string fullPath, DateTimeOffset openedAt)
    {
        FullPath = fullPath;
        Name = Path.GetFileName(fullPath);
        var directory = Path.GetDirectoryName(fullPath) ?? "";
        Directory = directory;

        if (File.Exists(fullPath))
        {
            var info = new FileInfo(fullPath);
            Info = $"{Fmt.Size(info.Length)} · {directory}";
            When = Fmt.RelativeDate(openedAt);
            IsMissing = false;
        }
        else
        {
            Info = $"Missing — was in {directory}";
            When = "";
            IsMissing = true;
        }

        Glyph = IsMissing ? "\uE783" : ArchiveFormats.FromExtension(fullPath) == ArchiveFormat.Zip ? "\uE7B8" : "\uE7C3";
    }

    public string FullPath { get; }

    public string Name { get; }

    public string Directory { get; }

    public string Info { get; }

    public string When { get; }

    public bool IsMissing { get; }

    public string Glyph { get; }
}
