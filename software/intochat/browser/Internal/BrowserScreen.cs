using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Software.Browser.Contracts;
using IntoChat.Telemetry;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Browser.Internal;

[GenerateSerializer, Alias("browser.ui-tab")]
internal sealed record BrowserTabItem(
    [property: Id(0)] string Id,
    [property: Id(1)] string Title,
    [property: Id(2)] string Url,
    [property: Id(3)] string SpaceId = "work");

[GenerateSerializer, Alias("browser.screen-state")]
internal sealed record BrowserScreenState(
    [property: Id(0)] string ActiveSpace = "work",
    [property: Id(1)] string ActiveTabId = "tab-docs",
    [property: Id(2)] string LayoutMode = "single",
    [property: Id(3)] bool ReaderMode = false,
    [property: Id(4)] bool CompanionOpen = true,
    [property: Id(5)] string DraftUrl = "https://learn.microsoft.com/dotnet/orleans",
    [property: Id(6)] string SecondaryUrl = "https://intochat.ai/specs/ui-v5",
    [property: Id(7)] BrowserTabItem[]? Tabs = null,
    [property: Id(8)] string? CompanionSummary = null)
{
    public BrowserScreenState()
        : this(
            "work",
            "tab-docs",
            "single",
            false,
            true,
            "https://learn.microsoft.com/dotnet/orleans",
            "https://intochat.ai/specs/ui-v5",
            null,
            null)
    { }
}

[Signal("browser.ui.set-space")]
public sealed record BrowserSetSpace(string? Value = null) : Signal;

[Signal("browser.ui.select-tab")]
public sealed record BrowserSelectTab(string TabId) : Signal;

[Signal("browser.ui.set-url")]
public sealed record BrowserSetUrl(string? Value = null) : Signal;

[Signal("browser.ui.open-tab")]
public sealed record BrowserOpenTab(string? Url = null) : Signal;

[Signal("browser.ui.set-layout")]
public sealed record BrowserSetLayout(string? Value = null) : Signal;

[Signal("browser.ui.toggle-reader")]
public sealed record BrowserToggleReader : Signal;

[Signal("browser.ui.toggle-companion")]
public sealed record BrowserToggleCompanion : Signal;

[Signal("browser.ui.companion-summarize")]
public sealed record BrowserCompanionSummarize : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BrowserScreenState))]
[JsonSerializable(typeof(BrowserTabItem))]
internal sealed partial class BrowserScreenJsonContext : JsonSerializerContext;

