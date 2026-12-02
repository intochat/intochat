using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using IntoChat.OS;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.UI;
using IntoChat.SoftwareEngineering.Contracts;
using Microsoft.Extensions.Logging;

namespace IntoChat.SoftwareEngineering;

/// <summary>Canonical column IDs, titles, and Linear workflow mappings for the 7-column SWE Scrum Board.</summary>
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

    public static string MapToLinearStatus(string columnId) => Normalize(columnId) switch
    {
        Refine => "Backlog",
        Queue => "Todo",
        Plan => "Todo",
        Deliver => "Assigned to Agent",
        Review => "In Review",
        LandQa => "In Review",
        Release => "Done",
        _ => "Todo",
    };

    public static string MapFromGraphOrLinearStatus(string? status) => status?.Trim().ToLowerInvariant() switch
    {
        "backlog" or "refine" or "triage" => Refine,
        "todo" or "ready" or "queue" or "queued" => Queue,
        "plan" or "planned" or "refined" => Plan,
        "assigned to agent" or "in progress" or "deliver" => Deliver,
        "review" => Review,
        "built" or "in review" or "land / qa" => LandQa,
        "done" or "completed" or "release" or "released" => Release,
        _ => Queue,
    };
}

/// <summary>Selectable Area / Project / Milestone scope in the board selector.</summary>
public sealed record ScrumScopeOption(
    string Id,
    string Label,
    string Kind = "area",
    string? MilestoneSlug = null);

/// <summary>A single story card tracked across the 7-column Scrum lifecycle board.</summary>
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

/// <summary>Live status of one parallel developer worker lane (slots 1..3).</summary>
public sealed record ScrumWorkerLane(
    int Slot,
    string? IssueId = null,
    string? BranchName = null,
    string[]? OwnedPaths = null,
    string Status = "Idle");

/// <summary>One message exchanged in the 1:1 <c>@scrum-master</c> thread.</summary>
public sealed record ScrumChatEntry(
    string Id,
    string Role,
    string Text);

/// <summary>Zero-overlap path fence health summary across active worker lanes.</summary>
public sealed record ScrumFenceHealth(
    int ActiveLanes,
    int FencedPathCount,
    int ConflictCount,
    bool IsHealthy);

