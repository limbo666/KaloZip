using KaloZip.Core.Models;

namespace KaloZip.App.ViewModels;

/// <summary>Folder node of the synthesized archive tree.</summary>
internal sealed class ArchiveFolder
{
    public ArchiveFolder(string key, string name, ArchiveFolder? parent)
    {
        Key = key;
        Name = name;
        Parent = parent;
    }

    public string Key { get; }

    public string Name { get; }

    public ArchiveFolder? Parent { get; }

    public Dictionary<string, ArchiveFolder> Folders { get; } = new(StringComparer.Ordinal);

    public List<ArchiveEntry> Files { get; } = new();

    public bool HasExplicitEntry { get; set; }

    public ArchiveEntry? ExplicitEntry { get; set; }

    /// <summary>Total uncompressed bytes of every file below this folder.</summary>
    public long TotalSize { get; private set; }

    /// <summary>Total packed bytes of every file below this folder.</summary>
    public long TotalPacked { get; private set; }

    /// <summary>Best available modified time (own entry, otherwise the newest child).</summary>
    public DateTime? Modified { get; private set; }

    public static ArchiveFolder Build(ArchiveListing listing)
    {
        var root = new ArchiveFolder("", "", null);

        foreach (var entry in listing.Entries)
        {
            var segments = entry.Key.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
            {
                continue;
            }

            var current = root;
            var prefix = "";
            for (var i = 0; i < segments.Length - 1; i++)
            {
                var segment = segments[i];
                var key = prefix.Length == 0 ? segment : prefix + "/" + segment;
                if (!current.Folders.TryGetValue(segment, out var child))
                {
                    child = new ArchiveFolder(key, segment, current);
                    current.Folders[segment] = child;
                }

                current = child;
                prefix = key;
            }

            var leaf = segments[^1];
            if (entry.IsDirectory)
            {
                if (!current.Folders.TryGetValue(leaf, out var folder))
                {
                    folder = new ArchiveFolder(entry.Key, leaf, current);
                    current.Folders[leaf] = folder;
                }

                folder.HasExplicitEntry = true;
                folder.ExplicitEntry ??= entry;
            }
            else
            {
                current.Files.Add(entry);
            }
        }

        root.ComputeTotals();
        return root;
    }

    public ArchiveFolder? Find(string key)
    {
        if (key.Length == 0)
        {
            return this;
        }

        var current = this;
        foreach (var segment in key.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!current.Folders.TryGetValue(segment, out var next))
            {
                return null;
            }

            current = next;
        }

        return current;
    }

    /// <summary>Finds a folder by walking case-insensitively; used for typed addresses.</summary>
    public ArchiveFolder? FindLoose(string key)
    {
        var current = this;
        foreach (var segment in key.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var match = current.Folders.Values.FirstOrDefault(
                f => string.Equals(f.Name, segment, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                return null;
            }

            current = match;
        }

        return current;
    }

    private void ComputeTotals()
    {
        long size = 0;
        long packed = 0;
        DateTime? newest = ExplicitEntry?.LastModified;

        foreach (var file in Files)
        {
            size += file.Size;
            packed += file.CompressedSize;
            if (file.LastModified is DateTime modified && (newest is null || modified > newest))
            {
                newest = modified;
            }
        }

        foreach (var child in Folders.Values)
        {
            child.ComputeTotals();
            size += child.TotalSize;
            packed += child.TotalPacked;
            if (child.Modified is DateTime modified && (newest is null || modified > newest))
            {
                newest = modified;
            }
        }

        TotalSize = size;
        TotalPacked = packed;
        Modified = ExplicitEntry?.LastModified ?? newest;
    }
}
