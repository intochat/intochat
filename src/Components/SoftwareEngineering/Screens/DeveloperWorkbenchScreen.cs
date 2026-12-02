/*
# SWE Developer Workbench
Role: Operator
Shipped: true
Operations: open, select-worker, update-diff, append-log, ask-developer

Parallel developer pool workbench (`app.swe-dev`) showing Dev-1..Dev-3 worker lanes,
live CodeDiff review rounds (`control.codeDiff`), OwnedPaths file fences, build/test/Roslyn
console output, and a 1:1 `@developer` assistant thread (`control.chatThread`).
*/
using System.Globalization;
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
using IntoChat.SoftwareEngineering;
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
        description: "Parallel @developer pool workbench for live CodeDiff review loops, OwnedPaths file fences, build/test/Roslyn console telemetry, and 1:1 @developer chat.",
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
            if (!await ApplyDecisionAsync(decision))
            {
                return;
            }

            next = decision.Next!;
        }
        else if (!string.IsNullOrWhiteSpace(request.IssueId))
        {
            var matching = next.Workers.FirstOrDefault(w =>
                string.Equals(w.IssueId, request.IssueId, StringComparison.OrdinalIgnoreCase));
            if (matching is not null)
            {
                next = next with
                {
                    ActiveWorkerId = matching.SlotId,
                    ActiveIssueId = matching.IssueId,
                    Status = $"{matching.Label} · {matching.StatusLine}",
                };
            }
        }

        await Show(next);
        await SyncDiffChildAsync(next.ActiveWorker);
    }

    [On]
    public async Task SelectWorker(DeveloperSelectWorker request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var decision = State.SelectWorker(request.WorkerId);
        if (await ApplyDecisionAsync(decision))
        {
            await SyncDiffChildAsync(State.ActiveWorker);
        }
    }

    [On]
    public async Task UpdateDiff(DeveloperUpdateDiff request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var next = State.ApplyDiffUpdate(
            request.WorkerId,
            request.Files ?? [],
            request.ReviewRound,
            request.MaxRounds,
            request.Verdict);
        await Show(next);
        await SyncDiffChildAsync(next.ActiveWorker);
    }

    [On]
    public Task AppendLog(DeveloperAppendLog request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return string.IsNullOrWhiteSpace(request.Line)
            ? Task.CompletedTask
            : Show(State.AppendConsoleLog(request.WorkerId, request.Line));
    }

    [On]
    public async Task AskDeveloper(DeveloperAsk request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Prompt))
        {
            return;
        }

        var basis = State;
        if (!string.IsNullOrWhiteSpace(request.WorkerId))
        {
            var selected = basis.SelectWorker(request.WorkerId);
            if (selected.IsAccepted)
            {
                basis = selected.Next!;
            }
        }

        var prompt = request.Prompt.Trim();
        var nowMs = SafeTimestampMs();
        var userMsgId = string.Create(CultureInfo.InvariantCulture, $"user-{nowMs}");
        await AppendChatMessageAsync(new ThreadMessage(userMsgId, "user", prompt));

        await Show(basis with { ChatWorking = true, Status = $"@developer ({basis.ActiveWorker.Label}) is analyzing..." });

        var reply = await DeveloperSupport.AskDeveloperAsync(Brain, Context, basis, prompt);
        var assistantMsgId = string.Create(CultureInfo.InvariantCulture, $"dev-{nowMs + 1}");
        await AppendChatMessageAsync(new ThreadMessage(assistantMsgId, "assistant", reply));

        await Show(basis with
        {
            ChatWorking = false,
            Status = $"@developer ({basis.ActiveWorker.Label}) replied.",
        });
    }

    [On]
    public async Task OnWorkerTabSelectionChanged(SelectionChanged signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (SignalChild != WorkerTabsKey)
        {
            return;
        }

        var decision = State.SelectWorker(signal.Id);
        if (await ApplyDecisionAsync(decision))
        {
            await SyncDiffChildAsync(State.ActiveWorker);
        }
    }

    [On]
    public Task OnDevChatSubmitted(Submitted signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (SignalChild != DevChatKey || signal.Values is null || !signal.Values.TryGetValue("text", out var text) || string.IsNullOrWhiteSpace(text))
        {
            return Task.CompletedTask;
        }

        return AskDeveloper(new DeveloperAsk(text, State.ActiveWorkerId));
    }

    [On]
    public async Task OnIssueDispatched(IssueDispatchedToDev signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (string.IsNullOrWhiteSpace(signal.LinearIssueId))
        {
            return;
        }

        var next = State.ApplyDispatched(signal);
        await Show(next);
        await SyncDiffChildAsync(next.ActiveWorker);
    }

    [On]
    public async Task OnStoryPrOpened(StoryPrOpened signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (string.IsNullOrWhiteSpace(signal.LinearIssueId))
        {
            return;
        }

        var next = State.ApplyPrOpened(signal);
        await Show(next);
        await SyncDiffChildAsync(next.ActiveWorker);
    }

    protected override Node Render(DeveloperWorkbenchState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var active = state.ActiveWorker;
        var verdictKind = active.Verdict switch
        {
            "Passed" => StatusKind.Done,
            "Failed" => StatusKind.Error,
            _ => StatusKind.Working,
        };

        var reviewLabel = string.Create(
            CultureInfo.InvariantCulture,
            $"Review {active.ReviewRound}/{active.MaxRounds} · {active.Verdict}");
        var fenceLabel = DeveloperSupport.FormatOwnedPathsBadge(active.EffectiveOwnedPaths);

        var workerTabs = Child<ISweTabStripMount, TabStripProps>(
            WorkerTabsKey,
            new TabStripProps(
                Items: state.Workers
                    .Select(w => new TabStripItem(
                        w.SlotId,
                        string.IsNullOrWhiteSpace(w.IssueId) ? w.Label : $"{w.Label} · {w.IssueId}",
                        "terminal"))
                    .ToArray(),
                IsEnabled: true,
                AutomationName: "Developer Worker Lanes",
                SelectedId: state.ActiveWorkerId));

        var diffControl = Child<ISweDiffMount, CodeDiffProps>(
            WorkerDiffKey,
            new CodeDiffProps(
                Title: string.IsNullOrWhiteSpace(active.IssueId)
                    ? $"Live Code Diff · {active.Label}"
                    : $"Live Code Diff · {active.Label} ({active.IssueId})",
                SplitMode: false,
                IsEnabled: true,
                AutomationName: $"Worker Code Diff {active.Label}"));

        var consolePanel = Card(
            $"Build / Test / Roslyn Console · {active.Label}",
            string.IsNullOrWhiteSpace(active.BranchName)
                ? $"DevBox: {active.DevBoxId} · Idle"
                : $"Branch: {active.BranchName} -> {active.MilestoneBranch ?? "main"} · DevBox: {active.DevBoxId}")[
            VStack(Space.Sm)[
                active.EffectiveOwnedPaths.Length > 0
                    ? HStack(Space.Xs, [.. active.EffectiveOwnedPaths.Take(6).Select(static p => (Node)StatusPill(StatusKind.Idle, p))])
                    : MutedText("No OwnedPaths fence active on this lane."),
                CodeBlock("Console Output", active.ConsoleLog, language: "text", maxHeight: 260)
            ]
        ];

        var devChat = Child<ISweChatThreadMount, ChatThreadProps>(
            DevChatKey,
            new ChatThreadProps(
                Placeholder: $"Message @developer ({active.Label})...",
                CanSend: !state.ChatWorking,
                Status: state.ChatWorking ? "working" : "ready",
                Working: state.ChatWorking,
                EmptyText: "Ask @developer about the active diff, Roslyn diagnostics, OwnedPaths fence, or failing tests.",
                IsEnabled: true,
                AutomationName: "Developer Assistant Chat",
                ActiveContextLabel: active.IssueId is { Length: > 0 } ? $"{active.Label} · {active.IssueId}" : active.Label,
                Title: $"@developer · {active.Label}",
                Presence: active.BranchName ?? "ready",
                AvatarKind: "agent"));

        return VStack(Space.Md)[
            LastRejection is not null
                ? Banner("Workbench rule refused command", string.Join(" ", LastRejection.Messages), tone: "error")
                : null,
            HeaderBar(
                "SWE Developer Workbench",
                state.Status,
                StatusPill(verdictKind, reviewLabel),
                StatusPill(active.EffectiveOwnedPaths.Length > 0 ? StatusKind.Done : StatusKind.Idle, fenceLabel)),
            workerTabs,
            ResponsiveSplit(
                leading: VStack(Space.Md)[
                    diffControl,
                    consolePanel
                ],
                trailing: devChat,
                leadingExtent: 680)
        ];
    }

    private async Task SyncDiffChildAsync(DeveloperWorkerSlotState worker)
    {
        if (!HasChildControl("control.codeDiff"))
        {
            return;
        }

        try
        {
            var payload = DeveloperSupport.BuildSetDiff(worker);
            await Send(new Command(
                WorkerDiffKey,
                "control.setDiff",
                RuntimeProtocol.SerializeToElement(payload, typeof(SetDiff))));
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
        {
            Log.LogSwallowed(ex, "Skipping live diff sync while control.codeDiff is unattached.");
        }
    }

    private async Task AppendChatMessageAsync(ThreadMessage message)
    {
        if (!HasChildControl("control.chatThread"))
        {
            return;
        }

        try
        {
            await Send(new Command(
                DevChatKey,
                "control.appendMessage",
                RuntimeProtocol.SerializeToElement(new AppendMessage(message), typeof(AppendMessage))));
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
        {
            Log.LogSwallowed(ex, "Skipping chat append while control.chatThread is unattached.");
        }
    }

    private long SafeTimestampMs()
    {
        try
        {
            return Context.Time.GetUtcNow().ToUnixTimeMilliseconds();
        }
        catch (InvalidOperationException ex)
        {
            Log.LogSwallowed(ex, "Unattached screen clock fallback in isolated test.");
            return 0L;
        }
    }

    private bool HasChildControl(string neuronType)
    {
        try
        {
            return Context.ClassOf(neuronType) is not null;
        }
        catch (InvalidOperationException ex)
        {
            Log.LogSwallowed(ex, "Unattached screen context in isolated test.");
            return false;
        }
    }

    private async Task TryOptionalChildAsync(string operation, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
        {
            Log.LogSwallowed(ex, $"Optional child subscription '{operation}' skipped.");
        }
    }
}
