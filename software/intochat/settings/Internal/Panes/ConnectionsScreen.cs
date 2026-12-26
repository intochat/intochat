using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Settings.Contracts;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Settings.Internal.Panes;

[GenerateSerializer, Alias("settings.connections-state")]
internal sealed record ConnectionsScreenState(
    [property: Id(0)] string[][] Rows,
    [property: Id(1)] string? Status = null)
{
    public ConnectionsScreenState() : this([], null) { }
}

[Signal("settings.connections.refresh")]
public sealed record RefreshConnectionsSignal : Signal;

[GrainType("settings.connections")]
internal sealed class ConnectionsScreen(
    [PersistentState("settings-connections", "brain-state")] IPersistentState<ConnectionsScreenState> state)
    : Screen<ConnectionsScreenState>(state), IConnectionsScreen
{
    protected override View Render(ConnectionsScreenState s) => new("Connections",
        Ui.VStack(
            Space.Lg,
            Ui.HStack(
                Space.Sm,
                Ui.Heading("Connections", 2, "Connected external accounts and MCP tool servers."),
                Ui.Button(key: "btn:refresh-connections", label: "Refresh", signal: new RefreshConnectionsSignal(), variant: ButtonVariant.Secondary, icon: Icons.RefreshCw, small: true)),
            s.Rows.Length > 0
                ? Ui.DataTable("Available Integrations", ["Connector", "Status"], s.Rows)
                : Ui.EmptyState("No external integrations connected", "Connect GitHub, Linear, Gmail, or custom MCP servers to extend Ino."),
            s.Status is { Length: > 0 } status ? Ui.StatusPill(StatusKind.Done, status) : null));

    [On]
    public async Task On(RefreshConnectionsSignal _)
    {
        var rows = new List<string[]>();
        if (IsAttached)
        {
            try
            {
                var offers = await ResolveContract<IConnectionRequests>(new NeuronId(Id.Brain, "connections.requests", IConnectionRequests.Key(Id.Brain.Value))).ListOffers();
                foreach (var offer in offers)
                {
                    rows.Add([offer.DisplayName, offer.Connected ? "Connected" : offer.Available ? "Available" : "Unavailable"]);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { }
        }

        await Show(State with { Rows = [.. rows], Status = $"Loaded {rows.Count} integration(s)." });
    }
}
