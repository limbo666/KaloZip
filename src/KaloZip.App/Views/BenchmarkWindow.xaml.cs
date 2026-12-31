using System.Windows;
using KaloZip.App.Services;
using KaloZip.Core.Providers;

namespace KaloZip.App.Views;

public sealed partial class BenchmarkWindow : Window, IDisposable
{
    private CancellationTokenSource? _cts;

    public BenchmarkWindow()
    {
        InitializeComponent();
        this.FollowTheme();
        Closing += (_, _) => _cts?.Cancel();
        Closed += (_, _) => Dispose();
    }

    public void Dispose()
    {
        _cts?.Dispose();
        _cts = null;
    }

    private async void OnRun(object sender, RoutedEventArgs e)
    {
        if (_cts is not null)
        {
            _cts.Cancel();
            return;
        }

        _cts = new CancellationTokenSource();
        RunButton.Content = "Stop";
        StatusText.Text = "Running benchmark (1 pass, usually takes 5–15 seconds)…";
        OutputBox.Text = "Running LZMA benchmark…";

        try
        {
            var result = await SevenZipEngineBridge.RunBenchmarkAsync(passes: 1, _cts.Token);
            OutputBox.Text = result;
            StatusText.Text = "Benchmark complete.";
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Benchmark cancelled.";
            OutputBox.Text = "Benchmark was stopped before completion.";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Benchmark failed.";
            OutputBox.Text = ex.Message;
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            RunButton.Content = "Run benchmark";
        }
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(OutputBox.Text))
        {
            ClipboardHelper.TrySetText(OutputBox.Text);
        }
    }
}
