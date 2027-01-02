using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Software.Assistant.Contracts;
using IntoChat.Software.Assistant.Internal.Provisioning;
using IntoChat.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Assistant.Specs.Steps;

[Binding]
public sealed class Day0HydrationAndMemoryGovernorSteps : IAsyncDisposable
{
    private const long GiB = 1024L * 1024L * 1024L;

    private byte[] _artifactBytes = [];
    private string _artifactSha256 = string.Empty;
    private string? _tempCacheDir;
    private ModelManifest? _manifest;
    private int _cutoffBytes;
    private bool _sawRangeHeader;
    private long _rangeStartRequested;
    private string? _downloadedDir;

    private LocalMemoryGovernor? _governor;
    private bool _qwen8bUnloaded;
    private readonly MeterListener _meterListener;
    private long _downloadBytesMetric;
    private long _sha256VerifiedMetric;
    private long _governorEvictionsMetric;

    public Day0HydrationAndMemoryGovernorSteps()
    {
        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (string.Equals(instrument.Meter.Name, IntoChatTelemetry.Meter.Name, StringComparison.Ordinal))
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _meterListener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            switch (instrument.Name)
            {
                case "intochat.provisioner.download_bytes":
                    Interlocked.Add(ref _downloadBytesMetric, measurement);
                    break;
                case "intochat.provisioner.sha256_verified":
                    Interlocked.Add(ref _sha256VerifiedMetric, measurement);
                    break;
                case "intochat.memory_governor.evictions":
                    Interlocked.Add(ref _governorEvictionsMetric, measurement);
                    break;
            }
        });
        _meterListener.Start();
    }

    [Given("a deterministic 256 KiB model artifact served by a resumable HTTP Range server")]
    public void GivenDeterministicArtifactAndRangeServer()
    {
        _artifactBytes = new byte[256 * 1024];
        for (var i = 0; i < _artifactBytes.Length; i++)
        {
            _artifactBytes[i] = (byte)((i * 31 + 17) & 0xFF);
        }

        _artifactSha256 = Convert.ToHexStringLower(SHA256.HashData(_artifactBytes));
        _cutoffBytes = (int)(_artifactBytes.Length * 0.45);
        _tempCacheDir = Directory.CreateTempSubdirectory("intochat-stage05-bdd-").FullName;

        _manifest = new ModelManifest(
            Id: new ModelId("lfm3-1.7b-test"),
            DisplayName: "LFM 3 1.7B Test",
            PreferredRuntime: RuntimeId.LlamaCpp,
            Abilities: ModelAbilities.Text | ModelAbilities.Tools,
            LicenseSpdx: "Apache-2.0",
            Zone: DistributionZone.PostInstallVerified,
            MinReliableContextTokens: 16_384,
            MaxContextTokens: 32_768,
            MinVramOrUnifiedBytes: 2L * GiB,
            Artifacts:
            [
                new ModelArtifact(
                    "lfm3-1.7b-test.gguf",
                    new Uri("http://127.0.0.1:9/artifacts/a1b2c3d4e5f60718293a4b5c6d7e8f9012345678/lfm3-1.7b-test.gguf"),
                    _artifactBytes.Length,
                    _artifactSha256),
            ]);
    }

    [When("the first download stops at 45 percent and resumes on a fresh downloader instance")]
    public async Task WhenFirstDownloadStopsAt45PercentAndResumes()
    {
        var opts = Options.Create(new AssistantOptions { ModelCacheDirectory = _tempCacheDir });
        var sink = new RecordingSink();

        // Phase 1: Simulate partial 45% download interrupted by process crash/kill.
        using (var firstHandler = new RangeStubHandler(_artifactBytes, _cutoffBytes, failAtCutoff: true, onRange: (_, _) => { }))
        using (var firstHttp = CreateScopedHttpClient(firstHandler))
        {
            var downloader1 = new ResumableCasDownloader(new ArtifactDownloadHttpClient(firstHttp), IntoChat.Testing.TestSovereignHome.At(_tempCacheDir!), options: opts);
            await Assert.ThrowsAnyAsync<Exception>(() =>
                downloader1.DownloadAndVerifyManifestAsync(_manifest!, null, sink, CancellationToken.None));
        }

        var partPath = Path.Combine(_tempCacheDir!, "lfm3-1.7b-test", "lfm3-1.7b-test.gguf.part");
        Assert.True(File.Exists(partPath));
        Assert.Equal(_cutoffBytes, new FileInfo(partPath).Length);

        // Phase 2: Fresh downloader instance resumes via HTTP Range: bytes=<45%>-
        using var secondHandler = new RangeStubHandler(_artifactBytes, _cutoffBytes, failAtCutoff: false, onRange: (hasRange, from) =>
        {
            _sawRangeHeader = hasRange;
            _rangeStartRequested = from;
        });
        using var secondHttp = CreateScopedHttpClient(secondHandler);
        var downloader2 = new ResumableCasDownloader(new ArtifactDownloadHttpClient(secondHttp), IntoChat.Testing.TestSovereignHome.At(_tempCacheDir!), options: opts);
        _downloadedDir = await downloader2.DownloadAndVerifyManifestAsync(_manifest!, "\"etag-v1\"", sink, CancellationToken.None);
    }

    private static HttpClient CreateScopedHttpClient(HttpMessageHandler handler)
    {
        var services = new ServiceCollection();
        services.AddHttpClient("range-test").ConfigurePrimaryHttpMessageHandler(() => handler);
        using var sp = services.BuildServiceProvider();
        return sp.GetRequiredService<IHttpClientFactory>().CreateClient("range-test");
    }

    [Then("the resumed download uses HTTP Range from 45 percent and verifies SHA-256 cleanly")]
    public async Task ThenResumedDownloadUsesRangeAndVerifiesSha256()
    {
        Assert.True(_sawRangeHeader);
        Assert.Equal(_cutoffBytes, _rangeStartRequested);
        Assert.NotNull(_downloadedDir);

        var finalFile = Path.Combine(_downloadedDir!, "lfm3-1.7b-test.gguf");
        Assert.True(File.Exists(finalFile));
        Assert.Equal(_artifactBytes.Length, new FileInfo(finalFile).Length);
        Assert.True(await ResumableCasDownloader.VerifySha256Async(finalFile, _artifactSha256, CancellationToken.None));
        Assert.True(Volatile.Read(ref _downloadBytesMetric) > 0, "Expected non-zero intochat.provisioner.download.bytes metric.");
        Assert.True(Volatile.Read(ref _sha256VerifiedMetric) >= 1, "Expected intochat.provisioner.sha256_verified >= 1.");
    }

    [Given("a 16GB VRAM machine with {string} currently loaded")]
    public async Task Given16GbVramWithModelLoaded(string loadedModelId)
    {
        var usableVram = (16L * GiB) - LlamaCppVramFitCalculator.DefaultDesktopReserveCpuPerceptionBytes;
        _governor = new LocalMemoryGovernor(TimeProvider.System, usableVramBytes: usableVram);
        _qwen8bUnloaded = false;

        await _governor.AcquireGpuSlotAsync(
            new ModelId(loadedModelId),
            6L * GiB,
            _ =>
            {
                _qwen8bUnloaded = true;
                return ValueTask.CompletedTask;
            });
    }

    [When("a Hard turn requests {string} requiring 9.0 GB VRAM")]
    public async Task WhenHardTurnRequests14BModel(string incomingModelId)
    {
        await _governor!.AcquireGpuSlotAsync(
            new ModelId(incomingModelId),
            9L * GiB,
            static _ => ValueTask.CompletedTask);
    }

    [Then("LocalMemoryGovernor cleanly unloads {string} before starting {string} with zero OOM")]
    public void ThenGovernorUnloadsPreviousModelBeforeStartingNew(string evictedModel, string activeModel)
    {
        Assert.True(_qwen8bUnloaded, $"Expected '{evictedModel}' to be cleanly unloaded before loading '{activeModel}'.");
        Assert.Single(_governor!.LoadedModels);
        Assert.Equal(activeModel, _governor.LoadedModels[0].Value);
        Assert.True(_governor.ActiveAllocatedVramBytes <= _governor.UsableVramBytes);
        Assert.True(Volatile.Read(ref _governorEvictionsMetric) >= 1, "Expected intochat.ai.memory_governor.evictions >= 1.");
    }

    public async ValueTask DisposeAsync()
    {
        _meterListener.Dispose();
        if (_governor is not null)
        {
            await _governor.DisposeAsync();
        }

        if (_tempCacheDir is not null && Directory.Exists(_tempCacheDir))
        {
            Directory.Delete(_tempCacheDir, recursive: true);
        }
    }

    private sealed class RecordingSink : IModelDownloadProgressSink
    {
        public ValueTask OnProgressAsync(long bytesReceived, long totalBytes, string? etag, long speedBytesPerSec, int? etaSeconds, CancellationToken ct)
            => ValueTask.CompletedTask;

        public ValueTask OnVerifyingAsync(long totalBytes, string? etag, CancellationToken ct)
            => ValueTask.CompletedTask;
    }

    private sealed class RangeStubHandler(
        byte[] payload,
        int cutoffBytes,
        bool failAtCutoff,
        Action<bool, long> onRange) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var range = request.Headers.Range?.Ranges.FirstOrDefault();
            if (range is { From: { } from })
            {
                onRange(true, from);
                var slice = payload[(int)from..];
                var resp = new HttpResponseMessage(HttpStatusCode.PartialContent)
                {
                    Content = new ByteArrayContent(slice),
                };
                resp.Headers.ETag = new EntityTagHeaderValue("\"etag-v1\"");
                resp.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, payload.Length - 1, payload.Length);
                return Task.FromResult(resp);
            }

            onRange(false, 0);
            if (failAtCutoff)
            {
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StreamContent(new TruncatingStream(payload, cutoffBytes)),
                };
                resp.Headers.ETag = new EntityTagHeaderValue("\"etag-v1\"");
                return Task.FromResult(resp);
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(payload),
            });
        }
    }

    private sealed class TruncatingStream(byte[] data, int cutoff) : Stream
    {
        private int _pos;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => data.Length;
        public override long Position { get => _pos; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_pos >= cutoff)
            {
                throw new IOException("Simulated network drop at 45%.");
            }

            var toCopy = Math.Min(count, cutoff - _pos);
            Buffer.BlockCopy(data, _pos, buffer, offset, toCopy);
            _pos += toCopy;
            return toCopy;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
