using System.Text.Json;

namespace IntoChat.OS.Kernel.Tests.E2E.Scenarios.UserActivity;

[Collection(LiveMcpScenariosCollection.Name)]
public sealed class UserStudiosAndScreensScenariosFacts(LiveOsMcpFixture fixture)
{
    [Fact]
    public async Task S07_FigCraftOpensAndListsVectorDesignTools()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        using var doc = await LiveOsMcpFixture.CallToolJsonAsync(client, "artcraft_tools_list", new Dictionary<string, object?>
        {
            ["studio"] = "figcraft",
        }, ct);

        Assert.Equal("figcraft", doc.RootElement.GetProperty("studio").GetString());
        var tools = doc.RootElement.GetProperty("tools").EnumerateArray().ToArray();
        Assert.NotEmpty(tools);
    }

    [Fact]
    public async Task S08_FigCraftMutatesDesignNodesAndSavesArtifact()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        var designPath = $"design/landing-hero-{Guid.NewGuid():N}.fig.json";
        var payload = JsonSerializer.Serialize(new
        {
            name = "Landing Hero",
            width = 1440,
            height = 900,
            nodes = new[] { new { id = "hero-title", type = "text", value = "IntoChat OS" } },
        }, LiveOsMcpFixture.Json);

        using var writeDoc = await LiveOsMcpFixture.CallToolJsonAsync(client, "artcraft_workspace_write", new Dictionary<string, object?>
        {
            ["path"] = designPath,
            ["utf8Text"] = payload,
            ["studio"] = "figcraft",
        }, ct);

        var storedPath = writeDoc.RootElement.GetProperty("storedPath").GetString()!;
        using var readDoc = await LiveOsMcpFixture.CallToolJsonAsync(client, "artcraft_workspace_read", new Dictionary<string, object?>
        {
            ["path"] = storedPath,
            ["asBase64"] = false,
        }, ct);

        var saved = readDoc.RootElement.GetProperty("utf8Text").GetString() ?? string.Empty;
        Assert.Contains("Landing Hero", saved, StringComparison.Ordinal);
        Assert.Contains("IntoChat OS", saved, StringComparison.Ordinal);
    }

    [Fact]
    public async Task S09_ScreenListExposesCoreOperatingSystemApps()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        using var listDoc = await LiveOsMcpFixture.CallToolJsonAsync(client, "screen_list", null, ct);
        var appIds = listDoc.RootElement.EnumerateArray()
            .Select(item => item.GetProperty("appId").GetString() ?? string.Empty)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains("ino", appIds);
        Assert.Contains("settings", appIds);
        Assert.Contains("creator", appIds);
        Assert.Contains("data", appIds);
    }

    [Fact]
    public async Task S10_UserNavigatesAndActsOnSettingsScreen()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        using var snapshot = await LiveOsMcpFixture.CallToolJsonAsync(client, "screen_read", new Dictionary<string, object?>
        {
            ["appId"] = "settings",
        }, ct);

        Assert.Equal("settings", snapshot.RootElement.GetProperty("appId").GetString());
        var generation = snapshot.RootElement.GetProperty("generation").GetInt64();
        var navKey = snapshot.RootElement.GetProperty("controls").EnumerateArray()
            .Select(c => c.GetProperty("key").GetString() ?? string.Empty)
            .FirstOrDefault(k => k.StartsWith("nav:", StringComparison.Ordinal));

        if (!string.IsNullOrWhiteSpace(navKey))
        {
            using var actDoc = await LiveOsMcpFixture.CallToolJsonAsync(client, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "settings",
                ["key"] = navKey,
                ["generation"] = generation,
            }, ct);
            Assert.True(actDoc.RootElement.GetProperty("accepted").GetBoolean());
        }
    }

    [Fact]
    public async Task S11_UserInteractsWithCreatorStudioScreen()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        using var snapshot = await LiveOsMcpFixture.CallToolJsonAsync(client, "screen_read", new Dictionary<string, object?>
        {
            ["appId"] = "creator",
        }, ct);

        Assert.Equal("creator", snapshot.RootElement.GetProperty("appId").GetString());
        var generation = snapshot.RootElement.GetProperty("generation").GetInt64();
        var controlKey = snapshot.RootElement.GetProperty("controls").EnumerateArray()
            .Select(c => c.GetProperty("key").GetString() ?? string.Empty)
            .FirstOrDefault(k => !string.IsNullOrWhiteSpace(k));
        Assert.False(string.IsNullOrWhiteSpace(controlKey));

        using var actDoc = await LiveOsMcpFixture.CallToolJsonAsync(client, "screen_act", new Dictionary<string, object?>
        {
            ["appId"] = "creator",
            ["key"] = controlKey,
            ["generation"] = generation,
        }, ct);
        Assert.True(actDoc.RootElement.GetProperty("accepted").GetBoolean());
    }

    [Fact]
    public async Task S12_UserComposesCustomInteractiveA2UiDashboardScreen()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        var screenId = $"daily-ops-{Guid.NewGuid():N}"[..24];
        const string a2ui = """
            <a2ui title="Daily Operations">
              Card(
                title="Status",
                Text("All core OS services healthy."),
                Button("Refresh", key="refresh-ops", action="refresh-ops")
              )
            </a2ui>
            """;

        using var composeDoc = await LiveOsMcpFixture.CallToolJsonAsync(client, "screen_compose", new Dictionary<string, object?>
        {
            ["screenId"] = screenId,
            ["specJson"] = a2ui,
        }, ct);
        Assert.True(composeDoc.RootElement.GetProperty("accepted").GetBoolean(), composeDoc.RootElement.GetRawText());

        using var readDoc = await LiveOsMcpFixture.CallToolJsonAsync(client, "screen_read", new Dictionary<string, object?>
        {
            ["appId"] = screenId,
        }, ct);
        Assert.Equal(screenId, readDoc.RootElement.GetProperty("appId").GetString());
    }
}
