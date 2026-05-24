namespace SunScout.Desktop.Services;

public sealed record RtmpPublishInfo(string StreamPath);

/// <summary>
/// Bridges RTMP server stream events into the FFmpeg decode loop.
/// </summary>
public sealed class RtmpPublishSignals
{
    private readonly object _lock = new();
    private TaskCompletionSource<RtmpPublishInfo>? _publishTcs;
    private TaskCompletionSource<string>? _unpublishTcs;
    private TaskCompletionSource<string>? _metadataTcs;
    private string? _activeStreamPath;
    private bool _metadataReceived;

    public void NotifyPublished(string streamPath)
    {
        lock (_lock)
        {
            _activeStreamPath = streamPath;
            _metadataReceived = false;
            _metadataTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            _publishTcs?.TrySetResult(new RtmpPublishInfo(streamPath));
            _unpublishTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    public void NotifyMetaDataReceived(string streamPath)
    {
        lock (_lock)
        {
            if (!string.Equals(_activeStreamPath, streamPath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _metadataReceived = true;
            _metadataTcs?.TrySetResult(streamPath);
        }
    }

    public void NotifyUnpublished(string streamPath)
    {
        lock (_lock)
        {
            if (string.Equals(_activeStreamPath, streamPath, StringComparison.OrdinalIgnoreCase))
            {
                _activeStreamPath = null;
            }

            _unpublishTcs?.TrySetResult(streamPath);
        }
    }

    public bool IsPublished(string streamPath)
    {
        lock (_lock)
        {
            return string.Equals(_activeStreamPath, streamPath, StringComparison.OrdinalIgnoreCase);
        }
    }

    public async Task<RtmpPublishInfo> WaitForPublishAsync(CancellationToken ct)
    {
        TaskCompletionSource<RtmpPublishInfo> tcs;
        lock (_lock)
        {
            _publishTcs = tcs = new TaskCompletionSource<RtmpPublishInfo>(
                TaskCreationOptions.RunContinuationsAsynchronously);
        }

        await using var reg = ct.Register(() => tcs.TrySetCanceled(ct));
        return await tcs.Task.ConfigureAwait(false);
    }

    /// <summary>
    /// Waits until stream metadata arrives or a short timeout elapses.
    /// </summary>
    public async Task WaitForStreamReadyAsync(string streamPath, CancellationToken ct)
    {
        Task? metadataTask;
        lock (_lock)
        {
            if (_metadataReceived &&
                string.Equals(_activeStreamPath, streamPath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            metadataTask = _metadataTcs?.Task;
        }

        if (metadataTask == null)
        {
            await Task.Delay(750, ct).ConfigureAwait(false);
            return;
        }

        var timeout = Task.Delay(TimeSpan.FromSeconds(3), ct);
        await Task.WhenAny(metadataTask, timeout).ConfigureAwait(false);
        await Task.Delay(250, ct).ConfigureAwait(false);
    }

    public async Task WaitForUnpublishAsync(string streamPath, CancellationToken ct)
    {
        TaskCompletionSource<string>? tcs;
        lock (_lock)
        {
            if (!IsPublished(streamPath))
            {
                return;
            }

            tcs = _unpublishTcs;
            if (tcs == null)
            {
                _unpublishTcs = tcs = new TaskCompletionSource<string>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        await using var reg = ct.Register(() => tcs.TrySetCanceled(ct));
        await tcs.Task.ConfigureAwait(false);
    }
}
