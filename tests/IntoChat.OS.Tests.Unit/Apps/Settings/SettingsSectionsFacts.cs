using System.Text.Json;
using System.Text.RegularExpressions;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Invocation;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Apps.Settings.Sections;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Tests.Unit.Settings;

public sealed class SettingsSectionsFacts
{
    private static readonly BrainId Brain = new("local");

    [Fact]
    public void AppsListUsesInstalledTilesAndTheirMetadataOnly()
    {
        var state = new SettingsAppState
        {
            Section = "apps",
            Apps = new AppsSettingsState(Apps:
            [
                new AppTile(
                    "zed", "Zed", Icon: null, Category: "Tools", Dock: null, Launch: AppLaunch.Windowed, Kind: "compiled",
                    Description: "Editor", Publisher: "Zed Labs", Version: "3.1", UpdateAvailable: true, CapabilityCount: 2),
                new AppTile(
                    "quill", "Quill", Icon: null, Category: null, Dock: null, Launch: AppLaunch.Windowed, Kind: "",
                    Description: null, Publisher: "Quill Co", Version: "0.4"),
            ]),
        };

        var json = Serialize(new AppsSection(), state, "apps");

        Assert.Contains("\"key\":\"apps:page-zed\"", json, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"apps:page-quill\"", json, StringComparison.Ordinal);
        Assert.Contains("Zed Labs", json, StringComparison.Ordinal);
        Assert.Contains("3.1", json, StringComparison.Ordinal);
        Assert.Contains("Built in", json, StringComparison.Ordinal);
        Assert.Contains("2 permission(s)", json, StringComparison.Ordinal);
        Assert.Contains("Update available", json, StringComparison.Ordinal);
        Assert.Contains("Quill Co", json, StringComparison.Ordinal);
        // Nothing is named by the page: a name that is not an installed tile never appears.
        Assert.DoesNotContain("Marketplace", json, StringComparison.Ordinal);
    }

    [Fact]
    public void ConnectionsGroupAccountsToolServersAndDevicesWithoutRenderingMcpTwice()
    {
        var now = DateTimeOffset.UnixEpoch;
        var state = new SettingsAppState
        {
            Section = "connections",
            Connections = new ConnectionsSettingsState(Rows:
            [
                new ConnectionRow("owner/connection/github/main", "github", "main", "GitHub · main", "intochat/os", ConnectionStatus.Connected, null, 0, ConnectionKind.Account, [], now),
                new ConnectionRow("owner/connection/mcp/docs", "mcp", "docs", "Docs", "https://example.org/mcp", ConnectionStatus.Connected, null, 5, ConnectionKind.ToolServer, [], now),
            ]),
            Devices = new DevicesSettingsState(EnrolledDevices:
            [
                new SettingsEnrolledDeviceRow("pc-1", "Studio", Online: true, Revoked: false, now, now, ["client.code-sandbox"], []),
            ]),
        };

        var json = Serialize(new ConnectionsSection(), state, "connections");

        Assert.Contains("Accounts", json, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"conn:row:owner/connection/github/main\"", json, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"conn:device:pc-1\"", json, StringComparison.Ordinal);
        Assert.Contains("Tool servers", json, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"mcp:docs\"", json, StringComparison.Ordinal);
        // The catalog row is the only tool-server row for that server, whatever the live connection projection says.
        var toolServerRows = Regex.Matches(json, Regex.Escape("\"key\":\"mcp:row:docs\""));
        Assert.True(toolServerRows.Count == 1, $"Expected one tool-server row for docs, found {toolServerRows.Count}.");
        Assert.DoesNotContain("conn:row:owner/connection/mcp/docs", json, StringComparison.Ordinal);
        Assert.Contains("Connected \\u00B7 5 tools", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "preset")]
    [InlineData("", "ai-main")]
    [InlineData("", "more")]
    [InlineData("providers", "providers")]
    [InlineData("providers", "installs")]
    [InlineData("voice", "voice")]
    [InlineData("web-tools", "web-search")]
    [InlineData("web-tools", "search-keys")]
    [InlineData("roles", "roles:language")]
    [InlineData("roles", "roles:other")]
    public void AiPageShowsOnlyTheSelectedTab(string subPage, string group)
    {
        var state = new SettingsAppState
        {
            Section = "models",
            SubPage = string.IsNullOrEmpty(subPage) ? null : subPage,
            Models = new ModelsBillingSettingsState(Section: "models", SubPage: string.IsNullOrEmpty(subPage) ? null : subPage),
        };

        var json = Serialize(new AiSection(), state, "models");

        if (subPage != "roles")
        {
            Assert.Contains($"\"key\":\"models:tab:models\"", json, StringComparison.Ordinal);
        }
        Assert.Contains($"\"key\":\"{group}\"", json, StringComparison.Ordinal);
        // A row's label appears once: the old page printed the role description again on the combo's header.
        Assert.DoesNotContain("Default conversation", json, StringComparison.Ordinal);

        string[] hidden = subPage switch
        {
            "providers" => ["preset", "roles:language", "web-search"],
            "voice" => ["preset", "roles:language", "installs"],
            "web-tools" => ["preset", "roles:language", "installs"],
            "roles" => ["preset", "installs", "web-search"],
            _ => ["installs", "roles:language", "web-search"],
        };
        foreach (var absent in hidden)
        {
            Assert.DoesNotContain($"\"key\":\"{absent}\"", json, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AppearanceWritesTheOneAggregateThroughOneWriter()
    {
        await using var os = TestOS.Local().RegisterCatalog().RegisterSettingsSubScreens();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
        var settings = await os.Install<SettingsApp>();

        await settings.Request("set-appearance", new SettingsSetAppearance("accent", "cobalt"));

        var resolver = os.Get<IAppearanceSettings>(new NeuronId(Brain, "os.appearance", IAppearanceSettings.DefaultKey));
        var appearance = await resolver.Read(TestContext.Current.CancellationToken);
        Assert.Equal("cobalt", appearance.Accent);

        var user = os.Get<IUserSettings>(new NeuronId(Brain, "os.settings", IUserSettings.DefaultKey));
        var stored = await user.Read();
        Assert.Contains(stored.Variables ?? [], variable => variable.Key == AppearanceSettingsKeys.Accent && variable.Value == "cobalt");

        await settings.Request("navigate", new SettingsNavigate("desktop"));
        var json = await settings.ReadChildJsonAsync("general", Brain);
        Assert.Contains("\"key\":\"appearance:accent:cobalt\"", json, StringComparison.Ordinal);
    }

    private static string Serialize(ISettingsSection section, SettingsAppState state, string pageId)
        => JsonSerializer.Serialize(section.Render(pageId, Context(state)), RuntimeProtocol.OptionsFor(typeof(Node)));

    private static SettingsContext Context(SettingsAppState state) => new(
        state,
        state.General,
        new SettingsChildren(
            (key, props) => Stub(key),
            (key, props) => Stub(key),
            (key, props) => Stub(key),
            (key, props) => Stub(key)));

    // The section tests assert the data a page carries, not the child controls it mounts.
    private static Node Stub(string key) => new Text(key);
}
