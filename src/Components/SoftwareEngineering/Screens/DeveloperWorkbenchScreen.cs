/*
# SWE Developer Workbench
Role: Operator
Shipped: true
Operations: open, select-worker, update-diff, append-log, ask-developer

Parallel developer pool workbench (`app.swe-dev`) projecting Dev-1..Dev-3 worker lanes,
live CodeDiff review rounds (`control.codeDiff`), OwnedPaths file fences, console output,
and a 1:1 `@developer` assistant thread (`control.chatThread`).
*/
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Host.Apps;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using IntoChat.SoftwareEngineering.Contracts;
using Microsoft.Extensions.Logging;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.SoftwareEngineering.Screens;

[Signal("swe-dev.open")]
public sealed record DeveloperWorkbenchOpen(string? WorkerId = null, string? IssueId = null) : Signal;

[Signal("swe-dev.select-worker")]
public sealed record DeveloperSelectWorker(string? WorkerId = null) : Signal;

[Signal("swe-dev.update-diff")]
public sealed record DeveloperUpdateDiff(
    string? WorkerId = null,
    DiffFileEntry[]? Files = null,
    int ReviewRound = 1,
    int MaxRounds = SweExperienceDefaults.MaxCodeReviewRounds,
    string Verdict = "Pending") : Signal;

[Signal("swe-dev.append-log")]
public sealed record DeveloperAppendLog(string? WorkerId = null, string Line = "") : Signal;

[Signal("swe-dev.ask-developer")]
public sealed record DeveloperAsk(string? Prompt = null, string? WorkerId = null) : Signal;

/// <summary>Per-lane runtime state tracked inside <see cref="DeveloperWorkbenchState"/>.</summary>
public sealed record DeveloperWorkerSlotState(
    string SlotId,
    string Label,
    string? IssueId = null,
    string? BranchName = null,
    string? MilestoneBranch = null,
    string DevBoxId = SweExperienceDefaults.DefaultDevBoxKey,
    string[]? OwnedPaths = null,
    int ReviewRound = 1,
    int MaxRounds = SweExperienceDefaults.MaxCodeReviewRounds,
    string Verdict = "Pending",
    string ConsoleLog = "Waiting for story dispatch...",
    DiffFileEntry[]? DiffFiles = null,
    string StatusLine = "Idle")
{
    public DeveloperWorkerSlotState() : this("dev-1", "Dev-1") { }

    public string[] EffectiveOwnedPaths => OwnedPaths ?? [];
    public DiffFileEntry[] EffectiveDiffFiles => DiffFiles ?? [];

    public bool Equals(DeveloperWorkerSlotState? other)
        => other is not null
            && SlotId == other.SlotId
            && Label == other.Label
            && IssueId == other.IssueId
            && BranchName == other.BranchName
            && MilestoneBranch == other.MilestoneBranch
            && DevBoxId == other.DevBoxId
            && ReviewRound == other.ReviewRound
            && MaxRounds == other.MaxRounds
            && Verdict == other.Verdict
            && ConsoleLog == other.ConsoleLog
            && StatusLine == other.StatusLine
            && EffectiveOwnedPaths.SequenceEqual(other.EffectiveOwnedPaths)
            && EffectiveDiffFiles.SequenceEqual(other.EffectiveDiffFiles);

    public override int GetHashCode()
        => HashCode.Combine(SlotId, IssueId, BranchName, ReviewRound, MaxRounds, Verdict, StatusLine);
}