/// <summary>Immutable DDD Aggregate state for <c>ScrumBoardScreen</c> (<c>app.swe-board</c>).</summary>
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
        var activeLanes = EffectiveWorkerLanes
            .Where(static l => !string.IsNullOrWhiteSpace(l.IssueId))
            .ToArray();

        var conflicts = 0;
        var pathCount = 0;
        for (var i = 0; i < activeLanes.Length; i++)
        {
            var a = ScrumMasterSupport.NormalizeFencePaths(activeLanes[i].OwnedPaths);
            pathCount += a.Length;
            for (var j = i + 1; j < activeLanes.Length; j++)
            {
                var b = ScrumMasterSupport.NormalizeFencePaths(activeLanes[j].OwnedPaths);
                if (ScrumMasterSupport.PathsOverlap(a, b))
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

        var nextMilestone = match.MilestoneSlug is { Length: > 0 } slugValue
            ? slugValue
            : ActiveMilestoneSlug;

        return Decision.Accept(this with
        {
            SelectedScopeId = match.Id,
            ActiveMilestoneSlug = nextMilestone,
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

        return Decision.Accept(this with
        {
            WipLimit = wipLimit,
            Status = $"Deliver WIP limit set to {wipLimit}.",
        });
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

        var targetIndices = new List<int>();
        for (var i = 0; i < cards.Count; i++)
        {
            if (string.Equals(cards[i].ColumnId, targetColumn, StringComparison.OrdinalIgnoreCase))
            {
                targetIndices.Add(i);
            }
        }

        var clampedIndex = Math.Clamp(index, 0, targetIndices.Count);
        var insertAt = clampedIndex < targetIndices.Count ? targetIndices[clampedIndex] : cards.Count;
        cards.Insert(insertAt, updatedCard);

        var nextLanes = EffectiveWorkerLanes;
        if (card.WorkerSlot is { } slot && !string.Equals(targetColumn, ScrumBoardColumns.Deliver, StringComparison.OrdinalIgnoreCase))
        {
            nextLanes = ReleaseWorkerLane(nextLanes, normalizedCardId, slot);
        }

        return Decision.Accept(this with
        {
            Cards = [.. cards],
            WorkerLanes = nextLanes,
            Status = $"Moved {updatedCard.Id} to {targetColumn}.",
        });
    }

    public ScrumBoardState ApplyIssueRefined(IssueRefined signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (string.IsNullOrWhiteSpace(signal.LinearIssueId))
        {
            return this;
        }

        var issueId = LinearKeys.NormalizeIssueKey(signal.LinearIssueId);
        var milestoneSlug = NormalizeMilestone(signal.MilestoneSlug, ActiveMilestoneSlug);
        var ownedPaths = ScrumMasterSupport.NormalizeFencePaths(signal.OwnedPaths);
        var dependsOn = signal.DependsOn?.Where(static d => !string.IsNullOrWhiteSpace(d))
            .Select(static d => LinearKeys.NormalizeIssueKey(d))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray() ?? [];

        var subtitle = dependsOn.Length > 0
            ? $"Blocked by {string.Join(", ", dependsOn)}"
            : $"Paths: {string.Join(", ", ownedPaths)}";

        var cards = EffectiveCards.ToList();
        var idx = cards.FindIndex(c => string.Equals(c.Id, issueId, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            var existing = cards[idx];
            var nextCol = existing.ColumnId is ScrumBoardColumns.Refine or ScrumBoardColumns.Plan
                ? ScrumBoardColumns.Queue
                : existing.ColumnId;
            cards[idx] = existing with
            {
                ColumnId = nextCol,
                MilestoneSlug = milestoneSlug,
                OwnedPaths = ownedPaths,
                DependsOn = dependsOn,
                Subtitle = subtitle,
            };
        }
        else
        {
            cards.Add(new ScrumStoryCard(
                issueId,
                issueId,
                ScrumBoardColumns.Queue,
                milestoneSlug,
                ownedPaths,
                dependsOn,
                Subtitle: subtitle));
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
        if (string.IsNullOrWhiteSpace(signal.LinearIssueId))
        {
            return this;
        }

        var issueId = LinearKeys.NormalizeIssueKey(signal.LinearIssueId);
        var milestoneSlug = NormalizeMilestone(signal.MilestoneSlug, ExtractMilestoneFromBranch(signal.MilestoneBranch, ActiveMilestoneSlug));
        var ownedPaths = ScrumMasterSupport.NormalizeFencePaths(signal.OwnedPaths);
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
            cards.Add(new ScrumStoryCard(
                issueId,
                issueId,
                ScrumBoardColumns.Deliver,
                milestoneSlug,
                ownedPaths,
                [],
                Assignee: assignee,
                WorkerSlot: slot,
                BranchName: branchName,
                Subtitle: $"Worker {slot} · {branchName}"));
        }

        var lanes = AssignWorkerLane(EffectiveWorkerLanes, slot, issueId, branchName, ownedPaths);

        return EnsureMilestoneScope(milestoneSlug) with
        {
            ActiveMilestoneSlug = milestoneSlug,
            Cards = [.. cards],
            WorkerLanes = lanes,
            Status = $"Dispatched {issueId} to Worker {slot} ({branchName}).",
        };
    }

    public ScrumBoardState ApplyStoryPrOpened(StoryPrOpened signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (string.IsNullOrWhiteSpace(signal.LinearIssueId))
        {
            return this;
        }

        var issueId = LinearKeys.NormalizeIssueKey(signal.LinearIssueId);
        var milestoneSlug = ExtractMilestoneFromBranch(signal.MilestoneBranch, ActiveMilestoneSlug);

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
            cards.Add(new ScrumStoryCard(
                issueId,
                issueId,
                ScrumBoardColumns.LandQa,
                milestoneSlug,
                ["*"],
                [],
                BranchName: signal.BranchName,
                HeadSha: signal.HeadSha,
                Subtitle: $"Landed on milestone/{milestoneSlug} (R{signal.ReviewRound})"));
        }

        var lanes = ReleaseWorkerLane(EffectiveWorkerLanes, issueId, releasedSlot);

        return EnsureMilestoneScope(milestoneSlug) with
        {
            ActiveMilestoneSlug = milestoneSlug,
            Cards = [.. cards],
            WorkerLanes = lanes,
            Status = $"Landed {issueId} into milestone/{milestoneSlug}; worker slot released.",
        };
    }

    public ScrumBoardState ApplyMilestoneReadyForRelease(MilestoneReadyForRelease signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (string.IsNullOrWhiteSpace(signal.MilestoneSlug))
        {
            return this;
        }

        var milestoneSlug = NormalizeMilestone(signal.MilestoneSlug, ActiveMilestoneSlug);
        var lanes = CreateIdleLanes();

        return EnsureMilestoneScope(milestoneSlug) with
        {
            ActiveMilestoneSlug = milestoneSlug,
            MilestoneStatus = "Ready for QA / Release",
            WorkerLanes = lanes,
            Status = $"Milestone {milestoneSlug} ready for release ({signal.IssueIds?.Length ?? 0} story(ies) landed).",
        };
    }

    public ScrumBoardState ApplyReleaseSignOffRequested(ReleaseSignOffRequested signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (string.IsNullOrWhiteSpace(signal.MilestoneSlug))
        {
            return this;
        }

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
        if (scopes.Any(s => string.Equals(s.Id, scopeId, StringComparison.OrdinalIgnoreCase)))
        {
            return this;
        }

        return this with
        {
            Scopes = [.. scopes, new ScrumScopeOption(scopeId, $"Milestone · {milestoneSlug}", "milestone", milestoneSlug)],
        };
    }

    private static ScrumWorkerLane[] AssignWorkerLane(
        ScrumWorkerLane[] current,
        int slot,
        string issueId,
        string branchName,
        string[] ownedPaths)
    {
        var lanes = new List<ScrumWorkerLane>(Math.Max(current.Length, SweExperienceDefaults.DefaultMaxParallelWorkers));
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
    {
        return [.. current.Select(l =>
            string.Equals(l.IssueId, issueId, StringComparison.OrdinalIgnoreCase) || (slot is { } s && l.Slot == s)
                ? new ScrumWorkerLane(l.Slot, null, null, [], "Idle")
                : l)];
    }

    private static string NormalizeMilestone(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.IsNullOrWhiteSpace(fallback) ? DefaultMilestoneSlug : fallback;
        }

        var clean = value.Trim().Replace('\\', '/').Trim('/');
        if (clean.StartsWith("milestone/", StringComparison.OrdinalIgnoreCase))
        {
            clean = clean["milestone/".Length..].Trim('/');
        }

        return clean.Length == 0 ? fallback : clean;
    }

    private static string ExtractMilestoneFromBranch(string? branch, string fallback)
    {
        if (string.IsNullOrWhiteSpace(branch))
        {
            return fallback;
        }

        return NormalizeMilestone(branch, fallback);
    }
}

/// <summary>
/// Cross-module twin helpers for <c>ScrumBoardScreen</c>, isolating Linear, RelateDB, and Conversation
/// module namespaces out of <c>Screens/</c> to satisfy <c>ComponentFacts.ScreenMayUse</c>.
/// </summary>
public static class ScrumMasterSupport
{
    private static readonly ILogger Log = OsConsoleLog.For(typeof(ScrumMasterSupport));

    private static T? OptionalNeuron<T>(IBrain brain, INeuronContext context, string key) where T : class
    {
        try
        {
            var type = DefaultNeuronTypeAttribute.Of(typeof(T));
            return type is not null && context.ClassOf(type) is not null ? brain.Get<T>(key) : null;
        }
        catch (InvalidOperationException error)
        {
            Log.LogDebug(error, "Optional neuron lookup skipped in unattached context.");
            return null;
        }
    }

    public static async Task SyncIssueColumnAsync(
        IBrain brain,
        INeuronContext context,
        string issueId,
        string columnId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(issueId) || string.IsNullOrWhiteSpace(columnId))
        {
            return;
        }

        var normalizedId = LinearKeys.NormalizeIssueKey(issueId);
        var linearStatus = ScrumBoardColumns.MapToLinearStatus(columnId);

        if (OptionalNeuron<ILinearIssue>(brain, context, normalizedId) is { } linearIssue)
        {
            try
            {
                await linearIssue.Transition(linearStatus, ct).ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Log.LogDebug(error, "Optional Linear issue transition skipped for {IssueId}.", normalizedId);
            }
        }

        if (OptionalNeuron<ISweRelateGraphProxy>(brain, context, ISweRelateGraphProxy.DefaultKey) is { } graph)
        {
            try
            {
                var graphStatus = string.Equals(columnId, ScrumBoardColumns.LandQa, StringComparison.OrdinalIgnoreCase)
                    ? "Built"
                    : linearStatus;
                await graph.UpsertNodeAsync(
                    "Story",
                    "id",
                    normalizedId,
                    new Dictionary<string, string?>(StringComparer.Ordinal)
                    {
                        ["status"] = graphStatus,
                    },
                    ct).ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Log.LogDebug(error, "Optional RelateGraph story sync skipped for {IssueId}.", normalizedId);
            }
        }
    }

    public static async Task<ScrumBoardState> HydrateFromTwinsAsync(
        IBrain brain,
        INeuronContext context,
        ScrumBoardState state,
        CancellationToken ct = default)
    {
        if (OptionalNeuron<ISweRelateGraphProxy>(brain, context, ISweRelateGraphProxy.DefaultKey) is not { } graph)
        {
            return state;
        }

        try
        {
            var result = await graph.QueryRead(
                "MATCH (s:Story) RETURN s.id AS id, s.milestoneSlug AS milestoneSlug, s.status AS status, s.ownedPathsCsv AS ownedPathsCsv, s.workerSlot AS workerSlot",
                maxRows: 200,
                ct: ct).ConfigureAwait(true);

            if (!result.Succeeded || result.Rows.Count == 0)
            {
                return state;
            }

            var cards = state.EffectiveCards.ToList();
            var scopes = state.EffectiveScopes.ToList();

            foreach (var row in result.Rows)
            {
                var rawId = ReadRowString(row, "id");
                if (string.IsNullOrWhiteSpace(rawId))
                {
                    continue;
                }

                var id = LinearKeys.NormalizeIssueKey(rawId);
                var milestone = ReadRowString(row, "milestoneSlug");
                var milestoneSlug = string.IsNullOrWhiteSpace(milestone) ? state.ActiveMilestoneSlug : milestone.Trim();
                var columnId = ScrumBoardColumns.MapFromGraphOrLinearStatus(ReadRowString(row, "status"));
                var rawPaths = ReadRowString(row, "ownedPathsCsv") ?? string.Empty;
                var paths = rawPaths.Length == 0
                    ? ["*"]
                    : NormalizeFencePaths(rawPaths.Split(['|', ','], StringSplitOptions.RemoveEmptyEntries));
                var slot = ReadRowInt(row, "workerSlot");
                if (slot <= 0) { slot = null; }

                if (!scopes.Any(s => string.Equals(s.Id, $"milestone:{milestoneSlug}", StringComparison.OrdinalIgnoreCase)))
                {
                    scopes.Add(new ScrumScopeOption($"milestone:{milestoneSlug}", $"Milestone · {milestoneSlug}", "milestone", milestoneSlug));
                }

                var existingIdx = cards.FindIndex(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
                if (existingIdx < 0)
                {
                    cards.Add(new ScrumStoryCard(
                        id,
                        id,
                        columnId,
                        milestoneSlug,
                        paths,
                        [],
                        WorkerSlot: slot,
                        Subtitle: $"Paths: {string.Join(", ", paths)}"));
                }
            }

            return state with
            {
                Scopes = [.. scopes],
                Cards = [.. cards],
            };
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogDebug(error, "Optional RelateGraph hydration skipped.");
            return state;
        }
    }

    public static async Task<string> SendToScrumMasterAsync(
        IBrain brain,
        INeuronContext context,
        ScrumBoardState state,
        string prompt,
        CancellationToken ct = default)
    {
        var trimmed = string.IsNullOrWhiteSpace(prompt) ? "Status?" : prompt.Trim();

        try
        {
            await brain.Publish(
                new ExperienceRequestRouted(
                    ConversationId.Parse("swe-scrum-master"),
                    EntryIds.Post($"scrum-{Guid.NewGuid():N}"[..16]),
                    "scrum-master",
                    trimmed),
                ct).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogDebug(error, "ExperienceRequestRouted publish to @scrum-master skipped.");
        }

        if (OptionalNeuron<IConversation>(brain, context, "conversations/swe-scrum-master") is { } conversation)
        {
            try
            {
                await conversation.PostUserMessage(trimmed, ct: ct).ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Log.LogDebug(error, "Optional IConversation.PostUserMessage skipped.");
            }
        }

        var health = state.ComputeFenceHealth();
        var scoped = state.ScopedCards();
        var queued = scoped.Count(c => c.ColumnId is ScrumBoardColumns.Queue or ScrumBoardColumns.Plan);
        var delivering = scoped.Count(c => c.ColumnId == ScrumBoardColumns.Deliver);
        var landed = scoped.Count(c => c.ColumnId is ScrumBoardColumns.LandQa or ScrumBoardColumns.Release);

        return $"@scrum-master acknowledged \"{trimmed}\" · milestone/{state.ActiveMilestoneSlug} " +
               $"(WIP {health.ActiveLanes}/{state.WipLimit}, Queued {queued}, Delivering {delivering}, Landed {landed}, " +
               $"Fence {(health.IsHealthy ? "Healthy" : $"{health.ConflictCount} conflict(s)")}).";
    }

    public static string[] NormalizeFencePaths(IEnumerable<string>? rawPaths)
    {
        if (rawPaths is null)
        {
            return ["*"];
        }

        var normalized = new List<string>();
        foreach (var raw in rawPaths)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var trimmed = raw.Trim().Replace('\\', '/').Trim('/');
            if (trimmed.Length == 0 || trimmed == "*")
            {
                return ["*"];
            }

            if (!DigitalBrain.Capabilities.Storage.Confinement.PathConfinement.TryNormalizeRelative(trimmed, out var clean))
            {
                return ["*"];
            }

            normalized.Add(clean);
        }

        return normalized.Count == 0
            ? ["*"]
            : [.. normalized.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    public static bool PathsOverlap(IReadOnlyList<string> pathsA, IReadOnlyList<string> pathsB)
    {
        var aList = pathsA.Count == 0 ? ["*"] : pathsA;
        var bList = pathsB.Count == 0 ? ["*"] : pathsB;

        foreach (var a in aList)
        {
            foreach (var b in bList)
            {
                if (a == "*" || b == "*"
                    || a.Equals(b, StringComparison.OrdinalIgnoreCase)
                    || a.StartsWith(b + "/", StringComparison.OrdinalIgnoreCase)
                    || b.StartsWith(a + "/", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string? ReadRowString(IReadOnlyDictionary<string, JsonElement> row, string key)
    {
        if (!row.TryGetValue(key, out var element) || element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        return element.ValueKind == JsonValueKind.String ? element.GetString() : element.ToString();
    }

    private static int? ReadRowInt(IReadOnlyDictionary<string, JsonElement> row, string key)
    {
        if (!row.TryGetValue(key, out var element) || element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var number))
        {
            return number;
        }

        return element.ValueKind == JsonValueKind.String
            && int.TryParse(element.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }
}
