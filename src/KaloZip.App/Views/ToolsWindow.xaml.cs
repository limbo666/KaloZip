using System.Windows;
using System.Windows.Controls;
using KaloZip.App.Services;

namespace KaloZip.App.Views;

public partial class ToolsWindow : Window
{
    private readonly string? _currentArchivePath;

    public ToolsWindow(string? currentArchivePath = null)
    {
        InitializeComponent();
        _currentArchivePath = currentArchivePath;
        this.FollowTheme();
    }

    private void OnToolClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag })
        {
            return;
        }

        Window? tool = tag switch
        {
            "Protect" => new ProtectArchiveWindow(_currentArchivePath),
            "Checksum" => new ChecksumWindow(),
            "Benchmark" => new BenchmarkWindow(),
            "Convert" => new ConvertArchiveWindow(),
            "BatchRename" => new BatchRenameWindow(),
            "Repair" => new RepairArchiveWindow(),
            "Sfx" => new SfxMakerWindow(_currentArchivePath),
            _ => null,
        };

        if (tool is not null)
        {
            tool.Owner = this;
            tool.ShowDialog();
        }
    }
}
