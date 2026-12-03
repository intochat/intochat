/*
# SWE QA & Release
Role: Engineering
Shipped: true
Operations: open, record-telemetry, approve-release, ask-qa

Software Engineering QA & Release Workbench (`app.swe-qa`) projecting Aspire OTel telemetry,
Reqnroll scenario verification results, `[PersonOnly]` owner release sign-off intent, and 1:1 `@qa` chat.
*/
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.Units;
using IntoChat.OS.Host.Apps;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using IntoChat.SoftwareEngineering.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.SoftwareEngineering.Screens;

[Signal("swe-qa.open")]
public sealed record SweQaOpen(string? MilestoneSlug = null, string? DevBoxId = null) : Signal;

[Signal("swe-qa.record-telemetry")]
public sealed record SweQaRecordTelemetry(
    string? MilestoneSlug = null,
    int PassedScenarios = 0,
    int OTelErrorSpans = 0,
    string? Service = null,
    string? Span = null,
    string? Status = null,
    double DurationMs = 0,
    string? EventId = null) : Signal;

[Signal("swe-qa.approve-release")]
public sealed record SweQaApproveRelease(
    string? MilestoneSlug = null,
    string? ReleaseBranch = null,
    string? DevBoxId = null,
    string? ReleaseCommitSha = null,
    string TargetBranch = "main") : Signal;

[Signal("swe-qa.ask-qa")]
public sealed record SweQaAskQa(string? Message = null) : Signal;

/// <summary>Snapshot row describing a verified scenario or Aspire OpenTelemetry span.</summary>
public sealed record QaTelemetryRow(string Id, string Service, string Span, string Status, double DurationMs);

public sealed record QaWorkbenchState
{
    public string MilestoneSlug { get; init; } = string.Empty;
    public string DevBoxId { get; init; } = SweExperienceDefaults.DefaultDevBoxKey;
    public string ReleaseBranch { get; init; } = string.Empty;
    public string? ReleaseCommitSha { get; init; }
    public int PassedScenarios { get; init; }
    public int OTelErrorSpans { get; init; }
    public bool SignOffRequested { get; init; }
    public bool IsApproved { get; init; }
    public bool Working { get; init; }
    public string? SelectedRowId { get; init; }
    public string Status { get; init; } = "Awaiting milestone verification";
    public QaTelemetryRow[] TelemetryRows { get; init; } = [];
    public LivePoint[] ChartPoints { get; init; } = [];
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(QaWorkbenchState))]
[JsonSerializable(typeof(SweQaOpen))]
[JsonSerializable(typeof(SweQaRecordTelemetry))]
[JsonSerializable(typeof(SweQaApproveRelease))]
[JsonSerializable(typeof(SweQaAskQa))]
public sealed partial class QaWorkbenchJsonContext : JsonSerializerContext;

[Neuron("app.swe-qa")]
[OwnerSurface]
[Screen("app.swe-qa", Title = "SWE QA & Release", Icon = "shield-check", Category = "Engineering", Launch = AppLaunch.Maximized)]
[Reacts(typeof(object), typeof(MilestoneReadyForRelease))]
[Reacts(typeof(object), typeof(ReleaseSignOffRequested))]
[Reacts(typeof(object), typeof(ReleaseApproved))]
public sealed class QaWorkbenchScreen : AggregateScreen<QaWorkbenchState>
{
    public const string AppName = "swe-qa";
    public const string ChartChildKey = "qa-telemetry-chart";
    public const string TableChildKey = "qa-results-table";
    public const string ChatChildKey = "qa-chat";
    public const string ApproveReleaseButtonKey = "swe-qa-approve-release";

    private static readonly QueryTableColumn[] ResultColumns =
    [
        new("service", "Service"),
        new("span", "Span"),
        new("status", "Status"),
        new("durationMs", "Duration (ms)"),
    ];

    private readonly ILogger<QaWorkbenchScreen>? _logger;

    static QaWorkbenchScreen()
    {
        RuntimeProtocol.Register(QaWorkbenchJsonContext.Default);
    }

    public QaWorkbenchScreen() : this(null) { }

    [ActivatorUtilitiesConstructor]
    public QaWorkbenchScreen(ILogger<QaWorkbenchScreen>? logger = null)
    {
        _logger = logger;
    }

    private ILogger Log => _logger ?? OsConsoleLog.For<QaWorkbenchScreen>();

