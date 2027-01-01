using System.Buffers.Binary;
using System.Text;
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

            // Step 4: Exercise IModelFabric Embed (256-D MRL CPU ONNX) via live /mcp
            using (var embedDoc = await CallToolJsonAsync(mcp1, "neurons_call", new Dictionary<string, object?>
            {
                ["contract"] = typeof(IModelFabric).FullName,
                ["key"] = $"{kernel1.Scope}/{IModelFabric.DefaultKey}",
                ["method"] = nameof(IModelFabric.EmbedAsync),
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

            // Exercise IModelFabric Transcribe (Moonshine/Parakeet CPU STT) via live /mcp
            var clipBytes = BuildCuedWav("Open Book1.xlsx");
            using (var hearDoc = await CallToolJsonAsync(mcp1, "neurons_call", new Dictionary<string, object?>
            {
                ["contract"] = typeof(IModelFabric).FullName,
                ["key"] = $"{kernel1.Scope}/{IModelFabric.DefaultKey}",
                ["method"] = nameof(IModelFabric.TranscribeAsync),
                ["arguments"] = JsonSerializer.Serialize(new
                {
                    clip = new { bytes = Convert.ToBase64String(clipBytes), mediaType = "audio/wav", sampleRateHz = 16_000 },
                }, Json),
            }, ct))
            {
                Assert.Equal("Open Book1.xlsx", hearDoc.RootElement.GetProperty("text").GetString());
            }

            // Exercise IModelFabric OpenVoiceSession (Cascaded local voice pipeline) via live /mcp
            using (var talkDoc = await CallToolJsonAsync(mcp1, "neurons_call", new Dictionary<string, object?>
            {
                ["contract"] = typeof(IModelFabric).FullName,
                ["key"] = $"{kernel1.Scope}/{IModelFabric.DefaultKey}",
                ["method"] = nameof(IModelFabric.OpenVoiceSessionAsync),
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

    private static byte[] BuildCuedWav(string text)
    {
        var utf8 = Encoding.UTF8.GetBytes(text);
        var buf = new byte[8 + utf8.Length];
        "ICTX"u8.CopyTo(buf.AsSpan(0, 4));
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(4, 4), utf8.Length);
        Buffer.BlockCopy(utf8, 0, buf, 8, utf8.Length);
        return buf;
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
