using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using KaloZip.App.Services;

namespace KaloZip.App.Views;

public partial class BatchRenameWindow : Window
{
    private sealed record RenamePreviewRow(string FullPath, string OldName, string NewName);

    private string? _folder;
    private List<string> _files = new();
    private List<RenamePreviewRow> _preview = new();

    public BatchRenameWindow()
    {
        InitializeComponent();
        this.FollowTheme();
    }

    private void OnPickFolder(object sender, RoutedEventArgs e)
    {
        var folder = new DialogService().PickFolder("Choose a folder containing files to rename", _folder, this);
        if (folder is null)
        {
            return;
        }

        _folder = folder;
        FolderBox.Text = folder;
        _files = Directory.EnumerateFiles(folder).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        RebuildPreview();
    }

    private void OnRuleChanged(object sender, RoutedEventArgs e) => RebuildPreview();

    private void RebuildPreview()
    {
        if (_folder is null)
        {
            return;
        }

        var prefix = PrefixBox.Text ?? "";
        var suffix = SuffixBox.Text ?? "";
        var find = FindBox.Text ?? "";
        var replace = ReplaceBox.Text ?? "";
        var number = NumberingCheck.IsChecked == true;

        _preview = new List<RenamePreviewRow>(_files.Count);
        var index = 1;
        foreach (var file in _files)
        {
            var oldName = Path.GetFileName(file);
            var stem = Path.GetFileNameWithoutExtension(file);
            var ext = Path.GetExtension(file);

            if (!string.IsNullOrEmpty(find))
            {
                stem = stem.Replace(find, replace, StringComparison.OrdinalIgnoreCase);
            }

            var newStem = prefix + stem + suffix;
            if (number)
            {
                newStem += "_" + index.ToString("D3", CultureInfo.InvariantCulture);
            }

            var newName = newStem + ext;
            _preview.Add(new RenamePreviewRow(file, oldName, newName));
            index++;
        }

        PreviewList.ItemsSource = _preview;
        var changes = _preview.Count(p => !string.Equals(p.OldName, p.NewName, StringComparison.Ordinal));
        StatusText.Text = $"{_files.Count:N0} file(s) loaded — {changes:N0} will be renamed.";
    }

    private void OnApply(object sender, RoutedEventArgs e)
    {
        if (_folder is null || _preview.Count == 0)
        {
            return;
        }

        var renamed = 0;
        var errors = 0;
        foreach (var row in _preview)
        {
            if (string.Equals(row.OldName, row.NewName, StringComparison.Ordinal))
            {
                continue;
            }

            var target = Path.Combine(_folder, row.NewName);
            try
            {
                if (!File.Exists(target))
                {
                    File.Move(row.FullPath, target);
                    renamed++;
                }
                else
                {
                    errors++;
                }
            }
            catch
            {
                errors++;
            }
        }

        _files = Directory.EnumerateFiles(_folder).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        RebuildPreview();
        StatusText.Text = errors == 0
            ? $"Renamed {renamed:N0} file(s)."
            : $"Renamed {renamed:N0} file(s); {errors:N0} skipped (name conflict or locked).";
    }
}
