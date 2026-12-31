using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using KaloZip.App.Services;
using KaloZip.Core;
using KaloZip.Core.Providers;

namespace KaloZip.App.Views;

public partial class AboutWindow : Window
{
    private DiagnosticsReport? _lastReport;

    public AboutWindow()
    {
        InitializeComponent();
        this.FollowTheme();

        var engineVer = SevenZipEngineBridge.GetVersion();
        EngineStatusText.Text = engineVer is not null
            ? $"Built-in engine: 7-Zip {engineVer}"
            : "Built-in engine: not found";
    }

    private void OnTabSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(AboutTabs.SelectedItem, DiagnosticsTab) && _lastReport is null)
        {
            RunDiagnostics();
        }
    }

    private void OnRunDiagnostics(object sender, RoutedEventArgs e) => RunDiagnostics();

    private void RunDiagnostics()
    {
        _lastReport = DiagnosticsService.Run();
        DiagSummaryText.Text = _lastReport.SummaryText;
        DiagnosticsList.ItemsSource = _lastReport.Checks;
        FixRegistrationButton.Visibility = _lastReport.CanRepairRegistration ? Visibility.Visible : Visibility.Collapsed;
        EngineStatusText.Text = $"Diagnostics checked at {_lastReport.CheckedAt:HH:mm:ss}.";
    }

    private void OnFixRegistration(object sender, RoutedEventArgs e)
    {
        DiagnosticsService.RepairRegistration();
        RunDiagnostics();
        EngineStatusText.Text = "Explorer registration refreshed. Restart Explorer if right-drag still needs reloading.";
    }

    private void OnCopyDiagnostics(object sender, RoutedEventArgs e)
    {
        if (_lastReport is null)
        {
            RunDiagnostics();
        }

        if (_lastReport is not null)
        {
            EngineStatusText.Text = ClipboardHelper.TrySetText(_lastReport.ToPlainText())
                ? "Copied diagnostics report to clipboard."
                : "Clipboard is busy right now. Please try again.";
        }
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
                var answer = MessageDialogWindow.Show(
                    this,
                    $"{result.Message}\n\nOpen the GitHub release page to download it?",
                    "Update available",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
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
        EngineStatusText.Text = ClipboardHelper.TrySetText(text)
            ? "Copied version & credits to clipboard."
            : "Clipboard is busy right now. Please try again.";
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
