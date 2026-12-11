using System.Text.Json;
using IntoChat.OS.Modules.Apps.Scripts;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.OS.Kernel.Tests.E2E.Aspire.Journeys;

[Collection(OsAppHostCollection.Name)]
public sealed class McpScreenUserJourneysFacts(OsAppHostFixture host)
{
    private const string McpScope = "mcp-journey";
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;

    [Fact]
    public async Task McpServerExposesScreenAndNeuronTools()
    {
        var ct = TestContext.Current.CancellationToken;
        await host.Healthy(McpScope, ct);

        await using var client = await CreateMcpClientAsync(ct: ct);
        var tools = await client.ListToolsAsync(cancellationToken: ct);
        var toolNames = tools.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);

        Assert.Contains("screen_list", toolNames);
        Assert.Contains("screen_read", toolNames);
        Assert.Contains("screen_act", toolNames);
        // A confirmation is the person's to answer on /confirmations/{planId}; no MCP tool answers one.
        Assert.DoesNotContain(toolNames, name => name.Contains("approve", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("neurons_list", toolNames);
        Assert.Contains("neurons_call", toolNames);

        var neuronsCall = tools.Single(t => t.Name == "neurons_call");
        var argsDescription = neuronsCall.JsonSchema.GetProperty("properties").GetProperty("arguments").GetProperty("description").GetString();
        Assert.Contains("named", argsDescription, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ScreenSurface_ReadsAndActsAcrossBuiltInApps()
    {
        var ct = TestContext.Current.CancellationToken;
        await host.Healthy(McpScope, ct);
        await using var client = await CreateMcpClientAsync(ct: ct);

        using var listPayload = await CallToolJsonAsync(client, "screen_list", new Dictionary<string, object?>(), ct);
        var initialAppIds = listPayload.RootElement
            .EnumerateArray()
            .Select(s => s.GetProperty("appId").GetString() ?? "")
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("creator", initialAppIds);
        Assert.Contains("settings", initialAppIds);
        Assert.Contains("ino", initialAppIds);

        using var creatorSnapshot = await CallToolJsonAsync(client, "screen_read", new Dictionary<string, object?> { ["appId"] = "creator" }, ct);
        Assert.Equal("creator", creatorSnapshot.RootElement.GetProperty("appId").GetString());
        var creatorGen = creatorSnapshot.RootElement.GetProperty("generation").GetInt64();
        var creatorControlKey = creatorSnapshot.RootElement
            .GetProperty("controls")
            .EnumerateArray()
            .Select(c => c.GetProperty("key").GetString() ?? "")
            .FirstOrDefault(k => string.Equals(k, "behavior-run-scenarios", StringComparison.Ordinal)
                || string.Equals(k, "behavior-new", StringComparison.Ordinal)
                || string.Equals(k, "toggle-state-graph", StringComparison.Ordinal))
            ?? creatorSnapshot.RootElement
                .GetProperty("controls")
                .EnumerateArray()
                .Select(c => c.GetProperty("key").GetString() ?? "")
                .FirstOrDefault(k => k.StartsWith("behavior:", StringComparison.Ordinal)
                    || k.StartsWith("mode-", StringComparison.Ordinal)
                    || k.StartsWith("app:", StringComparison.Ordinal));
        Assert.False(string.IsNullOrWhiteSpace(creatorControlKey));

        using var creatorAction = await CallToolJsonAsync(client, "screen_act", new Dictionary<string, object?>
        {
            ["appId"] = "creator",
            ["key"] = creatorControlKey,
            ["generation"] = creatorGen,
        }, ct);
        Assert.True(creatorAction.RootElement.GetProperty("accepted").GetBoolean());

        using var settingsSnapshot = await CallToolJsonAsync(client, "screen_read", new Dictionary<string, object?> { ["appId"] = "settings" }, ct);
        Assert.Equal("settings", settingsSnapshot.RootElement.GetProperty("appId").GetString());
        var settingsGen = settingsSnapshot.RootElement.GetProperty("generation").GetInt64();
        var navKey = settingsSnapshot.RootElement
            .GetProperty("controls")
            .EnumerateArray()
            .Select(c => c.GetProperty("key").GetString() ?? "")
            .FirstOrDefault(k => k.StartsWith("nav:", StringComparison.Ordinal));
        if (!string.IsNullOrWhiteSpace(navKey))
        {
            using var settingsNav = await CallToolJsonAsync(client, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "settings",
                ["key"] = navKey,
                ["generation"] = settingsGen,
            }, ct);
            Assert.True(settingsNav.RootElement.GetProperty("accepted").GetBoolean());
        }

        using var dataSnapshot = await CallToolJsonAsync(client, "screen_read", new Dictionary<string, object?> { ["appId"] = "data" }, ct);
        Assert.Equal("data", dataSnapshot.RootElement.GetProperty("appId").GetString());

        using var inoSnapshot = await CallToolJsonAsync(client, "screen_read", new Dictionary<string, object?> { ["appId"] = "ino" }, ct);
        Assert.Equal("ino", inoSnapshot.RootElement.GetProperty("appId").GetString());

        using var confSnapshot = await CallToolJsonAsync(client, "screen_read", new Dictionary<string, object?> { ["appId"] = "confirmations" }, ct);
        Assert.Equal("confirmations", confSnapshot.RootElement.GetProperty("appId").GetString());
    }

    [Fact]
    public async Task BehaviorHost_InspectsAndMountsApprovedScript()
    {
        var ct = TestContext.Current.CancellationToken;
        await host.Healthy(McpScope, ct);
        await using var journeyClient = await CreateMcpClientAsync(ct: ct);
        await using var ownerClient = await CreateLoopbackOwnerMcpClientAsync(ct: ct);

        const string scriptId = "organizer-work-notes";
        const string behaviorSource = """
            using IntoChat.OS.Modules.AI.Memory;

            var memory = Brain.Get<IMemory>();
            await memory.CaptureEpisode("organizer-work-notes", "mcp-journey-mounted", importance: 3);
            """;

        using var inspectDoc = await CallToolJsonAsync(journeyClient, "neurons_call", new Dictionary<string, object?>
        {
            ["contract"] = typeof(IBehaviorHost).FullName,
            ["key"] = $"{McpScope}/{IBehaviorHost.DefaultKey}",
            ["method"] = nameof(IBehaviorHost.InspectCapabilities),
            ["arguments"] = JsonSerializer.Serialize(new { scriptId, csharpSource = behaviorSource }, Json),
        }, ct);
        Assert.True(inspectDoc.RootElement.GetProperty("isValid").GetBoolean());
        var sha256 = inspectDoc.RootElement.GetProperty("sha256").GetString();
        Assert.False(string.IsNullOrWhiteSpace(sha256));

        // Mount the inspected behavior via the loopback owner MCP (PersonOnly authority) and verify ListMounted.
        using var mountDoc = await CallToolJsonAsync(ownerClient, "neurons_call", new Dictionary<string, object?>
        {
            ["contract"] = typeof(IBehaviorHost).FullName,
            ["key"] = $"{host.Scope}/{IBehaviorHost.DefaultKey}",
            ["method"] = nameof(IBehaviorHost.Mount),
            ["arguments"] = JsonSerializer.Serialize(new { scriptId, csharpSource = behaviorSource, approvedSha256 = sha256 }, Json),
        }, ct);
        Assert.True(mountDoc.RootElement.GetProperty("succeeded").GetBoolean(), mountDoc.RootElement.GetRawText());

        using var mountedDoc = await CallToolJsonAsync(ownerClient, "neurons_call", new Dictionary<string, object?>
        {
            ["contract"] = typeof(IBehaviorHost).FullName,
            ["key"] = $"{host.Scope}/{IBehaviorHost.DefaultKey}",
            ["method"] = nameof(IBehaviorHost.ListMounted),
            ["arguments"] = "{}",
        }, ct);
        var mountedScripts = mountedDoc.RootElement.EnumerateArray()
            .Select(m => m.GetProperty("scriptId").GetString())
            .ToArray();
        Assert.Contains(scriptId, mountedScripts);
    }

    [Fact]
    public async Task Marketplace_InstallsCreativeStudioExperience()
    {
        var ct = TestContext.Current.CancellationToken;
        await host.Healthy(McpScope, ct);
        await using var ownerClient = await CreateLoopbackOwnerMcpClientAsync(ct: ct);

        const string experienceId = "into-chat/creative-studio";
        using (var marketplaceSnapshot = await CallToolJsonAsync(ownerClient, "screen_read", new Dictionary<string, object?> { ["appId"] = "marketplace" }, ct))
        {
            var rawMarketplace = marketplaceSnapshot.RootElement.GetRawText();
            if (rawMarketplace.Contains($"marketplace:install-exp:{experienceId}", StringComparison.Ordinal))
            {
                (await CallToolJsonAsync(ownerClient, "screen_act", new Dictionary<string, object?>
                {
                    ["appId"] = "marketplace",
                    ["key"] = $"marketplace:install-exp:{experienceId}",
                }, ct)).Dispose();
                (await CallToolJsonAsync(ownerClient, "screen_act", new Dictionary<string, object?>
                {
                    ["appId"] = "marketplace",
                    ["key"] = "marketplace:consent-confirm-exp",
                }, ct)).Dispose();
            }
        }

        JsonDocument? studioSnapshot = null;
        for (var attempt = 0; attempt < 40; attempt++)
        {
            studioSnapshot?.Dispose();
            studioSnapshot = await TryCallToolJsonAsync(ownerClient, "screen_read", new Dictionary<string, object?> { ["appId"] = "creative-studio" }, ct);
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
    }

    private Task<McpClient> CreateMcpClientAsync(string? path = null, CancellationToken ct = default)
        => McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(host.Os.BaseAddress!, path ?? $"/brains/{McpScope}/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, host.Os, ownsHttpClient: false),
            cancellationToken: ct);

    /// <summary>
    /// The local, unproxied owner: no presence token, so the loopback dev proof answers and the caller stays the
    /// person at this machine — what the retired <c>/mcp/owner-person</c> door used to give PersonOnly tools.
    /// </summary>
    private Task<McpClient> CreateLoopbackOwnerMcpClientAsync(CancellationToken ct = default)
    {
        var http = new HttpClient { BaseAddress = host.Os.BaseAddress! };
        return McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                // Root /mcp, not the brain route: the loopback proof mints the default owner brain, exactly the
                // scope the retired /mcp/owner-person door acted in.
                Endpoint = new Uri(host.Os.BaseAddress!, "/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, http, ownsHttpClient: true),
            cancellationToken: ct);
    }

    private static async Task<JsonDocument> CallToolJsonAsync(McpClient client, string name, IReadOnlyDictionary<string, object?> arguments, CancellationToken ct)
    {
        var result = await client.CallToolAsync(name, arguments, cancellationToken: ct);
        var text = ExtractText(result);
        Assert.False(result.IsError == true, $"MCP tool '{name}' returned error: {text}");
        Assert.False(string.IsNullOrWhiteSpace(text), $"MCP tool '{name}' returned empty content.");
        return JsonDocument.Parse(text);
    }

    private static async Task<JsonDocument?> TryCallToolJsonAsync(McpClient client, string name, IReadOnlyDictionary<string, object?> arguments, CancellationToken ct)
    {
        var result = await client.CallToolAsync(name, arguments, cancellationToken: ct);
        if (result.IsError == true)
        {
            return null;
        }

        var text = ExtractText(result);
        return string.IsNullOrWhiteSpace(text) ? null : JsonDocument.Parse(text);
    }

    private static string ExtractText(CallToolResult result)
        => string.Join('\n', result.Content.OfType<TextContentBlock>().Select(b => b.Text));
}
