using System.Text.Json;
using IntoChat.Client;
using IntoChat.Tests.Support;

namespace IntoChat.Tests.E2E.Kernel;

[Collection(KernelProcessCollection.Name)]
public sealed class McpScreenUserJourneysFacts(KernelProcessFixture host)
{
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;

    [Fact]
    public async Task McpServerExposesScreenAndNeuronTools()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await host.Kernel.CreateMcpClientAsync(ct: ct);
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
        await using var client = await host.Kernel.CreateMcpClientAsync(ct: ct);

        using var listPayload = await client.CallToolJsonAsync("screen_list", new Dictionary<string, object?>(), ct);
        var initialAppIds = listPayload.RootElement
            .EnumerateArray()
            .Select(s => s.GetProperty("appId").GetString() ?? "")
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("devtools", initialAppIds);
        Assert.Contains("settings", initialAppIds);
        Assert.Contains("ino", initialAppIds);

        using var devuiSnapshot = await client.CallToolJsonAsync("screen_read", new Dictionary<string, object?> { ["appId"] = "devtools" }, ct);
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

        using var devuiAction = await client.CallToolJsonAsync("screen_act", new Dictionary<string, object?>
        {
            ["appId"] = "devtools",
            ["key"] = devuiControlKey,
            ["generation"] = devuiGen,
        }, ct);
        Assert.True(devuiAction.RootElement.GetProperty("accepted").GetBoolean());

        using var settingsSnapshot = await client.CallToolJsonAsync("screen_read", new Dictionary<string, object?> { ["appId"] = "settings" }, ct);
        Assert.Equal("settings", settingsSnapshot.RootElement.GetProperty("appId").GetString());
        var settingsGen = settingsSnapshot.RootElement.GetProperty("generation").GetInt64();
        var navKey = settingsSnapshot.RootElement
            .GetProperty("controls")
            .EnumerateArray()
            .Select(c => c.GetProperty("key").GetString() ?? "")
            .FirstOrDefault(k => k.StartsWith("nav:", StringComparison.Ordinal));
        if (!string.IsNullOrWhiteSpace(navKey))
        {
            using var settingsNav = await client.CallToolJsonAsync("screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "settings",
                ["key"] = navKey,
                ["generation"] = settingsGen,
            }, ct);
            Assert.True(settingsNav.RootElement.GetProperty("accepted").GetBoolean());
        }

        using var gallerySnapshot = await client.CallToolJsonAsync("screen_read", new Dictionary<string, object?> { ["appId"] = "gallery" }, ct);
        Assert.Equal("gallery", gallerySnapshot.RootElement.GetProperty("appId").GetString());

        using var inoSnapshot = await client.CallToolJsonAsync("screen_read", new Dictionary<string, object?> { ["appId"] = "ino" }, ct);
        Assert.Equal("ino", inoSnapshot.RootElement.GetProperty("appId").GetString());

        using var marketplaceSnapshot = await client.CallToolJsonAsync("screen_read", new Dictionary<string, object?> { ["appId"] = "marketplace" }, ct);
        Assert.Equal("marketplace", marketplaceSnapshot.RootElement.GetProperty("appId").GetString());
    }

    [Fact]
    public async Task BehaviorHost_InspectsAndMountsApprovedScript()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var journeyClient = await host.Kernel.CreateMcpClientAsync(ct: ct);
        await using var ownerClient = await host.Kernel.CreateMcpClientAsync(path: "/mcp", withPresence: false, ct: ct);

        const string scriptId = "organizer-work-notes";
        const string behaviorSource = """
            using IntoChat.Sdk.Memory;

            var memory = Brain.Get<IBrainMemory>();
            await memory.RememberFactOrRule("organizer-work-notes", "mcp-journey-mounted", "fact", importance: 3);
            """;

        using var inspectDoc = await journeyClient.CallToolJsonAsync("neurons_call", new Dictionary<string, object?>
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
        Assert.True(mcpMountRefused.IsError == true, $"Expected MCP Mount to be refused as Actor.Agent, got: {KernelMcpHelpers.ExtractText(mcpMountRefused)}");
        Assert.Contains("Person or Kernel caller", KernelMcpHelpers.ExtractText(mcpMountRefused), StringComparison.Ordinal);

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

        using var mountedDoc = await ownerClient.CallToolJsonAsync("neurons_call", new Dictionary<string, object?>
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
        await using var client = await host.Kernel.CreateMcpClientAsync(ct: ct);

        using (var connectorsTab = await client.CallToolJsonAsync("screen_act", new Dictionary<string, object?>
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

        using (var consentModal = await client.CallToolJsonAsync("screen_act", new Dictionary<string, object?>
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

        using (var confirmed = await client.CallToolJsonAsync("screen_act", new Dictionary<string, object?>
        {
            ["appId"] = "marketplace",
            ["key"] = "btn:confirm-install",
        }, ct))
        {
            Assert.True(confirmed.RootElement.GetProperty("accepted").GetBoolean());
        }

        using (var installedTab = await client.CallToolJsonAsync("screen_act", new Dictionary<string, object?>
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
}