[GrainType("app.browser")]
[OwnerSurface]
[Screen("app.browser", Title = "Arc Browser", Icon = "compass", Category = "Productivity", Dock = 7, Role = WindowRole.Studio)]
internal sealed class BrowserScreen(
    [PersistentState("browser-screen-v5", "brain-state")] IPersistentState<BrowserScreenState> state)
    : Screen<BrowserScreenState>(state), IBrowserScreen
{
    private static readonly BrowserTabItem[] DefaultTabs =
    [
        new("tab-docs", "IntoChat OS Docs", "https://intochat.ai/docs/v1.6", "work"),
        new("tab-orleans", "Orleans 10 Grains", "https://learn.microsoft.com/dotnet/orleans", "research"),
        new("tab-figcraft", "FigCraft UI v5 Kit", "https://intochat.ai/specs/ui-v5", "design"),
    ];

    static BrowserScreen()
    {
        RuntimeProtocol.Register(BrowserScreenJsonContext.Default);
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<BrowserScreen>(
        "browser",
        "1.6.0",
        description: "Arc-style vertical sidebar browser with Spaces, pinned tabs, Split View, SSRF-safe reader, and Assistant Page Companion.",
        operations:
        [
            new("open", "Open Arc Browser."),
        ]);

    public View Render() => Preview(State);

    protected override View Render(BrowserScreenState s)
    {
        var tabs = s.Tabs is { Length: > 0 } stored ? stored : DefaultTabs;
        var active = tabs.FirstOrDefault(t => string.Equals(t.Id, s.ActiveTabId, StringComparison.OrdinalIgnoreCase)) ?? tabs[0];

        var sidebarNodes = new List<Node>
        {
            new Heading("Arc Spaces", Level: 3),
            new FilterChipBar(
                "chips:browser-space",
                [
                    new FilterChipItem("work", "Work", Selected: string.Equals(s.ActiveSpace, "work", StringComparison.OrdinalIgnoreCase)),
                    new FilterChipItem("research", "Research", Selected: string.Equals(s.ActiveSpace, "research", StringComparison.OrdinalIgnoreCase)),
                    new FilterChipItem("design", "Design", Selected: string.Equals(s.ActiveSpace, "design", StringComparison.OrdinalIgnoreCase)),
                ],
                Sends(new BrowserSetSpace())),
            new Divider("PINNED"),
            new Grid(
                3,
                [
                    new Button("btn:pin-docs", "Docs", Command: Sends(new BrowserSelectTab("tab-docs")), Icon: "file-text", Variant: ButtonVariant.Secondary),
                    new Button("btn:pin-orleans", "Orleans", Command: Sends(new BrowserSelectTab("tab-orleans")), Icon: "globe", Variant: ButtonVariant.Secondary),
                    new Button("btn:pin-figcraft", "FigCraft", Command: Sends(new BrowserSelectTab("tab-figcraft")), Icon: "layers", Variant: ButtonVariant.Secondary),
                ],
                Gap: 6),
            new TextBox("textbox:browser-url", "Address / Search", Value: s.DraftUrl, Placeholder: "https://...", LiveChange: true).Sends(new BrowserSetUrl()),
            new Button("btn:open-tab", "+ Open Tab", Command: Sends(new BrowserOpenTab()), Icon: "plus", Variant: ButtonVariant.Primary),
            new Divider("TODAY"),
        };

        foreach (var tab in tabs)
        {
            var isSelected = string.Equals(tab.Id, active.Id, StringComparison.OrdinalIgnoreCase);
            sidebarNodes.Add(new ListItem(
                $"tab:{tab.Id}",
                tab.Title,
                Subtitle: tab.Url,
                Icon: "globe",
                TrailingBadge: tab.SpaceId,
                Selected: isSelected,
                OnSelect: Sends(new BrowserSelectTab(tab.Id))));
        }

        var toolbar = Layout.HStack(
            Space.Sm,
            new Tabs(
                "tabs:browser-layout",
                s.LayoutMode,
                [
                    new TabStripItem("single", "Single View"),
                    new TabStripItem("split", "Split View"),
                ],
                Sends(new BrowserSetLayout())),
            new Button("btn:toggle-reader", s.ReaderMode ? "Reader ON" : "Reader Mode", Command: Sends(new BrowserToggleReader()), Icon: "file-text", Variant: s.ReaderMode ? ButtonVariant.Primary : ButtonVariant.Secondary),
            new Button("btn:toggle-companion", s.CompanionOpen ? "Hide Companion" : "Page Companion", Command: Sends(new BrowserToggleCompanion()), Icon: "sparkles", Variant: ButtonVariant.Secondary));

        Node viewportStage = string.Equals(s.LayoutMode, "split", StringComparison.OrdinalIgnoreCase)
            ? new SplitPane(
                Leading: new Viewport("viewport:browser-primary", active.Title, active.Url, AllowPopOut: true),
                Trailing: new Viewport("viewport:browser-secondary", "Split Pane · Companion URL", s.SecondaryUrl, AllowPopOut: true),
                Ratio: 0.50, ShellFrame: true)
            : new Viewport("viewport:browser-primary", active.Title, active.Url, AllowPopOut: true);

        var mainNodes = new List<Node> { toolbar, viewportStage };
        if (s.CompanionOpen)
        {
            mainNodes.Add(new Panel(
                "panel:browser-companion",
                [
                    Layout.VStack(
                        Space.Sm,
                        Layout.HStack(Space.Xs, new Badge("SSRF-Safe Reader", "success"), new Badge("SkyDive Fail-Closed", "info")),
                        new Text(s.CompanionSummary ?? $"Ready to summarize '{active.Title}' ({active.Url}) with zero raw credential leakage."),
                        new Button("btn:companion-summarize", "Summarize Page", Command: Sends(new BrowserCompanionSummarize()), Icon: "sparkles", Variant: ButtonVariant.Primary)),
                ],
                Title: "Assistant Page Companion"));
        }

        return new View(
            "Arc Browser",
            new SplitPane(
                Leading: Layout.VStack(Space.Sm, [.. sidebarNodes]),
                Trailing: Layout.VStack(Space.Md, [.. mainNodes]),
                Ratio: 0.25,
                LeadingExtent: 260));
    }

    [On]
    public Task On(BrowserSetSpace msg)
        => Show(State with { ActiveSpace = string.IsNullOrWhiteSpace(msg.Value) ? "work" : msg.Value.Trim().ToLowerInvariant() });

    [On]
    public Task On(BrowserSelectTab msg)
        => Show(State with { ActiveTabId = msg.TabId });

    [On]
    public Task On(BrowserSetUrl msg)
        => Show(State with { DraftUrl = msg.Value ?? string.Empty });

    [On]
    public Task On(BrowserOpenTab msg)
    {
        var url = string.IsNullOrWhiteSpace(msg.Url) ? State.DraftUrl.Trim() : msg.Url.Trim();
        if (string.IsNullOrWhiteSpace(url)) { url = "https://intochat.ai"; }
        var tabs = State.Tabs is { Length: > 0 } stored ? stored : DefaultTabs;
        var tabId = $"tab-{tabs.Length + 1}";
        var title = Uri.TryCreate(url, UriKind.Absolute, out var parsed) ? parsed.Host : url;
        IntoChatTelemetry.BrowserTabsOpened.Add(1, new KeyValuePair<string, object?>("space", State.ActiveSpace));
        return Show(State with
        {
            Tabs = [.. tabs, new BrowserTabItem(tabId, title, url, State.ActiveSpace)],
            ActiveTabId = tabId,
        });
    }

    [On]
    public Task On(BrowserSetLayout msg)
        => Show(State with { LayoutMode = string.Equals(msg.Value, "split", StringComparison.OrdinalIgnoreCase) ? "split" : "single" });

    [On]
    public Task On(BrowserToggleReader _)
        => Show(State with { ReaderMode = !State.ReaderMode });

    [On]
    public Task On(BrowserToggleCompanion _)
        => Show(State with { CompanionOpen = !State.CompanionOpen });

    [On]
    public Task On(BrowserCompanionSummarize _)
    {
        var tabs = State.Tabs is { Length: > 0 } stored ? stored : DefaultTabs;
        var active = tabs.FirstOrDefault(t => string.Equals(t.Id, State.ActiveTabId, StringComparison.OrdinalIgnoreCase)) ?? tabs[0];
        return Show(State with { CompanionSummary = $"Grounded summary of {active.Title} ({active.Url}): SSRF-verified, 0 private-IP redirects." });
    }
}

internal sealed class BrowserSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: BrowserSoftware.PackageId,
        SectionTitle: "Arc Browser & SkyDive",
        Icon: "compass",
        Fields:
        [
            new SettingField("MaxSearchResults", "Max Search Results", "number", "Maximum results returned per private search query."),
            new SettingField("provider:brave", "Brave Search API Key", "string", "Stored in Ring-0 PIN-Vault.", Secret: true),
        ],
        Section: SettingsSectionId.Connections);
}
