/*
# SWE Scrum Board
Role: Engineering
Shipped: true
Operations: open, select-scope, move-card, set-wip-limit, ask-scrum-master

7-column Software Engineering Scrum Board (`app.swe-board`) projecting Area / Project / Milestone
scopes, live parallel worker lanes (Workers 1..3 with owned-path fence badges), and a 1:1 @scrum-master thread.
*/
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Host.Apps;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using IntoChat.SoftwareEngineering.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.SoftwareEngineering.Screens;

[Signal("swe-board.open")]
public sealed record ScrumBoardOpen(string? ScopeId = null, string? MilestoneSlug = null) : Signal;

[Signal("swe-board.select-scope")]
public sealed record ScrumBoardSelectScope(string? ScopeId = null) : Signal;

[Signal("swe-board.move-card")]
public sealed record ScrumBoardMoveCard(string? CardId = null, string? ColumnId = null, int Index = 0) : Signal;

[Signal("swe-board.set-wip-limit")]
public sealed record ScrumBoardSetWipLimit(int WipLimit = SweExperienceDefaults.DefaultMaxParallelWorkers) : Signal;

[Signal("swe-board.ask-scrum-master")]
public sealed record ScrumBoardAskScrumMaster(string? Message = null) : Signal;

/// <summary>Canonical column IDs and titles for the 7-column SWE Scrum Board.</summary>
public static class ScrumBoardColumns
{
    public const string Refine = "refine";
    public const string Queue = "queue";
    public const string Plan = "plan";
    public const string Deliver = "deliver";
    public const string Review = "review";
    public const string LandQa = "land-qa";
    public const string Release = "release";

    public static readonly (string Id, string Title, string Icon)[] All =
    [
        (Refine, "Refine", "sparkles"),
        (Queue, "Queue", "list-todo"),
        (Plan, "Plan", "compass"),
        (Deliver, "Deliver", "hammer"),
        (Review, "Review", "git-pull-request"),
        (LandQa, "Land / QA", "flask-conical"),
        (Release, "Release", "rocket"),
    ];

