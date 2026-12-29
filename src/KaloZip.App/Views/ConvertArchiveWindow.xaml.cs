using System.IO;
using System.Windows;
using System.Windows.Controls;
using KaloZip.App.Services;
using KaloZip.Core;
using KaloZip.Core.Models;

namespace KaloZip.App.Views;

public partial class ConvertArchiveWindow : Window
{
    private readonly ArchiveService _service = new();
    private string? _sourcePath;

    public ConvertArchiveWindow()
    {
        InitializeComponent();
        this.FollowTheme();
    }

    private void OnBrowseSource(object sender, RoutedEventArgs e)
    {
        var path = new DialogService().PickFile("Choose an archive to convert", DialogService.ArchiveFilter);
        if (path is null)
        {
            return;
        }

        _sourcePath = path;
        SourceBox.Text = path;
        StatusText.Text = "Ready to convert.";
    }

    private async void OnConvert(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_sourcePath) || !File.Exists(_sourcePath))
        {
            StatusText.Text = "Choose a source archive first.";
            return;
        }

        var tag = (FormatBox.SelectedItem as ComboBoxItem)?.Tag as string;
        var (format, ext) = tag switch
        {
            "7z" => (ArchiveFormat.SevenZip, ".7z"),
            "tar" => (ArchiveFormat.Tar, ".tar"),
            "tar.gz" => (ArchiveFormat.GZip, ".tar.gz"),
            "tar.bz2" => (ArchiveFormat.BZip2, ".tar.bz2"),
            _ => (ArchiveFormat.Zip, ".zip"),
        };

        var compression = LevelBox.SelectedIndex switch
        {
            0 => CompressionPreset.Store,
            1 => CompressionPreset.Fast,
            3 => CompressionPreset.Maximum,
            _ => CompressionPreset.Normal,
        };

        var dir = Path.GetDirectoryName(_sourcePath) ?? Environment.CurrentDirectory;
        var stem = Path.GetFileNameWithoutExtension(_sourcePath);
        if (stem.EndsWith(".tar", StringComparison.OrdinalIgnoreCase))
        {
            stem = stem[..^4];
        }

        var targetPath = Path.Combine(dir, stem + ext);
        if (string.Equals(Path.GetFullPath(targetPath), Path.GetFullPath(_sourcePath), StringComparison.OrdinalIgnoreCase))
        {
            targetPath = Path.Combine(dir, stem + "_converted" + ext);
        }

        var password = string.IsNullOrEmpty(PasswordBox.Password) ? null : PasswordBox.Password;
        var tempDir = Path.Combine(Path.GetTempPath(), "KaloZip", "Convert", Guid.NewGuid().ToString("N"));
        ConvertButton.IsEnabled = false;
        StatusText.Text = "Converting…";

        try
        {
            Directory.CreateDirectory(tempDir);
            var listing = await _service.ListAsync(_sourcePath, password);
            await _service.ExtractAsync(_sourcePath, listing, null, new ExtractOptions
            {
                DestinationDirectory = tempDir,
                Password = password,
                Overwrite = OverwritePolicy.Overwrite,
                KeepPaths = true,
            });

            var topEntries = Directory.GetFileSystemEntries(tempDir);
            if (topEntries.Length == 0)
            {
                StatusText.Text = "Source archive is empty — nothing to convert.";
                return;
            }

            await _service.CreateAsync(targetPath, topEntries, new AddOptions
            {
                Format = format,
                Compression = compression,
            });

            if (DeleteSourceCheck.IsChecked == true)
            {
                try
                {
                    File.Delete(_sourcePath);
                }
                catch
                {
                    // Non-fatal cleanup.
                }
            }

            StatusText.Text = $"Done! Saved to {Path.GetFileName(targetPath)}";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Couldn't convert: {ex.Message}";
        }
        finally
        {
            ConvertButton.IsEnabled = true;
            try
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
            catch
            {
                // Best-effort temp cleanup.
            }
        }
    }
}
