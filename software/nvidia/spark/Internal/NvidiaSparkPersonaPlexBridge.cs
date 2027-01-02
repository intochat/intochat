using System.Buffers.Binary;
using System.Net.WebSockets;
using System.Text;
using Concentus;
using Concentus.Enums;
using Concentus.Oggfile;

namespace Nvidia.Software.Spark.Internal;

internal sealed class NvidiaSparkPersonaPlexBridge : IDisposable
{
    private const int MoshiSampleRate = 24_000;
    private const int FrameSamples = 960; // 40 ms @ 24 kHz
    private readonly SemaphoreSlim _sessionGate = new(1, 1);
    private readonly Lock _activeCtsLock = new();
    private CancellationTokenSource? _activeSessionCts;

    public async Task RunAsync(
        WebSocket clientSocket,
        Uri personaplexWsBase,
        string voice,
        string prompt,
        int inputRate,
        int outputRate,
        CancellationToken ct)
    {
        var inRate = Math.Clamp(inputRate, 8_000, 48_000);
        var outRate = Math.Clamp(outputRate, 8_000, 48_000);

        CancellationTokenSource? priorCts;
        lock (_activeCtsLock)
        {
            priorCts = _activeSessionCts;
        }

        if (priorCts is not null)
        {
            try { await priorCts.CancelAsync().ConfigureAwait(false); }
            catch (ObjectDisposedException) { }
        }

        await _sessionGate.WaitAsync(ct).ConfigureAwait(false);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lock (_activeCtsLock)
        {
            _activeSessionCts = cts;
        }

        ClientWebSocket? upstream = null;
        try
        {
            var targetBuilder = new UriBuilder(personaplexWsBase)
            {
                Path = "/api/chat",
                Query = $"voice_prompt={Uri.EscapeDataString(voice)}&text_prompt={Uri.EscapeDataString(prompt)}",
            };

            upstream = new ClientWebSocket();
            upstream.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
            await upstream.ConnectAsync(targetBuilder.Uri, cts.Token).ConfigureAwait(false);

            using var oggSink = new MemoryStream();
            var opusEncoder = OpusCodecFactory.CreateEncoder(MoshiSampleRate, 1, OpusApplication.OPUS_APPLICATION_VOIP);
            var oggWriter = new OpusOggWriteStream(opusEncoder, oggSink, fileTags: null, inputSampleRate: MoshiSampleRate, resamplerQuality: 5, leaveOpen: true)
            {
                MaxAudioLengthPerPage = TimeSpan.FromMilliseconds(40),
            };

            using var sendLock = new SemaphoreSlim(1, 1);
            using var upstreamSendLock = new SemaphoreSlim(1, 1);

            var preReadyBuffer = new List<short>(MoshiSampleRate * 2);
            var readySignaled = 0;

            async Task FlushEncoderToUpstreamAsync(short[] samples24k)
            {
                if (samples24k.Length == 0 || upstream.State != WebSocketState.Open) { return; }
                await upstreamSendLock.WaitAsync(cts.Token).ConfigureAwait(false);
                try
                {
                    if (upstream.State != WebSocketState.Open) { return; }
                    oggWriter.WriteSamples(samples24k, 0, samples24k.Length);
                    if (oggSink.Length > 0)
                    {
                        var page = oggSink.GetBuffer().AsSpan(0, (int)oggSink.Length);
                        var packet = new byte[1 + page.Length];
                        packet[0] = 0x01;
                        page.CopyTo(packet.AsSpan(1));
                        oggSink.Position = 0;
                        oggSink.SetLength(0);
                        await upstream.SendAsync(packet, WebSocketMessageType.Binary, true, cts.Token).ConfigureAwait(false);
                    }
                }
                finally
                {
                    upstreamSendLock.Release();
                }
            }

            var pumpClient = Task.Run(async () =>
            {
                var buf = new byte[64 * 1024];
                var pending = new List<short>(FrameSamples * 4);
                try
                {
                    while (clientSocket.State == WebSocketState.Open && !cts.Token.IsCancellationRequested)
                    {
                        var (closed, msgType, payload) = await ReceiveFullMessageAsync(clientSocket, buf, cts.Token).ConfigureAwait(false);
                        if (closed) { break; }

                        if (msgType == WebSocketMessageType.Binary && payload.Length >= 2)
                        {
                            var samplesIn = BytesToInt16(payload);
                            var samples24k = inRate == MoshiSampleRate ? samplesIn : ResampleLinear(samplesIn, inRate, MoshiSampleRate);
                            if (Volatile.Read(ref readySignaled) == 0)
                            {
                                lock (preReadyBuffer)
                                {
                                    preReadyBuffer.AddRange(samples24k);
                                    if (preReadyBuffer.Count > MoshiSampleRate * 2)
                                    {
                                        preReadyBuffer.RemoveRange(0, preReadyBuffer.Count - (MoshiSampleRate * 2));
                                    }
                                }
                                continue;
                            }

                            pending.AddRange(samples24k);
                            while (pending.Count >= FrameSamples)
                            {
                                var chunk = pending.GetRange(0, FrameSamples).ToArray();
                                pending.RemoveRange(0, FrameSamples);
                                await FlushEncoderToUpstreamAsync(chunk).ConfigureAwait(false);
                            }
                        }
                        else if (msgType == WebSocketMessageType.Text && payload.Length > 0)
                        {
                            try
                            {
                                using var doc = JsonDocument.Parse(payload);
                                if (doc.RootElement.TryGetProperty("type", out var t)
                                    && string.Equals(t.GetString(), "stop", StringComparison.OrdinalIgnoreCase))
                                {
                                    break;
                                }
                            }
                            catch (JsonException)
                            {
                            }
                        }
                    }
                }
                catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or ObjectDisposedException)
                {
                }
            }, CancellationToken.None);

            var pumpUpstream = Task.Run(async () =>
            {
                var buf = new byte[64 * 1024];
                var opusDecoder = OpusCodecFactory.CreateDecoder(MoshiSampleRate, 1);
                var demuxer = new OggOpusDemuxer();
                var pcmBuf = new short[5760];
                try
                {
                    while (upstream.State == WebSocketState.Open && !cts.Token.IsCancellationRequested)
                    {
                        var (closed, msgType, payload) = await ReceiveFullMessageAsync(upstream, buf, cts.Token).ConfigureAwait(false);
                        if (closed) { break; }
                        if (msgType != WebSocketMessageType.Binary || payload.Length == 0) { continue; }

                        var kind = payload[0];
                        if (kind == 0x00)
                        {
                            Interlocked.Exchange(ref readySignaled, 1);
                            short[] initial;
                            lock (preReadyBuffer)
                            {
                                var usable = preReadyBuffer.Count / FrameSamples * FrameSamples;
                                initial = usable > 0 ? preReadyBuffer.GetRange(0, usable).ToArray() : [];
                                preReadyBuffer.Clear();
                            }

                            for (var i = 0; i < initial.Length; i += FrameSamples)
                            {
                                await FlushEncoderToUpstreamAsync(initial[i..(i + FrameSamples)]).ConfigureAwait(false);
                            }

                            await SendJsonTextSafeAsync(clientSocket, sendLock, $"{{\"type\":\"ready\",\"sample_rate\":{outRate}}}", cts.Token).ConfigureAwait(false);
                        }
                        else if (kind == 0x01 && payload.Length > 1)
                        {
                            foreach (var pkt in demuxer.Feed(payload.AsSpan(1)))
                            {
                                var decoded = opusDecoder.Decode(pkt, pcmBuf, pcmBuf.Length, false);
                                if (decoded <= 0) { continue; }
                                var pcm24k = pcmBuf.AsSpan(0, decoded);
                                var pcmOut = outRate == MoshiSampleRate ? pcm24k.ToArray() : ResampleLinear(pcm24k, MoshiSampleRate, outRate);
                                await SendBinarySafeAsync(clientSocket, sendLock, Int16ToBytes(pcmOut), cts.Token).ConfigureAwait(false);
                            }
                        }
                        else if (kind == 0x02 && payload.Length > 1)
                        {
                            var text = Encoding.UTF8.GetString(payload, 1, payload.Length - 1);
                            if (!string.IsNullOrEmpty(text))
                            {
                                var json = $"{{\"type\":\"text\",\"text\":{JsonSerializer.Serialize(text, NvidiaSparkJsonContext.Default.Options.GetTypeInfo(typeof(string))!)}}}";
                                await SendJsonTextSafeAsync(clientSocket, sendLock, json, cts.Token).ConfigureAwait(false);
                            }
                        }
                    }
                }
                catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or ObjectDisposedException)
                {
                }
            }, CancellationToken.None);

