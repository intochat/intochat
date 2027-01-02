using System.Net;
using System.Text;
using System.Text.Json;
using Concentus;
using Concentus.Enums;
using Concentus.Oggfile;
using Microsoft.AspNetCore.Http;
using Nvidia.Software.Spark.Internal;
using Xunit;

namespace Nvidia.Software.Spark.Specs;

public sealed class NvidiaSparkFacts
{
    [Fact]
    public void OptionsValidatorAcceptsDefaultsAndRejectsRelativeEndpoints()
    {
        var validator = new NvidiaSparkOptionsValidator();
        Assert.True(validator.Validate(null, new NvidiaSparkOptions()).Succeeded);

        var badVllm = new NvidiaSparkOptions { VllmEndpoint = new Uri("/relative", UriKind.Relative) };
        Assert.True(validator.Validate(null, badVllm).Failed);

        var badLlama = new NvidiaSparkOptions { LlamaEndpoint = new Uri("/relative", UriKind.Relative) };
        Assert.True(validator.Validate(null, badLlama).Failed);

        var badWs = new NvidiaSparkOptions { PersonaPlexWsEndpoint = new Uri("/relative", UriKind.Relative) };
        Assert.True(validator.Validate(null, badWs).Failed);
        Assert.True(validator.Validate(null, new NvidiaSparkOptions { ClusterName = " " }).Failed);
        Assert.True(validator.Validate(null, new NvidiaSparkOptions { ClusterName = new string('a', 65) }).Failed);
    }

    [Fact]
    public void ParseMemInfoComputesGibAndSwapAccurately()
    {
        const string sample = """
            MemTotal:       126877696 kB
            MemFree:         20971520 kB
            MemAvailable:   115343360 kB
            SwapTotal:       15728640 kB
            SwapFree:        15728640 kB
            """;

        var mem = NvidiaSparkClusterService.ParseMemInfo(sample);
        Assert.Equal(121.0, mem.TotalGib);
        Assert.Equal(110.0, mem.FreeGib);
        Assert.Equal(11.0, mem.UsedGib);
        Assert.Equal(0.0, mem.SwapUsedGib);

        const string swapped = """
            MemTotal:       126877696 kB
            MemAvailable:    10485760 kB
            SwapTotal:       15728640 kB
            SwapFree:        10485760 kB
            """;
        var memSwap = NvidiaSparkClusterService.ParseMemInfo(swapped);
        Assert.Equal(5.0, memSwap.SwapUsedGib);
    }

    [Fact]
    public void ParseMemInfoReadsSwapCountersAndPressureWhenTheTextGoesOnWithThem()
    {
        const string more = """
            MemTotal:       126877696 kB
            MemAvailable:   115343360 kB
            pswpin 512
            pswpout 1024
            some avg10=1.25 avg60=0.40 avg300=0.10 total=81234
            full avg10=0.50 avg60=0.20 avg300=0.05 total=40021
            """;

        // The same count of pages is sixteen times as much memory on a kernel with 64 KiB pages.
        var small = NvidiaSparkClusterService.ParseMemInfo($"{more}\npagesize 4096\n");
        Assert.Equal((2.0, 4.0), (small.SwappedInMib, small.SwappedOutMib));
        Assert.Equal((1.25, 0.5), (small.PressureSomeAvg10, small.PressureFullAvg10));
        Assert.Equal(121.0, small.TotalGib);
        Assert.Equal(32.0, NvidiaSparkClusterService.ParseMemInfo($"{more}\npagesize 65536\n").SwappedInMib);

        var unknownPageSize = NvidiaSparkClusterService.ParseMemInfo(more);
        Assert.Null(unknownPageSize.SwappedInMib);
        Assert.Null(NvidiaSparkClusterService.ParseMemInfo("MemTotal: 1 kB").PressureFullAvg10);
    }

    [Fact]
    public void AMetricsPageInTheEnginesFormatParsesIntoTheEngineBlock()
    {
        var engine = NvidiaSparkClusterService.ParseEngineMetrics(NvidiaSparkBenchFacts.Recorded("vllm-metrics.txt"));

        Assert.Equal(
            new SparkEngineWire(Drafts: 12_040, DraftTokens: 24_080, AcceptedTokens: 15_010, VerifiedTokens: 21_340, RequestsRunning: 2, RequestsWaiting: 1, KvCacheUse: 0.0817),
            engine);
    }

    [Fact]
    public void EngineMetricsAddUpSeriesReadOddLabelsAndLeaveOutWhatIsNotThere()
    {
        var engine = NvidiaSparkClusterService.ParseEngineMetrics("""
            vllm:num_requests_running{engine="0",model_name="a } \"b\" 9"} 1.0
            vllm:num_requests_running{engine="1",model_name="a"} 2.0 1767225600000
            vllm:kv_cache_usage_perc{engine="0"} 0.25
            vllm:kv_cache_usage_perc{engine="1"} 0.75
            vllm:num_requests_waiting NaN
            vllm:broken{engine="0
            """);

        Assert.Equal(new SparkEngineWire(RequestsRunning: 3, KvCacheUse: 0.75), engine);
    }

    [Fact]
    public void IsPrivateOrLoopbackAllowsLanAndTailscaleAndRejectsPublicIps()
    {
        static bool CheckIp(string ip)
        {
            var ctx = new DefaultHttpContext();
            ctx.Connection.RemoteIpAddress = IPAddress.Parse(ip);
            return NvidiaSparkEndpoints.IsPrivateOrLoopback(ctx);
        }

        Assert.True(CheckIp("127.0.0.1"));
        Assert.True(CheckIp("::1"));
        Assert.True(CheckIp("192.168.50.38"));
        Assert.True(CheckIp("10.0.0.12"));
        Assert.True(CheckIp("172.16.5.9"));
        Assert.True(CheckIp("100.64.12.34")); // Tailscale CGNAT
        Assert.True(CheckIp("::ffff:192.168.50.10"));
        Assert.False(CheckIp("8.8.8.8"));
        Assert.False(CheckIp("1.1.1.1"));
        Assert.False(CheckIp("172.32.0.1"));
    }

