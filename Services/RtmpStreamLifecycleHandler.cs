using LiveStreamingServerNet.Rtmp.Server.Contracts;
using LiveStreamingServerNet.Utilities.Contracts;

namespace SunScout.Desktop.Services;

internal sealed class RtmpStreamLifecycleHandler(RtmpPublishSignals signals) : IRtmpServerStreamEventHandler
{
    public ValueTask OnRtmpStreamPublishedAsync(
        IEventContext context,
        uint clientId,
        string streamPath,
        IReadOnlyDictionary<string, string> streamArguments)
    {
        signals.NotifyPublished(streamPath);
        return ValueTask.CompletedTask;
    }

    public ValueTask OnRtmpStreamUnpublishedAsync(
        IEventContext context,
        uint clientId,
        string streamPath)
    {
        signals.NotifyUnpublished(streamPath);
        return ValueTask.CompletedTask;
    }

    public ValueTask OnRtmpStreamSubscribedAsync(
        IEventContext context,
        uint clientId,
        string streamPath,
        IReadOnlyDictionary<string, string> streamArguments) =>
        ValueTask.CompletedTask;

    public ValueTask OnRtmpStreamUnsubscribedAsync(
        IEventContext context,
        uint clientId,
        string streamPath) =>
        ValueTask.CompletedTask;

    public ValueTask OnRtmpStreamMetaDataReceivedAsync(
        IEventContext context,
        uint clientId,
        string streamPath,
        IReadOnlyDictionary<string, object> metaData)
    {
        signals.NotifyMetaDataReceived(streamPath);
        return ValueTask.CompletedTask;
    }
}
