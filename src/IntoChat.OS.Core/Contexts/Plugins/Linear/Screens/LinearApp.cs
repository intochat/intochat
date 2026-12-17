/*
# Linear
Role: Operator
Shipped: true
Operations: open, sync, sign-in

Built-in Linear app (`app.linear`) over the brain's Linear workspace connection (`{brain}/connection/linear/{id}`) and 1:1
Linear aggregate twins (`linear.team`, `linear.project`, `linear.issue`). Not connected, it offers Sign in with Linear (OAuth,
PKCE, as the IntoChat app) and a personal API key through a server-side FormControl; connected, it lists the workspace's
issues from the team aggregate twin. Its connection, MCP tools, Ino access and notifications live in Settings > Apps > Linear
(`LinearSettings`).
*/
using System.Globalization;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Contracts.Connections;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Modules.Linear.Screens;

[DefaultNeuronType("control.form")]
internal interface ILinearFormControl : IScreen, IControl<FormProps>;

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
public sealed class LinearApp : AggregateScreen<LinearAppState>
{
    public const string AppName = "linear";
    public const string ApiKeyFormKey = "linear-api-key";
    // The kernel's own browser sign-in (OAuth, public PKCE client, loopback callback): what a local-only install uses, and the
    // fallback when the cloud does not broker it.
    public const string SignInRoute = "/connections/login/" + LinearModule.ManifestName;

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
        await FollowChild<ILinearFormControl, Submitted>(ApiKeyFormKey);
        await Show(await HydrateAsync(State, cancellationToken));
    }

    [On]
    public async Task Open(LinearOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Show(await HydrateAsync(State with { Notice = null }));
    }

    // Sign in with Linear: the cloud brokers it when this kernel is linked (the owner's choice), else the kernel's own loopback.
    [On]
    public async Task SignIn(LinearSignIn request)
    {
        ArgumentNullException.ThrowIfNull(request);
        string? url = null;
        try { url = await Brain.Get<ILinearInbound>(LinearKeys.ConnectionId(Id.Brain)).BeginSignIn(); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogWarning(error, "The cloud could not start the Linear sign-in; using this kernel's own sign-in.");
        }

        await Show(State with
        {
            SignInUrl = url ?? SignInRoute,
            Notice = url is null ? null : "Finish signing in to Linear in your browser; this page updates when Linear hands back.",
        });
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
            await Brain.Get<ILinearInbound>(LinearKeys.ConnectionId(Id.Brain, basis.ConnectionId!)).Sync();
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

    // The API key arrives as a vault reference; the binder opens it inside the connection, so this screen never holds it.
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

        var key = ConnectionKeys.For(Id.Brain.Value, LinearModule.ManifestName, LinearKeys.DefaultConnectionId);
        try
        {
            var view = await Binder.BindAsync(Id.Brain, LinearModule.ManifestName, key, "api-key", keyRef, probe: true);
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
        var settingsIntent = "os://window/settings?section=apps/linear";
        if (!state.Connected)
        {
            var disconnectedToolbar = AdaptiveToolbar(
                "Linear",
                subtitle: "Not connected — sign in with OAuth or enter a personal API key",
                actions:
                [
                    StatusPill(
                        state.Status is ConnectionStatus.Failing or ConnectionStatus.Expired ? StatusKind.Error : StatusKind.Idle,
                        state.Status.ToString()),
                    GhostButton("App settings", "settings")
                        .Key("linear:settings")
                        .Small()
                        .WithIntent(IntentKind.OpenWindow, settingsIntent)
                        .ToNode(),
                ],
                maxVisibleActions: 2,
                automationName: "Linear disconnected toolbar");

            Node? errorCard = null;
            if (state.Status is ConnectionStatus.Failing or ConnectionStatus.Expired)
            {
                errorCard = ErrorBoundaryCard(
                    "Linear connection needs attention",
                    state.Notice ?? $"Connection status is {state.Status}. Re-authenticate or check your API key.",
                    detail: $"Connection: {state.ConnectionId ?? "default"}",
                    retryLabel: "Sign in with Linear",
                    retryCommand: Sends(new LinearSignIn()));
            }
            else if (state.RevokePending)
            {
                errorCard = ErrorBoundaryCard("Linear access revocation pending", RevokePendingNotice);
            }
            else if (state.RevokeByHand is { Length: > 0 })
            {
                errorCard = ErrorBoundaryCard("Manual Linear revocation needed", RevokeByHandNotice(state.RevokeByHand));
            }
            else if (state.Notice is { Length: > 0 } notice)
            {
                errorCard = Banner("Linear", notice, tone: "neutral");
            }

            var form = Child<ILinearFormControl, FormProps>(ApiKeyFormKey, new FormProps(
                [new FormInput("apiKey", "Personal API key", FormFieldKind.Secret, Placeholder: "lin_api_…")],
                "Connect with API key",
                AutomationName: "Connect Linear with an API key"));

            var card = Card("Connect Linear", "Sign in once; Ino then follows your issues and can work on them with the Linear twins and tools.")
                .Style(OsMixStyles.Card())[
                VStack(Space.Md)[
                    errorCard,
                    Empty(
                        "Linear workspace disconnected",
                        "Connect your Linear workspace to browse issues in Master-Detail and collaborate with Ino."),
                    OverflowSafeActionRow(
                        [
                            state.SignInUrl is { Length: > 0 } signInUrl
                                ? PrimaryButton("Continue to Linear", "external-link").Key("linear:continue-sign-in").WithIntent(IntentKind.OpenWindow, signInUrl).ToNode()
                                : PrimaryButton("Sign in with Linear", "log-in").Key("linear:sign-in").Sends(new LinearSignIn()).ToNode(),
                            GhostButton("Connection settings", "settings").Key("linear:connect-settings").WithIntent(IntentKind.OpenWindow, settingsIntent).ToNode(),
                        ],
                        maxVisible: 2,
                        automationName: "Linear sign-in actions"),
                    MutedText("Or use a personal API key from Linear > Settings > Security & access."),
                    form
                ]
            ];
            return AppShell("linear-shell", sidebar: null,
                toolbar: disconnectedToolbar,
                body: new Column([new Row([FlexSpacer(), card, FlexSpacer()]) { Extents = [0, 560, 0] }]) { Padding = 32 },
                automationName: "Linear", transition: state.LastTransition);
        }

        var issues = state.Issues ?? [];
        var selected = !string.IsNullOrWhiteSpace(state.SelectedIssueId)
            ? issues.FirstOrDefault(i => string.Equals(i.Id, state.SelectedIssueId, StringComparison.OrdinalIgnoreCase)) ?? issues.FirstOrDefault()
            : issues.FirstOrDefault();

        var toolbar = AdaptiveToolbar(
            state.Workspace ?? "Linear",
            subtitle: state.Viewer is { Length: > 0 } viewer
                ? $"Signed in as {viewer} · {issues.Length} issue(s)"
                : string.Create(CultureInfo.InvariantCulture, $"{issues.Length} issue(s)"),
            actions:
            [
                StatusPill(StatusKind.Done, $"Connected · {issues.Length}"),
                Button("Sync", "refresh-cw").Key("linear:sync").Small().Sends(new LinearSync()).ToNode(),
                GhostButton("App settings", "settings").Key("linear:settings").Small().WithIntent(IntentKind.OpenWindow, settingsIntent).ToNode(),
            ],
            maxVisibleActions: 3,
            automationName: "Linear workspace actions");

        Node? bannerNode = null;
        if (state.RevokePending)
        {
            bannerNode = ErrorBoundaryCard("Linear access revocation pending", RevokePendingNotice);
        }
        else if (state.RevokeByHand is { Length: > 0 })
        {
            bannerNode = ErrorBoundaryCard("Manual Linear revocation needed", RevokeByHandNotice(state.RevokeByHand));
        }
        else if (state.Notice is { Length: > 0 } shown)
        {
            bannerNode = shown.Contains("could not", StringComparison.OrdinalIgnoreCase) || shown.Contains("failed", StringComparison.OrdinalIgnoreCase)
                ? ErrorBoundaryCard("Linear sync issue", shown, retryLabel: "Retry Sync", retryCommand: Sends(new LinearSync()))
                : Banner("Linear", shown);
        }

        Node masterNode = issues.Length == 0
            ? Empty(
                "No recent issue changes",
                "Sync with Linear to pull recent issues from your connected workspace.",
                Button("Sync now", "refresh-cw").Key("linear:empty-sync").Small().Sends(new LinearSync()).ToButton())
            : VStack(
                Space.Xs,
                issues.Take(50).Select(issue => NavItem(
                    key: $"linear:issue:{issue.Id}",
                    label: $"{issue.Identifier} · {issue.Title}",
                    icon: StateKind(issue.Status) switch
                    {
                        StatusKind.Done => Icons.Check,
                        StatusKind.Working => Icons.LoaderCircle,
                        _ => "circle-dot",
                    },
                    action: issue.Id,
                    selected: selected is not null && string.Equals(selected.Id, issue.Id, StringComparison.OrdinalIgnoreCase),
                    badge: string.IsNullOrWhiteSpace(issue.Status) ? "Issue" : issue.Status,
                    command: Sends(new LinearSelectIssue(issue.Id)),
                    subtitle: issue.Assignee is { Length: > 0 } who ? $"Assigned to {who}" : "Unassigned")).ToArray());

        Node detailNode = selected is null
            ? Empty("Select an issue", "Choose a Linear issue from the master list to inspect status, assignee, and actions.")
            : VStack(
                Space.Md,
                Card(selected.Title, selected.Identifier).Style(OsMixStyles.Card())[
                    VStack(
                        Space.Sm,
                        HStack(Space.Sm)[
                            StatusPill(StateKind(selected.Status), string.IsNullOrWhiteSpace(selected.Status) ? "Issue" : selected.Status),
                            selected.Assignee is { Length: > 0 } who ? new TagPill(who, "neutral", "user") : new TagPill("Unassigned", "neutral")
                        ],
                        RecordCard(
                            "Linear Issue",
                            selected.Title,
                            [
                                new("Identifier", selected.Identifier),
                                new("Status", string.IsNullOrWhiteSpace(selected.Status) ? "Open" : selected.Status),
                                new("Assignee", string.IsNullOrWhiteSpace(selected.Assignee) ? "Unassigned" : selected.Assignee),
                                new("Workspace", state.Workspace ?? "Linear"),
                            ]),
                        OverflowSafeActionRow(
                            [
                                .. selected.Url.Length > 0
                                    ? new[]
                                    {
                                        PrimaryButton("Open in Linear", "external-link").Key($"linear:open:{selected.Id}").Small().WithIntent(IntentKind.OpenWindow, selected.Url).ToNode(),
                                    }
                                    : [],
                                Button("Sync", "refresh-cw").Key("linear:detail-sync").Small().Sends(new LinearSync()).ToNode(),
                                GhostButton("App settings", "settings").Key("linear:detail-settings").Small().WithIntent(IntentKind.OpenWindow, settingsIntent).ToNode(),
                            ],
                            maxVisible: 3,
                            automationName: "Selected issue actions"))
                ].ToNode());

        var body = MasterDetail(
            key: "linear-master-detail",
            title: state.Workspace ?? "Linear",
            subtitle: state.SyncedAt is { } syncedAt
                ? $"Last synced {syncedAt:HH:mm} UTC"
                : "Connected workspace issues",
            master: masterNode,
            detail: detailNode,
            banner: bannerNode,
            masterWidth: 348,
            automationName: "Linear Issues");

        return AppShell("linear-shell", sidebar: null, body: body, toolbar: toolbar,
            automationName: "Linear", transition: state.LastTransition,
            windowStatus: "ok", windowStatusLabel: $"Connected · {state.Workspace}");
    }

    private static StatusKind StateKind(string state) => state.ToLowerInvariant() switch
    {
        "done" or "completed" or "canceled" or "cancelled" => StatusKind.Done,
        "in progress" or "in review" or "started" => StatusKind.Working,
        _ => StatusKind.Idle,
    };

    // Where a person revokes an OAuth application in Linear (linear.app/docs/security-and-access, checked 1 Dec 2026).
    internal const string RevokePath = "Settings > Account > Security & Access > Authorized applications, then Revoke access next to IntoChat";

    internal const string RevokePendingNotice =
        "IntoChat could not revoke its access to the removed Linear workspace yet and keeps trying. To cut it now, open Linear > " + RevokePath + ".";

    // Workspace names are the workspace's own text, shown as plain text only.
    internal static string RevokeByHandNotice(IReadOnlyCollection<string> workspaces)
    {
        var named = workspaces.Where(static w => w.Length > 0).ToArray();
        var which = named.Length == 0 ? "a removed Linear workspace" : $"the removed Linear workspace {string.Join(", ", named)}";
        return $"IntoChat cannot revoke its access to {which} automatically. Revoke it yourself: in that workspace open Linear > {RevokePath}.";
    }

    private async Task<LinearAppState> HydrateAsync(LinearAppState basis, CancellationToken ct = default)
    {
        try
        {
            var rows = (await Brain.Get<IConnectionCatalog>().Read()).Rows
                .Where(static row => row.ConnectorId == LinearModule.ManifestName)
                .ToArray();
            var revokePending = false;
            var byHand = new List<string>();
            foreach (var removed in rows.Where(static r => r.Status != ConnectionStatus.Connected))
            {
                var removedView = await Brain.Get<ILinearInbound>(LinearKeys.ConnectionId(Id.Brain, removed.ConnectionId)).ReadConnection(ct);
                revokePending |= removedView.RevokePending;
                byHand.AddRange(removedView.RevokeByHand ?? []);
            }

            string[]? revokeByHand = byHand.Count == 0 ? null : [.. byHand.Distinct(StringComparer.Ordinal)];

            var row = rows.FirstOrDefault(static r => r.Status == ConnectionStatus.Connected) ?? rows.FirstOrDefault();
            if (row is null) { return basis with { ConnectionId = null, Status = ConnectionStatus.Disconnected, Issues = null, RevokePending = false, RevokeByHand = null }; }
            if (row.Status != ConnectionStatus.Connected)
            {
                return basis with { ConnectionId = row.ConnectionId, Status = row.Status, Issues = null, RevokePending = revokePending, RevokeByHand = revokeByHand };
            }

            var view = await Brain.Get<ILinearInbound>(LinearKeys.ConnectionId(Id.Brain, row.ConnectionId)).ReadConnection(ct);
            var teamStates = await LinearTwinSupport.ReadTeamStatesAsync(Brain, view.TeamKeys, ct);
            var issues = teamStates
                .SelectMany(static s => s.Issues)
                .GroupBy(static i => string.IsNullOrWhiteSpace(i.Id) ? i.Identifier : i.Id, StringComparer.OrdinalIgnoreCase)
                .Select(static g => g.OrderByDescending(static i => i.UpdatedAt).First())
                .OrderByDescending(static i => i.UpdatedAt)
                .ToArray();
            var teamOrgName = teamStates.Select(static s => s.OrganizationName).FirstOrDefault(static n => !string.IsNullOrWhiteSpace(n));
            var teamSyncedAt = teamStates.Select(static s => s.LastSyncedAt).Where(static d => d.HasValue).Max();
            return basis with
            {
                ConnectionId = row.ConnectionId,
                Status = view.Connected ? ConnectionStatus.Connected : row.Status,
                Workspace = view.Organization ?? row.Account ?? teamOrgName,
                Viewer = view.Viewer,
                Issues = issues,
                SyncedAt = teamSyncedAt ?? view.LastSyncedAt,
                RevokePending = revokePending,
                RevokeByHand = revokeByHand,
            };
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Reading the Linear connection for its app failed.");
            return basis;
        }
    }
}
