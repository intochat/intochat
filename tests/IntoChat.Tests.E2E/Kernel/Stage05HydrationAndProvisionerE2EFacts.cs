using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Tests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class Stage05HydrationAndProvisionerE2EFacts
{
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;

    [Fact]
    public async Task LiveMcpMidDownloadSiloKillResumesOverHttpRangeVerifiesSha256AndRoundTripsOfflinePack()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);

        var payload = new byte[512 * 1024];
        for (var i = 0; i < payload.Length; i++)
        {
            payload[i] = (byte)((i * 29 + 7) & 0xFF);
        }

        var sha256 = Convert.ToHexStringLower(SHA256.HashData(payload));
        var cutoffBytes = (int)(payload.Length * 0.45);
        await using var rangeServer = await ResumableRangeArtifactServer.StartAsync(payload, cutoffBytes, ct);

        using var durableHome = new TestHome();
        var modelCacheDir = Path.Combine(durableHome.Path, "models", "cache");
        var packPath = Path.Combine(durableHome.Path, "exported", "stage05-test.intochat-pack");

        var extraConfig = new Dictionary<string, string?>
        {
            ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
            ["IntoChatOS:Storage:UseInMemory"] = "true",
            ["IntoChatOS:Software:postgres:postgres:Enabled"] = "false",
            ["IntoChatOS:Software:intochat:assistant:ModelCacheDirectory"] = modelCacheDir,
        };

        var testManifest = new ModelManifest(
            Id: new ModelId("stage05-range-model"),
            DisplayName: "Stage 05 Range Test Model",
            PreferredRuntime: RuntimeId.LlamaCpp,
            Abilities: ModelAbilities.Text | ModelAbilities.Tools,
            LicenseSpdx: "Apache-2.0",
            Zone: DistributionZone.PostInstallVerified,
            MinReliableContextTokens: 16_384,
            MaxContextTokens: 32_768,
            MinVramOrUnifiedBytes: 1024L * 1024L * 1024L,
            Artifacts:
            [
                new ModelArtifact(
                    "stage05-range-model.gguf",
                    new Uri(rangeServer.BaseAddress, "/artifacts/a1b2c3d4e5f60718293a4b5c6d7e8f9012345678/stage05-range-model.gguf"),
                    payload.Length,
                    sha256),
            ]);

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

            // Register verified SHA-256 manifest via /mcp
            await CallToolVoidAsync(mcp1, "neurons_call", new Dictionary<string, object?>
            {
                ["contract"] = typeof(IModelRegistry).FullName,
                ["key"] = $"{kernel1.Scope}/{IModelRegistry.DefaultKey}",
                ["method"] = nameof(IModelRegistry.RegisterManifestAsync),
                ["arguments"] = JsonSerializer.Serialize(new { manifest = testManifest }, Json),
            }, ct);

            // Trigger install via the Aspire-delegated HTTP endpoint POST /brains/{scope}/ai/provisioner/install
            using var installReq = new HttpRequestMessage(HttpMethod.Post, $"/brains/{kernel1.Scope}/ai/provisioner/install")
            {
                Content = new StringContent("""{"model":"stage05-range-model","promoteWhenReady":true}""", Encoding.UTF8, "application/json"),
            };
            using var installResp = await kernel1.Client.SendAsync(installReq, ct);
            Assert.Equal(HttpStatusCode.Accepted, installResp.StatusCode);

            // Wait until the first 45% has been written to the .part file on disk, then hard-kill Kernel #1!
            await rangeServer.FirstChunkDelivered.WaitAsync(TimeSpan.FromSeconds(15), ct);
            var partFile = Path.Combine(modelCacheDir, "stage05-range-model", "stage05-range-model.gguf.part");
            var partSw = Stopwatch.StartNew();
            while (partSw.Elapsed < TimeSpan.FromSeconds(5) && (!File.Exists(partFile) || new FileInfo(partFile).Length < cutoffBytes))
            {
                await Task.Delay(50, ct);
            }

            Assert.True(File.Exists(partFile), "Expected .part file at 45% before kill.");
            var ckptSw = Stopwatch.StartNew();
            while (ckptSw.Elapsed < TimeSpan.FromSeconds(5))
            {
                using var ckptDoc = await CallToolJsonAsync(mcp1, "neurons_call", new Dictionary<string, object?>
                {
                    ["contract"] = typeof(IModelTransfer).FullName,
                    ["key"] = $"{kernel1.Scope}/transfer/stage05-range-model",
                    ["method"] = nameof(IModelTransfer.ReadAsync),
                    ["arguments"] = "{}",
                }, ct);
                if (ckptDoc.RootElement.GetProperty("bytesReceived").GetInt64() > 0)
                {
                    break;
                }

                await Task.Delay(50, ct);
            }

            await kernel1.KillAsync(ct);
        }

        // Release server to accept resumed Range request
        rangeServer.AllowResumeCompletion();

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

            // Poll IModelTransfer.ReadAsync until startup reconciliation completes HTTP Range resume + SHA-256 verification
            string? phase = null;
            string? lastTransferJson = null;
            var pollSw = Stopwatch.StartNew();
            while (pollSw.Elapsed < TimeSpan.FromSeconds(20))
            {
                using var transferDoc = await CallToolJsonAsync(mcp2, "neurons_call", new Dictionary<string, object?>
                {
                    ["contract"] = typeof(IModelTransfer).FullName,
                    ["key"] = $"{kernel2.Scope}/transfer/stage05-range-model",
                    ["method"] = nameof(IModelTransfer.ReadAsync),
                    ["arguments"] = "{}",
                }, ct);
                lastTransferJson = transferDoc.RootElement.GetRawText();
                phase = transferDoc.RootElement.GetProperty("phase").GetString();
                if (string.Equals(phase, "Ready", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(phase, "Failed", StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                await Task.Delay(150, ct);
            }

            Assert.True(string.Equals(phase, "Ready", StringComparison.Ordinal), $"Expected Ready, got {phase}. Transfer: {lastTransferJson}");
            Assert.True(rangeServer.ObservedRangeResume, "Expected resumed download to send HTTP Range header.");
            Assert.Equal(cutoffBytes, rangeServer.ObservedRangeFrom);

            // Export & re-import signed Ed25519 .intochat-pack via /mcp
            using (var exportDoc = await CallToolJsonAsync(mcp2, "neurons_call", new Dictionary<string, object?>
            {
                ["contract"] = typeof(IModelProvisioner).FullName,
                ["key"] = $"{kernel2.Scope}/{IModelProvisioner.DefaultKey}",
                ["method"] = nameof(IModelProvisioner.ExportOfflinePackAsync),
                ["arguments"] = JsonSerializer.Serialize(new { modelId = "stage05-range-model", destinationPackPath = packPath }, Json),
            }, ct))
            {
                Assert.True(File.Exists(packPath));
            }

            using (var importDoc = await CallToolJsonAsync(mcp2, "neurons_call", new Dictionary<string, object?>
            {
                ["contract"] = typeof(IModelProvisioner).FullName,
                ["key"] = $"{kernel2.Scope}/{IModelProvisioner.DefaultKey}",
                ["method"] = nameof(IModelProvisioner.ImportOfflinePackAsync),
                ["arguments"] = JsonSerializer.Serialize(new { packFilePath = packPath }, Json),
            }, ct))
            {
                Assert.Equal("Ready", importDoc.RootElement.GetProperty("state").GetString());
            }

            kernel2.AssertZeroConsoleErrors();
        }

        otlp.AssertZeroErrors(includeClientSpans: false);
    }

    private static Task<McpClient> CreateMcpClientAsync(KernelProcessHarness kernel, CancellationToken ct)
        => McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(kernel.BaseAddress, $"/brains/{kernel.Scope}/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, kernel.Client, ownsHttpClient: false),
            cancellationToken: ct);

    private static async Task CallToolVoidAsync(McpClient client, string name, IReadOnlyDictionary<string, object?> arguments, CancellationToken ct)
    {
        var result = await client.CallToolAsync(name, arguments, cancellationToken: ct);
        var text = string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
        Assert.False(result.IsError == true, $"MCP tool '{name}' returned error: {text}");
    }

    private static async Task<JsonDocument> CallToolJsonAsync(McpClient client, string name, IReadOnlyDictionary<string, object?> arguments, CancellationToken ct)
    {
        var result = await client.CallToolAsync(name, arguments, cancellationToken: ct);
        var text = string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
        Assert.False(result.IsError == true, $"MCP tool '{name}' returned error: {text}");
        Assert.False(string.IsNullOrWhiteSpace(text), $"MCP tool '{name}' returned empty content.");
        return JsonDocument.Parse(text);
    }

    private sealed class ResumableRangeArtifactServer : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly TaskCompletionSource _firstChunkDelivered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _releaseFirstConnection = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private ResumableRangeArtifactServer(WebApplication app, Uri baseAddress)
        {
            _app = app;
            BaseAddress = baseAddress;
        }

        public Uri BaseAddress { get; }
        public Task FirstChunkDelivered => _firstChunkDelivered.Task;
        public bool ObservedRangeResume { get; private set; }
        public long ObservedRangeFrom { get; private set; }

        public void AllowResumeCompletion() => _releaseFirstConnection.TrySetResult();

        public static async Task<ResumableRangeArtifactServer> StartAsync(byte[] payload, int cutoffBytes, CancellationToken ct)
        {
            var port = GetFreePort();
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
            var app = builder.Build();
            var server = new ResumableRangeArtifactServer(app, new Uri($"http://127.0.0.1:{port}"));

            app.MapGet("/artifacts/{commit}/{file}", async http =>
            {
                http.Response.Headers.ETag = "\"stage05-etag\"";
                var rangeHeader = http.Request.Headers.Range.ToString();
                if (!string.IsNullOrWhiteSpace(rangeHeader) && rangeHeader.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
                {
                    var fromStr = rangeHeader["bytes=".Length..].Split('-')[0];
                    if (long.TryParse(fromStr, out var from) && from >= 0 && from < payload.Length)
                    {
                        server.ObservedRangeResume = true;
                        server.ObservedRangeFrom = from;
                        var remaining = payload.Length - (int)from;
                        http.Response.StatusCode = StatusCodes.Status206PartialContent;
                        http.Response.Headers.ContentRange = $"bytes {from}-{payload.Length - 1}/{payload.Length}";
                        http.Response.ContentLength = remaining;
                        await http.Response.Body.WriteAsync(payload.AsMemory((int)from, remaining), http.RequestAborted);
                        return;
                    }
                }

                http.Response.StatusCode = StatusCodes.Status200OK;
                http.Response.ContentLength = payload.Length;
                await http.Response.Body.WriteAsync(payload.AsMemory(0, cutoffBytes), http.RequestAborted);
                await http.Response.Body.FlushAsync(http.RequestAborted);
                server._firstChunkDelivered.TrySetResult();

                // Hold connection open until Kernel #1 is killed
                try
                {
                    await server._releaseFirstConnection.Task.WaitAsync(http.RequestAborted);
                }
                catch (OperationCanceledException)
                {
                }
            });

            await app.StartAsync(ct);
            return server;
        }

        public async ValueTask DisposeAsync()
        {
            _releaseFirstConnection.TrySetResult();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        private static int GetFreePort()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
    }
}
