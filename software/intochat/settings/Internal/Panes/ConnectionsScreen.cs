using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Software.Settings.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Settings.Internal.Panes;

[GenerateSerializer, Alias("settings.connections-state")]
internal sealed record ConnectionsScreenState(
    [property: Id(0)] string[][] Rows,
    [property: Id(1)] string? Status = null,
    [property: Id(2)] bool ProxyArtCraftMcp = true,
    [property: Id(3)] bool OAuthSyncEnabled = true,
    [property: Id(4)] bool AllowLoopbackMcp = true,
    [property: Id(5)] string SelectedConnectorId = "google",
    [property: Id(6)] string NewMcpServerName = "",
    [property: Id(7)] string NewMcpServerUrl = "")
{
    public ConnectionsScreenState() : this([], null, true, true, true, "google", "", "") { }
}

[Signal("settings.connections.refresh")]
public sealed record RefreshConnectionsSignal : Signal;

[Signal("settings.connections.toggle")]
public sealed record ToggleConnectionOptionSignal(string Option, bool Enabled) : Signal;

[Signal("settings.connections.select")]
public sealed record SelectConnectionSignal(string ConnectorId) : Signal;

[Signal("settings.connections.action")]
public sealed record ConnectionActionSignal(string ConnectorId, string Action) : Signal;

[Signal("settings.connections.add-mcp-url")]
public sealed record SetNewMcpUrlSignal(string Value = "") : Signal;

