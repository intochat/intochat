using System.Buffers.Binary;
using System.Text.Json;
using IntoChat.Sdk.AI;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class Stage04PerceptionAndToolBeltE2EFacts
{
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;

    [Fact]
    public async Task LiveMcpPerceptionEmbedHearTalkAndRestartRecoverySucceedWithZeroErrors()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);
        using var durableHome = new TestHome();

        var extraConfig = new Dictionary<string, string?>
        {
            ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
            ["IntoChatOS:Storage:UseInMemory"] = "true",
            ["IntoChatOS:Software:postgres:postgres:Enabled"] = "false",
        };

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

            // Step 4: Exercise IEmbedModel (256-D MRL CPU ONNX) via live /mcp
            using (var embedDoc = await CallToolJsonAsync(mcp1, "neurons_call", new Dictionary<string, object?>
            {
                ["contract"] = typeof(IEmbedModel).FullName,
                ["key"] = $"{kernel1.Scope}/{IEmbedModel.DefaultKey}",
                ["method"] = nameof(IEmbedModel.EmbedBatchAsync),
                ["arguments"] = JsonSerializer.Serialize(new
                {
                    inputs = new[] { "Open Book1.xlsx and sum column B", "Configure AI settings" },
                    targetDimensions = 256,
                }, Json),
            }, ct))
            {
                var vectors = embedDoc.RootElement;
                Assert.Equal(JsonValueKind.Array, vectors.ValueKind);
                Assert.Equal(2, vectors.GetArrayLength());
                Assert.Equal(256, vectors[0].GetArrayLength());
                Assert.Equal(256, vectors[1].GetArrayLength());
            }

            // Exercise ITalkModel (Cascaded local voice pipeline) via live /mcp
            using (var talkDoc = await CallToolJsonAsync(mcp1, "neurons_call", new Dictionary<string, object?>
            {
                ["contract"] = typeof(ITalkModel).FullName,
                ["key"] = $"{kernel1.Scope}/{ITalkModel.DefaultKey}",
                ["method"] = nameof(ITalkModel.OpenSessionAsync),
                ["arguments"] = JsonSerializer.Serialize(new
                {
                    config = new { sessionId = "stage04-live", enableBargeIn = true },
                }, Json),
            }, ct))
            {
                Assert.True(talkDoc.RootElement.GetProperty("ready").GetBoolean());
                Assert.Equal("cascaded-local", talkDoc.RootElement.GetProperty("pipelineLabel").GetString());
            }

            // Bind Embed role before kill/restart
            using (var bindDoc = await CallToolJsonAsync(mcp1, "neurons_call", new Dictionary<string, object?>
            {
                ["contract"] = typeof(IModelRegistry).FullName,
                ["key"] = $"{kernel1.Scope}/{IModelRegistry.DefaultKey}",
                ["method"] = nameof(IModelRegistry.BindRoleAsync),
                ["arguments"] = JsonSerializer.Serialize(new { role = "Embed", modelId = "snowflake-arctic-embed-m-v2" }, Json),
            }, ct))
            {
                Assert.NotEqual(JsonValueKind.Null, bindDoc.RootElement.ValueKind);
            }

            using (var resolvedBefore = await CallToolJsonAsync(mcp1, "neurons_call", new Dictionary<string, object?>
            {
                ["contract"] = typeof(IModelRegistry).FullName,
                ["key"] = $"{kernel1.Scope}/{IModelRegistry.DefaultKey}",
                ["method"] = nameof(IModelRegistry.ResolveAsync),
                ["arguments"] = JsonSerializer.Serialize(new { role = "Embed", required = "Embed", minContextTokens = 8_192 }, Json),
            }, ct))
            {
                Assert.Equal("snowflake-arctic-embed-m-v2", resolvedBefore.RootElement.GetProperty("modelId").GetString());
            }

            // Step 5: Kill & restart IntoChat.Kernel over the same INTOCHAT_HOME
            await kernel1.KillAsync(ct);
        }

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

            using var resolvedAfter = await CallToolJsonAsync(mcp2, "neurons_call", new Dictionary<string, object?>
            {
                ["contract"] = typeof(IModelRegistry).FullName,
                ["key"] = $"{kernel2.Scope}/{IModelRegistry.DefaultKey}",
                ["method"] = nameof(IModelRegistry.ResolveAsync),
                ["arguments"] = JsonSerializer.Serialize(new { role = "Embed", required = "Embed", minContextTokens = 8_192 }, Json),
            }, ct);
            Assert.Equal("snowflake-arctic-embed-m-v2", resolvedAfter.RootElement.GetProperty("modelId").GetString());

            // Step 6: Zero console errors & zero OTLP errors
            kernel2.AssertZeroConsoleErrors();
        }

        otlp.AssertZeroErrors(includeClientSpans: false);
    }

    [Fact]
    public async Task LiveMcpHearModelReportsMissingWeightsOnCleanHostWithStandardPcm16Wav()
    {
        var ct = TestContext.Current.CancellationToken;
        using var cleanHome = new TestHome();

        await using var kernel = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                Home = cleanHome,
                KeepHomeOnDispose = false,
                DisableLocalOllamaProbe = true,
                ExtraConfiguration = new Dictionary<string, string?>
                {
                    ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
                    ["IntoChatOS:Storage:UseInMemory"] = "true",
                    ["IntoChatOS:Software:postgres:postgres:Enabled"] = "false",
                },
            },
            ct);

        await using var mcp = await CreateMcpClientAsync(kernel, ct);
        var wavBytes = BuildPcm16Wav(sampleRateHz: 16_000, durationMs: 250);

        var result = await mcp.CallToolAsync("neurons_call", new Dictionary<string, object?>
        {
            ["contract"] = typeof(IHearModel).FullName,
            ["key"] = $"{kernel.Scope}/{IHearModel.DefaultKey}",
            ["method"] = nameof(IHearModel.TranscribeAsync),
            ["arguments"] = JsonSerializer.Serialize(new
            {
                clip = new { bytes = Convert.ToBase64String(wavBytes), mediaType = "audio/wav", sampleRateHz = 16_000 },
            }, Json),
        }, cancellationToken: ct);

        var text = string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
        Assert.True(result.IsError == true, $"Expected clean-host IHearModel.TranscribeAsync without weights to report an error, got: {text}");
        Assert.Contains("not downloaded", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LiveMcpMoonshineSttTranscribesStandardPcm16WavWhenWeightsPresent()
    {
        var modelDir = ResolveAvailableMoonshineModelDirectory();
        if (modelDir is null)
        {
            Assert.Skip("Moonshine-Tiny ONNX weights are not present. Set INTOCHAT_MOONSHINE_MODEL_DIR to a directory containing Moonshine weights to run live STT inference.");
        }

        var ct = TestContext.Current.CancellationToken;
        await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);
        using var home = new TestHome();

        await using var kernel = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                Home = home,
                KeepHomeOnDispose = false,
                DisableLocalOllamaProbe = true,
                OtlpEndpoint = otlp.Endpoint,
                ExtraConfiguration = new Dictionary<string, string?>
                {
                    ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
                    ["IntoChatOS:Storage:UseInMemory"] = "true",
                    ["IntoChatOS:Software:postgres:postgres:Enabled"] = "false",
                    ["IntoChatOS:Software:intochat:perception:ModelDirectory"] = modelDir,
                },
            },
            ct);

        await using var mcp = await CreateMcpClientAsync(kernel, ct);
        var wavBytes = BuildPcm16Wav(sampleRateHz: 16_000, durationMs: 500);

        using var hearDoc = await CallToolJsonAsync(mcp, "neurons_call", new Dictionary<string, object?>
        {
            ["contract"] = typeof(IHearModel).FullName,
            ["key"] = $"{kernel.Scope}/{IHearModel.DefaultKey}",
            ["method"] = nameof(IHearModel.TranscribeAsync),
            ["arguments"] = JsonSerializer.Serialize(new
            {
                clip = new { bytes = Convert.ToBase64String(wavBytes), mediaType = "audio/wav", sampleRateHz = 16_000 },
            }, Json),
        }, ct);

        Assert.True(hearDoc.RootElement.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String);
        Assert.Equal("moonshine-tiny", hearDoc.RootElement.GetProperty("modelId").GetString());

        kernel.AssertZeroConsoleErrors();
        otlp.AssertZeroErrors(includeClientSpans: false);
    }

    private static string? ResolveAvailableMoonshineModelDirectory()
    {
        var candidates = new List<string>();
        var configured = Environment.GetEnvironmentVariable("INTOCHAT_MOONSHINE_MODEL_DIR");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            candidates.Add(configured.Trim());
        }

        var intoChatHome = Environment.GetEnvironmentVariable("INTOCHAT_HOME");
        if (!string.IsNullOrWhiteSpace(intoChatHome))
        {
            candidates.Add(Path.Combine(intoChatHome.Trim(), "models", "perception"));
        }

        candidates.Add(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".intochat",
            "models",
            "perception"));

        foreach (var baseDir in candidates)
        {
            var dir = Directory.Exists(Path.Combine(baseDir, "moonshine"))
                ? Path.Combine(baseDir, "moonshine")
                : baseDir;
            if (File.Exists(Path.Combine(dir, "tokens.txt"))
                && File.Exists(Path.Combine(dir, "preprocess.onnx"))
                && File.Exists(Path.Combine(dir, "encode.int8.onnx"))
                && File.Exists(Path.Combine(dir, "uncached_decode.int8.onnx"))
                && File.Exists(Path.Combine(dir, "cached_decode.int8.onnx")))
            {
                return baseDir;
            }
        }

        return null;
    }

    private static byte[] BuildPcm16Wav(int sampleRateHz, int durationMs)
    {
        const short channels = 1;
        const short bitsPerSample = 16;
        const short blockAlign = channels * (bitsPerSample / 8);
        var sampleCount = Math.Max(1, sampleRateHz * durationMs / 1000);
        var dataSize = sampleCount * blockAlign;
        var buffer = new byte[44 + dataSize];

        "RIFF"u8.CopyTo(buffer.AsSpan(0, 4));
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(4, 4), 36 + dataSize);
        "WAVE"u8.CopyTo(buffer.AsSpan(8, 4));
        "fmt "u8.CopyTo(buffer.AsSpan(12, 4));
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(16, 4), 16);
        BinaryPrimitives.WriteInt16LittleEndian(buffer.AsSpan(20, 2), 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(buffer.AsSpan(22, 2), channels);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(24, 4), sampleRateHz);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(28, 4), sampleRateHz * blockAlign);
        BinaryPrimitives.WriteInt16LittleEndian(buffer.AsSpan(32, 2), blockAlign);
        BinaryPrimitives.WriteInt16LittleEndian(buffer.AsSpan(34, 2), bitsPerSample);
        "data"u8.CopyTo(buffer.AsSpan(36, 4));
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(40, 4), dataSize);

        return buffer;
    }

    private static Task<McpClient> CreateMcpClientAsync(KernelProcessHarness kernel, CancellationToken ct)
        => McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(kernel.BaseAddress, $"/brains/{kernel.Scope}/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, kernel.Client, ownsHttpClient: false),
            cancellationToken: ct);

    private static async Task<JsonDocument> CallToolJsonAsync(McpClient client, string name, IReadOnlyDictionary<string, object?> arguments, CancellationToken ct)
    {
        var result = await client.CallToolAsync(name, arguments, cancellationToken: ct);
        var text = string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
        Assert.False(result.IsError == true, $"MCP tool '{name}' returned error: {text}");
        Assert.False(string.IsNullOrWhiteSpace(text), $"MCP tool '{name}' returned empty content.");
        return JsonDocument.Parse(text);
    }
}
