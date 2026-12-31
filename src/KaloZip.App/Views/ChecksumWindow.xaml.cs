using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using KaloZip.App.Services;
using KaloZip.Core;

namespace KaloZip.App.Views;

public partial class ChecksumWindow : Window
{
    public ChecksumWindow()
    {
        InitializeComponent();
        this.FollowTheme();
    }

    private async void OnBrowse(object sender, RoutedEventArgs e)
    {
        var path = new DialogService().PickFile("Choose a file to hash", "All files (*.*)|*.*");
        if (path is null)
        {
            return;
        }

        FilePathBox.Text = path;
        StatusText.Text = "Calculating checksums…";
        CrcBox.Text = Md5Box.Text = Sha1Box.Text = Sha256Box.Text = "";

        try
        {
            var result = await Task.Run(() => ComputeAll(path));
            CrcBox.Text = result.Crc32;
            Md5Box.Text = result.Md5;
            Sha1Box.Text = result.Sha1;
            Sha256Box.Text = result.Sha256;
            StatusText.Text = $"Done ({new FileInfo(path).Length:N0} bytes).";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Couldn't read file: {ex.Message}";
        }
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: TextBox box } && !string.IsNullOrEmpty(box.Text))
        {
            StatusText.Text = ClipboardHelper.TrySetText(box.Text)
                ? "Copied checksum to clipboard."
                : "Clipboard is busy right now. Please try again.";
        }
    }

    private static (string Crc32, string Md5, string Sha1, string Sha256) ComputeAll(string path)
    {
        var crc = new Crc32();
#pragma warning disable CA5351, CA5350 // File integrity digests requested by the user, not cryptographic signatures.
        using var md5 = MD5.Create();
        using var sha1 = SHA1.Create();
#pragma warning restore CA5351, CA5350
        using var sha256 = SHA256.Create();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 128 * 1024);
        var buffer = new byte[128 * 1024];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            crc.Append(buffer.AsSpan(0, read));
            md5.TransformBlock(buffer, 0, read, null, 0);
            sha1.TransformBlock(buffer, 0, read, null, 0);
            sha256.TransformBlock(buffer, 0, read, null, 0);
        }

        md5.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        sha1.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        sha256.TransformFinalBlock(Array.Empty<byte>(), 0, 0);

        return (
            crc.Value.ToString("X8", CultureInfo.InvariantCulture),
            Convert.ToHexString(md5.Hash!),
            Convert.ToHexString(sha1.Hash!),
            Convert.ToHexString(sha256.Hash!));
    }
}
