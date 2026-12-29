using System.Collections.ObjectModel;
using KaloZip.App.Infrastructure;

namespace KaloZip.App.ViewModels;

/// <summary>A node in the left-hand folder tree (archive folders, drives or filesystem folders).</summary>
public sealed class TreeNode : ObservableObject
{
    public const string FolderGlyph = "\uE8B7";
    public const string ArchiveGlyph = "\uE7B8";
    public const string DriveGlyph = "\uEDA2";

    private bool _isExpanded;
    private bool _isSelected;

    public required string Name { get; init; }

    /// <summary>Archive folder key, or full directory path for filesystem nodes.</summary>
    public required string LocationKey { get; init; }

    public string Glyph { get; init; } = FolderGlyph;

    public bool IsRoot { get; init; }

    public bool IsPlaceholder { get; init; }

    /// <summary>True once real children have been loaded (or the node is known to be empty).</summary>
    public bool IsLoaded { get; set; }

    /// <summary>
    /// Folder name that must be included among the children even when the directory has more
    /// subfolders than the tree displays (set while walking to the current folder).
    /// </summary>
    public string? RequiredChildName { get; set; }

    /// <summary>Loads children on first expansion. Assigned by the browse view model.</summary>
    public Func<TreeNode, Task>? Loader { get; init; }

    /// <summary>Parent node; used to select and expand the path to a folder.</summary>
    public TreeNode? Parent { get; internal set; }

    public ObservableCollection<TreeNode> Children { get; } = new();

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetProperty(ref _isExpanded, value) && value && !IsLoaded && Loader is not null)
            {
                // The loader completes synchronously today, so children appear right away on the UI thread.
                _ = Loader(this);
            }
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public static TreeNode CreatePlaceholder() => new()
    {
        Name = "",
        LocationKey = "",
        IsPlaceholder = true,
        IsLoaded = true,
    };

    public void AddChild(TreeNode child)
    {
        child.Parent = this;
        Children.Add(child);
    }

    public async Task EnsureLoadedAsync()
    {
        if (IsLoaded || Loader is null)
        {
            return;
        }

        await Loader(this);
    }
}
