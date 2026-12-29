using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using KaloZip.App.Services;
using KaloZip.App.ViewModels;
using KaloZip.Core.Models;

namespace KaloZip.App.Views;

/// <summary>Compact progress window shown while a long operation runs in the background.</summary>
public partial class ProgressWindow : Window
{
    private readonly ProgressViewModel _viewModel;
    private readonly DispatcherTimer _timer;
    private bool _allowClose;

    public ProgressWindow(ProgressViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => _viewModel.RefreshElapsed();
        Loaded += (_, _) =>
        {
            _timer.Start();
            _viewModel.RefreshElapsed();
        };
        Closed += (_, _) => _timer.Stop();
        Closing += OnClosing;
        this.FollowTheme();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose)
        {
            return;
        }

        // Closing the window asks the running operation to stop; it closes for real once the work ends.
        e.Cancel = true;
        _viewModel.RequestCancel();
    }

    /// <summary>
    /// Runs <paramref name="work"/> behind the progress window, disabling the owner until it finishes.
    /// Errors and cancellation are returned instead of thrown so callers can show friendly messages.
    /// </summary>
    public static async Task<ProgressOutcome<T>> RunAsync<T>(
        Window? owner,
        string title,
        string verb,
        Func<IProgress<OperationProgress>, CancellationToken, Task<T>> work)
    {
        var viewModel = new ProgressViewModel(title, verb);
        var window = new ProgressWindow(viewModel);
        var hasOwner = owner is not null && owner.IsLoaded;
        if (hasOwner)
        {
            window.Owner = owner;
            owner!.IsEnabled = false;
        }

        window.Show();
        viewModel.Start();

        // Progress<T> captures the UI SynchronizationContext here, so updates always arrive on the UI thread.
        var progress = new Progress<OperationProgress>(viewModel.Update);
        ProgressOutcome<T> outcome;
        try
        {
            var result = await work(progress, viewModel.Token);
            outcome = new ProgressOutcome<T> { Result = result };
        }
        catch (OperationCanceledException)
        {
            outcome = new ProgressOutcome<T> { WasCancelled = true };
        }
        catch (Exception ex)
        {
            outcome = new ProgressOutcome<T> { Error = ex };
        }
        finally
        {
            window._allowClose = true;
            if (hasOwner)
            {
                owner!.IsEnabled = true;
                window.Owner = null;
            }

            window.Close();
            viewModel.Dispose();
        }

        return outcome;
    }
}
