using System.Threading.Channels;

namespace SunScout.Desktop.Services;

/// <summary>Background ONNX inspection worker with batch tracking and progress reporting.</summary>
public sealed class AssetInspectionQueueService : IDisposable
{
    private readonly record struct InspectionJob(long AssetId, Guid BatchId, bool Force);

    private readonly AppServices _services;
    private readonly InspectionProgressService _progress;
    private readonly Channel<InspectionJob> _queue = Channel.CreateUnbounded<InspectionJob>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _worker;
    private readonly object _batchLock = new();
    private readonly Dictionary<Guid, BatchState> _batches = new();

    private int _queuedCount;
    private int _activeCount;

    public AssetInspectionQueueService(AppServices services, InspectionProgressService progress)
    {
        _services = services;
        _progress = progress;
        _worker = Task.Run(ProcessLoopAsync);
    }

    public event Action<long>? AssetInspected;

    public void Enqueue(long assetId, bool force = false) =>
        EnqueueBatch([assetId], force);

    public void EnqueueMany(IEnumerable<long> assetIds, bool force = false) =>
        EnqueueBatch(assetIds, force);

    public Task EnqueueBatchAsync(IEnumerable<long> assetIds, bool force = false, CancellationToken cancellationToken = default)
    {
        var ids = assetIds.ToList();
        if (ids.Count == 0)
        {
            return Task.CompletedTask;
        }

        var batchId = Guid.NewGuid();
        TaskCompletionSource tcs;
        lock (_batchLock)
        {
            tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _batches[batchId] = new BatchState(ids.Count, tcs);
        }

        foreach (var assetId in ids)
        {
            _queue.Writer.TryWrite(new InspectionJob(assetId, batchId, force));
            Interlocked.Increment(ref _queuedCount);
        }

        UpdateProgress("Queued inspection jobs…");
        cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));

        return tcs.Task;
    }

    private void EnqueueBatch(IEnumerable<long> assetIds, bool force)
    {
        _ = EnqueueBatchAsync(assetIds, force);
    }

    private async Task ProcessLoopAsync()
    {
        try
        {
            await foreach (var job in _queue.Reader.ReadAllAsync(_cts.Token))
            {
                Interlocked.Decrement(ref _queuedCount);
                Interlocked.Increment(ref _activeCount);

                try
                {
                    var asset = _services.Database.GetAsset(job.AssetId);
                    if (asset == null)
                    {
                        CompleteBatchJob(job.BatchId, succeeded: false);
                        continue;
                    }

                    if (!job.Force && asset.HasPrediction)
                    {
                        AssetInspected?.Invoke(job.AssetId);
                        CompleteBatchJob(job.BatchId, succeeded: true);
                        continue;
                    }

                    UpdateProgress($"Analyzing {asset.OriginalName}…");

                    var path = _services.Images.GetAbsolutePath(asset.FilePath);
                    var result = asset.SourceType == "rtmp_panel"
                        ? _services.Pipeline.InspectCropFile(path)
                        : _services.Pipeline.InspectFile(path);

                    _services.Database.SaveInspectionResult(job.AssetId, result);
                    AssetInspected?.Invoke(job.AssetId);
                    CompleteBatchJob(job.BatchId, succeeded: true);
                }
                catch (OperationCanceledException)
                {
                    CompleteBatchJob(job.BatchId, succeeded: false);
                    break;
                }
                catch
                {
                    CompleteBatchJob(job.BatchId, succeeded: false);
                }
                finally
                {
                    Interlocked.Decrement(ref _activeCount);
                    UpdateProgress(null);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }

    private void CompleteBatchJob(Guid batchId, bool succeeded)
    {
        TaskCompletionSource? completed = null;
        lock (_batchLock)
        {
            if (!_batches.TryGetValue(batchId, out var batch))
            {
                return;
            }

            batch.Remaining--;
            if (succeeded)
            {
                batch.Succeeded++;
            }

            if (batch.Remaining <= 0)
            {
                _batches.Remove(batchId);
                completed = batch.Completion;
            }
        }

        completed?.TrySetResult();
    }

    private void UpdateProgress(string? currentAssetLabel)
    {
        int queued = Volatile.Read(ref _queuedCount);
        int active = Volatile.Read(ref _activeCount);
        int batchTotal;
        int batchDone;
        lock (_batchLock)
        {
            batchTotal = _batches.Values.Sum(b => b.Total);
            batchDone = _batches.Values.Sum(b => b.Total - b.Remaining);
        }

        var isRunning = queued > 0 || active > 0 || _batches.Count > 0;
        var status = currentAssetLabel
            ?? (isRunning ? $"Inspecting… {batchDone}/{Math.Max(batchTotal, batchDone + queued + active)}" : string.Empty);

        _progress.Report(isRunning, Math.Max(batchTotal, batchDone + queued + active), batchDone, status);

        if (!isRunning)
        {
            _progress.Reset();
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _queue.Writer.TryComplete();
        lock (_batchLock)
        {
            foreach (var batch in _batches.Values)
            {
                batch.Completion.TrySetCanceled();
            }

            _batches.Clear();
        }

        _progress.Reset();
    }

    private sealed class BatchState
    {
        public BatchState(int total, TaskCompletionSource completion)
        {
            Total = total;
            Remaining = total;
            Completion = completion;
        }

        public int Total { get; }
        public int Remaining { get; set; }
        public int Succeeded { get; set; }
        public TaskCompletionSource Completion { get; }
    }
}
