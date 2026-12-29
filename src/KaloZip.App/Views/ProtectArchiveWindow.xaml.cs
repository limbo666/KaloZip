using System.IO;
using System.Windows;
using KaloZip.App.Services;
using KaloZip.Core;
using KaloZip.Core.Models;

namespace KaloZip.App.Views;

public partial class ProtectArchiveWindow : Window
{
    private readonly ArchiveService _service = new();
    private string? _sourcePath;

    public ProtectArchiveWindow(string? initialArchivePath = null)
    {
        InitializeComponent();
        this.FollowTheme();

        if (!string.IsNullOrWhiteSpace(initialArchivePath) && File.Exists(initialArchivePath))
        {
            SetSource(initialArchivePath);
        }
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var path = new DialogService().PickFile(
            "Choose a ZIP or 7Z archive to protect",
            "ZIP and 7Z archives (*.zip;*.7z)|*.zip;*.7z|All files (*.*)|*.*");
        if (path is not null)
        {
            SetSource(path);
        }
    }

    private void SetSource(string path)
    {
        _sourcePath = path;
        SourceBox.Text = path;
        var is7z = string.Equals(Path.GetExtension(path), ".7z", StringComparison.OrdinalIgnoreCase);
        EncryptHeadersCheck.IsEnabled = is7z;
        if (!is7z)
        {
            EncryptHeadersCheck.IsChecked = false;
        }

        StatusText.Text = is7z || string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase)
            ? "Ready to encrypt with AES-256."
            : "Only .zip and .7z archives support password protection. Use Convert Archive first for other formats.";
    }

    private async void OnProtect(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_sourcePath) || !File.Exists(_sourcePath))
        {
            StatusText.Text = "Choose a .zip or .7z archive first.";
            return;
        }

        var ext = Path.GetExtension(_sourcePath).ToLowerInvariant();
        if (ext is not (".zip" or ".7z"))
        {
            StatusText.Text = "Password protection is supported for .zip and .7z archives.";
            return;
        }

        var password = PasswordBox.Password;
        if (string.IsNullOrEmpty(password))
        {
            StatusText.Text = "Enter a password.";
            return;
        }

        if (password != ConfirmBox.Password)
        {
            StatusText.Text = "Passwords do not match.";
            return;
        }

        var format = ext == ".7z" ? ArchiveFormat.SevenZip : ArchiveFormat.Zip;
        var dir = Path.GetDirectoryName(_sourcePath) ?? Environment.CurrentDirectory;
        var stem = Path.GetFileNameWithoutExtension(_sourcePath);
        var replace = ReplaceOriginalCheck.IsChecked == true;
        var targetPath = replace
            ? _sourcePath
            : Path.Combine(dir, $"{stem}_protected{ext}");
        var tempDir = Path.Combine(Path.GetTempPath(), "KaloZip", "Protect", Guid.NewGuid().ToString("N"));
        var tempArchive = Path.Combine(dir, $".kalozip-protect-{Guid.NewGuid():N}{ext}");

        ProtectButton.IsEnabled = false;
        StatusText.Text = "Encrypting archive with AES-256…";

        try
        {
            Directory.CreateDirectory(tempDir);
            var listing = await _service.ListAsync(_sourcePath);
            if (listing.IsEncrypted)
            {
                StatusText.Text = "This archive is already password-protected.";
                return;
            }

            await _service.ExtractAsync(_sourcePath, listing, null, new ExtractOptions
            {
                DestinationDirectory = tempDir,
                Overwrite = OverwritePolicy.Overwrite,
                KeepPaths = true,
            });

            var topEntries = Directory.GetFileSystemEntries(tempDir);
            if (topEntries.Length == 0)
            {
                StatusText.Text = "Archive is empty — nothing to protect.";
                return;
            }

            await _service.CreateAsync(tempArchive, topEntries, new AddOptions
            {
                Format = format,
                Compression = CompressionPreset.Normal,
                Password = password,
                EncryptHeaders = format == ArchiveFormat.SevenZip && EncryptHeadersCheck.IsChecked == true,
                Solid = format == ArchiveFormat.SevenZip,
            });

            File.Move(tempArchive, targetPath, overwrite: true);
            StatusText.Text = $"Done! Saved encrypted archive to {Path.GetFileName(targetPath)}.";
            PasswordBox.Clear();
            ConfirmBox.Clear();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Couldn't protect archive: {ex.Message}";
            try
            {
                if (File.Exists(tempArchive))
                {
                    File.Delete(tempArchive);
                }
            }
            catch
            {
                // Best-effort cleanup.
            }
        }
        finally
        {
            ProtectButton.IsEnabled = true;
            try
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
            catch
            {
                // Best-effort cleanup.
            }
        }
    }
}
