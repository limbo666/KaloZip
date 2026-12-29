using System.IO;
using System.Windows;
using KaloZip.App.Services;

namespace KaloZip.App.Views;

public partial class SfxMakerWindow : Window
{
    public SfxMakerWindow(string? initialArchivePath = null)
    {
        InitializeComponent();
        this.FollowTheme();

        var defaultStub = FindDefaultStub();
        if (defaultStub is not null)
        {
            StubBox.Text = defaultStub;
        }

        if (!string.IsNullOrWhiteSpace(initialArchivePath) && File.Exists(initialArchivePath))
        {
            ArchiveBox.Text = initialArchivePath;
            OutputBox.Text = Path.ChangeExtension(initialArchivePath, ".exe");
        }
    }

    private static string? FindDefaultStub()
    {
        var baseDir = AppContext.BaseDirectory;
        foreach (var candidate in new[]
                 {
                     Path.Combine(baseDir, "engine", "7z.sfx"),
                     Path.Combine(baseDir, "engine", "7zCon.sfx"),
                     @"C:\Program Files\7-Zip\7z.sfx",
                     @"C:\Program Files\7-Zip\7zCon.sfx",
                 })
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private void OnBrowseArchive(object sender, RoutedEventArgs e)
    {
        var path = new DialogService().PickFile("Choose a 7Z archive", "7Z archives (*.7z)|*.7z|All files (*.*)|*.*");
        if (path is null)
        {
            return;
        }

        ArchiveBox.Text = path;
        if (string.IsNullOrWhiteSpace(OutputBox.Text))
        {
            OutputBox.Text = Path.ChangeExtension(path, ".exe");
        }
    }

    private void OnBrowseStub(object sender, RoutedEventArgs e)
    {
        var path = new DialogService().PickFile("Choose a 7-Zip SFX stub", "SFX stubs (*.sfx)|*.sfx|All files (*.*)|*.*");
        if (path is not null)
        {
            StubBox.Text = path;
        }
    }

    private async void OnCreate(object sender, RoutedEventArgs e)
    {
        var archive = ArchiveBox.Text?.Trim() ?? "";
        var stub = StubBox.Text?.Trim() ?? "";
        var output = OutputBox.Text?.Trim() ?? "";

        if (!File.Exists(archive))
        {
            StatusText.Text = "Choose a valid source .7z archive.";
            return;
        }

        if (!File.Exists(stub))
        {
            StatusText.Text = "Choose a valid .sfx stub file (e.g. 7z.sfx or 7zCon.sfx).";
            return;
        }

        if (string.IsNullOrWhiteSpace(output))
        {
            StatusText.Text = "Enter an output .exe path.";
            return;
        }

        CreateButton.IsEnabled = false;
        StatusText.Text = "Building self-extracting executable…";

        try
        {
            await Task.Run(() =>
            {
                var outDir = Path.GetDirectoryName(Path.GetFullPath(output));
                if (!string.IsNullOrEmpty(outDir))
                {
                    Directory.CreateDirectory(outDir);
                }

                using var target = new FileStream(output, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024);
                using (var stubStream = File.OpenRead(stub))
                {
                    stubStream.CopyTo(target);
                }

                using (var archiveStream = File.OpenRead(archive))
                {
                    archiveStream.CopyTo(target);
                }
            });

            StatusText.Text = $"Done! Created {Path.GetFileName(output)}.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Couldn't create SFX: {ex.Message}";
        }
        finally
        {
            CreateButton.IsEnabled = true;
        }
    }
}