/// <summary>Immutable aggregate projection state for <c>app.swe-dev</c> (<c>DeveloperWorkbenchScreen</c>).</summary>
public sealed record DeveloperWorkbenchState(
    string ActiveWorkerId,
    DeveloperWorkerSlotState[] Workers,
    string Status,
    bool ChatWorking = false,
    string? ActiveIssueId = null)
{
    private const int MaxConsoleChars = 12_000;

    public DeveloperWorkbenchState()
        : this("dev-1", CreateDefaultWorkers(), "SWE Developer Workbench ready · 3 parallel worker lanes idle.")
    { }

    [Invariant("ActiveWorkerId identifies a configured worker slot."), JsonIgnore]
    public bool ValidActiveWorker => Workers is { Length: > 0 }
        && Workers.Any(w => string.Equals(w.SlotId, ActiveWorkerId, StringComparison.Ordinal));

    [Invariant("Developer workbench maintains at least one worker lane."), JsonIgnore]
    public bool HasWorkers => Workers is { Length: > 0 };

    [JsonIgnore]
    public DeveloperWorkerSlotState ActiveWorker
        => Workers.FirstOrDefault(w => string.Equals(w.SlotId, ActiveWorkerId, StringComparison.Ordinal))
            ?? (Workers.Length > 0 ? Workers[0] : new DeveloperWorkerSlotState());

    public static DeveloperWorkerSlotState[] CreateDefaultWorkers()
        => [new("dev-1", "Dev-1"), new("dev-2", "Dev-2"), new("dev-3", "Dev-3")];

    public static string NormalizeWorkerId(string? workerId)
    {
        if (string.IsNullOrWhiteSpace(workerId)) { return "dev-1"; }
        return workerId.Trim().ToLowerInvariant() switch
        {
            "1" or "dev1" or "dev-1" => "dev-1",
            "2" or "dev2" or "dev-2" => "dev-2",
            "3" or "dev3" or "dev-3" => "dev-3",
            var other => other,
        };
    }

    public static string FormatOwnedPathsBadge(string[] ownedPaths)
    {
        ArgumentNullException.ThrowIfNull(ownedPaths);
        return ownedPaths.Length switch
        {
            0 => "Fence: Unscoped",
            1 => $"Fence: {ownedPaths[0]}",
            _ => string.Create(CultureInfo.InvariantCulture, $"Fence: {ownedPaths.Length} paths"),
        };
    }

    public Decision<DeveloperWorkbenchState> SelectWorker(string? workerId)
    {
        var normalized = NormalizeWorkerId(workerId);
        var rule = Decision.Rule(
            "unknown_worker_slot",
            normalized,
            id => Workers.All(w => !string.Equals(w.SlotId, id, StringComparison.Ordinal)),
            $"Worker slot '{workerId}' does not exist.");
        if (Decision.Check("select-worker", rule) is { } rejected) { return rejected; }

        var selected = Workers.First(w => string.Equals(w.SlotId, normalized, StringComparison.Ordinal));
        return Decision.Accept(this with { ActiveWorkerId = selected.SlotId, ActiveIssueId = selected.IssueId, Status = $"{selected.Label} · {selected.StatusLine}" });
    }

    public DeveloperWorkbenchState ApplyDispatched(IssueDispatchedToDev dispatched)
    {
        ArgumentNullException.ThrowIfNull(dispatched);
        var slotId = string.Create(CultureInfo.InvariantCulture, $"dev-{Math.Clamp(dispatched.WorkerSlot, 1, SweExperienceDefaults.DefaultMaxParallelWorkers)}");
        var branchName = $"feat/{SanitizeSlug(dispatched.LinearIssueId)}";
        var owned = dispatched.OwnedPaths ?? [];
        var devBoxId = string.IsNullOrWhiteSpace(dispatched.DevBoxId) ? SweExperienceDefaults.DefaultDevBoxKey : dispatched.DevBoxId.Trim().ToLowerInvariant();
        var logEntry = string.Create(CultureInfo.InvariantCulture, $"[{slotId}] Dispatched {dispatched.LinearIssueId} on {branchName} (base: {dispatched.MilestoneBranch}, fence: {owned.Length} path(s))");

        var updated = Workers.Select(w => !string.Equals(w.SlotId, slotId, StringComparison.Ordinal) ? w : w with
        {
            IssueId = dispatched.LinearIssueId,
            BranchName = branchName,
            MilestoneBranch = dispatched.MilestoneBranch,
            DevBoxId = devBoxId,
            OwnedPaths = owned,
            ReviewRound = 1,
            MaxRounds = SweExperienceDefaults.MaxCodeReviewRounds,
            Verdict = "Pending",
            ConsoleLog = AppendBoundedLog(w.ConsoleLog, logEntry),
            StatusLine = $"Working {dispatched.LinearIssueId} ({branchName})",
        }).ToArray();

        return this with { ActiveWorkerId = slotId, ActiveIssueId = dispatched.LinearIssueId, Workers = updated, Status = $"Dispatched {dispatched.LinearIssueId} to {slotId}." };
    }

    public DeveloperWorkbenchState ApplyPrOpened(StoryPrOpened opened)
    {
        ArgumentNullException.ThrowIfNull(opened);
        var target = Workers.FirstOrDefault(w => string.Equals(w.IssueId, opened.LinearIssueId, StringComparison.OrdinalIgnoreCase)) ?? ActiveWorker;
        var logEntry = string.Create(CultureInfo.InvariantCulture, $"[{target.SlotId}] PR opened for {opened.LinearIssueId}: {opened.BranchName} @ {opened.HeadSha} (Review {opened.ReviewRound}/{SweExperienceDefaults.MaxCodeReviewRounds})");

        var updated = Workers.Select(w => !string.Equals(w.SlotId, target.SlotId, StringComparison.Ordinal) ? w : w with
        {
            IssueId = opened.LinearIssueId,
            BranchName = opened.BranchName,
            MilestoneBranch = opened.MilestoneBranch,
            DevBoxId = string.IsNullOrWhiteSpace(opened.DevBoxId) ? w.DevBoxId : opened.DevBoxId,
            ReviewRound = Math.Max(1, opened.ReviewRound),
            MaxRounds = SweExperienceDefaults.MaxCodeReviewRounds,
            Verdict = "Passed",
            ConsoleLog = AppendBoundedLog(w.ConsoleLog, logEntry),
            StatusLine = $"Passed {opened.LinearIssueId} ({opened.HeadSha})",
        }).ToArray();

        return this with { ActiveIssueId = opened.LinearIssueId, Workers = updated, Status = $"{opened.LinearIssueId} passed review ({opened.ReviewRound}/{SweExperienceDefaults.MaxCodeReviewRounds})." };
    }

    public DeveloperWorkbenchState ApplyDiffUpdate(string? workerId, DiffFileEntry[] files, int reviewRound, int maxRounds, string verdict)
    {
        ArgumentNullException.ThrowIfNull(files);
        var targetId = string.IsNullOrWhiteSpace(workerId) ? ActiveWorkerId : NormalizeWorkerId(workerId);
        var safeRound = Math.Max(1, reviewRound);
        var safeMax = Math.Max(1, maxRounds);
        var safeVerdict = Enum.TryParse<DiffVerdict>(verdict, ignoreCase: true, out var parsed) ? parsed.ToString() : nameof(DiffVerdict.Pending);

        var updated = Workers.Select(w => !string.Equals(w.SlotId, targetId, StringComparison.Ordinal) ? w : w with
        {
            DiffFiles = files,
            ReviewRound = safeRound,
            MaxRounds = safeMax,
            Verdict = safeVerdict,
            StatusLine = $"Review {safeRound}/{safeMax} · {safeVerdict} ({files.Length} file(s))",
        }).ToArray();

        return this with { Workers = updated, Status = $"Diff updated for {targetId}: Review {safeRound}/{safeMax} · {safeVerdict}." };
    }

    public DeveloperWorkbenchState AppendConsoleLog(string? workerId, string line)
    {
        var targetId = string.IsNullOrWhiteSpace(workerId) ? ActiveWorkerId : NormalizeWorkerId(workerId);
        var updated = Workers.Select(w => string.Equals(w.SlotId, targetId, StringComparison.Ordinal) ? w with { ConsoleLog = AppendBoundedLog(w.ConsoleLog, line) } : w).ToArray();
        return this with { Workers = updated };
    }

    public bool Equals(DeveloperWorkbenchState? other)
        => other is not null && ActiveWorkerId == other.ActiveWorkerId && Status == other.Status && ChatWorking == other.ChatWorking && ActiveIssueId == other.ActiveIssueId && Workers.SequenceEqual(other.Workers);

    public override int GetHashCode() => HashCode.Combine(ActiveWorkerId, Status, ChatWorking, ActiveIssueId, Workers.Length);

    private static string SanitizeSlug(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return "story"; }
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw.Trim()) { sb.Append(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' ? char.ToLowerInvariant(ch) : '-'); }
        var cleaned = sb.ToString().Trim('-');
        return cleaned.Length == 0 ? "story" : cleaned;
    }

    private static string AppendBoundedLog(string existing, string line)
    {
        if (string.IsNullOrWhiteSpace(line)) { return existing; }
        var clean = line.TrimEnd();
        var combined = string.IsNullOrWhiteSpace(existing) || existing == "Waiting for story dispatch..." ? clean : $"{existing}\n{clean}";
        return combined.Length <= MaxConsoleChars ? combined : combined[^MaxConsoleChars..];
    }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(DeveloperWorkbenchState))]
