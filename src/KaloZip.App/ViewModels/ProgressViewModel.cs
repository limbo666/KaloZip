using System.Diagnostics;
using System.Windows.Input;
using KaloZip.App.Infrastructure;
using KaloZip.Core.Models;

namespace KaloZip.App.ViewModels;

/// <summary>Backs the compact progress window: bar, percentage, current file, items, speed, elapsed, cancel.</summary>
public sealed class ProgressViewModel : ObservableObject, IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly Stopwatch _watch = new();
    private readonly RelayCommand _cancelCommand;

    private long _sampleBytes;
    private TimeSpan _sampleTime;
    private double _speedBytesPerSecond;
    private OperationProgress? _last;

    private double _percent;
    private string _percentText = "0%";
    private string _currentItem = "";
    private string _itemsText = "";
    private string _bytesText = "";
    private string _speedText = "";
    private string _elapsedText = "00:00";
    private bool _isCancelling;

    public ProgressViewModel(string title, string verb)
    {
        Title = title;
        Verb = verb;
        _cancelCommand = new RelayCommand(RequestCancel, () => !IsCancelling);
    }

    public string Title { get; }

    public string Verb { get; }

    public CancellationToken Token => _cts.Token;

    public ICommand CancelCommand => _cancelCommand;

    public double Percent
    {
        get => _percent;
        private set => SetProperty(ref _percent, value);
    }

    public string PercentText
    {
        get => _percentText;
        private set => SetProperty(ref _percentText, value);
    }

    public string CurrentItem
    {
        get => _currentItem;
        private set => SetProperty(ref _currentItem, value);
    }

    public string ItemsText
    {
        get => _itemsText;
        private set => SetProperty(ref _itemsText, value);
    }

    public string BytesText
    {
        get => _bytesText;
        private set => SetProperty(ref _bytesText, value);
    }

    public string SpeedText
    {
        get => _speedText;
        private set => SetProperty(ref _speedText, value);
    }

    public string ElapsedText
    {
        get => _elapsedText;
        private set => SetProperty(ref _elapsedText, value);
    }

    public bool IsCancelling
    {
        get => _isCancelling;
        private set
        {
            if (SetProperty(ref _isCancelling, value))
            {
                OnPropertyChanged(nameof(CancelLabel));
                _cancelCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string CancelLabel => IsCancelling ? "Cancelling…" : "Cancel";

    public void Start()
    {
        _watch.Start();
        CurrentItem = "Starting…";
    }

    public void Update(OperationProgress progress)
    {
        _last = progress;
        var now = _watch.Elapsed;

        if (_sampleTime == TimeSpan.Zero)
        {
            _sampleTime = now;
            _sampleBytes = progress.BytesDone;
        }
        else
        {
            var seconds = (now - _sampleTime).TotalSeconds;
            if (seconds >= 0.35)
            {
                var instant = (progress.BytesDone - _sampleBytes) / seconds;
                _speedBytesPerSecond = _speedBytesPerSecond <= 0
                    ? instant
                    : (_speedBytesPerSecond * 0.6) + (instant * 0.4);
                _sampleBytes = progress.BytesDone;
                _sampleTime = now;
                SpeedText = _speedBytesPerSecond > 0 ? $"{Fmt.Size((long)_speedBytesPerSecond)}/s" : "";
            }
        }

        if (progress.Percent is double percent)
        {
            Percent = percent;
            PercentText = $"{percent:0}%";
        }
        else
        {
            PercentText = "Working…";
        }

        if (!string.IsNullOrEmpty(progress.CurrentItem))
        {
            CurrentItem = progress.CurrentItem;
        }

        ItemsText = progress.ItemsTotal > 0
            ? $"{progress.ItemsDone:N0} of {progress.ItemsTotal:N0} items"
            : "";
        BytesText = progress.BytesTotal > 0
            ? $"{Fmt.Size(progress.BytesDone)} of {Fmt.Size(progress.BytesTotal)}"
            : "";
    }

    public void RefreshElapsed()
    {
        var elapsed = _watch.Elapsed;
        ElapsedText = elapsed.TotalHours >= 1
            ? $"{(int)elapsed.TotalHours}:{elapsed.Minutes:00}:{elapsed.Seconds:00}"
            : $"{elapsed.Minutes:00}:{elapsed.Seconds:00}";
    }

    public void RequestCancel()
    {
        if (IsCancelling)
        {
            return;
        }

        IsCancelling = true;
        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public void Dispose() => _cts.Dispose();
}

/// <summary>Result of running a long operation behind the progress window.</summary>
public sealed class ProgressOutcome<T>
{
    public T? Result { get; init; }

    public bool WasCancelled { get; init; }

    public Exception? Error { get; init; }

    public bool IsSuccess => Error is null && !WasCancelled;
}
