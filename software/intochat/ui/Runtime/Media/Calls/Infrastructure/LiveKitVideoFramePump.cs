using System.Threading.Channels;
using LiveKit.Rtc;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Calls.Infrastructure;

internal sealed class LiveKitVideoFramePump(TimeProvider clock, ILogger logger)
{
    private static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(1);

    private readonly record struct VideoSample(byte[] Rgba, int Width, int Height);

    public async Task PumpAsync(
        RemoteVideoTrack track,
        Func<byte[], int, int, byte[]?> encodeRgbaToJpeg,
        IRealtimeClientSession session,
        CancellationToken ct)
    {
        var channel = Channel.CreateBounded<VideoSample>(new BoundedChannelOptions(2)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.DropOldest,
        });

        var sender = SendSamplesAsync(channel.Reader, encodeRgbaToJpeg, session, ct);
        try
        {
            await ReadFramesAsync(track, channel.Writer, ct).ConfigureAwait(false);
        }
        finally
        {
            channel.Writer.TryComplete();
            await sender.ConfigureAwait(false);
        }
    }

    private async Task ReadFramesAsync(RemoteVideoTrack track, ChannelWriter<VideoSample> writer, CancellationToken ct)
    {
        var lastSampledAt = long.MinValue;
        try
        {
            await using var stream = VideoStream.FromTrack(track, format: LiveKit.Proto.VideoBufferType.Rgba, capacity: 2);
            await foreach (var frameEvent in stream.WithCancellation(ct).ConfigureAwait(false))
            {
                var now = clock.GetTimestamp();
                if (lastSampledAt != long.MinValue && clock.GetElapsedTime(lastSampledAt) < SampleInterval) { continue; }
                lastSampledAt = now;
                var frame = frameEvent.Frame;
                if (frame.Data is { Length: > 0 }) { writer.TryWrite(new VideoSample(frame.Data.ToArray(), frame.Width, frame.Height)); }
            }
        }
        catch (OperationCanceledException) { logger.LogDebug("LiveKit video stream pump cancelled."); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException or TimeoutException) { logger.LogDebug(ex, "LiveKit video stream pump ended."); }
    }

    private async Task SendSamplesAsync(
        ChannelReader<VideoSample> reader,
        Func<byte[], int, int, byte[]?> encodeRgbaToJpeg,
        IRealtimeClientSession session,
        CancellationToken ct)
    {
        try
        {
            await foreach (var sample in reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                var jpeg = encodeRgbaToJpeg(sample.Rgba, sample.Width, sample.Height);
                if (jpeg is not { Length: > 0 }) { continue; }

                await session.SendAsync(
                    new CreateConversationItemRealtimeClientMessage(new RealtimeConversationItem([new DataContent(jpeg, "image/jpeg")])),
                    ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or ObjectDisposedException or TimeoutException or System.Net.WebSockets.WebSocketException) { logger.LogDebug(ex, "LiveKit video encoder stage stopped."); }
    }
}
