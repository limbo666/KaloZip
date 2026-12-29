using System.Diagnostics;
using System.IO;
using System.Windows;
using KaloZip.App.Services;
using KaloZip.Core;
using KaloZip.Core.Models;
using KaloZip.Core.Providers;

namespace KaloZip.App.Views;

public partial class RepairArchiveWindow : Window
{
    private readonly ArchiveService _service = new();
    private string? _sourcePath;

    public RepairArchiveWindow()
    {
        InitializeComponent();
        this.FollowTheme();
    }

    private void OnBrowseSource(object sender, RoutedEventArgs e)
    {
        var path = new DialogService().PickFile("Choose a damaged archive to repair", DialogService.ArchiveFilter);
        if (path is null)
        {
            return;
        }

        _sourcePath = path;
        SourceBox.Text = path;
        StatusText.Text = "Ready to scan and rebuild.";
    }

    private async void OnRepair(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_sourcePath) || !File.Exists(_sourcePath))
        {
            StatusText.Text = "Choose an archive first.";
            return;
        }

        var exe = SevenZipEngineBridge.FindExecutable();
        if (exe is null)
        {
            StatusText.Text = "KaloZip's bundled engine (engine\\7z.exe) is missing.";
            return;
        }

        var dir = Path.GetDirectoryName(_sourcePath) ?? Environment.CurrentDirectory;
        var stem = Path.GetFileNameWithoutExtension(_sourcePath);
        var ext = Path.GetExtension(_sourcePath).ToLowerInvariant();
        var (outFormat, outExt) = ext == ".7z" ? (ArchiveFormat.SevenZip, ".7z") : (ArchiveFormat.Zip, ".zip");
        var repairedPath = Path.Combine(dir, $"{stem}_repaired{outExt}");
        var tempDir = Path.Combine(Path.GetTempPath(), "KaloZip", "Repair", Guid.NewGuid().ToString("N"));

        RepairButton.IsEnabled = false;
        StatusText.Text = "Extracting all readable files…";
        LogBox.Text = $"Source: {_sourcePath}\nTarget: {repairedPath}\n\nScanning with bundled recovery engine…\n";

        try
        {
            Directory.CreateDirectory(tempDir);
            var startInfo = new ProcessStartInfo(exe)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("x");
            startInfo.ArgumentList.Add("-y");
            startInfo.ArgumentList.Add("-aoa");
            startInfo.ArgumentList.Add($"-o{tempDir}");
            startInfo.ArgumentList.Add(_sourcePath);

            using (var proc = Process.Start(startInfo)!)
            {
                var stdout = await proc.StandardOutput.ReadToEndAsync();
                var stderr = await proc.StandardError.ReadToEndAsync();
                await proc.WaitForExitAsync();
                LogBox.AppendText(stdout);
                if (!string.IsNullOrWhiteSpace(stderr))
                {
                    LogBox.AppendText("\n" + stderr);
                }
            }

            var recovered = Directory.GetFileSystemEntries(tempDir);
            if (recovered.Length == 0)
            {
                StatusText.Text = "No readable files could be recovered.";
                LogBox.AppendText("\nNo readable entries found.");
                return;
            }

            StatusText.Text = "Rebuilding clean archive…";
            await _service.CreateAsync(repairedPath, recovered, new AddOptions
            {
                Format = outFormat,
                Compression = CompressionPreset.Normal,
            });

            var fileCount = Directory.EnumerateFiles(tempDir, "*", SearchOption.AllDirectories).Count();
            StatusText.Text = $"Done! Recovered {fileCount:N0} file(s) into {Path.GetFileName(repairedPath)}.";
            LogBox.AppendText($"\n\nSaved repaired archive: {repairedPath}");
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Repair failed: {ex.Message}";
        }
        finally
        {
            RepairButton.IsEnabled = true;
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