[JsonSerializable(typeof(DeveloperWorkbenchOpen))]
[JsonSerializable(typeof(DeveloperSelectWorker))]
[JsonSerializable(typeof(DeveloperUpdateDiff))]
[JsonSerializable(typeof(DeveloperAppendLog))]
[JsonSerializable(typeof(DeveloperAsk))]
public sealed partial class DeveloperWorkbenchJsonContext : JsonSerializerContext;

[Neuron("app.swe-dev")]
[Screen("app.swe-dev", Title = "SWE Developer Workbench", Icon = "code-2", Category = "Engineering", Launch = AppLaunch.Maximized)]
[Reacts(typeof(object), typeof(IssueDispatchedToDev))]
[Reacts(typeof(object), typeof(StoryPrOpened))]
public sealed class DeveloperWorkbenchScreen : AggregateScreen<DeveloperWorkbenchState>
{
    public const string AppName = SweExperienceDefaults.DevAppKey;
    public const string WorkerTabsKey = "worker-tabs";
    public const string WorkerDiffKey = "worker-diff";
    public const string DevChatKey = "dev-chat";

    private static readonly ILogger Log = OsConsoleLog.For<DeveloperWorkbenchScreen>();

    static DeveloperWorkbenchScreen()
    {
        RuntimeProtocol.Register(DeveloperWorkbenchJsonContext.Default);
    }