            try
            {
                _ = await Task.WhenAny(pumpClient, pumpUpstream).ConfigureAwait(false);
            }
            finally
            {
                await cts.CancelAsync().ConfigureAwait(false);
                if (upstream is not null)
                {
                    await CloseGracefullyAsync(upstream).ConfigureAwait(false);
                }

                await CloseGracefullyAsync(clientSocket).ConfigureAwait(false);
                try { await Task.WhenAll(pumpClient, pumpUpstream).ConfigureAwait(false); }
                catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or ObjectDisposedException) { }
            }
        }
        finally
        {
            upstream?.Dispose();
            lock (_activeCtsLock)
            {
                if (ReferenceEquals(_activeSessionCts, cts))
                {
                    _activeSessionCts = null;
                }
            }

            // A call can outlive the kernel's shutdown wait, and then the gate is already gone.
            try { _sessionGate.Release(); }
            catch (ObjectDisposedException) { }
        }
    }

    public void Dispose() => _sessionGate.Dispose();

    private static async Task CloseGracefullyAsync(WebSocket ws)
    {
        try
        {
            if (ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var closeCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(1500));
                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "closed", closeCts.Token).ConfigureAwait(false);
            }
            else if (ws.State == WebSocketState.CloseSent)
            {
                using var closeCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(1500));
                await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "closed", closeCts.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or ObjectDisposedException)
        {
            try { ws.Abort(); }
            catch (ObjectDisposedException) { }
        }
    }

    internal static short[] BytesToInt16(ReadOnlySpan<byte> bytes)
    {
        var count = bytes.Length / 2;
        var samples = new short[count];
        for (var i = 0; i < count; i++)
        {
            samples[i] = BinaryPrimitives.ReadInt16LittleEndian(bytes.Slice(i * 2, 2));
        }
        return samples;
    }

    internal static byte[] Int16ToBytes(ReadOnlySpan<short> samples)
    {
        var bytes = new byte[samples.Length * 2];
        for (var i = 0; i < samples.Length; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2, 2), samples[i]);
        }
        return bytes;
    }

    internal static short[] ResampleLinear(ReadOnlySpan<short> src, int srcRate, int dstRate)
    {
        if (srcRate == dstRate || src.Length == 0) { return src.ToArray(); }
        var dstLen = Math.Max(1, (int)Math.Round(src.Length * (dstRate / (double)srcRate)));
        var dst = new short[dstLen];
        var ratio = (src.Length - 1) / (double)Math.Max(1, dstLen - 1);
        for (var i = 0; i < dstLen; i++)
        {
            var pos = i * ratio;
            var lo = (int)pos;
            var hi = Math.Min(src.Length - 1, lo + 1);
            var frac = pos - lo;
            var val = src[lo] + ((src[hi] - src[lo]) * frac);
            dst[i] = (short)Math.Clamp((int)Math.Round(val), short.MinValue, short.MaxValue);
        }
        return dst;
    }

    private static async Task<(bool Closed, WebSocketMessageType Type, byte[] Payload)> ReceiveFullMessageAsync(
        WebSocket socket, byte[] buffer, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(buffer, ct).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close) { return (true, WebSocketMessageType.Close, []); }
            ms.Write(buffer, 0, result.Count);
        }
        while (!result.EndOfMessage);

        return (false, result.MessageType, ms.ToArray());
    }

    private static async Task SendBinarySafeAsync(WebSocket ws, SemaphoreSlim gate, byte[] bytes, CancellationToken ct)
    {
        if (ws.State != WebSocketState.Open || bytes.Length == 0) { return; }
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (ws.State == WebSocketState.Open)
            {
                await ws.SendAsync(bytes, WebSocketMessageType.Binary, true, ct).ConfigureAwait(false);
            }
        }
        finally { gate.Release(); }
    }

    private static async Task SendJsonTextSafeAsync(WebSocket ws, SemaphoreSlim gate, string json, CancellationToken ct)
    {
        if (ws.State != WebSocketState.Open) { return; }
        var bytes = Encoding.UTF8.GetBytes(json);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (ws.State == WebSocketState.Open)
            {
                await ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
            }
        }
        finally { gate.Release(); }
    }

    internal sealed class OggOpusDemuxer
    {
        private readonly List<byte> _rx = [];
        private readonly List<byte> _pkt = [];

        public List<byte[]> Feed(ReadOnlySpan<byte> chunk)
        {
            _rx.AddRange(chunk);
            var outPkts = new List<byte[]>();
            while (_rx.Count >= 27)
            {
                if (_rx[0] != (byte)'O' || _rx[1] != (byte)'g' || _rx[2] != (byte)'g' || _rx[3] != (byte)'S')
                {
                    _rx.RemoveAt(0);
                    continue;
                }

                var segCount = _rx[26];
                var hdrLen = 27 + segCount;
                if (_rx.Count < hdrLen) { break; }

                var payloadLen = 0;
                for (var i = 0; i < segCount; i++)
                {
                    payloadLen += _rx[27 + i];
                }

                if (_rx.Count < hdrLen + payloadLen) { break; }

                var off = hdrLen;
                for (var i = 0; i < segCount; i++)
                {
                    var segLen = _rx[27 + i];
                    for (var k = 0; k < segLen; k++)
                    {
                        _pkt.Add(_rx[off + k]);
                    }
                    off += segLen;
                    if (segLen < 255)
                    {
                        if (_pkt.Count > 0 && !IsHeaderPacket(_pkt))
                        {
                            outPkts.Add([.. _pkt]);
                        }
                        _pkt.Clear();
                    }
                }

                _rx.RemoveRange(0, hdrLen + payloadLen);
            }

            return outPkts;
        }

        private static bool IsHeaderPacket(List<byte> p) => p.Count >= 8 && (
            (p[0] == 'O' && p[1] == 'p' && p[2] == 'u' && p[3] == 's' && p[4] == 'H' && p[5] == 'e' && p[6] == 'a' && p[7] == 'd') ||
            (p[0] == 'O' && p[1] == 'p' && p[2] == 'u' && p[3] == 's' && p[4] == 'T' && p[5] == 'a' && p[6] == 'g' && p[7] == 's'));
    }
}
