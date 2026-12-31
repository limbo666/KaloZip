using System.Windows;
using System.Windows.Threading;
using KaloZip.App.Services;
using KaloZip.App.ViewModels;
using KaloZip.App.Views;

namespace KaloZip.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        var settings = new SettingsService();
        settings.Load();
        ThemeService.Apply(settings.Current.Theme);
        SessionLogService.Initialize(settings.Current.EnableSessionLog);
        ShellIntegrationService.RefreshRegisteredPaths(settings.Current.ArchiveIcon);

        var dialogs = new DialogService();
        var viewModel = new MainViewModel(settings, dialogs);
        var window = new MainWindow(viewModel);
        MainWindow = window;

        if (e.Args.Length >= 2 &&
            (string.Equals(e.Args[0], "--add", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(e.Args[0], "--quick-zip", StringComparison.OrdinalIgnoreCase)))
        {
            var mode = e.Args[0];
            var quick = string.Equals(mode, "--quick-zip", StringComparison.OrdinalIgnoreCase);

            // When Explorer spawns one process per selected file, merge them into one action.
            string[]? targets;
            if (e.Args.Length == 2)
            {
                targets = MultiSelectBatcher.CollectOrEnqueue(mode, e.Args[1]);
                if (targets is null)
                {
                    Shutdown(0);
                    return;
                }
            }
            else
            {
                targets = e.Args.Skip(1).ToArray();
            }

            await viewModel.CreateArchiveAsync(targets, quick: quick);
            if (!viewModel.IsBrowse)
            {
                Shutdown(0);
                return;
            }

            window.Show();
            return;
        }

        if (e.Args.Length > 0)
        {
            var flag = e.Args[0];
            var isHeadlessExtract =
                string.Equals(flag, "--extract-here", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(flag, "--extract-to", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(flag, "--extract-to-sub", StringComparison.OrdinalIgnoreCase);

            // Load the target archive/folder BEFORE showing MainWindow so HomeView never flashes.
            await RunLaunchAsync(viewModel, e.Args);

            if (isHeadlessExtract && !viewModel.IsBrowse)
            {
                Shutdown(0);
                return;
            }
        }

        window.Show();
    }

    private static async Task RunLaunchAsync(MainViewModel viewModel, string[] args)
    {
        try
        {
            await viewModel.HandleLaunchAsync(args);
        }
        catch (Exception ex)
        {
            SessionLogService.Write("Launch", $"Failed: {ex.Message}");
            MessageDialogWindow.Show(null, $"KaloZip couldn't open that item. ({ex.Message})", "KaloZip", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        SessionLogService.Write("Unhandled error", e.Exception.Message);
        // Unexpected errors should never take the whole app down mid-task; explain and keep running.
        MessageDialogWindow.Show(
            MainWindow,
            $"Something went wrong:\n\n{e.Exception.Message}\n\nKaloZip will keep running. If this keeps happening, try restarting the app.",
            "KaloZip",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
