using System.Text.Json;
using IntoChat.Sdk.AI;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class Stage01RuntimeGuardrailsE2EFacts
{
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;

    [Fact]
    public async Task LiveMcpOllamaGuardrailsAndRoleBindingsPersistAcrossKernelRestartWithZeroErrors()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);
        await using var ollama = ScriptedOllama.Start("qwen3:8b", "lfm3-1.7b-uncensored");
        ollama.EnqueueReply("<think>hidden chain of thought</think>Clean live MCP reply!");

        using var durableHome = new TestHome();
        var extraConfig = new Dictionary<string, string?>
        {
            ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
            ["IntoChatOS:Storage:UseInMemory"] = "true",
            ["IntoChatOS:Software:postgres:postgres:Enabled"] = "false",
            ["IntoChatOS:Software:intochat:assistant:OllamaEndpoint"] = ollama.BaseAddress.AbsoluteUri,
        };

        await using (var kernel1 = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                Home = durableHome,
                KeepHomeOnDispose = true,
                OllamaEndpoint = ollama.BaseAddress,
                DisableLocalOllamaProbe = false,
                OtlpEndpoint = otlp.Endpoint,
                ExtraConfiguration = extraConfig,
            },
            ct))
        {
            await using var mcp1 = await CreateMcpClientAsync(kernel1, ct);

            // Step 4: Live /mcp screen & unified IModelRegistry interaction
            using (var settingsSnap = await CallToolJsonAsync(mcp1, "screen_read", new Dictionary<string, object?> { ["appId"] = "settings" }, ct))
            {
                Assert.Equal("settings", settingsSnap.RootElement.GetProperty("appId").GetString());
            }

            using (var profileRes = await CallToolJsonAsync(mcp1, "neurons_call", new Dictionary<string, object?>
            {
                ["contract"] = typeof(IModelRegistry).FullName,
                ["key"] = $"{kernel1.Scope}/{IModelRegistry.DefaultKey}",
                ["method"] = nameof(IModelRegistry.SetProfileAsync),
                ["arguments"] = JsonSerializer.Serialize(new { profile = "LocalFirst" }, Json),
            }, ct))
            {
                Assert.Equal("local-first", profileRes.RootElement.GetProperty("routingProfile").GetString());
            }

            using (var roleRes = await CallToolJsonAsync(mcp1, "neurons_call", new Dictionary<string, object?>
            {
                ["contract"] = typeof(IModelRegistry).FullName,
                ["key"] = $"{kernel1.Scope}/{IModelRegistry.DefaultKey}",
                ["method"] = nameof(IModelRegistry.BindRoleAsync),
                ["arguments"] = JsonSerializer.Serialize(new { role = "Light", modelId = "ollama/lfm3-1.7b-uncensored" }, Json),
            }, ct))
            {
                Assert.Contains("ollama/lfm3-1.7b-uncensored", roleRes.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            // Resolve all 8 ModelRoles through IModelRegistry
            foreach (var role in Enum.GetNames<ModelRole>())
            {
                using var resolved = await CallToolJsonAsync(mcp1, "neurons_call", new Dictionary<string, object?>
                {
                    ["contract"] = typeof(IModelRegistry).FullName,
                    ["key"] = $"{kernel1.Scope}/{IModelRegistry.DefaultKey}",
                    ["method"] = nameof(IModelRegistry.ResolveAsync),
                    ["arguments"] = JsonSerializer.Serialize(new { role, required = "None", minContextTokens = 16_384 }, Json),
                }, ct);
                Assert.False(string.IsNullOrWhiteSpace(resolved.RootElement.GetProperty("modelId").GetString()));
            }

            var askResult = await mcp1.CallToolAsync("neurons_call", new Dictionary<string, object?>
            {
                ["contract"] = typeof(IModelFabric).FullName,
                ["key"] = $"{kernel1.Scope}/{IModelFabric.DefaultKey}",
                ["method"] = nameof(IModelFabric.CompleteAsync),
                ["arguments"] = JsonSerializer.Serialize(new { request = new { prompt = "Say hello cleanly.", role = "Light", systemPrompt = (string?)null } }, Json),
            }, cancellationToken: ct);
            var askText = string.Join('\n', askResult.Content.OfType<TextContentBlock>().Select(static b => b.Text));
            Assert.False(askResult.IsError == true, $"IModelFabric.CompleteAsync failed: {askText} | ScriptedOllama paths=[{string.Join(", ", ollama.RequestedPaths)}]");
            using (var askRes = JsonDocument.Parse(askText))
            {
                var visibleText = askRes.RootElement.GetProperty("text").GetString() ?? string.Empty;
                Assert.Equal("Clean live MCP reply!", visibleText);
                Assert.DoesNotContain("<think>", visibleText, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("hidden chain of thought", visibleText, StringComparison.OrdinalIgnoreCase);
            }

            Assert.NotEmpty(ollama.ChatRequests);
            var wireJson = ollama.ChatRequests[0].RawJson;
            using var wireDoc = JsonDocument.Parse(wireJson);
            Assert.True(wireDoc.RootElement.TryGetProperty("options", out var optionsElem), $"Expected 'options' in Ollama /api/chat payload, got: {wireJson}");
            Assert.True(optionsElem.TryGetProperty("num_ctx", out var numCtxElem), $"Expected 'num_ctx' in Ollama options, got: {wireJson}");
            Assert.True(numCtxElem.GetInt32() >= 16_384, $"Expected num_ctx >= 16384 in Ollama wire request, got: {numCtxElem.GetInt32()}");

            // Step 5: Kill & restart IntoChat.Kernel over the same INTOCHAT_HOME
            await kernel1.KillAsync(ct);
        }

        await using (var kernel2 = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                Home = durableHome,
                KeepHomeOnDispose = false,
                OllamaEndpoint = ollama.BaseAddress,
                DisableLocalOllamaProbe = false,
                OtlpEndpoint = otlp.Endpoint,
                ExtraConfiguration = extraConfig,
            },
            ct))
        {
            await using var mcp2 = await CreateMcpClientAsync(kernel2, ct);

            using var routerAfter = await CallToolJsonAsync(mcp2, "neurons_call", new Dictionary<string, object?>
            {
                ["contract"] = typeof(IModelRegistry).FullName,
                ["key"] = $"{kernel2.Scope}/{IModelRegistry.DefaultKey}",
                ["method"] = nameof(IModelRegistry.ReadRouterAsync),
                ["arguments"] = "{}",
            }, ct);

            Assert.Equal("local-first", routerAfter.RootElement.GetProperty("routingProfile").GetString());
            Assert.Contains("ollama/lfm3-1.7b-uncensored", routerAfter.RootElement.GetRawText(), StringComparison.Ordinal);

            // Step 6: Zero console errors & zero OTLP errors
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

    private static async Task<JsonDocument> CallToolJsonAsync(McpClient client, string name, IReadOnlyDictionary<string, object?> arguments, CancellationToken ct)
    {
        var result = await client.CallToolAsync(name, arguments, cancellationToken: ct);
        var text = string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
        Assert.False(result.IsError == true, $"MCP tool '{name}' returned error: {text}");
        Assert.False(string.IsNullOrWhiteSpace(text), $"MCP tool '{name}' returned empty content.");
        return JsonDocument.Parse(text);
    }
}
