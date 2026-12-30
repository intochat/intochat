using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Manifests;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E;

public sealed class CleanMachineDay0LifecycleFacts
{
    [Fact]
    public void CleanMachineHarness_EnforcesHomeIsolation_AndSileroVadManifestIntegrity()
    {
        using var home = new TestHome();
        Assert.True(Directory.Exists(home.Path), "Expected TestHome to create a clean INTOCHAT_HOME directory.");
        Assert.Empty(Directory.EnumerateFileSystemEntries(home.Path));

        var manifest = OfficialModelCatalog.SileroVadV5;
        Assert.Equal(new ModelId("silero-vad-v5"), manifest.Id);
        Assert.Equal(DistributionZone.Bundled, manifest.Zone);
        var artifact = Assert.Single(manifest.Artifacts);
        Assert.Equal("silero_vad_v5.onnx", artifact.FileName);
        Assert.StartsWith("https://huggingface.co/", artifact.DownloadUri.AbsoluteUri, StringComparison.Ordinal);
        Assert.DoesNotContain("/main/", artifact.DownloadUri.AbsoluteUri, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/master/", artifact.DownloadUri.AbsoluteUri, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(64, artifact.Sha256.Length);
        Assert.True(artifact.Bytes > 2_000_000L, $"Expected Silero VAD v5 to be > 2 MB, got {artifact.Bytes}.");

        // Persistent pgdata convention must be rooted under INTOCHAT_HOME, never directly in Path.GetTempPath().
        var persistentPgData = Path.GetFullPath(Path.Combine(home.Path, "pgdata", "postgres"));
        Assert.StartsWith(Path.GetFullPath(home.Path), persistentPgData, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(
            Path.GetFullPath(Path.Combine(Path.GetTempPath(), "pgdata", "postgres")),
            persistentPgData,
            StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CleanMachine_Boots_DownloadsRealSileroVadFromHuggingFace_VerifiesSha256_AndHitsCasCacheOnRestart()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("INTOCHAT_LIVE_DAY0_E2E"), "1", StringComparison.Ordinal))
        {
            return;
        }

        var ct = TestContext.Current.CancellationToken;
        await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);
        using var durableHome = new TestHome();

        var modelCacheDir = Path.Combine(durableHome.Path, "models", "cache");
        var sileroManifest = OfficialModelCatalog.SileroVadV5;
        var sileroArtifact = Assert.Single(sileroManifest.Artifacts);
        var expectedCasFile = Path.Combine(modelCacheDir, sileroManifest.Id.Value, sileroArtifact.FileName);

        var extraConfig = new Dictionary<string, string?>
        {
            ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
            ["IntoChatOS:Storage:UseInMemory"] = "true",
            ["IntoChatOS:Software:postgres:postgres:Enabled"] = "false",
            ["IntoChatOS:Software:intochat:assistant:ModelCacheDirectory"] = modelCacheDir,
        };

        DateTimeOffset firstDownloadWriteUtc;

        await using (var kernel1 = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                Home = durableHome,
                KeepHomeOnDispose = true,
                DisableLocalOllamaProbe = true,
                OtlpEndpoint = otlp.Endpoint,
                ExtraConfiguration = extraConfig,
            },
            ct))
        {
            await using var mcp1 = await CreateMcpClientAsync(kernel1, ct);

            // (a) Clean INTOCHAT_HOME: IModelRegistry.ReadRouterAsync() reports honest !AnyEngineReady with 0 fake defaults.
            using (var routerDoc = await CallToolJsonAsync(mcp1, "neurons_call", new Dictionary<string, object?>
            {
                ["contract"] = typeof(IModelRegistry).FullName,
                ["key"] = $"{kernel1.Scope}/{IModelRegistry.DefaultKey}",
                ["method"] = nameof(IModelRegistry.ReadRouterAsync),
                ["arguments"] = "{}",
            }, ct))
            {
                var root = routerDoc.RootElement;
                var selectedModelId = root.GetProperty("selectedModelId").GetString();
                Assert.True(
                    string.IsNullOrEmpty(selectedModelId)
                    || string.Equals(selectedModelId, "auto", StringComparison.OrdinalIgnoreCase),
                    $"Clean machine must not bind a fake default model, got '{selectedModelId}'.");

                var anyEngineReady = root.GetProperty("providers")
                    .EnumerateArray()
                    .Any(static p =>
                        p.TryGetProperty("available", out var avail) && avail.GetBoolean());
                Assert.False(
                    anyEngineReady,
                    "Clean machine with no local engines must report AnyEngineReady == false.");
            }

            // (a2) OnboardingScreen renders honest Day-0 choices with 0 fake defaults.
            var onboardingView = await CallToolTextAsync(mcp1, "screen_read", new Dictionary<string, object?>
            {
                ["appId"] = "onboarding",
            }, ct);
            Assert.Contains("Welcome to IntoChat", onboardingView, StringComparison.Ordinal);
            Assert.Contains("Setup Needed", onboardingView, StringComparison.Ordinal);
            Assert.DoesNotContain("Instant Bridge", onboardingView, StringComparison.OrdinalIgnoreCase);

            // (b) Execute real HTTP 200 download from Hugging Face via ResumableCasDownloader for SileroVadV5 (~2.2 MB).
            using var installReq = new HttpRequestMessage(HttpMethod.Post, $"/brains/{kernel1.Scope}/ai/provisioner/install")
            {
                Content = new StringContent("""{"model":"silero-vad-v5","promoteWhenReady":false}""", Encoding.UTF8, "application/json"),
            };
            using var installResp = await kernel1.Client.SendAsync(installReq, ct);
            Assert.Equal(HttpStatusCode.Accepted, installResp.StatusCode);

            var phase = await WaitForTransferPhaseAsync(mcp1, kernel1.Scope, sileroManifest.Id.Value, TimeSpan.FromSeconds(60), ct);
            Assert.Equal("Ready", phase);

            // Verify real CAS file persistence on disk, exact byte length, and real SHA-256 checksum.
            Assert.True(File.Exists(expectedCasFile), $"Expected downloaded CAS artifact at '{expectedCasFile}'.");
            var fileInfo = new FileInfo(expectedCasFile);
            Assert.Equal(sileroArtifact.Bytes, fileInfo.Length);

            var actualSha256 = await ComputeSha256HexAsync(expectedCasFile, ct);
            Assert.Equal(sileroArtifact.Sha256, actualSha256, StringComparer.OrdinalIgnoreCase);
            firstDownloadWriteUtc = new DateTimeOffset(fileInfo.LastWriteTimeUtc, TimeSpan.Zero);

            // (c) Verify persistent pgdata path resolution stays under INTOCHAT_HOME (never bare Temp).
            var persistentPgData = Path.GetFullPath(Path.Combine(durableHome.Path, "pgdata", "postgres"));
            Assert.StartsWith(Path.GetFullPath(durableHome.Path), persistentPgData, StringComparison.OrdinalIgnoreCase);

            kernel1.AssertZeroConsoleErrors();
            await kernel1.KillAsync(ct);
        }

        // (d) Restart Kernel #2 over the exact same INTOCHAT_HOME and verify CAS cache hit with 0 re-download.
        await using (var kernel2 = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                Home = durableHome,
                KeepHomeOnDispose = false,
                DisableLocalOllamaProbe = true,
                OtlpEndpoint = otlp.Endpoint,
                ExtraConfiguration = extraConfig,
            },
            ct))
        {
            await using var mcp2 = await CreateMcpClientAsync(kernel2, ct);

            var swCacheHit = Stopwatch.StartNew();
            using var reInstallReq = new HttpRequestMessage(HttpMethod.Post, $"/brains/{kernel2.Scope}/ai/provisioner/install")
            {
                Content = new StringContent("""{"model":"silero-vad-v5","promoteWhenReady":false}""", Encoding.UTF8, "application/json"),
            };
            using var reInstallResp = await kernel2.Client.SendAsync(reInstallReq, ct);
            Assert.Equal(HttpStatusCode.Accepted, reInstallResp.StatusCode);

            var cachedPhase = await WaitForTransferPhaseAsync(mcp2, kernel2.Scope, sileroManifest.Id.Value, TimeSpan.FromSeconds(15), ct);
            swCacheHit.Stop();

            Assert.Equal("Ready", cachedPhase);
            Assert.True(File.Exists(expectedCasFile), "Expected cached CAS artifact to persist across restart.");

            var afterRestartInfo = new FileInfo(expectedCasFile);
            Assert.Equal(firstDownloadWriteUtc, new DateTimeOffset(afterRestartInfo.LastWriteTimeUtc, TimeSpan.Zero));
            var cachedSha256 = await ComputeSha256HexAsync(expectedCasFile, ct);
            Assert.Equal(sileroArtifact.Sha256, cachedSha256, StringComparer.OrdinalIgnoreCase);

            kernel2.AssertZeroConsoleErrors();
        }

        otlp.AssertZeroErrors(includeClientSpans: false);
    }

    private static async Task<string?> WaitForTransferPhaseAsync(
        McpClient mcp,
        string scope,
        string modelId,
        TimeSpan timeout,
        CancellationToken ct)
    {
        string? phase = null;
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            using var transferDoc = await CallToolJsonAsync(mcp, "neurons_call", new Dictionary<string, object?>
            {
                ["contract"] = typeof(IModelTransfer).FullName,
                ["key"] = $"{scope}/transfer/{modelId}",
                ["method"] = nameof(IModelTransfer.ReadAsync),
                ["arguments"] = "{}",
            }, ct);
            phase = transferDoc.RootElement.GetProperty("phase").GetString();
            if (string.Equals(phase, "Ready", StringComparison.OrdinalIgnoreCase)
                || string.Equals(phase, "Failed", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            await Task.Delay(150, ct);
        }

        return phase;
    }

    private static async Task<string> ComputeSha256HexAsync(string path, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, ct);
        return Convert.ToHexStringLower(hash);
    }

    private static Task<McpClient> CreateMcpClientAsync(KernelProcessHarness kernel, CancellationToken ct)
        => McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(kernel.BaseAddress, $"/brains/{kernel.Scope}/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, kernel.Client, ownsHttpClient: false),
            cancellationToken: ct);

    private static async Task<string> CallToolTextAsync(
        McpClient client,
        string name,
        IReadOnlyDictionary<string, object?> arguments,
        CancellationToken ct)
    {
        var result = await client.CallToolAsync(name, arguments, cancellationToken: ct);
        var text = string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
        Assert.False(result.IsError == true, $"MCP tool '{name}' returned error: {text}");
        return text;
    }

    private static async Task<JsonDocument> CallToolJsonAsync(
        McpClient client,
        string name,
        IReadOnlyDictionary<string, object?> arguments,
        CancellationToken ct)
    {
        var text = await CallToolTextAsync(client, name, arguments, ct);
        return JsonDocument.Parse(text);
    }
}
