using IntoChat.Capabilities.Connections;
using IntoChat.Capabilities.Connections.Catalog;
using IntoChat.Connector.Linear;
using IntoChat.Apps;
using IntoChat.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Modules.Linear.Screens;

[Signal("linear.select-issue")]
public sealed record LinearSelectIssue(string? IssueId = null) : Signal;

[Signal("linear.submit-api-key")]
public sealed record LinearSubmitApiKey(string? Value = null) : Signal;

[GenerateSerializer, Alias("app.linear.state")]
public sealed record LinearAppState(
    [property: Id(0)] string? ConnectionId = null,
    [property: Id(1)] ConnectionStatus Status = ConnectionStatus.Disconnected,
    [property: Id(2)] string? Workspace = null,
    [property: Id(3)] string? Viewer = null,
    [property: Id(4)] LinearIssueSummary[]? Issues = null,
    [property: Id(5)] DateTimeOffset? SyncedAt = null,
    [property: Id(6)] string? Notice = null,
    [property: Id(7)] string? SignInUrl = null,
    [property: Id(8)] bool RevokePending = false,
    [property: Id(9)] string[]? RevokeByHand = null,
    [property: Id(10)] string? SelectedIssueId = null)
{
    public LinearAppState() : this(ConnectionId: null) { }

    public bool Connected => Status == ConnectionStatus.Connected && ConnectionId is { Length: > 0 };
}

internal interface ILinearAppGrain : IScreen, IGrainWithStringKey;

[GrainType("app.linear")]
[Screen("app.linear", Title = "Linear", Icon = "list-checks", Category = "Business")]
public sealed class LinearApp : MasterDetailScreen<LinearAppState>, ILinearAppGrain
{
    public const string AppName = "linear";
    public const string ApiKeyFormKey = "linear-api-key";
    public const string SignInRoute = "/connections/login/" + LinearKeys.ConnectionNeuronType;

    private readonly ILogger _logger;
    private IConnectionSecretBinder? Binder { get; }

    public LinearApp() : this(new InMemoryPersistentState<LinearAppState>(), null, null) { }

    public LinearApp(IConnectionSecretBinder? binder, ILogger<LinearApp>? logger = null)
        : this(new InMemoryPersistentState<LinearAppState>(), binder, logger)
    {
    }

    [ActivatorUtilitiesConstructor]
    public LinearApp(
        [PersistentState("app-linear", "brain-state")] IPersistentState<LinearAppState> state,
        IConnectionSecretBinder? binder = null,
        ILogger<LinearApp>? logger = null)
        : base(state)
    {
        Binder = binder;
        _logger = (ILogger?)logger ?? NullLogger<LinearApp>.Instance;
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<LinearApp>(
        AppName,
        "1.0.0",
        description: "Linear issues from your connected workspace; Ino works on them through the Linear aggregate twins and MCP tools.",
        operations:
        [
            new("open", "Show the connected Linear workspace's recently changed issues."),
            new("sync", "Ask Linear for what changed now."),
            new("sign-in", "Start signing in to Linear: through IntoChat Cloud when linked, else through this kernel."),
        ]);

    public new LinearAppState State => base.State;

    public View Render() => PreviewView(State);

    protected override string Title => "Linear";

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await Show(await HydrateAsync(State, cancellationToken));
    }

    [On]
    public async Task Open(LinearOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Show(await HydrateAsync(State with { Notice = null }));
    }