    public static bool IsValid(string? columnId)
        => !string.IsNullOrWhiteSpace(columnId)
            && All.Any(c => string.Equals(c.Id, columnId.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string Normalize(string? columnId)
    {
        if (string.IsNullOrWhiteSpace(columnId))
        {
            return Queue;
        }

        var trimmed = columnId.Trim();
        foreach (var (id, _, _) in All)
        {
            if (string.Equals(id, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return id;
            }
        }

        return Queue;
    }
}

public sealed record ScrumScopeOption(string Id, string Label, string Kind = "area", string? MilestoneSlug = null);

public sealed record ScrumStoryCard(
    string Id,
    string Title,
    string ColumnId,
    string MilestoneSlug,
    string[] OwnedPaths,
    string[] DependsOn,
    string? Assignee = null,
    int? WorkerSlot = null,
    string? BranchName = null,
    string? HeadSha = null,
    string? Subtitle = null);

public sealed record ScrumWorkerLane(
    int Slot,
    string? IssueId = null,
    string? BranchName = null,
    string[]? OwnedPaths = null,
    string Status = "Idle");

public sealed record ScrumChatEntry(string Id, string Role, string Text);

public sealed record ScrumFenceHealth(int ActiveLanes, int FencedPathCount, int ConflictCount, bool IsHealthy);

/// <summary>Immutable aggregate projection state for <c>ScrumBoardScreen</c> (<c>app.swe-board</c>).</summary>
public sealed record ScrumBoardState(
    string SelectedScopeId,
    string ActiveMilestoneSlug,
    int WipLimit,
    string MilestoneStatus,
    string Status,
    string? SelectedCardId,
    ScrumScopeOption[] Scopes,
    ScrumStoryCard[] Cards,
    ScrumWorkerLane[] WorkerLanes,
    ScrumChatEntry[] ChatMessages,
    string LastTransition = "")
{
    public const string DefaultScopeId = "area:engineering";
    public const string DefaultMilestoneSlug = "active";

    public ScrumBoardState() : this(
        DefaultScopeId,
        DefaultMilestoneSlug,
        SweExperienceDefaults.DefaultMaxParallelWorkers,
        "Active",
        "Scrum Board ready · Zero-Overlap WIP scheduler online.",
        null,
        [
            new(DefaultScopeId, $"Area · {SweExperienceDefaults.DefaultAreaName}", "area"),
            new($"milestone:{DefaultMilestoneSlug}", $"Milestone · {DefaultMilestoneSlug}", "milestone", DefaultMilestoneSlug),
        ],
        [],
        CreateIdleLanes(),
        [])
    { }

    [Invariant("WipLimit is between 1 and 12."), JsonIgnore]
    public bool ValidWipLimit => WipLimit is >= 1 and <= 12;

    [Invariant("SelectedScopeId is non-empty."), JsonIgnore]
    public bool ValidScope => !string.IsNullOrWhiteSpace(SelectedScopeId);

    public static ScrumWorkerLane[] CreateIdleLanes()
        => [.. Enumerable.Range(1, SweExperienceDefaults.DefaultMaxParallelWorkers)
            .Select(static slot => new ScrumWorkerLane(slot, null, null, [], "Idle"))];

    public ScrumScopeOption[] EffectiveScopes
        => Scopes is { Length: > 0 }
            ? Scopes
            : [new(DefaultScopeId, $"Area · {SweExperienceDefaults.DefaultAreaName}", "area")];

    public ScrumStoryCard[] EffectiveCards => Cards ?? [];

    public ScrumWorkerLane[] EffectiveWorkerLanes
        => WorkerLanes is { Length: > 0 } ? WorkerLanes : CreateIdleLanes();

    public ScrumChatEntry[] EffectiveChatMessages => ChatMessages ?? [];

    public ScrumStoryCard[] ScopedCards()
    {
        var all = EffectiveCards;
        var selected = EffectiveScopes.FirstOrDefault(s => string.Equals(s.Id, SelectedScopeId, StringComparison.OrdinalIgnoreCase));
        if (selected?.Kind == "milestone" && !string.IsNullOrWhiteSpace(selected.MilestoneSlug))
        {
            return [.. all.Where(c => string.Equals(c.MilestoneSlug, selected.MilestoneSlug, StringComparison.OrdinalIgnoreCase))];
        }

        return all;
    }

    public ScrumFenceHealth ComputeFenceHealth()
    {
        var activeLanes = EffectiveWorkerLanes.Where(static l => !string.IsNullOrWhiteSpace(l.IssueId)).ToArray();
        var conflicts = 0;
        var pathCount = 0;
        for (var i = 0; i < activeLanes.Length; i++)
        {
            var a = NormalizeFencePaths(activeLanes[i].OwnedPaths);
            pathCount += a.Length;
            for (var j = i + 1; j < activeLanes.Length; j++)
            {
                if (PathsOverlap(a, NormalizeFencePaths(activeLanes[j].OwnedPaths)))
                {
                    conflicts++;
                }
            }
        }

        return new ScrumFenceHealth(activeLanes.Length, pathCount, conflicts, conflicts == 0);
    }

    public Decision<ScrumBoardState> SelectScope(string? scopeId)
    {
        if (string.IsNullOrWhiteSpace(scopeId))
        {
            return Decision.Accept(this);
        }

        var normalized = scopeId.Trim();
        var scopes = EffectiveScopes;
        var match = scopes.FirstOrDefault(s => string.Equals(s.Id, normalized, StringComparison.OrdinalIgnoreCase));
        if (match is null && normalized.StartsWith("milestone:", StringComparison.OrdinalIgnoreCase))
        {
            var slug = normalized["milestone:".Length..].Trim();
            if (slug.Length > 0)
            {
                match = new ScrumScopeOption($"milestone:{slug}", $"Milestone · {slug}", "milestone", slug);
                scopes = [.. scopes, match];
            }
        }

        if (match is null)
        {
            return Decision.Check(
                "select-scope",
                Decision.Rule("unknown_scope", normalized, static _ => true, $"Scope '{normalized}' is not registered on this board."))!;
        }

        return Decision.Accept(this with
        {
            SelectedScopeId = match.Id,
            ActiveMilestoneSlug = match.MilestoneSlug is { Length: > 0 } slugValue ? slugValue : ActiveMilestoneSlug,
            Scopes = scopes,
            Status = $"Scope switched to {match.Label}.",
        });
    }

    public Decision<ScrumBoardState> SetWipLimit(int wipLimit)
    {
        var rule = Decision.Rule(
            "invalid_wip_limit",
            wipLimit,
            static limit => limit is < 1 or > 12,
            static limit => $"Deliver WIP limit {limit} must be between 1 and 12.");

        if (Decision.Check("set-wip-limit", rule) is { } refusal)
        {
            return refusal;
        }

        return Decision.Accept(this with { WipLimit = wipLimit, Status = $"Deliver WIP limit set to {wipLimit}." });
    }

    public Decision<ScrumBoardState> MoveCard(string? cardId, string? columnId, int index = 0)
    {
        if (string.IsNullOrWhiteSpace(cardId) || string.IsNullOrWhiteSpace(columnId))
        {
            return Decision.Accept(this);
        }

        var normalizedCardId = cardId.Trim().ToUpperInvariant();
        if (!ScrumBoardColumns.IsValid(columnId))
        {
            return Decision.Check(
                "move-card",
                Decision.Rule("unknown_column", columnId, static _ => true, $"Column '{columnId}' is not a valid Scrum Board lifecycle stage."))!;
        }

        var targetColumn = ScrumBoardColumns.Normalize(columnId);
        var cards = EffectiveCards.ToList();
        var existingIndex = cards.FindIndex(c => string.Equals(c.Id, normalizedCardId, StringComparison.OrdinalIgnoreCase));
        if (existingIndex < 0)
        {
            return Decision.Check(
                "move-card",
                Decision.Rule("unknown_card", normalizedCardId, static _ => true, $"Card '{normalizedCardId}' is not on the Scrum Board."))!;
        }

        var card = cards[existingIndex];
        if (!string.Equals(card.ColumnId, targetColumn, StringComparison.OrdinalIgnoreCase)
            && string.Equals(targetColumn, ScrumBoardColumns.Deliver, StringComparison.OrdinalIgnoreCase))
        {
            var deliverCount = cards.Count(c => string.Equals(c.ColumnId, ScrumBoardColumns.Deliver, StringComparison.OrdinalIgnoreCase));
            if (deliverCount >= WipLimit)
            {
                return Decision.Check(
                    "move-card",
                    Decision.Rule("wip_limit_reached", deliverCount, _ => true, $"Deliver column is at WIP limit ({deliverCount}/{WipLimit})."))!;
            }
        }

        cards.RemoveAt(existingIndex);
        var updatedCard = card with { ColumnId = targetColumn };
        var targetIndices = cards
            .Select((c, i) => (c, i))
            .Where(x => string.Equals(x.c.ColumnId, targetColumn, StringComparison.OrdinalIgnoreCase))
            .Select(x => x.i)
            .ToList();
        var clampedIndex = Math.Clamp(index, 0, targetIndices.Count);
        cards.Insert(clampedIndex < targetIndices.Count ? targetIndices[clampedIndex] : cards.Count, updatedCard);

        var nextLanes = card.WorkerSlot is { } slot && !string.Equals(targetColumn, ScrumBoardColumns.Deliver, StringComparison.OrdinalIgnoreCase)
            ? ReleaseWorkerLane(EffectiveWorkerLanes, normalizedCardId, slot)
            : EffectiveWorkerLanes;

        return Decision.Accept(this with { Cards = [.. cards], WorkerLanes = nextLanes, Status = $"Moved {updatedCard.Id} to {targetColumn}." });
    }

    public ScrumBoardState ApplyIssueRefined(IssueRefined signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (string.IsNullOrWhiteSpace(signal.LinearIssueId)) { return this; }

        var issueId = signal.LinearIssueId.Trim().ToUpperInvariant();
        var milestoneSlug = NormalizeMilestone(signal.MilestoneSlug, ActiveMilestoneSlug);
        var ownedPaths = NormalizeFencePaths(signal.OwnedPaths);
        var dependsOn = signal.DependsOn?.Where(static d => !string.IsNullOrWhiteSpace(d))
            .Select(static d => d.Trim().ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray() ?? [];

        var subtitle = dependsOn.Length > 0 ? $"Blocked by {string.Join(", ", dependsOn)}" : $"Paths: {string.Join(", ", ownedPaths)}";
        var cards = EffectiveCards.ToList();
        var idx = cards.FindIndex(c => string.Equals(c.Id, issueId, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            var existing = cards[idx];
            var nextCol = existing.ColumnId is ScrumBoardColumns.Refine or ScrumBoardColumns.Plan ? ScrumBoardColumns.Queue : existing.ColumnId;
            cards[idx] = existing with { ColumnId = nextCol, MilestoneSlug = milestoneSlug, OwnedPaths = ownedPaths, DependsOn = dependsOn, Subtitle = subtitle };
        }
        else
        {
            cards.Add(new ScrumStoryCard(issueId, issueId, ScrumBoardColumns.Queue, milestoneSlug, ownedPaths, dependsOn, Subtitle: subtitle));
        }

        return EnsureMilestoneScope(milestoneSlug) with
        {
            ActiveMilestoneSlug = milestoneSlug,
            Cards = [.. cards],
            Status = $"Refined {issueId} for milestone/{milestoneSlug} ({ownedPaths.Length} fenced path(s)).",
        };
    }

    public ScrumBoardState ApplyIssueDispatchedToDev(IssueDispatchedToDev signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (string.IsNullOrWhiteSpace(signal.LinearIssueId)) { return this; }

        var issueId = signal.LinearIssueId.Trim().ToUpperInvariant();
        var milestoneSlug = NormalizeMilestone(signal.MilestoneSlug, NormalizeMilestone(signal.MilestoneBranch, ActiveMilestoneSlug));
        var ownedPaths = NormalizeFencePaths(signal.OwnedPaths);
        var slot = Math.Clamp(signal.WorkerSlot > 0 ? signal.WorkerSlot : 1, 1, SweExperienceDefaults.DefaultMaxParallelWorkers);
        var branchName = $"feat/{issueId}";
        var assignee = $"worker-{slot}";

        var cards = EffectiveCards.ToList();
        var idx = cards.FindIndex(c => string.Equals(c.Id, issueId, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            cards[idx] = cards[idx] with
            {
                ColumnId = ScrumBoardColumns.Deliver,
                MilestoneSlug = milestoneSlug,
                OwnedPaths = ownedPaths,
                Assignee = assignee,
                WorkerSlot = slot,
                BranchName = branchName,
                Subtitle = $"Worker {slot} · {branchName}",
            };
        }
        else
        {
            cards.Add(new ScrumStoryCard(issueId, issueId, ScrumBoardColumns.Deliver, milestoneSlug, ownedPaths, [], assignee, slot, branchName, Subtitle: $"Worker {slot} · {branchName}"));
        }

        return EnsureMilestoneScope(milestoneSlug) with
        {
            ActiveMilestoneSlug = milestoneSlug,
            Cards = [.. cards],
            WorkerLanes = AssignWorkerLane(EffectiveWorkerLanes, slot, issueId, branchName, ownedPaths),
            Status = $"Dispatched {issueId} to Worker {slot} ({branchName}).",
        };
    }

    public ScrumBoardState ApplyStoryPrOpened(StoryPrOpened signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (string.IsNullOrWhiteSpace(signal.LinearIssueId)) { return this; }

        var issueId = signal.LinearIssueId.Trim().ToUpperInvariant();
        var milestoneSlug = NormalizeMilestone(signal.MilestoneBranch, ActiveMilestoneSlug);
        var cards = EffectiveCards.ToList();
        var idx = cards.FindIndex(c => string.Equals(c.Id, issueId, StringComparison.OrdinalIgnoreCase));
        int? releasedSlot = null;
        if (idx >= 0)
        {
            var existing = cards[idx];
            releasedSlot = existing.WorkerSlot;
            milestoneSlug = existing.MilestoneSlug;
            cards[idx] = existing with
            {
                ColumnId = ScrumBoardColumns.LandQa,
                WorkerSlot = null,
                BranchName = string.IsNullOrWhiteSpace(signal.BranchName) ? existing.BranchName : signal.BranchName,
                HeadSha = string.IsNullOrWhiteSpace(signal.HeadSha) ? existing.HeadSha : signal.HeadSha,
                Subtitle = $"Landed on milestone/{milestoneSlug} (R{signal.ReviewRound})",
            };
        }
        else
        {
            cards.Add(new ScrumStoryCard(issueId, issueId, ScrumBoardColumns.LandQa, milestoneSlug, ["*"], [], BranchName: signal.BranchName, HeadSha: signal.HeadSha, Subtitle: $"Landed on milestone/{milestoneSlug} (R{signal.ReviewRound})"));
        }

        return EnsureMilestoneScope(milestoneSlug) with
        {
            ActiveMilestoneSlug = milestoneSlug,
            Cards = [.. cards],
            WorkerLanes = ReleaseWorkerLane(EffectiveWorkerLanes, issueId, releasedSlot),
            Status = $"Landed {issueId} into milestone/{milestoneSlug}; worker slot released.",
        };
    }

    public ScrumBoardState ApplyMilestoneReadyForRelease(MilestoneReadyForRelease signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (string.IsNullOrWhiteSpace(signal.MilestoneSlug)) { return this; }
        var milestoneSlug = NormalizeMilestone(signal.MilestoneSlug, ActiveMilestoneSlug);
        return EnsureMilestoneScope(milestoneSlug) with
        {
            ActiveMilestoneSlug = milestoneSlug,
            MilestoneStatus = "Ready for QA / Release",
            WorkerLanes = CreateIdleLanes(),
            Status = $"Milestone {milestoneSlug} ready for release ({signal.IssueIds?.Length ?? 0} story(ies) landed).",
        };
    }

    public ScrumBoardState ApplyReleaseSignOffRequested(ReleaseSignOffRequested signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (string.IsNullOrWhiteSpace(signal.MilestoneSlug)) { return this; }
        var milestoneSlug = NormalizeMilestone(signal.MilestoneSlug, ActiveMilestoneSlug);
        var cards = EffectiveCards
            .Select(c => string.Equals(c.MilestoneSlug, milestoneSlug, StringComparison.OrdinalIgnoreCase)
                ? c with { ColumnId = ScrumBoardColumns.Release, WorkerSlot = null }
                : c)
            .ToArray();

        return EnsureMilestoneScope(milestoneSlug) with
        {
            ActiveMilestoneSlug = milestoneSlug,
            MilestoneStatus = $"Release Sign-Off ({signal.PassedScenarios} passed · {signal.OTelErrorSpans} OTel errors)",
            Cards = cards,
            WorkerLanes = CreateIdleLanes(),
            Status = $"Release sign-off requested for {signal.ReleaseBranch} ({signal.PassedScenarios} BDD passed, {signal.OTelErrorSpans} OTel errors).",
        };
    }

    private ScrumBoardState EnsureMilestoneScope(string milestoneSlug)
    {
        var scopeId = $"milestone:{milestoneSlug}";
        var scopes = EffectiveScopes;
        return scopes.Any(s => string.Equals(s.Id, scopeId, StringComparison.OrdinalIgnoreCase))
            ? this
            : this with { Scopes = [.. scopes, new ScrumScopeOption(scopeId, $"Milestone · {milestoneSlug}", "milestone", milestoneSlug)] };
    }

    private static ScrumWorkerLane[] AssignWorkerLane(ScrumWorkerLane[] current, int slot, string issueId, string branchName, string[] ownedPaths)
    {
        var lanes = new List<ScrumWorkerLane>(SweExperienceDefaults.DefaultMaxParallelWorkers);
        for (var s = 1; s <= SweExperienceDefaults.DefaultMaxParallelWorkers; s++)
        {
            if (s == slot)
            {
                lanes.Add(new ScrumWorkerLane(s, issueId, branchName, ownedPaths, "Delivering"));
            }
            else
            {
                var existing = current.FirstOrDefault(l => l.Slot == s);
                lanes.Add(existing is not null && !string.Equals(existing.IssueId, issueId, StringComparison.OrdinalIgnoreCase)
                    ? existing
                    : new ScrumWorkerLane(s, null, null, [], "Idle"));
            }
        }
        return [.. lanes];
    }

    private static ScrumWorkerLane[] ReleaseWorkerLane(ScrumWorkerLane[] current, string issueId, int? slot)
        => [.. current.Select(l => string.Equals(l.IssueId, issueId, StringComparison.OrdinalIgnoreCase) || (slot is { } s && l.Slot == s)
            ? new ScrumWorkerLane(l.Slot, null, null, [], "Idle")
            : l)];

    private static string NormalizeMilestone(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) { return string.IsNullOrWhiteSpace(fallback) ? DefaultMilestoneSlug : fallback; }
        var clean = value.Trim().Replace('\\', '/').Trim('/');
        if (clean.StartsWith("milestone/", StringComparison.OrdinalIgnoreCase)) { clean = clean["milestone/".Length..].Trim('/'); }
        return clean.Length == 0 ? fallback : clean;
    }

    private static string[] NormalizeFencePaths(IEnumerable<string>? rawPaths)
    {
        if (rawPaths is null) { return ["*"]; }
        var normalized = new List<string>();
        foreach (var raw in rawPaths)
        {
            if (string.IsNullOrWhiteSpace(raw)) { continue; }
            var trimmed = raw.Trim().Replace('\\', '/').Trim('/');
            if (trimmed.Length == 0 || trimmed == "*") { return ["*"]; }
            normalized.Add(trimmed);
        }
        return normalized.Count == 0 ? ["*"] : [.. normalized.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static bool PathsOverlap(IReadOnlyList<string> pathsA, IReadOnlyList<string> pathsB)
    {
        var aList = pathsA.Count == 0 ? ["*"] : pathsA;
        var bList = pathsB.Count == 0 ? ["*"] : pathsB;
        return aList.Any(a => bList.Any(b =>
            a == "*" || b == "*"
            || a.Equals(b, StringComparison.OrdinalIgnoreCase)
            || a.StartsWith(b + "/", StringComparison.OrdinalIgnoreCase)
            || b.StartsWith(a + "/", StringComparison.OrdinalIgnoreCase)));
    }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ScrumBoardState))]
[JsonSerializable(typeof(ScrumBoardOpen))]
[JsonSerializable(typeof(ScrumBoardSelectScope))]
[JsonSerializable(typeof(ScrumBoardMoveCard))]
[JsonSerializable(typeof(ScrumBoardSetWipLimit))]
[JsonSerializable(typeof(ScrumBoardAskScrumMaster))]
public sealed partial class ScrumBoardJsonContext : JsonSerializerContext;

[Neuron("app.swe-board")]
[Screen("app.swe-board", Title = "SWE Scrum Board", Icon = "kanban", Category = "Engineering", Launch = AppLaunch.Maximized)]
[Reacts(typeof(object), typeof(IssueRefined))]
[Reacts(typeof(object), typeof(IssueDispatchedToDev))]
[Reacts(typeof(object), typeof(StoryPrOpened))]
[Reacts(typeof(object), typeof(MilestoneReadyForRelease))]
[Reacts(typeof(object), typeof(ReleaseSignOffRequested))]
public sealed class ScrumBoardScreen : AggregateScreen<ScrumBoardState>
{
    public const string AppName = SweExperienceDefaults.BoardAppKey;
    public const string ScopeSelectorKey = "scope-selector";
    public const string KanbanChildKey = "lifecycle-board";
    public const string ScrumChatKey = "scrum-chat";

    static ScrumBoardScreen()
    {
        RuntimeProtocol.Register(ScrumBoardJsonContext.Default);
    }

    private readonly ILogger<ScrumBoardScreen>? _logger;

    public ScrumBoardScreen() : this(null) { }

    [ActivatorUtilitiesConstructor]
    public ScrumBoardScreen(ILogger<ScrumBoardScreen>? logger = null)
    {
        _logger = logger;
    }

    public static AppBundle Bundle => AppBundle.FromScreen<ScrumBoardScreen>(
        AppName,
        "1.0.0",
        description: "7-column SWE Scrum Board with parallel WIP scheduling, zero-overlap path fences, and @scrum-master chat.",
        operations:
        [
            new("open", "Open the SWE Scrum Board, optionally focusing a scope or milestone."),
            new("select-scope", "Switch the board scope across Area, Project, or Milestone."),
            new("move-card", "Move a story card across the 7 lifecycle columns."),
            new("set-wip-limit", "Update the Deliver column parallel WIP limit (1..12)."),
            new("ask-scrum-master", "Send a message directly to @scrum-master in the 1:1 thread."),
        ],
        toolbar:
        [
            new("open", Icon: "kanban", Label: "Refresh Board"),
            new("set-wip-limit", Icon: "sliders-horizontal", Label: "WIP Limit"),
        ]);

    public new ScrumBoardState State => base.State;

    public View Render() => PreviewView(State);

    private ILogger Log => _logger ?? OsConsoleLog.For<ScrumBoardScreen>();

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        AppActivationScope.Notify(this);
        await base.OnActivate(cancellationToken);
        await FollowChild<ISweComboBoxMount, SelectionChanged>(ScopeSelectorKey);
        await FollowChild<ISweKanbanMount, CardMoved>(KanbanChildKey);
        await FollowChild<ISweKanbanMount, SelectionChanged>(KanbanChildKey);
        await FollowChild<ISweChatThreadMount, Submitted>(ScrumChatKey);
    }

    [On]
    public Task Open(ScrumBoardOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var targetScope = !string.IsNullOrWhiteSpace(request.ScopeId)
            ? request.ScopeId
            : (!string.IsNullOrWhiteSpace(request.MilestoneSlug) ? $"milestone:{request.MilestoneSlug.Trim()}" : null);
        return string.IsNullOrWhiteSpace(targetScope)
            ? Show(State)
            : ApplyDecisionAsync(State.SelectScope(targetScope));
    }

    [On]
    public Task SelectScope(ScrumBoardSelectScope request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ApplyDecisionAsync(State.SelectScope(request.ScopeId));
    }

    [On]
    public Task MoveCard(ScrumBoardMoveCard request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ApplyDecisionAsync(State.MoveCard(request.CardId, request.ColumnId, request.Index));
    }

    [On]
    public Task SetWipLimit(ScrumBoardSetWipLimit request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var effectiveLimit = request.WipLimit == 0 && LastRejection is null
            ? SweExperienceDefaults.DefaultMaxParallelWorkers
            : request.WipLimit;
        return ApplyDecisionAsync(State.SetWipLimit(effectiveLimit));
    }

    [On]
    public Task AskScrumMaster(ScrumBoardAskScrumMaster request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return string.IsNullOrWhiteSpace(request.Message)
            ? Show(State)
            : RouteMessageToScrumMasterAsync(request.Message.Trim(), ct);
    }

    [On]
    public Task OnSelectionChanged(SelectionChanged signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (string.IsNullOrWhiteSpace(signal.Id)) { return Task.CompletedTask; }
        if (string.Equals(SignalChild, ScopeSelectorKey, StringComparison.Ordinal)) { return ApplyDecisionAsync(State.SelectScope(signal.Id)); }
        if (string.Equals(SignalChild, KanbanChildKey, StringComparison.Ordinal) && !string.Equals(State.SelectedCardId, signal.Id, StringComparison.OrdinalIgnoreCase))
        {
            return Show(State with { SelectedCardId = signal.Id });
        }
        return Task.CompletedTask;
    }

    [On]
    public Task OnCardMoved(CardMoved moved)
    {
        ArgumentNullException.ThrowIfNull(moved);
        if (SignalChild is not null && !string.Equals(SignalChild, KanbanChildKey, StringComparison.Ordinal)) { return Task.CompletedTask; }
        if (string.IsNullOrWhiteSpace(moved.CardId) || string.IsNullOrWhiteSpace(moved.ColumnId)) { return Task.CompletedTask; }
        return ApplyDecisionAsync(State.MoveCard(moved.CardId, moved.ColumnId, moved.Index));
    }

    [On]
    public Task OnSubmitted(Submitted submitted, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(submitted);
        if (SignalChild is not null && !string.Equals(SignalChild, ScrumChatKey, StringComparison.Ordinal)) { return Task.CompletedTask; }
        if (submitted.Values is null) { return Task.CompletedTask; }
        var text = submitted.Values.GetValueOrDefault("text") ?? submitted.Values.GetValueOrDefault("message") ?? submitted.Values.Values.FirstOrDefault();
        return string.IsNullOrWhiteSpace(text) ? Task.CompletedTask : RouteMessageToScrumMasterAsync(text.Trim(), ct);
    }

    [On]
    public Task OnIssueRefined(IssueRefined signal)
        => string.IsNullOrWhiteSpace(signal?.LinearIssueId) ? Task.CompletedTask : Show(State.ApplyIssueRefined(signal));

    [On]
    public Task OnIssueDispatchedToDev(IssueDispatchedToDev signal)
        => string.IsNullOrWhiteSpace(signal?.LinearIssueId) ? Task.CompletedTask : Show(State.ApplyIssueDispatchedToDev(signal));

    [On]
    public Task OnStoryPrOpened(StoryPrOpened signal)
        => string.IsNullOrWhiteSpace(signal?.LinearIssueId) ? Task.CompletedTask : Show(State.ApplyStoryPrOpened(signal));

    [On]
    public Task OnMilestoneReadyForRelease(MilestoneReadyForRelease signal)
        => string.IsNullOrWhiteSpace(signal?.MilestoneSlug) ? Task.CompletedTask : Show(State.ApplyMilestoneReadyForRelease(signal));

    [On]
    public Task OnReleaseSignOffRequested(ReleaseSignOffRequested signal)
        => string.IsNullOrWhiteSpace(signal?.MilestoneSlug) ? Task.CompletedTask : Show(State.ApplyReleaseSignOffRequested(signal));

    protected override Node Render(ScrumBoardState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var health = state.ComputeFenceHealth();
        var scopedCards = state.ScopedCards();
        var scopeOptions = state.EffectiveScopes.Select(static s => new ComboBoxOption(s.Id, s.Label)).ToArray();
        var columns = ScrumBoardColumns.All.Select(col => new KanbanColumnItem(col.Id, col.Title, col.Icon, col.Id == ScrumBoardColumns.Deliver ? state.WipLimit : null)).ToArray();
        var kanbanCards = scopedCards.Select(c => new KanbanCardItem(
            c.Id,
            ScrumBoardColumns.Normalize(c.ColumnId),
            c.Title,
            c.Subtitle ?? (c.OwnedPaths.Length > 0 ? string.Join(", ", c.OwnedPaths) : null),
            c.WorkerSlot is { } slot ? $"W{slot}" : c.MilestoneSlug,
            c.Assignee)).ToArray();

        var scopeSelector = Child<ISweComboBoxMount, ComboBoxProps>(
            ScopeSelectorKey,
            new ComboBoxProps("Area / Project / Milestone", scopeOptions, SelectedId: state.SelectedScopeId, AutomationName: "Board Scope Selector"));

        var kpiStrip = Grid(3, Space.Sm)[
            StatCard("kpi-milestone-branch", "Active Milestone Branch", $"milestone/{state.ActiveMilestoneSlug}", state.MilestoneStatus, BadgeTone.Accent, "git-branch"),
            StatCard("kpi-parallel-wip", "Parallel WIP", string.Create(CultureInfo.InvariantCulture, $"{health.ActiveLanes}/{state.WipLimit}"), health.ActiveLanes == 0 ? "All lanes idle" : $"{health.ActiveLanes} lane(s) delivering", health.ActiveLanes >= state.WipLimit ? BadgeTone.Working : BadgeTone.Done, "cpu"),
            StatCard("kpi-fence-health", "Zero-Overlap Fence", health.IsHealthy ? "Healthy (0 overlaps)" : $"{health.ConflictCount} conflict(s)", string.Create(CultureInfo.InvariantCulture, $"{health.FencedPathCount} active path fence(s)"), health.IsHealthy ? BadgeTone.Done : BadgeTone.Error, "shield-check")
        ];

        var kanbanBoard = Child<ISweKanbanMount, KanbanProps>(
            KanbanChildKey,
            new KanbanProps($"Lifecycle Board · milestone/{state.ActiveMilestoneSlug}", columns, kanbanCards, AutomationName: "SWE 7-Column Lifecycle Board", SelectedCardId: state.SelectedCardId));

        var lanesStrip = VStack(Space.Xs)[
            SectionHeader("Active Parallel Worker Lanes", $"Slots 1..{SweExperienceDefaults.DefaultMaxParallelWorkers}"),
            Grid(3, Space.Sm, [.. state.EffectiveWorkerLanes.Select(RenderWorkerLaneCard)])
        ];

        var body = VStack(Space.Md)[
            LastRejection is not null ? Banner("Scrum Board rule refused action", string.Join(" ", LastRejection.Messages), tone: "error") : null,
            HStack(Space.Md)[
                scopeSelector,
                FlexSpacer(),
                StatusPill(health.IsHealthy ? StatusKind.Done : StatusKind.Error, health.IsHealthy ? "Fences Disjoint" : "Fence Conflict"),
                Button("-1 WIP").Key("wip-dec").Small().Sends(new ScrumBoardSetWipLimit(Math.Max(1, state.WipLimit - 1))).Disabled(state.WipLimit <= 1),
                Button("+1 WIP").Key("wip-inc").Small().Sends(new ScrumBoardSetWipLimit(Math.Min(12, state.WipLimit + 1))).Disabled(state.WipLimit >= 12)
            ],
            kpiStrip,
            kanbanBoard,
            lanesStrip
        ];

        var toolbar = HeaderBar(
            "SWE Scrum Board",
            state.Status,
            StatusPill(health.ActiveLanes > 0 ? StatusKind.Working : StatusKind.Idle, $"{health.ActiveLanes}/{state.WipLimit} WIP"),
            PrimaryButton("Refresh", "refresh-cw").Key("swe-board-refresh").Small().Sends(new ScrumBoardOpen()));

        var chatInspector = VStack(Space.Sm)[
            SectionHeader("@scrum-master", "1:1 Orchestration Thread"),
            Child<ISweChatThreadMount, ChatThreadProps>(
                ScrumChatKey,
                new ChatThreadProps(Placeholder: "Message @scrum-master…", Status: "ready", EmptyText: "Ask @scrum-master about parallel WIP, path fences, or milestone readiness.", AutomationName: "@scrum-master Chat Thread", Title: "@scrum-master", Presence: "online", AvatarKind: "agent"))
        ];

        return AppShell("swe-board-shell", sidebar: null, body: body, toolbar: toolbar, inspector: chatInspector, automationName: "SWE Scrum Board", transition: state.LastTransition);
    }

    private static Node RenderWorkerLaneCard(ScrumWorkerLane lane)
    {
        var active = !string.IsNullOrWhiteSpace(lane.IssueId);
        var branch = active ? (lane.BranchName ?? $"feat/{lane.IssueId}") : "—";
        var paths = lane.OwnedPaths is { Length: > 0 } ? lane.OwnedPaths : [];

        return Card(string.Create(CultureInfo.InvariantCulture, $"Worker {lane.Slot}"), active ? $"{lane.IssueId} · {branch}" : "Idle slot")[
            VStack(Space.Xs)[
                HStack(Space.Xs)[
                    StatusPill(active ? StatusKind.Working : StatusKind.Idle, lane.Status),
                    active ? MutedText(branch).Tabular().ToNode() : MutedText("Available for dispatch").ToNode()
                ],
                paths.Length > 0 ? HStack(Space.Xs, [.. paths.Select(p => (Node)new TagPill(p, "accent", "folder"))]) : MutedText("No active path fence").ToNode()
            ]
        ];
    }

    private async Task RouteMessageToScrumMasterAsync(string text, CancellationToken ct)
    {
        _ = ct;
        var userEntry = new ScrumChatEntry($"u-{State.EffectiveChatMessages.Length + 1}", "user", text);
        await Publish(new SweRolePromptRequested("scrum-master", text, State.ActiveMilestoneSlug, State.SelectedCardId));
        await Show(State with
        {
            ChatMessages = [.. State.EffectiveChatMessages, userEntry],
            Status = $"Sent prompt to @scrum-master for milestone/{State.ActiveMilestoneSlug}.",
        });
        await TryAppendThreadMessageAsync(new ThreadMessage(userEntry.Id, "user", userEntry.Text));
    }

    private async Task TryAppendThreadMessageAsync(ThreadMessage message)
    {
        if (Context.ClassOf("control.chatThread") is null) { return; }
        try
        {
            await Send(new Command(ScrumChatKey, "control.appendMessage", RuntimeProtocol.SerializeToElement(new AppendMessage(message), typeof(AppendMessage))));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogDebug(error, "Optional control.chatThread append skipped.");
        }
    }
}
