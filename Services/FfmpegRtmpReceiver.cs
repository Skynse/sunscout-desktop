using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using LiveStreamingServerNet;
using LiveStreamingServerNet.Contracts;

namespace SunScout.Desktop.Services;

public sealed class StreamStats
{
    public bool Listening { get; set; }
    public bool Streaming { get; set; }
    public bool PublisherConnected { get; set; }
    public int FrameCount { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public double Fps { get; set; }
    public string? LastError { get; set; }
}

/// <summary>
/// Accepts RTMP publish via LiveStreamingServerNet and decodes to BGRA frames with FFmpeg.
/// </summary>
public sealed class FfmpegRtmpReceiver : IDisposable
{
    private readonly int _width;
    private readonly int _height;
    private readonly int _frameBytes;
    private readonly object _statsLock = new();
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private Process? _ffmpegProcess;
    private ILiveStreamingServer? _rtmpServer;

    public FfmpegRtmpReceiver(int width = 1280, int height = 720)
    {
        _width = width;
        _height = height;
        _frameBytes = width * height * 4;
    }

    public event Action<WriteableBitmap>? FrameReady;
    public event Action<StreamStats>? StatsUpdated;

    public StreamStats Stats { get; } = new();

    public void Start(int port = 1935, string app = "live", string streamKey = "")
    {
        Stop();
        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => RunLoopAsync(port, app, streamKey, _cts.Token));
    }

    public void Stop()
    {
        _cts?.Cancel();
        KillFfmpegProcess();

        try
        {
            _loopTask?.Wait(TimeSpan.FromSeconds(3));
        }
        catch
        {
            // ignored
        }

        _rtmpServer?.Dispose();
        _rtmpServer = null;

        _cts?.Dispose();
        _cts = null;
        _loopTask = null;

        lock (_statsLock)
        {
            Stats.Listening = false;
            Stats.Streaming = false;
            Stats.Fps = 0;
        }

        PublishStats();
    }

    public void Dispose() => Stop();