    [On]
    public Task SignIn(LinearSignIn request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State with { SignInUrl = SignInRoute, Notice = null });
    }

    [On]
    public async Task Sync(LinearSync request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var basis = await HydrateAsync(State);
        if (!basis.Connected)
        {
            await Show(basis with { Notice = "Connect Linear first." });
            return;
        }

        try
        {
            _ = await Brain.Get<IConnection>(LinearKeys.ConnectionId(Id.Brain, basis.ConnectionId!)).Probe();
            await Show(await HydrateAsync(basis with { Notice = "Synced with Linear." }));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogWarning(error, "Linear sync failed.");
            await Show(basis with { Notice = "Linear could not be reached. Try again shortly." });
        }
    }

    [On]
    public Task SelectIssue(LinearSelectIssue request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Store(State with { SelectedIssueId = request.IssueId });
    }

    [On]
    public async Task SubmitApiKey(LinearSubmitApiKey submitted)
    {
        ArgumentNullException.ThrowIfNull(submitted);
        if (submitted.Value?.Trim() is not { Length: > 0 } keyRef || Binder is null)
        {
            await Show(State with { Notice = "Paste a Linear personal API key (it starts with lin_api_)." });
            return;
        }

        var key = ConnectionKeys.For(Id.Brain.Value, LinearKeys.ConnectionNeuronType, LinearKeys.DefaultConnectionId);
        try
        {
            var view = await Binder.BindAsync(Id.Brain, LinearKeys.ConnectionNeuronType, key, "api-key", keyRef, probe: true);
            await Show(await HydrateAsync(State with
            {
                Notice = view.Status == ConnectionStatus.Connected ? "Linear is connected." : view.Detail ?? "Linear refused the key.",
            }));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogWarning(error, "Connecting Linear with an API key failed.");
            await Show(State with { Notice = "Linear refused the key. Check it and try again." });
        }
    }

    protected override Node RenderNode(LinearAppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.Connected)
        {
            return LinearAppView.RenderDisconnected(state);
        }

        var (toolbar, master, detail, banner, subtitle) = LinearAppView.BuildConnectedParts(state);
        return BuildMasterDetailShell(
            "linear-shell",
            "linear-master-detail",
            state.Workspace ?? "Linear",
            subtitle,
            master,
            detail,
            toolbar: toolbar,
            banner: banner,
            masterWidth: 348,
            windowStatus: "ok",
            windowStatusLabel: $"Connected · {state.Workspace}");
    }

    private async Task<LinearAppState> HydrateAsync(LinearAppState basis, CancellationToken ct = default)
    {
        try
        {
            var rows = (await Brain.Get<IConnectionCatalog>().Read()).Rows
                .Where(static row => row.ConnectorId == LinearKeys.ConnectionNeuronType)
                .ToArray();
            var row = rows.FirstOrDefault(static r => r.Status == ConnectionStatus.Connected) ?? rows.FirstOrDefault();
            if (row is null) { return basis with { ConnectionId = null, Status = ConnectionStatus.Disconnected, Issues = null }; }
            if (row.Status != ConnectionStatus.Connected) { return basis with { ConnectionId = row.ConnectionId, Status = row.Status, Issues = null }; }

            var teamStates = await ReadTeamStatesAsync(ct);
            var issues = teamStates
                .SelectMany(static s => s.Issues)
                .GroupBy(static i => string.IsNullOrWhiteSpace(i.Id) ? i.Identifier : i.Id, StringComparer.OrdinalIgnoreCase)
                .Select(static g => g.OrderByDescending(static i => i.UpdatedAt).First())
                .OrderByDescending(static i => i.UpdatedAt)
                .ToArray();
            var orgName = teamStates.Select(static s => s.OrganizationName).FirstOrDefault(static n => !string.IsNullOrWhiteSpace(n));
            var syncedAt = teamStates.Select(static s => s.LastSyncedAt).Where(static d => d.HasValue).Max();
            return basis with
            {
                ConnectionId = row.ConnectionId,
                Status = ConnectionStatus.Connected,
                Workspace = row.Account ?? orgName ?? "Linear",
                Issues = issues,
                SyncedAt = syncedAt,
            };
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Reading the Linear connection for its app failed.");
            return basis;
        }
    }

    private async Task<LinearTeamState[]> ReadTeamStatesAsync(CancellationToken ct)
    {
        if (!HasContract(LinearKeys.TeamNeuronType)) { return []; }
        try
        {
            var state = await Brain.Get<ILinearTeam>(LinearKeys.NormalizeTeamKey(LinearKeys.DefaultTeamKey)).State(ct);
            return [state];
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Reading default Linear team twin skipped.");
            return [];
        }
    }
}