    [Fact]
    public void MetricsAccumulatesAndResetsCleanly()
    {
        var metrics = new NvidiaSparkMetrics();
        metrics.Record(new SparkMetricEntryWire(1.0, "/v1/chat/completions", "deepseek-v4-flash", "deepseek-v4-flash", false, 200, 1000.0, 220.0, 120, 48, 168, 45.2, 2, ["a", "b"]));
        metrics.Record(new SparkMetricEntryWire(2.0, "/v1/chat/completions", "deepseek-v4-flash", "deepseek-v4-flash", false, 200, 1000.0, 180.0, 80, 52, 132, 48.0, 0, []));
        metrics.Record(new SparkMetricEntryWire(5.0, "/v1/chat/completions", "muse-glimmer-1.5-uncensored", "muse-glimmer-1.5-uncensored", false, 500, 200.0, null, 10, 0, 10, null, 0, []));

        var snap = metrics.Snapshot();
        Assert.Equal(3, snap.Count);
        Assert.Equal(210, snap.TotalPromptTokens);
        Assert.Equal(100, snap.TotalCompletionTokens);
        Assert.Equal(310, snap.TotalTokens);
        Assert.Equal(2, snap.TotalToolCalls);
        Assert.Equal(46.6, snap.ByModel["deepseek-v4-flash"].MeanTokPerSec);
        Assert.Equal(200.0, snap.ByModel["deepseek-v4-flash"].MeanTtftMs);
        Assert.Equal(1, snap.ByModel["muse-glimmer-1.5-uncensored"].Errors);

        var reset = metrics.Reset();
        Assert.True(reset.Reset);
        Assert.Equal(0, metrics.Snapshot().Count);
    }

    [Fact]
    public void ConcentusOggWriteAndBlockingChunkReadStreamRoundTripsPcmIncrementally()
    {
        var encoder = OpusCodecFactory.CreateEncoder(24_000, 1, OpusApplication.OPUS_APPLICATION_VOIP);
        var decoder = OpusCodecFactory.CreateDecoder(24_000, 1);

        using var encodedSink = new MemoryStream();
        var writer = new OpusOggWriteStream(encoder, encodedSink, fileTags: null, inputSampleRate: 24_000, resamplerQuality: 5, leaveOpen: true)
        {
            MaxAudioLengthPerPage = TimeSpan.FromMilliseconds(40),
        };

        var demuxer = new NvidiaSparkPersonaPlexBridge.OggOpusDemuxer();
        var pcmBuf = new short[5760];
        var frame = new short[960];
        for (var i = 0; i < frame.Length; i++)
        {
            frame[i] = (short)(Math.Sin(2.0 * Math.PI * 440.0 * i / 24_000.0) * 12_000);
        }

        // Emit 5 frames (200 ms = 4800 samples) incrementally and verify Ogg pages decode immediately without Finish()
        var emittedChunks = 0;
        var decodedSamples = 0;
        for (var f = 0; f < 5; f++)
        {
            writer.WriteSamples(frame, 0, frame.Length);
            if (encodedSink.Length > 0)
            {
                emittedChunks++;
                var bytes = encodedSink.GetBuffer().AsSpan(0, (int)encodedSink.Length);
                foreach (var pkt in demuxer.Feed(bytes))
                {
                    var n = decoder.Decode(pkt, pcmBuf, pcmBuf.Length, false);
                    if (n > 0) { decodedSamples += n; }
                }
                encodedSink.Position = 0;
                encodedSink.SetLength(0);
            }
        }
        Assert.True(emittedChunks >= 4, $"Expected >= 4 incremental Ogg page emissions, got {emittedChunks}");
        Assert.Equal(4800, decodedSamples);

        // Verify Int16 byte round-trip + 16k -> 24k resampling helper
        var pcm16k = Enumerable.Range(0, 320).Select(i => (short)(i * 20)).ToArray();
        var raw = NvidiaSparkPersonaPlexBridge.Int16ToBytes(pcm16k);
        Assert.Equal(pcm16k, NvidiaSparkPersonaPlexBridge.BytesToInt16(raw));
        var resampled = NvidiaSparkPersonaPlexBridge.ResampleLinear(pcm16k, 16_000, 24_000);
        Assert.Equal(480, resampled.Length);
    }

    [Fact]
    public void RewriteChatPayloadClampsMaxTokensAgainstConfiguredContextLimit()
    {
        var bigPrompt = new string('x', 30_000); // ~10,000 est tokens
        var json = $$"""{"model":"intochat/auto","stream":true,"max_tokens":8192,"messages":[{"role":"user","content":"{{bigPrompt}}"}]}""";
        using var doc = JsonDocument.Parse(json);
        var rewritten = NvidiaSparkEndpoints.RewriteChatPayload(doc.RootElement, "deepseek-v4-flash", stream: true, maxModelLen: 12_288);
        using var outDoc = JsonDocument.Parse(rewritten);

        Assert.Equal("deepseek-v4-flash", outDoc.RootElement.GetProperty("model").GetString());
        var clamped = outDoc.RootElement.GetProperty("max_tokens").GetInt32();
        Assert.InRange(clamped, 256, 2_200);
        Assert.True(outDoc.RootElement.GetProperty("stream_options").GetProperty("include_usage").GetBoolean());
    }
}
