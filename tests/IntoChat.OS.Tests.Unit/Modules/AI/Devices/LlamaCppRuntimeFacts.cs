using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Tests.Unit.Modules.Devices;

public sealed class LlamaCppRuntimeFacts : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const long GiB = 1024L * 1024L * 1024L;

    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "intochat-llamacpp-facts-" + Guid.NewGuid().ToString("N"));

    public LlamaCppRuntimeFacts()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup in temp directory.
        }
    }

    [Fact]
    public async Task UncensoredQwen4AndLfm3AreInTheCatalog()
    {
        var (runtime, _, _, _) = CreateRuntime();
        var cards = await runtime.Catalog(Ct).ToArrayAsync(Ct);

        Assert.Contains(cards, c => c.Id == KnownModels.Qwen435BA3BUncensored.Id);
        Assert.Contains(cards, c => c.Id == KnownModels.Lfm317BUncensored.Id);
    }

    [Fact]
    public void BuildServerArgumentsAppliesCpuMoeAndMmapOn16GbVram64GbRam()
    {
        var rtx5080 = new Hardware(64 * GiB, 16 * GiB, [Accelerator.Cpu, Accelerator.Cuda]);

        var args = LlamaCppModels.BuildServerArguments(
            LlamaCppModels.Qwen435BA3BUncensored,
            weightsPath: "/models/qwen4.gguf",
            mmprojPath: null,
            port: 18080,
            contextWindowTokens: 32_768,
            rtx5080);

        Assert.Contains("--jinja", args);
        Assert.Contains("--cpu-moe", args);
        Assert.Contains("--load-mode", args);
        Assert.Contains("mmap", args);
        Assert.Contains("-fa", args);
        Assert.Contains("q8_0", args);
        Assert.Equal(Fit.Good, FitRule.Of(KnownModels.Qwen435BA3BUncensored, rtx5080));
    }

    [Fact]
    public void BuildServerArgumentsUsesNativeJinjaTemplateForQwen25Coder14B()
    {
        var rtx5080 = new Hardware(64 * GiB, 16 * GiB, [Accelerator.Cpu, Accelerator.Cuda]);

        Assert.Null(LlamaCppModels.Qwen25Coder14BUncensored.ChatTemplate);

        var args = LlamaCppModels.BuildServerArguments(
            LlamaCppModels.Qwen25Coder14BUncensored,
            weightsPath: "/models/qwen25-coder-14b.gguf",
            mmprojPath: null,
            port: 18081,
            contextWindowTokens: 32_768,
            rtx5080);

        Assert.Contains("--jinja", args);
        Assert.DoesNotContain("--chat-template", args);
    }

    [Fact]
    public async Task InstallDownloadsBinaryAndGgufVerifiesSha256AndSupportsRemove()
    {
        var (runtime, modelDir, binDir, host) = CreateRuntime();
        Assert.Empty(await runtime.Installed(Ct).ToArrayAsync(Ct));

        var states = await runtime.Install(KnownModels.Lfm317BUncensored.Id, Ct)
            .Select(static p => p.State)
            .ToArrayAsync(Ct);

        Assert.Contains(InstallState.Downloading, states);
        Assert.Contains(InstallState.Verifying, states);
        Assert.Equal(InstallState.Ready, states[^1]);

        var installed = await runtime.Installed(Ct).ToArrayAsync(Ct);
        Assert.Contains(installed, c => c.Id == KnownModels.Lfm317BUncensored.Id);
        Assert.True(Directory.Exists(Path.Combine(binDir, "test-v1")));
        Assert.True(Directory.Exists(Path.Combine(modelDir, KnownModels.Lfm317BUncensored.Id.Value)));

        var chat = runtime.Chat(KnownModels.Lfm317BUncensored.Id);
        Assert.NotNull(chat);

        await runtime.Remove(KnownModels.Lfm317BUncensored.Id, Ct);
        Assert.Equal(KnownModels.Lfm317BUncensored.Id, host.StoppedModel);
        Assert.Empty(await runtime.Installed(Ct).ToArrayAsync(Ct));
    }

    [Fact]
    public async Task InstallResumesPartialGgufViaHttpRange()
    {
        var (runtime, modelDir, _, handler) = CreateRuntimeWithHandler();
        var modelFolder = Path.Combine(modelDir, KnownModels.Lfm317BUncensored.Id.Value);
        Directory.CreateDirectory(modelFolder);

        var fullGguf = "0123456789ABCDEF-fake-gguf-weights-payload"u8.ToArray();
        var partPath = Path.Combine(modelFolder, "fake.gguf.part");
        await File.WriteAllBytesAsync(partPath, fullGguf[..16], Ct);

        var last = await runtime.Install(KnownModels.Lfm317BUncensored.Id, Ct).LastAsync(Ct);

        Assert.Equal(InstallState.Ready, last.State);
        Assert.Equal(16, handler.LastRangeFrom);
        var finalBytes = await File.ReadAllBytesAsync(Path.Combine(modelFolder, "fake.gguf"), Ct);
        Assert.Equal(fullGguf, finalBytes);
    }

    private (LlamaCppRuntime Runtime, string ModelDir, string BinDir, FakeLlamaProcessHost Host) CreateRuntime()
    {
        var (runtime, modelDir, binDir, _) = CreateRuntimeCore();
        return (runtime, modelDir, binDir, _lastHost!);
    }

    private FakeLlamaProcessHost? _lastHost;

    private (LlamaCppRuntime Runtime, string ModelDir, string BinDir, RangeAwareHttpHandler Handler) CreateRuntimeWithHandler()
        => CreateRuntimeCore();

    private (LlamaCppRuntime Runtime, string ModelDir, string BinDir, RangeAwareHttpHandler Handler) CreateRuntimeCore()
    {
        var modelDir = Path.Combine(_tempRoot, "models-" + Guid.NewGuid().ToString("N"));
        var binDir = Path.Combine(_tempRoot, "bin-" + Guid.NewGuid().ToString("N"));

        var exeName = OperatingSystem.IsWindows() ? "llama-server.exe" : "llama-server";
        var zipBytes = BuildFakeServerZip(exeName);
        var zipSha = Convert.ToHexStringLower(SHA256.HashData(zipBytes));

        var ggufBytes = "0123456789ABCDEF-fake-gguf-weights-payload"u8.ToArray();
        var ggufSha = Convert.ToHexStringLower(SHA256.HashData(ggufBytes));

        var binUrl = new Uri("https://example.test/llama-bin.zip");
        var ggufUrl = new Uri("https://example.test/fake.gguf");

        var pkg = new LlamaCppBinaryPackage(
            "test-v1",
            exeName,
            new LlamaCppAssetFile("llama-bin.zip", binUrl, zipBytes.Length, zipSha));

        var catalog = new Dictionary<string, LlamaCppModelSpec>(StringComparer.OrdinalIgnoreCase)
        {
            [KnownModels.Qwen435BA3BUncensored.Id.Value] = LlamaCppModels.Qwen435BA3BUncensored,
            [KnownModels.Lfm317BUncensored.Id.Value] = new LlamaCppModelSpec(
                KnownModels.Lfm317BUncensored.Id,
                new LlamaCppAssetFile("fake.gguf", ggufUrl, ggufBytes.Length, ggufSha),
                Mmproj: null,
                IsSparseMoe: false,
                UsesLazyMmap: false),
        };

        var handler = new RangeAwareHttpHandler(new Dictionary<Uri, byte[]>
        {
            [binUrl] = zipBytes,
            [ggufUrl] = ggufBytes,
        });

        var options = new DevicesOptions
        {
            LlamaCpp = new LlamaCppRuntimeOptions
            {
                Enabled = true,
                ModelDirectory = modelDir,
                BinaryDirectory = binDir,
            },
        };

        var host = new FakeLlamaProcessHost();
        _lastHost = host;
        var hw = new FixedHardware(new Hardware(64 * GiB, 16 * GiB, [Accelerator.Cpu, Accelerator.Cuda]));
        var runtime = new LlamaCppRuntime(
            options,
            host,
            hw,
            new StubEgress(handler),
            NullLogger<LlamaCppRuntime>.Instance,
            catalog,
            _ => pkg);

        return (runtime, modelDir, binDir, handler);
    }

    private static byte[] BuildFakeServerZip(string exeName)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry(exeName);
            using var writer = new StreamWriter(entry.Open());
            writer.Write("fake-llama-server-binary");
        }
        return ms.ToArray();
    }

    private sealed class FixedHardware(Hardware hw) : IHardwareProbe
    {
        public Hardware Read() => hw;
        public void ReportNpu() { }
    }

    private sealed class StubEgress(HttpMessageHandler handler) : IEgress
    {
        public HttpClient Client(string name) => new(handler, disposeHandler: false);
    }

    private sealed class RangeAwareHttpHandler(IReadOnlyDictionary<Uri, byte[]> payloads) : HttpMessageHandler
    {
        public long? LastRangeFrom { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri is null || !payloads.TryGetValue(request.RequestUri, out var data))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }

            if (request.Headers.Range?.Ranges.FirstOrDefault()?.From is { } from && from > 0 && from < data.Length)
            {
                LastRangeFrom = from;
                var slice = data[(int)from..];
                var partial = new ByteArrayContent(slice);
                partial.Headers.ContentLength = slice.Length;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = partial });
            }

            var content = new ByteArrayContent(data);
            content.Headers.ContentLength = data.Length;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    private sealed class FakeLlamaProcessHost : LlamaCppProcessHost
    {
        public override Uri? ActiveEndpoint => _activeEndpoint;
        public override ModelId? ActiveModel => _activeModel;
        public ModelId? StoppedModel { get; private set; }

        private Uri? _activeEndpoint;
        private ModelId? _activeModel;

        public override Task<Uri> EnsureRunningAsync(
            LlamaCppModelSpec spec,
            string weightsPath,
            string? mmprojPath,
            string serverExecutablePath,
            int contextWindowTokens,
            Hardware hardware,
            CancellationToken ct)
        {
            _activeModel = spec.Id;
            _activeEndpoint = new Uri("http://127.0.0.1:18999/v1");
            return Task.FromResult(_activeEndpoint);
        }

        public override Task StopIfModelAsync(ModelId id, CancellationToken ct)
        {
            StoppedModel = id;
            if (_activeModel == id)
            {
                _activeModel = null;
                _activeEndpoint = null;
            }
            return Task.CompletedTask;
        }

        public override void Dispose() { }
    }
}
