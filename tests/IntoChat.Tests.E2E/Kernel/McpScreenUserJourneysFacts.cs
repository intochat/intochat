using System.Net.Http.Json;
using System.Text.Json;
using IntoChat.Client;
using IntoChat.Sdk.Sandbox;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

[Collection(KernelProcessCollection.Name)]
public sealed class McpScreenUserJourneysFacts(KernelProcessFixture host)
{
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;

    [Fact]
    public async Task McpServerExposesScreenAndNeuronTools()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await CreateMcpClientAsync(ct: ct);
        var tools = await client.ListToolsAsync(cancellationToken: ct);
        var toolNames = tools.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);

        Assert.Contains("screen_list", toolNames);
        Assert.Contains("screen_read", toolNames);
        Assert.Contains("screen_act", toolNames);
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
        await using var client = await CreateMcpClientAsync(ct: ct);

        using var listPayload = await CallToolJsonAsync(client, "screen_list", new Dictionary<string, object?>(), ct);
        var initialAppIds = listPayload.RootElement
            .EnumerateArray()
            .Select(s => s.GetProperty("appId").GetString() ?? "")
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("devtools", initialAppIds);
        Assert.Contains("settings", initialAppIds);
        Assert.Contains("ino", initialAppIds);

        using var devuiSnapshot = await CallToolJsonAsync(client, "screen_read", new Dictionary<string, object?> { ["appId"] = "devtools" }, ct);
        Assert.Equal("devtools", devuiSnapshot.RootElement.GetProperty("appId").GetString());
        var devuiGen = devuiSnapshot.RootElement.GetProperty("generation").GetInt64();
        var devuiControlKey = devuiSnapshot.RootElement
            .GetProperty("controls")
            .EnumerateArray()
            .Select(c => c.GetProperty("key").GetString() ?? "")
            .FirstOrDefault(k => k.StartsWith("nav:", StringComparison.Ordinal)
                || k.StartsWith("behavior:", StringComparison.Ordinal)
                || k.StartsWith("mode-", StringComparison.Ordinal)
                || k.StartsWith("app:", StringComparison.Ordinal)
                || !string.IsNullOrWhiteSpace(k));
        Assert.False(string.IsNullOrWhiteSpace(devuiControlKey));

        using var devuiAction = await CallToolJsonAsync(client, "screen_act", new Dictionary<string, object?>
        {
            ["appId"] = "devtools",
            ["key"] = devuiControlKey,
            ["generation"] = devuiGen,
        }, ct);
        Assert.True(devuiAction.RootElement.GetProperty("accepted").GetBoolean());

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

        using var gallerySnapshot = await CallToolJsonAsync(client, "screen_read", new Dictionary<string, object?> { ["appId"] = "gallery" }, ct);
        Assert.Equal("gallery", gallerySnapshot.RootElement.GetProperty("appId").GetString());

        using var inoSnapshot = await CallToolJsonAsync(client, "screen_read", new Dictionary<string, object?> { ["appId"] = "ino" }, ct);
        Assert.Equal("ino", inoSnapshot.RootElement.GetProperty("appId").GetString());

        using var marketplaceSnapshot = await CallToolJsonAsync(client, "screen_read", new Dictionary<string, object?> { ["appId"] = "marketplace" }, ct);
        Assert.Equal("marketplace", marketplaceSnapshot.RootElement.GetProperty("appId").GetString());
    }

    [Fact]
    public async Task BehaviorHost_InspectsAndMountsApprovedScript()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var journeyClient = await CreateMcpClientAsync(ct: ct);
        await using var ownerClient = await CreateLoopbackOwnerMcpClientAsync(ct: ct);

        const string scriptId = "organizer-work-notes";
        const string behaviorSource = """
            using IntoChat.Sdk.Memory;

            var memory = Brain.Get<IBrainMemory>();
            await memory.RememberFactOrRule("organizer-work-notes", "mcp-journey-mounted", "fact", importance: 3);
            """;

        using var inspectDoc = await CallToolJsonAsync(journeyClient, "neurons_call", new Dictionary<string, object?>
        {
            ["contract"] = typeof(IntoChat.Sdk.Sandbox.ISoftwareHost).FullName,
            ["key"] = $"{host.Scope}/{IntoChat.Sdk.Sandbox.ISoftwareHost.DefaultKey}",
            ["method"] = nameof(IntoChat.Sdk.Sandbox.ISoftwareHost.InspectAsync),
            ["arguments"] = JsonSerializer.Serialize(new { softwareKey = scriptId, csharpSource = behaviorSource }, Json),
        }, ct);
        Assert.True(inspectDoc.RootElement.GetProperty("isValid").GetBoolean());
        var sha256 = inspectDoc.RootElement.GetProperty("sha256").GetString();
        Assert.False(string.IsNullOrWhiteSpace(sha256));

        // Zero-trust MCP: even loopback /mcp stays Actor.Agent, so ISoftwareHost.MountAsync is refused over MCP.
        var mcpMountRefused = await ownerClient.CallToolAsync("neurons_call", new Dictionary<string, object?>
        {
            ["contract"] = typeof(IntoChat.Sdk.Sandbox.ISoftwareHost).FullName,
            ["key"] = $"{host.Scope}/{IntoChat.Sdk.Sandbox.ISoftwareHost.DefaultKey}",
            ["method"] = nameof(IntoChat.Sdk.Sandbox.ISoftwareHost.MountAsync),
            ["arguments"] = JsonSerializer.Serialize(new { softwareKey = scriptId, csharpSource = behaviorSource, featureGherkin = (string?)null, approvedSha256 = sha256 }, Json),
        }, cancellationToken: ct);
        Assert.True(mcpMountRefused.IsError == true, $"Expected MCP Mount to be refused as Actor.Agent, got: {ExtractText(mcpMountRefused)}");
        Assert.Contains("Person or Kernel caller", ExtractText(mcpMountRefused), StringComparison.Ordinal);

        // The direct owner caller (gRPC with PresenceProof) mounts the approved script.
        using var ownerEdge = new NeuronsEdge(host.BaseAddress, host.Scope, new CliProof(CliProofKind.Presence, host.Kernel.PresenceToken), app: null);
        var mountBytes = await ownerEdge.Call(
            typeof(IntoChat.Sdk.Sandbox.ISoftwareHost).FullName!,
            $"{host.Scope}/{IntoChat.Sdk.Sandbox.ISoftwareHost.DefaultKey}",
            nameof(IntoChat.Sdk.Sandbox.ISoftwareHost.MountAsync),
            JsonSerializer.SerializeToUtf8Bytes(new { softwareKey = scriptId, csharpSource = behaviorSource, featureGherkin = (string?)null, approvedSha256 = sha256 }, Json),
            ct);
        using var mountDoc = JsonDocument.Parse(mountBytes);
        Assert.Equal(scriptId, mountDoc.RootElement.GetProperty("softwareKey").GetString());

        using var mountedDoc = await CallToolJsonAsync(ownerClient, "neurons_call", new Dictionary<string, object?>
        {
            ["contract"] = typeof(IntoChat.Sdk.Sandbox.ISoftwareHost).FullName,
            ["key"] = $"{host.Scope}/{IntoChat.Sdk.Sandbox.ISoftwareHost.DefaultKey}",
            ["method"] = nameof(IntoChat.Sdk.Sandbox.ISoftwareHost.ListMountedAsync),
            ["arguments"] = "{}",
        }, ct);
        var mountedScripts = mountedDoc.RootElement.EnumerateArray()
            .Select(m => m.GetProperty("softwareKey").GetString())
            .ToArray();
        Assert.Contains(scriptId, mountedScripts);
    }

    [Fact]
    public async Task Marketplace_InstallsCreativeStudioExperience()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await CreateMcpClientAsync(ct: ct);

        using (var connectorsTab = await CallToolJsonAsync(client, "screen_act", new Dictionary<string, object?>
        {
            ["appId"] = "marketplace",
            ["key"] = "tabs:store",
            ["value"] = "connectors",
        }, ct))
        {
            Assert.True(connectorsTab.RootElement.GetProperty("accepted").GetBoolean());
            var raw = connectorsTab.RootElement.GetRawText();
            Assert.Contains("btn:install:github", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("\"kind\":\"masterDetail\"", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("\"kind\":\"codeBlock\"", raw, StringComparison.Ordinal);
        }

        using (var consentModal = await CallToolJsonAsync(client, "screen_act", new Dictionary<string, object?>
        {
            ["appId"] = "marketplace",
            ["key"] = "btn:install:github",
        }, ct))
        {
            Assert.True(consentModal.RootElement.GetProperty("accepted").GetBoolean());
            var raw = consentModal.RootElement.GetRawText();
            Assert.Contains("modal:install-consent", raw, StringComparison.Ordinal);
            Assert.Contains("Store OAuth token in PIN-Vault", raw, StringComparison.Ordinal);
            Assert.Contains("btn:confirm-install", raw, StringComparison.Ordinal);
        }

        using (var confirmed = await CallToolJsonAsync(client, "screen_act", new Dictionary<string, object?>
        {
            ["appId"] = "marketplace",
            ["key"] = "btn:confirm-install",
        }, ct))
        {
            Assert.True(confirmed.RootElement.GetProperty("accepted").GetBoolean());
        }

        using (var installedTab = await CallToolJsonAsync(client, "screen_act", new Dictionary<string, object?>
        {
            ["appId"] = "marketplace",
            ["key"] = "tabs:store",
            ["value"] = "installed",
        }, ct))
        {
            var raw = installedTab.RootElement.GetRawText();
            Assert.Contains("btn:uninstall:github", raw, StringComparison.Ordinal);
            Assert.Contains("Installed", raw, StringComparison.Ordinal);
        }
    }

    private Task<McpClient> CreateMcpClientAsync(string? path = null, CancellationToken ct = default)
        => McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(host.BaseAddress, path ?? $"/brains/{host.Scope}/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, host.Client, ownsHttpClient: false),
            cancellationToken: ct);

    private Task<McpClient> CreateLoopbackOwnerMcpClientAsync(CancellationToken ct = default)
        => McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(host.BaseAddress, "/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, host.Kernel.CreateClient(withPresence: false), ownsHttpClient: true),
            cancellationToken: ct);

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
