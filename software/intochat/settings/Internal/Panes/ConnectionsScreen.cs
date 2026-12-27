using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Nodes;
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
        Ui.VStack(
            Space.Lg,
            Ui.HStack(
                Space.Sm,
                Ui.Heading("Connections & MCP", 2, "OAuth accounts, local MCP, and 15 ArtCraft studio proxies."),
                Ui.Button(key: "btn:refresh-connections", label: "Refresh", signal: new RefreshConnectionsSignal(), variant: ButtonVariant.Secondary, icon: Icons.RefreshCw, small: true)),
            Ui.Panel(
                key: "panel:mcp-options",
                title: "Local MCP & OAuth Custody",
                child: Ui.VStack(
                    Space.Sm,
                    Ui.SettingRow(
                        key: "row:proxy-artcraft",
                        title: "Proxy ArtCraft MCP Studios (15 Local Tools)",
                        description: "Exposes FigCraft, GridCraft, and VectorCraft to Assistant & IDE.",
                        control: Ui.Toggle("toggle:proxy-artcraft", "Proxy ArtCraft", s.ProxyArtCraftMcp, new ToggleConnectionOptionSignal("artcraft", !s.ProxyArtCraftMcp))),
                    Ui.SettingRow(
                        key: "row:oauth-sync",
                        title: "GitHub & Linear OAuth Sync",
                        description: "Uses PIN-Vault tokens; never exposes raw credentials to prompts.",
                        control: Ui.Toggle("toggle:oauth-sync", "OAuth Sync", s.OAuthSyncEnabled, new ToggleConnectionOptionSignal("oauth", !s.OAuthSyncEnabled))),
                    Ui.SettingRow(
                        key: "row:loopback-mcp",
                        title: "Allow Loopback MCP Clients (localhost)",
                        description: "Lets external coding agents connect to IntoChat OS safely.",
                        control: Ui.Toggle("toggle:loopback-mcp", "Allow Loopback", s.AllowLoopbackMcp, new ToggleConnectionOptionSignal("loopback", !s.AllowLoopbackMcp))))),
            s.Rows.Length > 0
                ? Ui.DataTable("Registered Connectors & Integrations", ["Connector", "Status"], s.Rows)
                : Ui.Panel(
                    key: "panel:connectors-ready",
                    title: "Installed Connectors",
                    child: Ui.Text("Click Refresh to probe live OAuth connections and registered SDK connectors.", tone: "muted")),
            s.Status is { Length: > 0 } status ? Ui.StatusPill(StatusKind.Done, status) : null));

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
