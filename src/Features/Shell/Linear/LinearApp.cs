using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Apps;
using IntoChat.OS.Modules.Identity.Contracts.Connections;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Linear.Screens;

[Signal("linear.select-issue")]
public sealed record LinearSelectIssue(string? IssueId = null) : Signal;

public sealed record LinearAppState(
    string? ConnectionId = null,
    ConnectionStatus Status = ConnectionStatus.Disconnected,
    string? Workspace = null,
    string? Viewer = null,
    LinearIssueSummary[]? Issues = null,
    DateTimeOffset? SyncedAt = null,
    string? Notice = null,
    string LastTransition = "",
    string? SignInUrl = null,
    bool RevokePending = false,
    string[]? RevokeByHand = null,
    string? SelectedIssueId = null)
{
    public LinearAppState() : this(ConnectionId: null) { }

    public bool Connected => Status == ConnectionStatus.Connected && ConnectionId is { Length: > 0 };
}

[Neuron("app.linear")]
[Screen("app.linear", Title = "Linear", Icon = "list-checks", Category = "Business")]
public sealed class LinearApp : MasterDetailScreen<LinearAppState>
{
    public const string AppName = "linear";
    public const string ApiKeyFormKey = "linear-api-key";
    public const string SignInRoute = "/connections/login/" + LinearKeys.ConnectionNeuronType;

    private readonly ILogger _logger;
    private IConnectionSecretBinder? Binder { get; }

    public LinearApp() : this(null, null) { }

    [ActivatorUtilitiesConstructor]
    public LinearApp(IConnectionSecretBinder? binder = null, ILogger<LinearApp>? logger = null)
    {
        Binder = binder;
        _logger = (ILogger?)logger ?? NullLogger<LinearApp>.Instance;
    }

    public static AppBundle Bundle => AppBundle.FromScreen<LinearApp>(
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
        await FollowChild<IFormControl, Submitted>(ApiKeyFormKey);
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
    public async Task OnSubmitted(Submitted submitted)
    {
        ArgumentNullException.ThrowIfNull(submitted);
        if (!string.Equals(SignalChild, ApiKeyFormKey, StringComparison.Ordinal)) { return; }
        if (submitted.SecretRefs?.GetValueOrDefault("apiKey") is not { Length: > 0 } keyRef || Binder is null)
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

    protected override Node Render(LinearAppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.Connected)
        {
            return LinearAppView.RenderDisconnected(state, Child<IFormControl, FormProps>);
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
            transition: state.LastTransition,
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
        if (Context.ClassOf(LinearKeys.TeamNeuronType) is null) { return []; }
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
