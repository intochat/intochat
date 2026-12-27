using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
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
    [property: Id(4)] bool AllowLoopbackMcp = true)
{
    public ConnectionsScreenState() : this([], null, true, true, true) { }
}

[Signal("settings.connections.refresh")]
public sealed record RefreshConnectionsSignal : Signal;

[Signal("settings.connections.toggle")]
public sealed record ToggleConnectionOptionSignal(string Option, bool Enabled) : Signal;

[GrainType("settings.connections")]
internal sealed class ConnectionsScreen(
    [PersistentState("settings-connections", "brain-state")] IPersistentState<ConnectionsScreenState> state)
    : Screen<ConnectionsScreenState>(state), IConnectionsScreen
{
    protected override View Render(ConnectionsScreenState s) => new("Connections & MCP",
        Layout.VStack(
            Space.Lg,
            Layout.HStack(
                Space.Sm,
                new Heading("Connections & MCP", 2, "OAuth accounts, local MCP, and 15 ArtCraft studio proxies."),
                new Button("btn:refresh-connections", "Refresh", Variant: ButtonVariant.Secondary, Icon: Icons.RefreshCw).Sends(new RefreshConnectionsSignal()).WithSize(ControlSize.Sm)),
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
                        Key: "row:oauth-sync",
                        Title: "GitHub & Linear OAuth Sync",
                        Description: "Uses PIN-Vault tokens; never exposes raw credentials to prompts.",
                        Control: new Toggle("toggle:oauth-sync", "OAuth Sync", s.OAuthSyncEnabled, Sends(new ToggleConnectionOptionSignal("oauth", !s.OAuthSyncEnabled)))),
                    new SettingRow(
                        Key: "row:loopback-mcp",
                        Title: "Allow Loopback MCP Clients (localhost)",
                        Description: "Lets external coding agents connect to IntoChat OS safely.",
                        Control: new Toggle("toggle:loopback-mcp", "Allow Loopback", s.AllowLoopbackMcp, Sends(new ToggleConnectionOptionSignal("loopback", !s.AllowLoopbackMcp)))))),
            s.Rows.Length > 0
                ? new DataTable("Registered Connectors & Integrations", ["Connector", "Status"], s.Rows)
                : Layout.Panel(
                    key: "panel:connectors-ready",
                    title: "Installed Connectors",
                    child: new Text("Click Refresh to probe live OAuth connections and registered SDK connectors.") { Tone = "muted" }),
            s.Status is { Length: > 0 } status ? new StatusPill(StatusKind.Done, status) : null));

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