    private async Task RunLoopAsync(int port, string app, string streamKey, CancellationToken ct)
    {
        EnsurePortAvailable(port);

        var signals = new RtmpPublishSignals();
        _rtmpServer = LiveStreamingServerBuilder.Create()
            .ConfigureRtmpServer(rtmp =>
            {
                rtmp.AddStreamEventHandler(_ => new RtmpStreamLifecycleHandler(signals));
            })
            .Build();

        var serverTask = _rtmpServer.RunAsync(new IPEndPoint(IPAddress.Any, port), ct);

        try
        {
            await Task.Delay(250, ct).ConfigureAwait(false);

            lock (_statsLock)
            {
                Stats.Listening = true;
                Stats.LastError = null;
                Stats.Width = _width;
                Stats.Height = _height;
            }

            PublishStats();

            while (!ct.IsCancellationRequested)
            {
                RtmpPublishInfo publish;
                try
                {
                    publish = await signals.WaitForPublishAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (!StreamPathMatches(publish.StreamPath, app, streamKey))
                {
                    lock (_statsLock)
                    {
                        Stats.LastError =
                            $"Publisher connected on {publish.StreamPath}. Expected {RtmpEndpoints.BuildStreamPath(app, streamKey)}.";
                    }

                    PublishStats();
                    continue;
                }

                try
                {
                    await RunDecodeSessionAsync(port, publish.StreamPath, signals, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    lock (_statsLock)
                    {
                        Stats.LastError = ex.Message;
                        Stats.Streaming = false;
                        Stats.Listening = !ct.IsCancellationRequested;
                    }

                    PublishStats();
                }

                if (ct.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    await Task.Delay(750, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
        finally
        {
            KillFfmpegProcess();
            _rtmpServer?.Dispose();
            _rtmpServer = null;

            try
            {
                await serverTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // expected on shutdown
            }
            catch
            {
                // server task may fault after dispose
            }
        }
    }

    private async Task RunDecodeSessionAsync(
        int port,
        string streamPath,
        RtmpPublishSignals signals,
        CancellationToken ct)
    {
        lock (_statsLock)
        {
            Stats.LastError = null;
            Stats.Streaming = false;
            Stats.PublisherConnected = true;
        }

        PublishStats();

        string? sessionError = null;
        var everGotFrame = false;

        while (signals.IsPublished(streamPath) && !ct.IsCancellationRequested)
        {
            if (!everGotFrame)
            {
                await signals.WaitForStreamReadyAsync(streamPath, ct).ConfigureAwait(false);
            }

            if (!signals.IsPublished(streamPath) || ct.IsCancellationRequested)
            {
                break;
            }

            var attempt = await RunFfmpegDecodeAttemptAsync(
                    port,
                    streamPath,
                    signals,
                    ct)
                .ConfigureAwait(false);

            if (attempt.GotFirstFrame)
            {
                everGotFrame = true;
                sessionError = null;
            }
            else
            {
                sessionError = attempt.Error;
            }

            if (!signals.IsPublished(streamPath) || ct.IsCancellationRequested)
            {
                break;
            }

            try
            {
                await Task.Delay(attempt.GotFirstFrame ? 500 : 1000, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        if (!ct.IsCancellationRequested && !everGotFrame && !string.IsNullOrWhiteSpace(sessionError))
        {
            lock (_statsLock)
            {
                Stats.LastError = sessionError;
                Stats.Streaming = false;
                Stats.Fps = 0;
                Stats.Listening = true;
                Stats.PublisherConnected = false;
            }

            PublishStats();
        }
        else
        {
            lock (_statsLock)
            {
                Stats.PublisherConnected = false;
            }

            PublishStats();
        }
    }

    private sealed record FfmpegDecodeAttempt(bool GotFirstFrame, string? Error);

    private async Task<FfmpegDecodeAttempt> RunFfmpegDecodeAttemptAsync(
        int port,
        string streamPath,
        RtmpPublishSignals signals,
        CancellationToken ct)
    {
        var pullUrl = RtmpEndpoints.BuildPullUrl(port, streamPath);
        var ffmpegArgs =
            "-hide_banner -nostdin -loglevel warning " +
            "-fflags nobuffer+discardcorrupt -flags low_delay " +
            "-rw_timeout 5000000 " +
            $"-i \"{pullUrl}\" -an -map 0:v:0 " +
            $"-vf scale={_width}:{_height}:flags=fast_bilinear,format=bgra -fps_mode passthrough " +
            "-f rawvideo -";

        var ffmpegPsi = new ProcessStartInfo
        {
            FileName = "ffmpeg",
            Arguments = ffmpegArgs,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        using var ffmpegProcess = Process.Start(ffmpegPsi)
            ?? throw new InvalidOperationException("Failed to start ffmpeg. Is it installed and on PATH?");

        _ffmpegProcess = ffmpegProcess;

        lock (_statsLock)
        {
            Stats.LastError = null;
        }

        PublishStats();

        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var unpublishTask = signals.WaitForUnpublishAsync(streamPath, sessionCts.Token);
        _ = unpublishTask.ContinueWith(
            _ => sessionCts.Cancel(),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        using var stderrCts = CancellationTokenSource.CreateLinkedTokenSource(sessionCts.Token);
        var ffmpegStderrTask = CollectStderrAsync(ffmpegProcess, stderrCts.Token);

        var bitmapA = CreateFrameBitmap();
        var bitmapB = CreateFrameBitmap();
        var useA = true;

        var buffer = new byte[_frameBytes];
        var frameTimer = Stopwatch.StartNew();
        var framesInWindow = 0;
        var gotFirstFrame = false;
        string? sessionError = null;

        try
        {
            var stream = ffmpegProcess.StandardOutput.BaseStream;

            while (!sessionCts.Token.IsCancellationRequested &&
                   !ffmpegProcess.HasExited &&
                   signals.IsPublished(streamPath))
            {
                if (!await ReadExactAsync(stream, buffer, sessionCts.Token).ConfigureAwait(false))
                {
                    break;
                }

                var bitmap = useA ? bitmapA : bitmapB;
                useA = !useA;

                using (var fb = bitmap.Lock())
                {
                    Marshal.Copy(buffer, 0, fb.Address, buffer.Length);
                }

                if (!gotFirstFrame)
                {
                    gotFirstFrame = true;
                    lock (_statsLock)
                    {
                        Stats.Streaming = true;
                        Stats.LastError = null;
                    }

                    PublishStats();
                }

                framesInWindow++;
                if (frameTimer.ElapsedMilliseconds >= 1000)
                {
                    lock (_statsLock)
                    {
                        Stats.FrameCount += framesInWindow;
                        Stats.Fps = framesInWindow * 1000.0 / frameTimer.ElapsedMilliseconds;
                    }

                    framesInWindow = 0;
                    frameTimer.Restart();
                    PublishStats();
                }

                FrameReady?.Invoke(bitmap);
            }
        }
        catch (OperationCanceledException) when (sessionCts.Token.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            // publisher disconnected
        }
        finally
        {
            stderrCts.Cancel();
            KillProcess(ffmpegProcess);
            _ffmpegProcess = null;

            string ffmpegStderr;
            try
            {
                ffmpegStderr = await ffmpegStderrTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                ffmpegStderr = string.Empty;
            }

            try
            {
                await ffmpegProcess.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                ffmpegProcess.WaitForExit(1000);
            }

            if (!gotFirstFrame && signals.IsPublished(streamPath) && !ct.IsCancellationRequested)
            {
                sessionError = DescribeSessionEnd(ffmpegProcess, ffmpegStderr, false, port, pullUrl);
            }
        }

        return new FfmpegDecodeAttempt(gotFirstFrame, sessionError);
    }

    private static bool StreamPathMatches(string streamPath, string app, string streamKey)
    {
        var expected = RtmpEndpoints.BuildStreamPath(app, streamKey);
        var actual = "/" + streamPath.Trim().TrimStart('/').TrimEnd('/');
        expected = expected.TrimEnd('/');
        return string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
    }

    private WriteableBitmap CreateFrameBitmap() =>
        new(
            new PixelSize(_width, _height),
            new Vector(96, 96),
            PixelFormat.Bgra8888,
            AlphaFormat.Premul);

    private static string? DescribeSessionEnd(
        Process process,
        string stderr,
        bool gotFirstFrame,
        int port,
        string pullUrl)
    {
        if (gotFirstFrame)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(stderr))
        {
            if (stderr.Contains("Output file does not contain any stream", StringComparison.OrdinalIgnoreCase))
            {
                return "Waiting for video from publisher. If this persists, set DJI/OBS to H.264 (not H.265).";
            }

            if (stderr.Contains("Connection refused", StringComparison.OrdinalIgnoreCase) ||
                stderr.Contains("Cannot open connection", StringComparison.OrdinalIgnoreCase))
            {
                return $"FFmpeg could not pull {pullUrl}. The RTMP server may still be starting.";
            }

            if (stderr.Contains("Address already in use", StringComparison.OrdinalIgnoreCase))
            {
                return $"Port {port} is already in use. Stop other RTMP servers and try again.";
            }

            return stderr;
        }

        if (process.HasExited && process.ExitCode != 0)
        {
            return $"FFmpeg exited with code {process.ExitCode}.";
        }

        return null;
    }

    private static async Task<string> CollectStderrAsync(Process process, CancellationToken ct)
    {
        var recent = new StringBuilder();

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var line = await process.StandardError.ReadLineAsync(ct).ConfigureAwait(false);
                if (line == null)
                {
                    break;
                }

                if (recent.Length > 4000)
                {
                    recent.Clear();
                }

                recent.AppendLine(line);
            }
        }
        catch (OperationCanceledException)
        {
            // expected on shutdown
        }
        catch (IOException)
        {
            // process pipe closed
        }

        return recent.ToString().Trim();
    }

    private static void EnsurePortAvailable(int port)
    {
        try
        {
            using var listener = new TcpListener(IPAddress.Any, port);
            listener.Start();
            listener.Stop();
        }
        catch (SocketException)
        {
            throw new InvalidOperationException(
                $"Port {port} is already in use. Stop the other process using it and try again.");
        }
    }

    private void KillFfmpegProcess()
    {
        KillProcess(_ffmpegProcess);
        _ffmpegProcess = null;
    }

    private static void KillProcess(Process? process)
    {
        if (process == null || process.HasExited)
        {
            return;
        }

        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch
        {
            // ignored
        }

        try
        {
            process.WaitForExit(1000);
        }
        catch
        {
            // ignored
        }
    }

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), ct)
                .ConfigureAwait(false);
            if (read == 0)
            {
                return false;
            }

            offset += read;
        }

        return true;
    }

    private void PublishStats()
    {
        StreamStats snapshot;
        lock (_statsLock)
        {
            snapshot = new StreamStats
            {
                Listening = Stats.Listening,
                Streaming = Stats.Streaming,
                PublisherConnected = Stats.PublisherConnected,
                FrameCount = Stats.FrameCount,
                Width = Stats.Width,
                Height = Stats.Height,
                Fps = Stats.Fps,
                LastError = Stats.LastError,
            };
        }

        StatsUpdated?.Invoke(snapshot);
    }
}
