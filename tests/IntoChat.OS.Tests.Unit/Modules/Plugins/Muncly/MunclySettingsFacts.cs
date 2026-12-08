using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.Muncly;
using IntoChat.Muncly.Screens;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Apps.Tests.Unit;
using IntoChat.OS.Apps.Tests.Unit.Settings;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Tests.Unit.Components.Muncly;

[CollectionDefinition(nameof(MunclySettingsFacts), DisableParallelization = true)]
public sealed class MunclySettingsFactsCollection;

[Collection(nameof(MunclySettingsFacts))]
public sealed class MunclySettingsFacts
{
    private static readonly BrainId Brain = new("local");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ThePersonTurnsToolsAndAskBeforeChangesOnTheConnectionAndInoCannot()
    {
        RecordingMcpConnection.Reset();
        await using var os = TestOS.Local().RegisterCatalog().Register<RecordingMcpConnection>().Register<MunclySettings>();
        var page = os.Get<IAppSettings>(IAppSettings.NeuronIdOf(Brain, "muncly"));

        using (os.Edge.Enter(os.Edge.Person("local", "local", Brain)))
        {
            var read = await page.Read(Ct);
            var tools = Assert.Single(read.Sections, s => s.Id == "tools");
            Assert.True(tools.Searchable);
            Assert.Contains(tools.Rows, r => r.Id == "tool:list_records" && r.On && r.Value == "reads");
            Assert.Contains(tools.Rows, r => r.Id == "tool:delete_record" && r.On && r.Value == "changes" && r.Detail!.Contains("Input schema", StringComparison.Ordinal));
            Assert.Contains(read.Sections.Single(s => s.Id == "ino").Rows, r => r.Id == MunclySettings.AskChangesRow && r.On);

            // A tool off: the connection is left allowing every other tool.
            await page.Apply(new AppSettingChange("tool:delete_record", false), Ct);
            Assert.Equal(["list_records", "update_record"], RecordingMcpConnection.Last!.AllowedTools ?? []);
            Assert.Equal(McpConfirmationMode.Changes, RecordingMcpConnection.Last.ConfirmationMode);

            // Ask before changes off, then Ino off and on again: the tool selection comes back.
            await page.Apply(new AppSettingChange(MunclySettings.AskChangesRow, false), Ct);
            Assert.Equal(McpConfirmationMode.None, RecordingMcpConnection.Last!.ConfirmationMode);
            await page.Apply(new AppSettingChange(MunclySettings.InoUseRow, false), Ct);
            Assert.Empty(RecordingMcpConnection.Last!.AllowedTools!);
            var restored = await page.Apply(new AppSettingChange(MunclySettings.InoUseRow, true), Ct);
            Assert.Equal(["list_records", "update_record"], RecordingMcpConnection.Last!.AllowedTools ?? []);
            Assert.Contains(restored.Sections.Single(s => s.Id == "tools").Rows, r => r.Id == "tool:delete_record" && !r.On);

            // Every tool on again clears the allow list, so a tool the server adds later is on too.
            await page.Apply(new AppSettingChange(MunclySettings.AllToolsRow), Ct);
            Assert.Null(RecordingMcpConnection.Last!.AllowedTools);
        }

        using (os.Edge.Enter(os.Edge.Agent(new Actor.Person("local", "local"), Brain)))
        {
            await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() => page.Apply(new AppSettingChange("tool:list_records", false), Ct));
        }
    }

    [Fact]
    public void ToggleToolKeepsAnAllowListOnlyWhileSomeToolIsOff()
    {
        string[] all = ["a", "b", "c"];
        Assert.Equal(["a", "c"], McpAppSettings.ToggleTool(all, null, "b", false) ?? []);
        Assert.Null(McpAppSettings.ToggleTool(all, ["a", "c"], "b", true));
        Assert.Equal(["c"], McpAppSettings.ToggleTool(all, ["a", "c"], "a", false) ?? []);
    }

    [Fact]
    public void ANotConnectedCrmShowsOnlyWhereToConnect()
    {
        var page = MunclySettings.Page(null, new MunclySettingsRecord(), notice: null);
        Assert.Equal("Not connected", page.Status);
        var section = Assert.Single(page.Sections);
        Assert.Contains(section.Rows, r => r.Kind == AppSettingRowKind.Link && r.Link == MunclySettings.ConnectionsLink);
    }

    [Fact]
    public async Task SettingsDrawsMunclysPageUnderAppsAndHandsItsTogglesBack()
    {
        RecordingMcpConnection.Reset();
        await using var os = TestOS.Local()
            .RegisterCatalog()
            .RegisterSettingsSubScreens()
            .Register<UserSettingsNeuron>()
            .Register<RecordingMcpConnection>()
            .Register<MunclySettings>();

        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
        var settings = await os.Install<SettingsApp>();
        await settings.Request("open", new SettingsOpen("apps/muncly"));
        Assert.Equal("apps", settings.App.State.Section);
        Assert.Equal("muncly", settings.App.State.SubPage);

        var json = await settings.ReadChildJsonAsync("apps");
        Assert.Contains("list_records", json, StringComparison.Ordinal);
        Assert.Contains("Ask before changes", json, StringComparison.Ordinal);
        Assert.Contains("Re-probe", json, StringComparison.Ordinal);
        Assert.Contains("\"word\":true", json, StringComparison.Ordinal);
        Assert.DoesNotContain("statusWord", json, StringComparison.Ordinal);
        Assert.Contains(SettingsApp.ToggleKey("tool:delete_record"), json, StringComparison.Ordinal);

        await settings.Request("app-setting", new SettingsAppSettingApply("muncly", "tool:delete_record", false));
        Assert.Equal(["list_records", "update_record"], RecordingMcpConnection.Last!.AllowedTools ?? []);
    }

    [Fact]
    public async Task TheToolSearchFiltersTheToolsAsThePersonTypes()
    {
        RecordingMcpConnection.Reset();
        await using var testOs = MunclyOs();
        using var person = testOs.Edge.Enter(testOs.Edge.Person("local", "local", Brain));
        var os = await OpenMunclyPageAsync(testOs);

        await os.SendChildCommandAsync("apps", new SettingsAppFilter("  update "));

        var json = await os.ReadChildJsonAsync("apps");
        Assert.Contains(SettingsApp.ToggleKey("tool:update_record"), json, StringComparison.Ordinal);
        Assert.DoesNotContain(SettingsApp.ToggleKey("tool:list_records"), json, StringComparison.Ordinal);

        await os.SendChildCommandAsync("apps", new SettingsAppFilter(""));
        Assert.Contains(SettingsApp.ToggleKey("tool:list_records"), await os.ReadChildJsonAsync("apps"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OneToolSchemaIsOpenAtATimeAndASecondPressClosesIt()
    {
        RecordingMcpConnection.Reset();
        await using var testOs = MunclyOs();
        using var person = testOs.Edge.Enter(testOs.Edge.Person("local", "local", Brain));
        var os = await OpenMunclyPageAsync(testOs);

        await os.SendChildCommandAsync("apps", new SettingsAppToggleSchema("tool:list_records"));
        Assert.Equal(1, HideInputCount(await os.ReadChildJsonAsync("apps")));

        // Opening another closes the first.
        await os.SendChildCommandAsync("apps", new SettingsAppToggleSchema("tool:update_record"));
        var json = await os.ReadChildJsonAsync("apps");
        Assert.Equal(1, HideInputCount(json));
        Assert.Contains("apps:muncly:tool:update_record:schema", json, StringComparison.Ordinal);

        // The same row again closes it.
        await os.SendChildCommandAsync("apps", new SettingsAppToggleSchema("tool:update_record"));
        Assert.Equal(0, HideInputCount(await os.ReadChildJsonAsync("apps")));

        static int HideInputCount(string json) => json.Split("Hide input").Length - 1;
    }

    [Fact]
    public void AToolReadsAsItsTitleOrItsNameInWords()
    {
        (string Name, string? Title, string Expected)[] cases =
        [
            ("list_records", "Read the list", "Read the list"),
            ("list_records", null, "List records"),
            ("list_records", "list_records", "List records"),
            ("delete-record", "  ", "Delete record"),
            ("", null, ""),
        ];
        foreach (var (name, title, expected) in cases)
        {
            Assert.Equal(expected, McpAppSettings.ToolLabel(new ToolDescriptor(name, title ?? "", "", """{"type":"object"}""", true)));
        }
    }

    // Settings, with Muncly's page over a connection that offers its three recorded tools.
    private static TestOS MunclyOs() => TestOS.Local()
        .RegisterCatalog()
        .RegisterSettingsSubScreens()
        .Register<UserSettingsNeuron>()
        .Register<RecordingMcpConnection>()
        .Register<MunclySettings>();

    private static async Task<InstalledApp<SettingsApp>> OpenMunclyPageAsync(TestOS os)
    {
        var settings = await os.Install<SettingsApp>();
        await settings.Request("open", new SettingsOpen("apps/muncly"));
        return settings;
    }

    [Fact]
    public void EmbedPolicyRefusesOnlyWhatTheSiteRefuses()
    {
        (string? FrameOptions, string? Csp, bool Refused)[] cases =
        [
            ("DENY", null, true),
            ("sameorigin", null, true),
            (null, "default-src 'self'; frame-ancestors 'self'", true),
            (null, "frame-ancestors 'none'", true),
            (null, "frame-ancestors https:", false),
            (null, "frame-ancestors *", false),
            (null, "default-src 'self'", false),
            (null, null, false),
        ];
        foreach (var (frameOptions, csp, refused) in cases)
        {
            Assert.Equal(refused, EmbedPolicy.RefusesFraming(frameOptions, csp));
        }
    }

    [Fact]
    public void OpenTakesASectionAndAnAppPage()
    {
        Assert.Equal(("apps", "muncly"), SettingsApp.SplitSectionPath("apps/muncly"));
        Assert.Equal(("apps", null), SettingsApp.SplitSectionPath("apps"));
        Assert.Equal(("apps", null), SettingsApp.SplitSectionPath("apps/"));
    }
}

// The Muncly CRM connection as Settings sees it: three tools, and every Configure recorded.
[Neuron("mcp")]
public sealed class RecordingMcpConnection : Neuron, IMcpToolConnection
{
    private static readonly ToolDescriptor[] Offered =
    [
        new("list_records", "List records", "List records of a type", """{"type":"object"}""", true),
        new("update_record", "Update record", "Change fields on a record", """{"type":"object"}""", false),
        new("delete_record", "Delete record", "Delete a record", """{"type":"object","properties":{"id":{"type":"string"}}}""", false),
    ];

    public static McpConnectionConfig? Last { get; private set; }

    private static McpServerState Current { get; set; } = Fresh();

    public static void Reset()
    {
        Last = null;
        Current = Fresh();
    }

    private static McpServerState Fresh() => new("Muncly CRM", "https://mcpdemo-crm.munc.ly/api/mcp", true, Offered, null, DateTimeOffset.UtcNow, "Authorization", "Bearer ", null, McpConfirmationMode.Changes);

    public Task<McpServerState> ConnectServer(McpConnectionConfig config, CancellationToken ct = default)
    {
        Last = config;
        Current = Current with { AllowedTools = config.AllowedTools, ConfirmationMode = config.ConfirmationMode };
        return Task.FromResult(Current);
    }

    public Task<McpServerState> Configure(McpConnectionConfig config, CancellationToken ct = default) => ConnectServer(config, ct);
    public Task DisconnectServer(CancellationToken ct = default) => Task.CompletedTask;
    public Task<McpServerState> ReadState(CancellationToken ct = default) => Task.FromResult(Current);
    public Task<IReadOnlyList<string>> List() => Task.FromResult<IReadOnlyList<string>>([]);
    public Task<ToolSet> Tools(CancellationToken ct = default) => Task.FromResult(new ToolSet("Muncly CRM", Offered));
    public Task<IReadOnlyList<ToolDescriptor>> Search(string query, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ToolDescriptor>>(Offered);
    public Task<bool> Validate(string tool, JsonElement args, CancellationToken ct = default) => Task.FromResult(true);
    public Task<JsonElement> Run(string tool, JsonElement args, CancellationToken ct = default) => Task.FromResult(JsonDocument.Parse("{}").RootElement.Clone());
    public Task<ToolResult> Run(string tool, string arguments, CancellationToken ct = default) => Task.FromResult(new ToolResult(false, "{}", []));
}
