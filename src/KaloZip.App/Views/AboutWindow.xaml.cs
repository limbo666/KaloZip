using System.Diagnostics;
using System.Windows;
using System.Windows.Navigation;
using KaloZip.App.Services;
using KaloZip.Core;
using KaloZip.Core.Providers;

namespace KaloZip.App.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        this.FollowTheme();

        var engineVer = SevenZipEngineBridge.GetVersion();
        EngineStatusText.Text = engineVer is not null
            ? $"Built-in engine: 7-Zip {engineVer}"
            : "Built-in engine: not found";
    }

    private void OnOpenLink(object sender, RequestNavigateEventArgs e)
    {
        OpenUrl(e.Uri.AbsoluteUri);
        e.Handled = true;
    }

    private void OnOpenRepo(object sender, RoutedEventArgs e) => OpenUrl(ProductInfo.RepositoryUrl);

    private async void OnCheckUpdates(object sender, RoutedEventArgs e)
    {
        CheckUpdatesButton.IsEnabled = false;
        EngineStatusText.Text = "Checking GitHub…";
        try
        {
            var result = await UpdateChecker.CheckAsync();
            EngineStatusText.Text = result.Message;

            if (result.Status == UpdateStatus.UpdateAvailable && !string.IsNullOrEmpty(result.ReleaseUrl))
            {
                var answer = MessageBox.Show(
                    this,
                    $"{result.Message}\n\nOpen the GitHub release page to download it?",
                    "Update available",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information);
                if (answer == MessageBoxResult.Yes)
                {
                    OpenUrl(result.ReleaseUrl);
                }
            }
        }
        finally
        {
            CheckUpdatesButton.IsEnabled = true;
        }
    }

    private void OnCopyInfo(object sender, RoutedEventArgs e)
    {
        var text = $"""
            {ProductInfo.FullTitle} ({ProductInfo.MilestoneLabel})
            Creator: {ProductInfo.Creator}
            Software firm: {ProductInfo.Company}
            Website: {ProductInfo.WebsiteUrl}
            Repository: {ProductInfo.RepositoryUrl}
            """;
        Clipboard.SetText(text);
        EngineStatusText.Text = "Copied version & credits to clipboard.";
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // Non-fatal if no browser is associated.
        }
    }
}