    public static AppBundle Bundle => AppBundle.FromScreen<DeveloperWorkbenchScreen>(
        AppName,
        "1.0.0",
        description: "Parallel @developer pool workbench for live CodeDiff review loops, OwnedPaths file fences, console telemetry, and 1:1 @developer chat.",
        operations:
        [
            new("open", "Open the SWE Developer Workbench on the active or requested worker lane."),
            new("select-worker", "Switch the active parallel developer worker lane (Dev-1, Dev-2, Dev-3)."),
            new("update-diff", "Update the live CodeDiff files, review round counter, and verdict for a worker lane."),
            new("append-log", "Append build, test, or Roslyn diagnostic console output for a worker lane."),
            new("ask-developer", "Ask @developer a 1:1 question about the active worker lane, diff, or build errors."),
        ],
        toolbar:
        [
            new("open", Icon: "code-2", Label: "Open Workbench"),
            new("select-worker", Icon: "terminal", Label: "Switch Lane"),
        ]);

    public new DeveloperWorkbenchState State => base.State;

    public View Render() => PreviewView(State);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        AppActivationScope.Notify(this);
        await base.OnActivate(cancellationToken);
        await TryOptionalChildAsync("follow-worker-tabs", () => FollowChild<ISweTabStripMount, SelectionChanged>(WorkerTabsKey));
        await TryOptionalChildAsync("follow-dev-chat", () => FollowChild<ISweChatThreadMount, Submitted>(DevChatKey));
        await SyncDiffChildAsync(State.ActiveWorker);
    }

    [On]
    public async Task Open(DeveloperWorkbenchOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var next = State;
        if (!string.IsNullOrWhiteSpace(request.WorkerId))
        {
            var decision = next.SelectWorker(request.WorkerId);
            if (!await ApplyDecisionAsync(decision)) { return; }
            next = decision.Next!;
        }
        else if (!string.IsNullOrWhiteSpace(request.IssueId))
        {
            var matching = next.Workers.FirstOrDefault(w => string.Equals(w.IssueId, request.IssueId, StringComparison.OrdinalIgnoreCase));
            if (matching is not null)
            {
                next = next with { ActiveWorkerId = matching.SlotId, ActiveIssueId = matching.IssueId, Status = $"{matching.Label} · {matching.StatusLine}" };
            }
        }

        await Show(next);
        await SyncDiffChildAsync(next.ActiveWorker);
    }

    [On]
    public async Task SelectWorker(DeveloperSelectWorker request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await ApplyDecisionAsync(State.SelectWorker(request.WorkerId)))
        {
            await SyncDiffChildAsync(State.ActiveWorker);
        }
    }

    [On]
    public async Task UpdateDiff(DeveloperUpdateDiff request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var next = State.ApplyDiffUpdate(request.WorkerId, request.Files ?? [], request.ReviewRound, request.MaxRounds, request.Verdict);
        await Show(next);
        await SyncDiffChildAsync(next.ActiveWorker);
    }

    [On]
    public Task AppendLog(DeveloperAppendLog request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return string.IsNullOrWhiteSpace(request.Line) ? Task.CompletedTask : Show(State.AppendConsoleLog(request.WorkerId, request.Line));
    }

    [On]
    public async Task AskDeveloper(DeveloperAsk request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Prompt)) { return; }

        var basis = State;
        if (!string.IsNullOrWhiteSpace(request.WorkerId))
        {
            var selected = basis.SelectWorker(request.WorkerId);
            if (selected.IsAccepted) { basis = selected.Next!; }
        }

        _ = ct;
        var prompt = request.Prompt.Trim();
        var nowMs = SafeTimestampMs();
        await AppendChatMessageAsync(new ThreadMessage(string.Create(CultureInfo.InvariantCulture, $"user-{nowMs}"), "user", prompt));
        await Publish(new SweRolePromptRequested("developer", prompt, basis.ActiveWorker.MilestoneBranch, basis.ActiveWorker.IssueId));
        await Show(basis with { ChatWorking = false, Status = $"@developer ({basis.ActiveWorker.Label}) prompt published." });
    }

    [On]
    public async Task OnWorkerTabSelectionChanged(SelectionChanged signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (SignalChild != WorkerTabsKey) { return; }
        if (await ApplyDecisionAsync(State.SelectWorker(signal.Id))) { await SyncDiffChildAsync(State.ActiveWorker); }
    }

    [On]
    public Task OnDevChatSubmitted(Submitted signal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (SignalChild != DevChatKey || signal.Values is null || !signal.Values.TryGetValue("text", out var text) || string.IsNullOrWhiteSpace(text))
        {
            return Task.CompletedTask;
        }

        return AskDeveloper(new DeveloperAsk(text, State.ActiveWorkerId), ct);
    }

    [On]
    public async Task OnIssueDispatched(IssueDispatchedToDev signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (string.IsNullOrWhiteSpace(signal.LinearIssueId)) { return; }
        var next = State.ApplyDispatched(signal);
        await Show(next);
        await SyncDiffChildAsync(next.ActiveWorker);
    }

    [On]
    public async Task OnStoryPrOpened(StoryPrOpened signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (string.IsNullOrWhiteSpace(signal.LinearIssueId)) { return; }
        var next = State.ApplyPrOpened(signal);
        await Show(next);
        await SyncDiffChildAsync(next.ActiveWorker);
    }

    protected override Node Render(DeveloperWorkbenchState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var active = state.ActiveWorker;
        var verdictKind = active.Verdict switch { "Passed" => StatusKind.Done, "Failed" => StatusKind.Error, _ => StatusKind.Working };
        var reviewLabel = string.Create(CultureInfo.InvariantCulture, $"Review {active.ReviewRound}/{active.MaxRounds} · {active.Verdict}");
        var fenceLabel = DeveloperWorkbenchState.FormatOwnedPathsBadge(active.EffectiveOwnedPaths);

        var workerTabs = Child<ISweTabStripMount, TabStripProps>(
            WorkerTabsKey,
            new TabStripProps(
                Items: state.Workers.Select(w => new TabStripItem(w.SlotId, string.IsNullOrWhiteSpace(w.IssueId) ? w.Label : $"{w.Label} · {w.IssueId}", "terminal")).ToArray(),
                IsEnabled: true,
                AutomationName: "Developer Worker Lanes",
                SelectedId: state.ActiveWorkerId));

        var diffControl = Child<ISweDiffMount, CodeDiffProps>(
            WorkerDiffKey,
            new CodeDiffProps(Title: string.IsNullOrWhiteSpace(active.IssueId) ? $"Live Code Diff · {active.Label}" : $"Live Code Diff · {active.Label} ({active.IssueId})", SplitMode: false, IsEnabled: true, AutomationName: $"Worker Code Diff {active.Label}"));

        var consolePanel = Card(
            $"Build / Test / Roslyn Console · {active.Label}",
            string.IsNullOrWhiteSpace(active.BranchName) ? $"DevBox: {active.DevBoxId} · Idle" : $"Branch: {active.BranchName} -> {active.MilestoneBranch ?? "main"} · DevBox: {active.DevBoxId}")[
            VStack(Space.Sm)[
                active.EffectiveOwnedPaths.Length > 0 ? HStack(Space.Xs, [.. active.EffectiveOwnedPaths.Take(6).Select(static p => (Node)StatusPill(StatusKind.Idle, p))]) : MutedText("No OwnedPaths fence active on this lane."),
                CodeBlock("Console Output", active.ConsoleLog, language: "text", maxHeight: 260)
            ]
        ];

        var devChat = Child<ISweChatThreadMount, ChatThreadProps>(
            DevChatKey,
            new ChatThreadProps(Placeholder: $"Message @developer ({active.Label})...", CanSend: !state.ChatWorking, Status: state.ChatWorking ? "working" : "ready", Working: state.ChatWorking, EmptyText: "Ask @developer about the active diff, Roslyn diagnostics, OwnedPaths fence, or failing tests.", IsEnabled: true, AutomationName: "Developer Assistant Chat", ActiveContextLabel: active.IssueId is { Length: > 0 } ? $"{active.Label} · {active.IssueId}" : active.Label, Title: $"@developer · {active.Label}", Presence: active.BranchName ?? "ready", AvatarKind: "agent"));

        return VStack(Space.Md)[
            LastRejection is not null ? Banner("Workbench rule refused command", string.Join(" ", LastRejection.Messages), tone: "error") : null,
            HeaderBar("SWE Developer Workbench", state.Status, StatusPill(verdictKind, reviewLabel), StatusPill(active.EffectiveOwnedPaths.Length > 0 ? StatusKind.Done : StatusKind.Idle, fenceLabel)),
            workerTabs,
            ResponsiveSplit(leading: VStack(Space.Md)[diffControl, consolePanel], trailing: devChat, leadingExtent: 680)
        ];
    }

    private async Task SyncDiffChildAsync(DeveloperWorkerSlotState worker)
    {
        if (!HasChildControl("control.codeDiff")) { return; }
        try
        {
            var payload = new SetDiff(worker.EffectiveDiffFiles, ReviewRound: Math.Max(1, worker.ReviewRound), MaxRounds: Math.Max(1, worker.MaxRounds), Verdict: worker.Verdict);
            await Send(new Command(WorkerDiffKey, "control.setDiff", RuntimeProtocol.SerializeToElement(payload, typeof(SetDiff))));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogSwallowed(ex, "Skipping live diff sync while control.codeDiff is unattached.");
        }
    }

    private async Task AppendChatMessageAsync(ThreadMessage message)
    {
        if (!HasChildControl("control.chatThread")) { return; }
        try
        {
            await Send(new Command(DevChatKey, "control.appendMessage", RuntimeProtocol.SerializeToElement(new AppendMessage(message), typeof(AppendMessage))));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogSwallowed(ex, "Skipping chat append while control.chatThread is unattached.");
        }
    }

    private long SafeTimestampMs()
    {
        try { return Context.Time.GetUtcNow().ToUnixTimeMilliseconds(); }
        catch (InvalidOperationException ex) { Log.LogSwallowed(ex, "Unattached screen clock fallback in isolated test."); return 0L; }
    }

    private bool HasChildControl(string neuronType)
    {
        try { return Context.ClassOf(neuronType) is not null; }
        catch (InvalidOperationException ex) { Log.LogSwallowed(ex, "Unattached screen context in isolated test."); return false; }
    }

    private async Task TryOptionalChildAsync(string operation, Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogSwallowed(ex, $"Optional child subscription '{operation}' skipped."); }
    }
}