    public static AppBundle Bundle => AppBundle.FromScreen<QaWorkbenchScreen>(
        AppName,
        "1.0.0",
        description: "Software Engineering QA & Release Workbench with Aspire OTel telemetry, scenario results, [PersonOnly] release sign-off, and 1:1 @qa conversation.",
        operations:
        [
            new("open", "Open the QA & Release workbench for a milestone or DevBox."),
            new("record-telemetry", "Record a scenario pass/failure or OTel trace span on the QA workbench."),
            new("approve-release", "Owner sign-off to approve and publish ReleaseApproved for a verified release branch."),
            new("ask-qa", "Ask @qa a question or request verification details in the 1:1 QA thread."),
        ],
        toolbar:
        [
            new("open", Icon: "refresh-cw", Label: "Refresh Telemetry"),
            new("approve-release", Icon: "shield-check", Label: "Approve & Release"),
        ]);

    public new QaWorkbenchState State => base.State;
    public View Render() => PreviewView(State);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        AppActivationScope.Notify(this);
        await base.OnActivate(cancellationToken);
        await FollowChild<ISweChatThreadMount, Submitted>(ChatChildKey);
    }

    [On]
    public async Task Open(SweQaOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var devBoxId = string.IsNullOrWhiteSpace(request.DevBoxId) ? State.DevBoxId : request.DevBoxId.Trim();
        var slug = string.IsNullOrWhiteSpace(request.MilestoneSlug) ? State.MilestoneSlug : request.MilestoneSlug.Trim();
        var points = BuildChartPoints(State.PassedScenarios, State.TelemetryRows);

        var next = State with
        {
            MilestoneSlug = slug,
            DevBoxId = devBoxId,
            ChartPoints = points,
            Status = string.IsNullOrWhiteSpace(slug)
                ? $"Connected to DevBox '{devBoxId}' · {State.TelemetryRows.Length} span(s)"
                : $"Milestone '{slug}' · {State.PassedScenarios} scenario(s) · {State.OTelErrorSpans} error span(s)",
        };

        await Show(next);
        await SyncChartAsync(points);
    }

    [On]
    public async Task RecordTelemetry(SweQaRecordTelemetry request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var slug = string.IsNullOrWhiteSpace(request.MilestoneSlug) ? State.MilestoneSlug : request.MilestoneSlug.Trim();
        var passed = request.PassedScenarios > 0 ? request.PassedScenarios : State.PassedScenarios;
        var errors = Math.Max(0, request.OTelErrorSpans);

        var rows = State.TelemetryRows;
        if (!string.IsNullOrWhiteSpace(request.Span) || !string.IsNullOrWhiteSpace(request.Service))
        {
            var status = string.IsNullOrWhiteSpace(request.Status) ? (errors > 0 ? "error" : "ok") : request.Status.Trim();
            var rowId = string.IsNullOrWhiteSpace(request.EventId) ? $"span-{rows.Length + 1}" : request.EventId.Trim();
            var entry = new QaTelemetryRow(rowId, string.IsNullOrWhiteSpace(request.Service) ? "app" : request.Service.Trim(), string.IsNullOrWhiteSpace(request.Span) ? "verify" : request.Span.Trim(), status, request.DurationMs);
            rows = [.. rows.Where(r => !string.Equals(r.Id, entry.Id, StringComparison.Ordinal)), entry];
        }

        var points = BuildChartPoints(passed, rows);
        var next = State with
        {
            MilestoneSlug = slug,
            PassedScenarios = passed,
            OTelErrorSpans = errors,
            TelemetryRows = rows,
            ChartPoints = points,
            Status = errors > 0 ? $"Blocked: {errors} OTel error span(s) on {slug}" : $"Verified {passed} scenario(s) with 0 OTel errors",
        };

        await Show(next);
        await SyncChartAsync(points);
    }

    [On]
    [PersonOnly("Merging a release branch to main requires owner sign-off.")]
    public async Task ApproveRelease(SweQaApproveRelease request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequirePersonCaller();

        var milestoneSlug = string.IsNullOrWhiteSpace(request.MilestoneSlug) ? State.MilestoneSlug : request.MilestoneSlug.Trim();
        var releaseBranch = string.IsNullOrWhiteSpace(request.ReleaseBranch) ? State.ReleaseBranch : request.ReleaseBranch.Trim();
        var devBoxId = string.IsNullOrWhiteSpace(request.DevBoxId) ? State.DevBoxId : request.DevBoxId.Trim();
        var releaseSha = string.IsNullOrWhiteSpace(request.ReleaseCommitSha) ? State.ReleaseCommitSha : request.ReleaseCommitSha.Trim();
        var targetBranch = string.IsNullOrWhiteSpace(request.TargetBranch) ? "main" : request.TargetBranch.Trim();

        var blocked = Decision.Check(
            "approve-release",
            Decision.Rule("release_branch_required", releaseBranch, static b => string.IsNullOrWhiteSpace(b), "No release branch is ready for approval."),
            Decision.Rule("otel_errors_present", State.OTelErrorSpans, static errs => errs > 0, "Cannot approve release while OTel error spans are non-zero."));
        if (blocked is not null)
        {
            await ApplyDecisionAsync(blocked);
            return;
        }

        if (string.IsNullOrWhiteSpace(milestoneSlug))
        {
            milestoneSlug = releaseBranch.StartsWith("release/", StringComparison.OrdinalIgnoreCase)
                ? releaseBranch["release/".Length..]
                : releaseBranch;
        }

        _ = ct;
        await Publish(new ReleaseApproved(milestoneSlug, releaseBranch, devBoxId, releaseSha, targetBranch));
        await Show(State with
        {
            MilestoneSlug = milestoneSlug,
            ReleaseBranch = releaseBranch,
            DevBoxId = devBoxId,
            ReleaseCommitSha = releaseSha,
            IsApproved = true,
            SignOffRequested = false,
            Status = $"Approved release {releaseBranch} -> {targetBranch}.",
        });
    }

    [On]
    public Task AskQa(SweQaAskQa request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return string.IsNullOrWhiteSpace(request.Message)
            ? Task.CompletedTask
            : SubmitQaPromptAsync(request.Message.Trim(), ct);
    }

    [On]
    public Task OnChatSubmitted(Submitted? submitted, CancellationToken ct = default)
    {
        if (submitted?.Values is null || SignalChild != ChatChildKey || !submitted.Values.TryGetValue("text", out var text) || string.IsNullOrWhiteSpace(text))
        {
            return Task.CompletedTask;
        }

        return SubmitQaPromptAsync(text.Trim(), ct);
    }

    [On]
    public async Task OnMilestoneReadyForRelease(MilestoneReadyForRelease? signal)
    {
        if (signal is null || string.IsNullOrWhiteSpace(signal.MilestoneSlug)) { return; }

        var issueCount = signal.IssueIds?.Length ?? 0;
        var releaseBranch = $"release/{signal.MilestoneSlug}";
        var row = new QaTelemetryRow($"milestone-{signal.MilestoneSlug}", "qa-gate", $"Verify {releaseBranch}", "running", 0);
        QaTelemetryRow[] rows = [.. State.TelemetryRows.Where(r => r.Id != row.Id), row];
        var points = BuildChartPoints(State.PassedScenarios, rows);

        await Show(State with
        {
            MilestoneSlug = signal.MilestoneSlug,
            DevBoxId = string.IsNullOrWhiteSpace(signal.DevBoxId) ? State.DevBoxId : signal.DevBoxId,
            ReleaseBranch = releaseBranch,
            Working = true,
            IsApproved = false,
            SignOffRequested = false,
            TelemetryRows = rows,
            ChartPoints = points,
            Status = $"Verifying {releaseBranch} ({issueCount} issue(s))…",
        });

        await SyncChartAsync(points);
    }

    [On]
    public async Task OnReleaseSignOffRequested(ReleaseSignOffRequested? signal)
    {
        if (signal is null || string.IsNullOrWhiteSpace(signal.MilestoneSlug)) { return; }

        var scenarioRow = new QaTelemetryRow($"reqnroll-{signal.MilestoneSlug}", "reqnroll", $"Suite ({signal.PassedScenarios} passed)", signal.OTelErrorSpans == 0 ? "ok" : "error", 120);
        QaTelemetryRow[] rows = [scenarioRow, .. State.TelemetryRows.Where(r => r.Id != scenarioRow.Id)];
        var points = BuildChartPoints(signal.PassedScenarios, rows);

        await Show(State with
        {
            MilestoneSlug = signal.MilestoneSlug,
            ReleaseBranch = signal.ReleaseBranch ?? $"release/{signal.MilestoneSlug}",
            DevBoxId = string.IsNullOrWhiteSpace(signal.DevBoxId) ? State.DevBoxId : signal.DevBoxId,
            ReleaseCommitSha = signal.ReleaseCommitSha,
            PassedScenarios = signal.PassedScenarios,
            OTelErrorSpans = signal.OTelErrorSpans,
            Working = false,
            SignOffRequested = signal.OTelErrorSpans == 0,
            IsApproved = false,
            TelemetryRows = rows,
            ChartPoints = points,
            Status = signal.OTelErrorSpans == 0
                ? $"Sign-off requested · {signal.ReleaseBranch} ({signal.PassedScenarios} passed, 0 OTel errors)"
                : $"Blocked · {signal.OTelErrorSpans} OTel error span(s)",
        });

        await SyncChartAsync(points);
    }

    [On]
    public Task OnReleaseApproved(ReleaseApproved? signal)
    {
        if (signal is null || string.IsNullOrWhiteSpace(signal.MilestoneSlug)) { return Task.CompletedTask; }
        return Show(State with
        {
            MilestoneSlug = signal.MilestoneSlug,
            ReleaseBranch = signal.ReleaseBranch,
            DevBoxId = string.IsNullOrWhiteSpace(signal.DevBoxId) ? State.DevBoxId : signal.DevBoxId,
            ReleaseCommitSha = signal.ReleaseCommitSha ?? State.ReleaseCommitSha,
            IsApproved = true,
            SignOffRequested = false,
            Working = false,
            Status = $"Released {signal.ReleaseBranch} -> {signal.TargetBranch}",
        });
    }

    protected override Node Render(QaWorkbenchState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var statusKind = state.OTelErrorSpans > 0 ? StatusKind.Error
            : state.IsApproved ? StatusKind.Done
            : state.Working ? StatusKind.Working
            : state.SignOffRequested ? StatusKind.NeedsYou
            : StatusKind.Idle;

        var branchLabel = string.IsNullOrWhiteSpace(state.ReleaseBranch) ? "No release branch"
            : string.IsNullOrWhiteSpace(state.ReleaseCommitSha) ? state.ReleaseBranch
            : $"{state.ReleaseBranch} · {ShortSha(state.ReleaseCommitSha)}";

        var canApprove = !state.IsApproved && state.OTelErrorSpans == 0 && !string.IsNullOrWhiteSpace(state.ReleaseBranch);
        var approveButton = PrimaryButton("Approve & Release", "shield-check")
            .Key(ApproveReleaseButtonKey)
            .Small()
            .Disabled(!canApprove)
            .Sends(new SweQaApproveRelease(state.MilestoneSlug, state.ReleaseBranch, state.DevBoxId, state.ReleaseCommitSha, "main"))
            .ToNode();

        var toolbar = HeaderBar("SWE QA & Release", state.Status, [StatusPill(statusKind, branchLabel), approveButton]);
        var metrics = Grid(3, Space.Sm)[
            Metric("Passed Scenarios", state.PassedScenarios.ToString(CultureInfo.InvariantCulture), string.IsNullOrWhiteSpace(state.MilestoneSlug) ? "Reqnroll + Unit" : state.MilestoneSlug, state.PassedScenarios > 0 ? BadgeTone.Done : BadgeTone.Neutral, "check"),
            Metric("OTel Error Spans", state.OTelErrorSpans.ToString(CultureInfo.InvariantCulture), state.OTelErrorSpans == 0 ? "Zero-error gate clear" : "Regression blocks release", state.OTelErrorSpans == 0 ? BadgeTone.Done : BadgeTone.Error, "activity"),
            Metric("Release Candidate", string.IsNullOrWhiteSpace(state.ReleaseBranch) ? "—" : state.ReleaseBranch, ShortSha(state.ReleaseCommitSha), state.IsApproved ? BadgeTone.Done : state.SignOffRequested ? BadgeTone.Accent : BadgeTone.Neutral, "git-branch")
        ];

        var telemetryChart = Child<ISweLiveChartMount, LiveChartProps>(ChartChildKey, new LiveChartProps("Scenario Pass & OTel Span Latency", "bar"));
        var tableRows = state.TelemetryRows.Select(static row => new QueryTableRow(row.Id, [row.Service, row.Span, row.Status, row.DurationMs.ToString("0.##", CultureInfo.InvariantCulture)])).ToArray();
        var resultsTable = Child<ISweQueryTableMount, QueryTableProps>(TableChildKey, new QueryTableProps("Reqnroll Scenarios & Aspire OTel Spans", ResultColumns, Rows: tableRows, SelectedRowId: state.SelectedRowId));
        var qaChat = Child<ISweChatThreadMount, ChatThreadProps>(
            ChatChildKey,
            new ChatThreadProps(Placeholder: "Ask @qa about test runs, OTel spans, or release readiness…", CanSend: true, Status: state.Working ? "working" : "ready", Working: state.Working, EmptyText: "Ask @qa to inspect Aspire traces, check regressions, or summarize release readiness.", Conversation: QaConversationKey(state.MilestoneSlug), Title: "@qa", Presence: state.Working ? "verifying…" : "online", AvatarKind: "agent"));

        var mainBody = VStack(Space.Md)[
            LastRejection is { } rejection ? Banner("Release action refused", string.Join(" ", rejection.Messages), tone: "error") : null,
            metrics,
            telemetryChart,
            resultsTable
        ];

        return AppShell("swe-qa-shell", sidebar: null, body: mainBody, toolbar: toolbar, inspector: qaChat, automationName: "SWE QA & Release");
    }

    private async Task SubmitQaPromptAsync(string prompt, CancellationToken ct)
    {
        _ = ct;
        var now = SafeTimestampMs();
        await Publish(new SweRolePromptRequested("qa", prompt, State.MilestoneSlug, State.ReleaseBranch));
        await Show(State with { Status = $"Sent prompt to @qa for {State.MilestoneSlug}." });
        await SyncChatMessagesAsync([new ThreadMessage($"qa-u-{now}", "user", prompt, "completed")]);
    }

    private void RequirePersonCaller()
    {
        Caller? caller = null;
        try { caller = Context.Caller; }
        catch (InvalidOperationException error) { Log.LogDebug(error, "Skipping caller check in detached ScreenBaseline preview."); }
        if (caller is { Actor: not Actor.Person })
        {
            throw new UnauthorizedAccessException("Merging a release branch to main requires a signed-in person.");
        }
    }

    private async Task SyncChartAsync(LivePoint[] points)
    {
        if (points.Length == 0 || !HasChildControl("control.liveChart")) { return; }
        try
        {
            await Send(new Command(ChartChildKey, "control.replace", RuntimeProtocol.SerializeToElement(new Replace(points), typeof(Replace))));
        }
        catch (Exception error) when (error is ActivationRefusedException or InvalidOperationException or UnauthorizedAccessException)
        {
            Log.LogDebug(error, "Optional qa-telemetry-chart sync skipped before child slot materialized.");
        }
    }

    private async Task SyncChatMessagesAsync(ThreadMessage[] messages)
    {
        if (messages.Length == 0 || !HasChildControl("control.chatThread")) { return; }
        try
        {
            await Send(new Command(ChatChildKey, "control.importMessages", RuntimeProtocol.SerializeToElement(new ImportMessages(messages, Replace: false), typeof(ImportMessages))));
        }
        catch (Exception error) when (error is ActivationRefusedException or InvalidOperationException or UnauthorizedAccessException)
        {
            Log.LogDebug(error, "Optional qa-chat sync skipped before child slot materialized.");
        }
    }

    private bool HasChildControl(string neuronType)
    {
        try { return Context.ClassOf(neuronType) is not null; }
        catch (InvalidOperationException) { return false; }
    }

    private long SafeTimestampMs()
    {
        try { return Context.Time.GetUtcNow().ToUnixTimeMilliseconds(); }
        catch (InvalidOperationException) { return 0L; }
    }

    private static string QaConversationKey(string? milestoneSlug)
    {
        var clean = string.IsNullOrWhiteSpace(milestoneSlug)
            ? string.Empty
            : new string(milestoneSlug.Trim().ToLowerInvariant().Select(static c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        return string.IsNullOrEmpty(clean) ? "conversations/swe-qa" : $"conversations/swe-qa-{clean}";
    }

    private static LivePoint[] BuildChartPoints(int passedScenarios, QaTelemetryRow[] rows)
    {
        var points = new List<LivePoint>(rows.Length + 1);
        if (passedScenarios > 0) { points.Add(new LivePoint($"scenarios-{passedScenarios}", "Scenarios Passed", passedScenarios)); }
        foreach (var row in rows) { points.Add(new LivePoint(row.Id, $"{row.Service}:{row.Span}", row.DurationMs)); }
        return [.. points];
    }

    private static string ShortSha(string? sha)
        => string.IsNullOrWhiteSpace(sha) ? "pending" : sha.Length <= 8 ? sha : sha[..8];
}
