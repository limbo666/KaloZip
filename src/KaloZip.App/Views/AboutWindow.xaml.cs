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
