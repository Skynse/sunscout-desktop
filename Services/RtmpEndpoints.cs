namespace SunScout.Desktop.Services;

public static class RtmpEndpoints
{
    public static string NormalizeApp(string app) =>
        string.IsNullOrWhiteSpace(app) ? "live" : app.Trim().Trim('/');

    /// <summary>
    /// RTMP stream path used by LiveStreamingServerNet (e.g. /live or /live/demo).
    /// </summary>
    public static string BuildStreamPath(string app = "live", string streamKey = "")
    {
        app = NormalizeApp(app);
        streamKey = streamKey.Trim().Trim('/');
        return string.IsNullOrEmpty(streamKey) ? $"/{app}" : $"/{app}/{streamKey}";
    }

    /// <summary>
    /// Local FFmpeg pull URL for a published stream path.
    /// </summary>
    public static string BuildPullUrl(int port, string streamPath)
    {
        var path = streamPath.Trim().TrimStart('/');
        return string.IsNullOrEmpty(path)
            ? $"rtmp://127.0.0.1:{port}/"
            : $"rtmp://127.0.0.1:{port}/{path.TrimEnd('/')}";
    }

    public static string BuildListenUrl(int port, string app = "live", string streamKey = "")
    {
        app = NormalizeApp(app);
        streamKey = streamKey.Trim().Trim('/');

        return string.IsNullOrEmpty(streamKey)
            ? $"rtmp://0.0.0.0:{port}/{app}/"
            : $"rtmp://0.0.0.0:{port}/{app}/{streamKey}";
    }

    /// <summary>
    /// URL shown to publishers. DJI Fly/Pilot: use as Server URL, leave Stream Key blank.
    /// </summary>
    public static string BuildPublishUrl(string ip, int port, string app = "live", string streamKey = "")
    {
        app = NormalizeApp(app);
        streamKey = streamKey.Trim().Trim('/');

        return string.IsNullOrEmpty(streamKey)
            ? $"rtmp://{ip}:{port}/{app}"
            : $"rtmp://{ip}:{port}/{app}/{streamKey}";
    }

}