[GrainType("settings.connections")]
internal sealed class ConnectionsScreen(
    [PersistentState("settings-connections", "brain-state")] IPersistentState<ConnectionsScreenState> state)
    : Screen<ConnectionsScreenState>(state), IConnectionsScreen
{
    protected override View Render(ConnectionsScreenState s)
    {
        var selected = string.IsNullOrWhiteSpace(s.SelectedConnectorId) ? "google" : s.SelectedConnectorId;
        (string Id, string Name, string Kind)[] railItems =
        [
            ("google-calendar", "Google Calendar", "OAuth 2.1"),
            ("google", "Google Workspace (Drive & Gmail)", "OAuth 2.1"),
            ("github", "GitHub", "OAuth 2.1"),
            ("linear", "Linear", "OAuth 2.1"),
            ("mcp-remote", "Remote MCP Servers", "MCP 2.5.0"),
        ];

        var railNodes = new List<Node>(railItems.Length + 1);
        foreach (var item in railItems)
        {
            var isSelected = string.Equals(selected, item.Id, StringComparison.OrdinalIgnoreCase);
            railNodes.Add(new Button(
                $"btn:conn-select:{item.Id}",
                $"{item.Name} · {item.Kind}",
                Variant: isSelected ? ButtonVariant.Primary : ButtonVariant.Ghost)
                .Sends(new SelectConnectionSignal(item.Id)));
        }
        railNodes.Add(new Button(
            "btn:refresh-connections",
            "Refresh All",
            Variant: ButtonVariant.Secondary,
            Icon: Icons.RefreshCw)
            .Sends(new RefreshConnectionsSignal())
            .WithSize(ControlSize.Sm));

        Node detail = selected switch
        {
            "mcp-remote" => Layout.VStack(
                Space.Lg,
                new Heading("Remote MCP Servers (OAuth 2.1 / Bearer / Stdio)", 2, "Connect external MCP servers using ModelContextProtocol.Core 2.5.0 OAuth 2.1 with sealed GrainVaultTokenCache."),
                Layout.Panel(
                    key: "panel:add-remote-mcp",
                    title: "Add Remote MCP Server",
                    child: Layout.VStack(
                        Space.Sm,
                        new TextBox(
                            Key: "textbox:new-mcp-url",
                            Label: "Server Endpoint URL",
                            Value: s.NewMcpServerUrl,
                            Placeholder: "https://mcp.example.com/mcp",
                            OnSubmit: Sends(new SetNewMcpUrlSignal())),
                        new Button(
                            "btn:conn-connect:mcp-remote",
                            "Connect & Discover OAuth 2.1",
                            Variant: ButtonVariant.Primary,
                            Icon: Icons.Check)
                            .Sends(new ConnectionActionSignal("mcp-remote", "connect"))
                            .WithSize(ControlSize.Sm))),
                Layout.Panel(
                    key: "panel:mcp-options",
                    title: "Local MCP & OAuth Custody",
                    child: Layout.VStack(
                        Space.Sm,
                        new SettingRow(
                            Key: "row:proxy-artcraft",
                            Title: "Proxy ArtCraft MCP Studios (15 Local Tools)",
                            Description: "Exposes FigCraft, GridCraft, and VectorCraft to Assistant & IDE.",
                            Control: new Toggle("toggle:proxy-artcraft", "Proxy ArtCraft", s.ProxyArtCraftMcp, Sends(new ToggleConnectionOptionSignal("artcraft", !s.ProxyArtCraftMcp)))),
                        new SettingRow(
                            Key: "row:loopback-mcp",
                            Title: "Allow Loopback MCP Clients (localhost)",
                            Description: "Lets external coding agents connect to IntoChat OS safely.",
                            Control: new Toggle("toggle:loopback-mcp", "Allow Loopback", s.AllowLoopbackMcp, Sends(new ToggleConnectionOptionSignal("loopback", !s.AllowLoopbackMcp)))))),
                s.Status is { Length: > 0 } mcpStatus ? new StatusPill(StatusKind.Done, mcpStatus) : null),
            "google-calendar" => Layout.VStack(
                Space.Lg,
                new Heading(
                    "Google Calendar",
                    2,
                    "Read-only Google Calendar OAuth 2.1 sync (calendar.readonly) that backfills past and upcoming meetings into Brain Memory without modifying your calendar."),
                Layout.Panel(
                    key: "panel:conn-actions:google-calendar",
                    title: "Cloud Account Actions",
                    child: Layout.HStack(
                        Space.Sm,
                        new Button("btn:conn-connect:google-calendar", "Sign in", Variant: ButtonVariant.Primary, Icon: Icons.Check)
                            .Sends(new ConnectionActionSignal("google-calendar", "connect"))
                            .WithSize(ControlSize.Sm),
                        new Button("btn:conn-probe:google-calendar", "Probe", Variant: ButtonVariant.Secondary, Icon: Icons.RefreshCw)
                            .Sends(new ConnectionActionSignal("google-calendar", "probe"))
                            .WithSize(ControlSize.Sm),
                        new Button("btn:conn-sync:google-calendar", "Sync now", Variant: ButtonVariant.Secondary, Icon: Icons.RefreshCw)
                            .Sends(new ConnectionActionSignal("google-calendar", "sync"))
                            .WithSize(ControlSize.Sm),
                        new Button("btn:conn-disconnect:google-calendar", "Disconnect", Variant: ButtonVariant.Ghost)
                            .Sends(new ConnectionActionSignal("google-calendar", "disconnect"))
                            .WithSize(ControlSize.Sm))),
                s.Rows.Length > 0
                    ? new DataTable("Registered Connectors & Integrations", ["Connector", "Status"], s.Rows)
                    : Layout.Panel(
                        key: "panel:connectors-ready",
                        title: "Installed Connectors",
                        child: new Text("Click Sign in to authorize read-only Google Calendar access, or click Refresh All to inspect live connector status.") { Tone = "muted" }),
                s.Status is { Length: > 0 } gcalStatus ? new StatusPill(StatusKind.Done, gcalStatus) : null),
            _ => Layout.VStack(
                Space.Lg,
                new Heading(
                    selected == "google" ? "Google Workspace (Drive & Gmail)" : $"{selected.ToUpperInvariant()} Connector",
                    2,
                    selected == "google"
                        ? "OAuth 2.1 PKCE with single-flight Orleans grain token refresh and fail-closed SNI egress."
                        : "OAuth 2.1 user-data connector sealed in Ring-0 custody."),
                Layout.Panel(
                    key: $"panel:conn-actions:{selected}",
                    title: "Connection Actions",
                    child: Layout.HStack(
                        Space.Sm,
                        new Button($"btn:conn-connect:{selected}", "Connect / Authorize", Variant: ButtonVariant.Primary, Icon: Icons.Check)
                            .Sends(new ConnectionActionSignal(selected, "connect"))
                            .WithSize(ControlSize.Sm),
                        new Button($"btn:conn-probe:{selected}", "Probe", Variant: ButtonVariant.Secondary, Icon: Icons.RefreshCw)
                            .Sends(new ConnectionActionSignal(selected, "probe"))
                            .WithSize(ControlSize.Sm),
                        new Button($"btn:conn-disconnect:{selected}", "Disconnect / Revoke", Variant: ButtonVariant.Ghost)
                            .Sends(new ConnectionActionSignal(selected, "disconnect"))
                            .WithSize(ControlSize.Sm))),
                s.Rows.Length > 0
                    ? new DataTable("Registered Connectors & Integrations", ["Connector", "Status"], s.Rows)
                    : Layout.Panel(
                        key: "panel:connectors-ready",
                        title: "Installed Connectors",
                        child: new Text("Click Refresh All to probe live OAuth connections and registered SDK connectors.") { Tone = "muted" }),
                s.Status is { Length: > 0 } status ? new StatusPill(StatusKind.Done, status) : null),
        };

        return new("Connections & MCP",
            new SplitPane(
                Leading: new ScrollViewer("scroll:connections-rail", Layout.VStack(Space.Xs, [.. railNodes]), Padding: 12),
                Trailing: new ScrollViewer("scroll:connections-detail", detail, MaxContentWidth: 920, Padding: 24),
                Ratio: 0.28,
                LeadingExtent: 260,
                Gap: Space.Md));
    }

    [On]
    public Task On(SelectConnectionSignal msg)
        => Show(State with { SelectedConnectorId = string.IsNullOrWhiteSpace(msg.ConnectorId) ? "google" : msg.ConnectorId });

    [On]
    public Task On(SetNewMcpUrlSignal msg)
        => ShowEphemeral(State with { NewMcpServerUrl = msg.Value ?? "" });

    [On]
    public Task On(ConnectionActionSignal msg)
        => Show(State with { Status = $"Triggered '{msg.Action}' for '{msg.ConnectorId}'." });

    [On]
    public async Task On(RefreshConnectionsSignal signal)
    {
        _ = signal;
        var rows = new List<string[]>();
        if (IsAttached)
        {
            foreach (var descriptor in Services.GetServices<IConnectorDescriptor>())
            {
                try
                {
                    var info = await descriptor.DescribeConnectorAsync(CancellationToken.None);
                    rows.Add([info.DisplayName, info.IsConfigured ? "Configured" : "Ready"]);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _ = ex;
                }
            }

            try
            {
                var offers = await ResolveContract<IConnectionRequests>(new NeuronId(Id.Brain, "connections.requests", IConnectionRequests.Key(Id.Brain.Value))).ListOffers();
                foreach (var offer in offers)
                {
                    rows.Add([offer.DisplayName, offer.Connected ? "Connected" : offer.Available ? "Available" : "Unavailable"]);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; }
        }

        await Show(State with { Rows = [.. rows], Status = $"Loaded {rows.Count} integration(s)." });
    }

    [On]
    public Task On(ToggleConnectionOptionSignal msg) => msg.Option switch
    {
        "artcraft" => Show(State with { ProxyArtCraftMcp = msg.Enabled, Status = "Updated ArtCraft MCP proxy setting." }),
        "oauth" => Show(State with { OAuthSyncEnabled = msg.Enabled, Status = "Updated OAuth sync setting." }),
        "loopback" => Show(State with { AllowLoopbackMcp = msg.Enabled, Status = "Updated loopback MCP setting." }),
        _ => Task.CompletedTask,
    };
}
