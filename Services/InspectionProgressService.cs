using CommunityToolkit.Mvvm.ComponentModel;

namespace SunScout.Desktop.Services;

public sealed partial class InspectionProgressService : ObservableObject
{
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private int _total;
    [ObservableProperty] private int _completed;
    [ObservableProperty] private string _statusText = string.Empty;

    public double ProgressFraction => Total > 0 ? (double)Completed / Total : 0;
    public bool IsIndeterminate => IsRunning && Total <= 0;

    partial void OnTotalChanged(int value) => OnPropertyChanged(nameof(ProgressFraction));
    partial void OnCompletedChanged(int value) => OnPropertyChanged(nameof(ProgressFraction));
    partial void OnIsRunningChanged(bool value) => OnPropertyChanged(nameof(IsIndeterminate));

    internal void Report(bool isRunning, int total, int completed, string statusText)
    {
        RunOnUi(() =>
        {
            IsRunning = isRunning;
            Total = total;
            Completed = completed;
            StatusText = statusText;
        });
    }

    internal void Reset()
    {
        Report(false, 0, 0, string.Empty);
    }

    private static void RunOnUi(Action action)
    {
        if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            action();
            return;
        }

        Avalonia.Threading.Dispatcher.UIThread.Post(action);
    }
}
