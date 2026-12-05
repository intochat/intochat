using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.Scripts;

namespace IntoChat.OS.Kernel.Tests.E2E.Aspire.Journeys;

[Collection(OsAppHostCollection.Name)]
public sealed class McpScreenUserJourneysFacts(OsAppHostFixture host)
{
    private const string McpScope = "mcp-journey";
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;
    private int _requestId;

    [Fact]
    public async Task McpServerExposesScreenAndNeuronTools()
    {
        var ct = TestContext.Current.CancellationToken;
        await host.Healthy(McpScope, ct);

        await InitializeMcpAsync(ct);

        using var listResult = await SendMcpAsync("tools/list", new { }, ct);
        var tools = listResult.RootElement
            .GetProperty("result")
            .GetProperty("tools")
            .EnumerateArray()
            .ToArray();
        var toolNames = tools
            .Select(t => t.GetProperty("name").GetString() ?? "")
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains("screen_list", toolNames);
        Assert.Contains("screen_read", toolNames);
        Assert.Contains("screen_act", toolNames);
        // A confirmation is the person's to answer on /confirmations/{planId}; no MCP tool answers one.
        Assert.DoesNotContain(toolNames, name => name.Contains("approve", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("neurons_list", toolNames);
        Assert.Contains("neurons_call", toolNames);

        var neuronsCall = tools.Single(t => t.GetProperty("name").GetString() == "neurons_call");
        var argsDescription = neuronsCall.GetProperty("inputSchema").GetProperty("properties").GetProperty("arguments").GetProperty("description").GetString();
        Assert.Contains("named", argsDescription, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task McpScreenUserJourneysExerciseAppsAndRuntimeUnits()
    {
        var ct = TestContext.Current.CancellationToken;
        await host.Healthy(McpScope, ct);
        await InitializeMcpAsync(ct);

        // J0: Discover available screens via screen_list
        var listPayload = await CallToolJsonAsync("screen_list", new { }, ct);
        var initialAppIds = listPayload.RootElement
            .EnumerateArray()
            .Select(s => s.GetProperty("appId").GetString() ?? "")
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("creator", initialAppIds);
        Assert.Contains("settings", initialAppIds);
        Assert.Contains("ino", initialAppIds);

        // J1: Open Creator via screen_read, exercise its live studio control via screen_act, and stage a runtime unit via neurons_call
        var creatorSnapshot = await CallToolJsonAsync("screen_read", new { appId = "creator" }, ct);
        Assert.Equal("creator", creatorSnapshot.RootElement.GetProperty("appId").GetString());
        var creatorGen = creatorSnapshot.RootElement.GetProperty("generation").GetInt64();
        var creatorControlKey = creatorSnapshot.RootElement
            .GetProperty("controls")
            .EnumerateArray()
            .Select(c => c.GetProperty("key").GetString() ?? "")
            .FirstOrDefault(k => string.Equals(k, "toggle-state-graph", StringComparison.Ordinal))
            ?? creatorSnapshot.RootElement
                .GetProperty("controls")
                .EnumerateArray()
                .Select(c => c.GetProperty("key").GetString() ?? "")
                .FirstOrDefault(k => k.StartsWith("mode-", StringComparison.Ordinal) || k.StartsWith("app:", StringComparison.Ordinal));
        Assert.False(string.IsNullOrWhiteSpace(creatorControlKey));

        using (var creatorAction = await CallToolJsonAsync("screen_act", new
        {
            appId = "creator",
            key = creatorControlKey,
            generation = creatorGen,
        }, ct))
        {
            Assert.True(creatorAction.RootElement.GetProperty("accepted").GetBoolean());
        }

        const string scriptId = "organizer-work-notes";
        const string behaviorSource = """
            using IntoChat.OS.Modules.AI.Memory;

            var memory = Brain.Get<IMemory>();
            await memory.CaptureEpisode("organizer-work-notes", "mcp-journey-mounted", importance: 3);
            """;

        using var inspectDoc = await CallToolJsonAsync("neurons_call", new
        {
            contract = typeof(IBehaviorHost).FullName,
            key = $"{McpScope}/{IBehaviorHost.DefaultKey}",
            method = nameof(IBehaviorHost.InspectCapabilities),
            arguments = JsonSerializer.Serialize(new { scriptId, csharpSource = behaviorSource }, Json),
        }, ct);
        Assert.True(inspectDoc.RootElement.GetProperty("isValid").GetBoolean());
        var sha256 = inspectDoc.RootElement.GetProperty("sha256").GetString();
        Assert.False(string.IsNullOrWhiteSpace(sha256));

        // Mount the inspected behavior via owner-person MCP (PersonOnly authority) and verify ListMounted over /brains/{McpScope}/mcp.
        await InitializeMcpAsync(ct, "/mcp/owner-person");
        using (var mountDoc = await CallToolJsonAsync("neurons_call", new
        {
            contract = typeof(IBehaviorHost).FullName,
            key = $"{host.Scope}/{IBehaviorHost.DefaultKey}",
            method = nameof(IBehaviorHost.Mount),
            arguments = JsonSerializer.Serialize(new { scriptId, csharpSource = behaviorSource, approvedSha256 = sha256 }, Json),
        }, ct, "/mcp/owner-person"))
        {
            Assert.True(mountDoc.RootElement.GetProperty("succeeded").GetBoolean(), mountDoc.RootElement.GetRawText());
        }

        using (var mountedDoc = await CallToolJsonAsync("neurons_call", new
        {
            contract = typeof(IBehaviorHost).FullName,
            key = $"{host.Scope}/{IBehaviorHost.DefaultKey}",
            method = nameof(IBehaviorHost.ListMounted),
            arguments = "{}",
        }, ct, "/mcp/owner-person"))
        {
            var mountedScripts = mountedDoc.RootElement.EnumerateArray()
                .Select(m => m.GetProperty("scriptId").GetString())
                .ToArray();
            Assert.Contains(scriptId, mountedScripts);
        }

        // J2: Verify Marketplace Experience installation & Creative Studio screen interaction on /mcp/owner-person
        const string experienceId = "into-chat/creative-studio";
        using (var marketplaceSnapshot = await CallToolJsonAsync("screen_read", new { appId = "marketplace" }, ct, "/mcp/owner-person"))
        {
            var rawMarketplace = marketplaceSnapshot.RootElement.GetRawText();
            if (rawMarketplace.Contains($"marketplace:install-exp:{experienceId}", StringComparison.Ordinal))
            {
                _ = await CallToolJsonAsync("screen_act", new
                {
                    appId = "marketplace",
                    key = $"marketplace:install-exp:{experienceId}",
                }, ct, "/mcp/owner-person");
                _ = await CallToolJsonAsync("screen_act", new
                {
                    appId = "marketplace",
                    key = "marketplace:consent-confirm-exp",
                }, ct, "/mcp/owner-person");
            }
        }

        JsonDocument? studioSnapshot = null;
        for (var attempt = 0; attempt < 40; attempt++)
        {
            studioSnapshot?.Dispose();
            studioSnapshot = await TryCallToolJsonAsync("screen_read", new { appId = "creative-studio" }, ct, "/mcp/owner-person");
            if (studioSnapshot is not null &&
                studioSnapshot.RootElement.TryGetProperty("controls", out var studioControls) &&
                studioControls.GetArrayLength() > 0)
            {
                break;
            }
            await Task.Delay(250, ct);
        }

        Assert.NotNull(studioSnapshot);
        using (studioSnapshot)
        {
            var controls = studioSnapshot!.RootElement.GetProperty("controls").EnumerateArray().ToArray();
            Assert.True(controls.Length > 0, $"Expected controls for creative-studio, got snapshot: {studioSnapshot!.RootElement.GetRawText()}");
        }

        // J3 / J5 / J6: Navigate Settings and read Data, Ino, Confirmations via screen_read / screen_act
        using var settingsSnapshot = await CallToolJsonAsync("screen_read", new { appId = "settings" }, ct);
        Assert.Equal("settings", settingsSnapshot.RootElement.GetProperty("appId").GetString());
        var settingsGen = settingsSnapshot.RootElement.GetProperty("generation").GetInt64();
        var navKey = settingsSnapshot.RootElement
            .GetProperty("controls")
            .EnumerateArray()
            .Select(c => c.GetProperty("key").GetString() ?? "")
            .FirstOrDefault(k => k.StartsWith("nav:", StringComparison.Ordinal));
        if (!string.IsNullOrWhiteSpace(navKey))
        {
            using var settingsNav = await CallToolJsonAsync("screen_act", new
            {
                appId = "settings",
                key = navKey!,
                generation = settingsGen,
            }, ct);
            Assert.True(settingsNav.RootElement.GetProperty("accepted").GetBoolean());
        }

        using var dataSnapshot = await CallToolJsonAsync("screen_read", new { appId = "data" }, ct);
        Assert.Equal("data", dataSnapshot.RootElement.GetProperty("appId").GetString());

        using var inoSnapshot = await CallToolJsonAsync("screen_read", new { appId = "ino" }, ct);
        Assert.Equal("ino", inoSnapshot.RootElement.GetProperty("appId").GetString());

        using var confSnapshot = await CallToolJsonAsync("screen_read", new { appId = "confirmations" }, ct);
        Assert.Equal("confirmations", confSnapshot.RootElement.GetProperty("appId").GetString());

    }

    private async Task InitializeMcpAsync(CancellationToken ct, string? path = null)
    {
        using var init = await SendMcpAsync("initialize", new
        {
            protocolVersion = "2025-03-26",
            capabilities = new { },
            clientInfo = new { name = "e2e-mcp-user", version = "1.0" },
        }, ct, path);
        Assert.True(init.RootElement.TryGetProperty("result", out _));
    }

    private async Task<JsonDocument> CallToolJsonAsync(string name, object arguments, CancellationToken ct, string? path = null)
    {
        var doc = await TryCallToolJsonAsync(name, arguments, ct, path);
        Assert.NotNull(doc);
        return doc!;
    }

    private async Task<JsonDocument?> TryCallToolJsonAsync(string name, object arguments, CancellationToken ct, string? path = null)
    {
        using var rpc = await SendMcpAsync("tools/call", new { name, arguments }, ct, path);
        if (!rpc.RootElement.TryGetProperty("result", out var result))
        {
            return null;
        }
        if (result.TryGetProperty("isError", out var isError) && isError.ValueKind == JsonValueKind.True)
        {
            return null;
        }
        var content = result.GetProperty("content");
        if (content.GetArrayLength() == 0)
        {
            return null;
        }
        var text = content[0].GetProperty("text").GetString();
        return string.IsNullOrWhiteSpace(text) ? null : JsonDocument.Parse(text);
    }

    private async Task<JsonDocument> SendMcpAsync(string method, object @params, CancellationToken ct, string? path = null)
    {
        var id = Interlocked.Increment(ref _requestId);
        var body = JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method, @params }, Json);

        using var request = new HttpRequestMessage(HttpMethod.Post, path ?? $"/brains/{McpScope}/mcp")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        using var response = await host.Os.SendAsync(request, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var raw = await response.Content.ReadAsStringAsync(ct);
        if (response.Content.Headers.ContentType?.MediaType?.Contains("event-stream", StringComparison.OrdinalIgnoreCase) == true ||
            raw.StartsWith("event:", StringComparison.Ordinal) ||
            raw.StartsWith("data:", StringComparison.Ordinal))
        {
            foreach (var line in raw.Split('\n'))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("data:", StringComparison.Ordinal))
                {
                    var jsonPayload = trimmed["data:".Length..].Trim();
                    if (!string.IsNullOrWhiteSpace(jsonPayload))
                    {
                        return JsonDocument.Parse(jsonPayload);
                    }
                }
            }
        }

        return JsonDocument.Parse(raw);
    }
}
