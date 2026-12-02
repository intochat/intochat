using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DigitalBrain;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Modules.Linear.Signals;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.SoftwareEngineering.Contracts;

namespace IntoChat.SoftwareEngineering.Scripts;

/// <summary>
/// <c>@scrum-master</c> behavior script (<c>swe/scrum-master</c>): coordinates milestone integration
/// branches, RelateDB dependency unblocking, zero-overlap parallel WIP scheduling, and milestone
/// release readiness.
/// </summary>
public sealed class SweScrumMasterBehavior : IBehaviorScript
{
    private readonly Dictionary<string, TrackedStory> _stories = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _milestoneRevisions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _emittedReleaseRevisions = new(StringComparer.OrdinalIgnoreCase);
    private long _nextOrder;

    public async Task RunAsync(IBrain brain, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(brain);

        await foreach (var ev in brain.On([typeof(IssueRefined), typeof(LinearIssueTransitioned), typeof(StoryPrOpened)], ct: ct))
        {
            switch (ev.Signal)
            {
                case IssueRefined refined:
                    await HandleIssueRefinedAsync(brain, refined, ct);
                    break;

                case StoryPrOpened pr:
                    await HandleStoryPrOpenedAsync(brain, pr, ct);
                    break;

                case LinearIssueTransitioned transitioned:
                    await HandleLinearIssueTransitionedAsync(brain, transitioned, ct);
                    break;
            }
        }
    }

    private async Task HandleIssueRefinedAsync(IBrain brain, IssueRefined refined, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(refined.LinearIssueId))
        {
            return;
        }

        var issueId = LinearKeys.NormalizeIssueKey(refined.LinearIssueId);
        var milestoneSlug = NormalizeMilestoneSlug(refined.MilestoneSlug);
        var milestoneBranch = $"milestone/{milestoneSlug}";
        var devBoxId = DevBoxKeyCodec.NormalizeDevBoxKey(refined.DevBoxId);
        var ownedPaths = NormalizeFencePaths(refined.OwnedPaths);
        var dependsOn = NormalizeIssueIds(refined.DependsOn);

        await EnsureMilestoneBranchAsync(brain, devBoxId, milestoneBranch, ct);

        if (_stories.TryGetValue(issueId, out var existing))
        {
            existing.MilestoneSlug = milestoneSlug;
            existing.DevBoxId = devBoxId;
            existing.OwnedPaths = ownedPaths;
            existing.DependsOn = dependsOn;
            existing.SpecSummary = string.IsNullOrWhiteSpace(refined.SpecMarkdown)
                ? existing.SpecSummary
                : refined.SpecMarkdown.Trim();

            if (!IsActiveStatus(existing.Status) && !IsLandedStatus(existing.Status))
            {
                existing.Status = "Todo";
                existing.WorkerSlot = null;
            }
        }
        else
        {
            _stories[issueId] = new TrackedStory
            {
                IssueId = issueId,
                MilestoneSlug = milestoneSlug,
                DevBoxId = devBoxId,
                Status = "Todo",
                OwnedPaths = ownedPaths,
                DependsOn = dependsOn,
                SpecSummary = string.IsNullOrWhiteSpace(refined.SpecMarkdown) ? null : refined.SpecMarkdown.Trim(),
                Order = ++_nextOrder,
            };
        }

        TouchMilestoneRevision(milestoneSlug);
        await SyncRefinedToGraphAsync(brain, _stories[issueId], milestoneBranch, ct);
        await ScheduleMilestoneAsync(brain, milestoneSlug, ct);
    }

    private async Task HandleStoryPrOpenedAsync(IBrain brain, StoryPrOpened pr, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(pr.LinearIssueId))
        {
            return;
        }

        var issueId = LinearKeys.NormalizeIssueKey(pr.LinearIssueId);
        var tracked = _stories.GetValueOrDefault(issueId);
        var milestoneSlug = tracked?.MilestoneSlug
            ?? ExtractMilestoneSlugFromBranch(pr.MilestoneBranch);
        var devBoxId = DevBoxKeyCodec.NormalizeDevBoxKey(pr.DevBoxId ?? tracked?.DevBoxId);

        if (tracked is not null)
        {
            tracked.Status = "In Review";
            tracked.WorkerSlot = null;
            tracked.DevBoxId = devBoxId;
        }
        else
        {
            tracked = new TrackedStory
            {
                IssueId = issueId,
                MilestoneSlug = milestoneSlug,
                DevBoxId = devBoxId,
                Status = "In Review",
                OwnedPaths = ["*"],
                DependsOn = [],
                Order = ++_nextOrder,
            };
            _stories[issueId] = tracked;
        }

        TouchMilestoneRevision(milestoneSlug);

        try
        {
            var linearIssue = brain.Get<ILinearIssue>(issueId);
            await linearIssue.Transition("In Review", ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceInformation(ex.Message);
        }

        await SyncLandedToGraphAsync(brain, tracked, pr, ct);
        await ScheduleMilestoneAsync(brain, milestoneSlug, ct);
        await CheckMilestoneCompletionAsync(brain, milestoneSlug, devBoxId, ct);
    }

    private async Task HandleLinearIssueTransitionedAsync(IBrain brain, LinearIssueTransitioned transitioned, CancellationToken ct)
    {
        var rawId = !string.IsNullOrWhiteSpace(transitioned.Identifier)
            ? transitioned.Identifier
            : transitioned.IssueId;
        if (string.IsNullOrWhiteSpace(rawId))
        {
            return;
        }

        var issueId = LinearKeys.NormalizeIssueKey(rawId);
        var incomingStatus = string.IsNullOrWhiteSpace(transitioned.ToStatus)
            ? "Todo"
            : transitioned.ToStatus.Trim();

        var tracked = _stories.GetValueOrDefault(issueId);
        if (tracked is null)
        {
            var milestoneSlug = NormalizeMilestoneSlug(transitioned.Milestone);
            tracked = new TrackedStory
            {
                IssueId = issueId,
                MilestoneSlug = milestoneSlug,
                DevBoxId = SweExperienceDefaults.DefaultDevBoxKey,
                Status = incomingStatus,
                OwnedPaths = ["*"],
                DependsOn = [],
                Order = ++_nextOrder,
            };
            _stories[issueId] = tracked;
            TouchMilestoneRevision(milestoneSlug);
        }
        else
        {
            var normalizedIncoming = NormalizeStatusCategory(incomingStatus);
            var normalizedCurrent = NormalizeStatusCategory(tracked.Status);
            if (string.Equals(normalizedIncoming, normalizedCurrent, StringComparison.OrdinalIgnoreCase))
            {
                // Ignore self-triggered transitions (e.g., our own Assigned to Agent / In Review calls).
                return;
            }

            if (IsLandedStatus(incomingStatus))
            {
                tracked.Status = incomingStatus;
                tracked.WorkerSlot = null;
            }
            else if (IsBlockedStatus(incomingStatus))
            {
                tracked.Status = "Blocked";
                tracked.WorkerSlot = null;
            }
            else if (IsTodoStatus(incomingStatus))
            {
                tracked.Status = "Todo";
                tracked.WorkerSlot = null;
            }
            else
            {
                tracked.Status = incomingStatus;
            }

            TouchMilestoneRevision(tracked.MilestoneSlug);
        }

        await SyncStatusToGraphAsync(brain, tracked, ct);

        if (IsTodoStatus(incomingStatus) || IsBlockedStatus(incomingStatus) || IsLandedStatus(incomingStatus))
        {
            await ScheduleMilestoneAsync(brain, tracked.MilestoneSlug, ct);
        }

        if (IsLandedStatus(incomingStatus))
        {
            await CheckMilestoneCompletionAsync(brain, tracked.MilestoneSlug, tracked.DevBoxId, ct);
        }
    }

    private async Task EnsureMilestoneBranchAsync(IBrain brain, string devBoxId, string milestoneBranch, CancellationToken ct)
    {
        try
        {
            var devBox = brain.Get<IDevBox>(devBoxId);
            var info = await devBox.EnsureReady(ct: ct);
            if (info.Worktrees is { Length: > 0 } worktrees
                && worktrees.Any(w => string.Equals(w.BranchName, milestoneBranch, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            try
            {
                await devBox.GitInit("main", ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && IsBenignGitSetupError(ex))
            {
                System.Diagnostics.Trace.TraceInformation(ex.Message);
            }

            try
            {
                await devBox.ForkWorktree(milestoneBranch, "main", ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && IsBenignGitSetupError(ex))
            {
                System.Diagnostics.Trace.TraceInformation(ex.Message);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceInformation(ex.Message);
        }
    }

    private async Task SyncRefinedToGraphAsync(IBrain brain, TrackedStory story, string milestoneBranch, CancellationToken ct)
    {
        try
        {
            var graph = brain.Get<IRelateGraph>(IRelateGraph.DefaultKey);
            await graph.UpsertNodeAsync(
                "Milestone",
                "slug",
                story.MilestoneSlug,
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["branch"] = milestoneBranch,
                    ["devBoxId"] = story.DevBoxId,
                },
                ct);

            await graph.UpsertNodeAsync(
                "Story",
                "id",
                story.IssueId,
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["milestoneSlug"] = story.MilestoneSlug,
                    ["devBoxId"] = story.DevBoxId,
                    ["status"] = story.Status,
                    ["ownedPathsCsv"] = string.Join('|', story.OwnedPaths),
                    ["workerSlot"] = story.WorkerSlot ?? 0,
                },
                ct);

            await graph.UpsertRelationshipAsync(
                "Milestone",
                "slug",
                story.MilestoneSlug,
                "CONTAINS",
                "Story",
                "id",
                story.IssueId,
                ct: ct);

            foreach (var depId in story.DependsOn)
            {
                await graph.UpsertRelationshipAsync(
                    "Story",
                    "id",
                    story.IssueId,
                    "DEPENDS_ON",
                    "Story",
                    "id",
                    depId,
                    ct: ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceInformation(ex.Message);
        }
    }

    private async Task SyncLandedToGraphAsync(IBrain brain, TrackedStory story, StoryPrOpened pr, CancellationToken ct)
    {
        try
        {
            var graph = brain.Get<IRelateGraph>(IRelateGraph.DefaultKey);
            await graph.UpsertNodeAsync(
                "Story",
                "id",
                story.IssueId,
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["milestoneSlug"] = story.MilestoneSlug,
                    ["devBoxId"] = story.DevBoxId,
                    ["status"] = "Built",
                    ["workerSlot"] = 0,
                    ["branchName"] = pr.BranchName ?? string.Empty,
                    ["headSha"] = pr.HeadSha ?? string.Empty,
                },
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceInformation(ex.Message);
        }
    }

    private async Task SyncStatusToGraphAsync(IBrain brain, TrackedStory story, CancellationToken ct)
    {
        try
        {
            var graph = brain.Get<IRelateGraph>(IRelateGraph.DefaultKey);
            var graphStatus = IsLandedStatus(story.Status) ? "Built" : story.Status;
            await graph.UpsertNodeAsync(
                "Story",
                "id",
                story.IssueId,
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["milestoneSlug"] = story.MilestoneSlug,
                    ["devBoxId"] = story.DevBoxId,
                    ["status"] = graphStatus,
                    ["workerSlot"] = story.WorkerSlot ?? 0,
                },
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceInformation(ex.Message);
        }
    }

    private async Task ScheduleMilestoneAsync(IBrain brain, string milestoneSlug, CancellationToken ct)
    {
        var snapshot = await LoadMilestoneStoriesAsync(brain, milestoneSlug, ct);
        if (snapshot.Count == 0)
        {
            return;
        }

        var statusById = snapshot.ToDictionary(s => s.IssueId, s => s.Status, StringComparer.OrdinalIgnoreCase);

        var usedSlots = new HashSet<int>();
        var activeFences = new List<string[]>();
        foreach (var story in snapshot)
        {
            if (IsActiveStatus(story.Status))
            {
                if (story.WorkerSlot is > 0 and <= SweExperienceDefaults.DefaultMaxParallelWorkers)
                {
                    usedSlots.Add(story.WorkerSlot.Value);
                }

                activeFences.Add(story.OwnedPaths);
            }
        }

        if (usedSlots.Count >= SweExperienceDefaults.DefaultMaxParallelWorkers)
        {
            return;
        }

        var candidates = snapshot
            .Where(s => IsTodoStatus(s.Status))
            .OrderBy(s => s.Order)
            .ThenBy(s => s.IssueId, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        foreach (var candidate in candidates)
        {
            var slot = NextFreeSlot(usedSlots);
            if (slot is null)
            {
                break;
            }

            if (!AreBlockersLanded(candidate, statusById))
            {
                continue;
            }

            var candidatePaths = NormalizeFencePaths(candidate.OwnedPaths);
            if (activeFences.Any(active => PathsOverlap(candidatePaths, active)))
            {
                continue;
            }

            usedSlots.Add(slot.Value);
            activeFences.Add(candidatePaths);

            candidate.Status = "Assigned to Agent";
            candidate.WorkerSlot = slot.Value;
            if (_stories.TryGetValue(candidate.IssueId, out var local))
            {
                local.Status = "Assigned to Agent";
                local.WorkerSlot = slot.Value;
            }
            TouchMilestoneRevision(milestoneSlug);

            try
            {
                var linearIssue = brain.Get<ILinearIssue>(candidate.IssueId);
                await linearIssue.Transition("Assigned to Agent", ct);
                await linearIssue.Assign("@developer", ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                System.Diagnostics.Trace.TraceInformation(ex.Message);
            }

            await SyncStatusToGraphAsync(brain, candidate, ct);

            await brain.Publish(
                new IssueDispatchedToDev(
                    candidate.IssueId,
                    $"milestone/{milestoneSlug}",
                    candidate.DevBoxId,
                    candidatePaths,
                    slot.Value,
                    milestoneSlug,
                    candidate.SpecSummary),
                ct);
        }
    }

    private async Task CheckMilestoneCompletionAsync(IBrain brain, string milestoneSlug, string devBoxId, CancellationToken ct)
    {
        var snapshot = await LoadMilestoneStoriesAsync(brain, milestoneSlug, ct);
        if (snapshot.Count == 0)
        {
            return;
        }

        var hasRemaining = snapshot.Any(s => !IsLandedStatus(s.Status));
        if (hasRemaining)
        {
            return;
        }

        var currentRevision = _milestoneRevisions.GetValueOrDefault(milestoneSlug, 0);
        if (_emittedReleaseRevisions.TryGetValue(milestoneSlug, out var lastEmitted) && lastEmitted == currentRevision)
        {
            return;
        }

        _emittedReleaseRevisions[milestoneSlug] = currentRevision;
        var issueIds = snapshot
            .Select(s => s.IssueId)
            .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        await brain.Publish(
            new MilestoneReadyForRelease(
                milestoneSlug,
                $"milestone/{milestoneSlug}",
                devBoxId,
                issueIds),
            ct);
    }

    private async Task<List<TrackedStory>> LoadMilestoneStoriesAsync(IBrain brain, string milestoneSlug, CancellationToken ct)
    {
        var merged = new Dictionary<string, TrackedStory>(StringComparer.OrdinalIgnoreCase);

        foreach (var story in _stories.Values)
        {
            if (string.Equals(story.MilestoneSlug, milestoneSlug, StringComparison.OrdinalIgnoreCase))
            {
                merged[story.IssueId] = CloneStory(story);
            }
        }

        try
        {
            var graph = brain.Get<IRelateGraph>(IRelateGraph.DefaultKey);
            var queryResult = await graph.QueryRead(
                "MATCH (s:Story {milestoneSlug: $milestone}) " +
                "OPTIONAL MATCH (s)-[:DEPENDS_ON]->(b:Story) " +
                "RETURN s.id AS id, s.status AS status, s.devBoxId AS devBoxId, s.ownedPathsCsv AS ownedPathsCsv, s.workerSlot AS workerSlot, b.id AS blockerId",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["milestone"] = milestoneSlug },
                maxRows: 500,
                ct: ct);

            if (queryResult.Succeeded)
            {
                var graphDeps = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
                foreach (var row in queryResult.Rows)
                {
                    var rawId = row.GetValueOrDefault("id")?.ToString();
                    if (string.IsNullOrWhiteSpace(rawId))
                    {
                        continue;
                    }

                    var id = LinearKeys.NormalizeIssueKey(rawId);
                    var blockerId = row.GetValueOrDefault("blockerId")?.ToString();
                    if (!string.IsNullOrWhiteSpace(blockerId))
                    {
                        if (!graphDeps.TryGetValue(id, out var deps))
                        {
                            deps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            graphDeps[id] = deps;
                        }
                        deps.Add(LinearKeys.NormalizeIssueKey(blockerId));
                    }

                    if (!merged.TryGetValue(id, out var story))
                    {
                        var rawPaths = row.GetValueOrDefault("ownedPathsCsv")?.ToString() ?? string.Empty;
                        var parsedPaths = rawPaths.Length == 0
                            ? ["*"]
                            : NormalizeFencePaths(rawPaths.Split(['|', ','], StringSplitOptions.RemoveEmptyEntries));
                        var slotObj = row.GetValueOrDefault("workerSlot");
                        var slotInt = slotObj is long l
                            ? (int)l
                            : slotObj is int i
                                ? i
                                : int.TryParse(slotObj?.ToString(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsedSlot)
                                    ? parsedSlot
                                    : 0;

                        story = new TrackedStory
                        {
                            IssueId = id,
                            MilestoneSlug = milestoneSlug,
                            DevBoxId = DevBoxKeyCodec.NormalizeDevBoxKey(row.GetValueOrDefault("devBoxId")?.ToString()),
                            Status = row.GetValueOrDefault("status")?.ToString() ?? "Todo",
                            OwnedPaths = parsedPaths,
                            DependsOn = [],
                            WorkerSlot = slotInt > 0 ? slotInt : null,
                            Order = ++_nextOrder,
                        };
                        merged[id] = story;
                    }
                    else
                    {
                        // Trust graph status if it is already landed/built while local state was behind.
                        var graphStatus = row.GetValueOrDefault("status")?.ToString();
                        if (!string.IsNullOrWhiteSpace(graphStatus) && IsLandedStatus(graphStatus) && !IsLandedStatus(story.Status))
                        {
                            story.Status = graphStatus;
                            story.WorkerSlot = null;
                        }
                    }
                }

                foreach (var (id, deps) in graphDeps)
                {
                    if (merged.TryGetValue(id, out var story))
                    {
                        story.DependsOn = [.. story.DependsOn.Concat(deps).Distinct(StringComparer.OrdinalIgnoreCase)];
                    }
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceInformation(ex.Message);
        }

        return [.. merged.Values];
    }

    private void TouchMilestoneRevision(string milestoneSlug)
    {
        _milestoneRevisions[milestoneSlug] = _milestoneRevisions.GetValueOrDefault(milestoneSlug, 0) + 1;
    }

    private static int? NextFreeSlot(HashSet<int> usedSlots)
    {
        for (var slot = 1; slot <= SweExperienceDefaults.DefaultMaxParallelWorkers; slot++)
        {
            if (!usedSlots.Contains(slot))
            {
                return slot;
            }
        }

        return null;
    }

    private static bool AreBlockersLanded(TrackedStory story, IReadOnlyDictionary<string, string> statusById)
    {
        foreach (var blockerId in story.DependsOn)
        {
            if (!statusById.TryGetValue(blockerId, out var blockerStatus))
            {
                return false;
            }

            if (!IsLandedStatus(blockerStatus))
            {
                return false;
            }
        }

        return true;
    }

    private static string[] NormalizeFencePaths(IEnumerable<string>? rawPaths)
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

    private static bool PathsOverlap(IReadOnlyList<string> pathsA, IReadOnlyList<string> pathsB)
    {
        var aList = pathsA.Count == 0 ? ["*"] : pathsA;
        var bList = pathsB.Count == 0 ? ["*"] : pathsB;

        foreach (var a in aList)
        {
            foreach (var b in bList)
            {
                if (SinglePathOverlaps(a, b))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool SinglePathOverlaps(string a, string b)
    {
        if (a == "*" || b == "*")
        {
            return true;
        }

        return a.Equals(b, StringComparison.OrdinalIgnoreCase)
            || a.StartsWith(b + "/", StringComparison.OrdinalIgnoreCase)
            || b.StartsWith(a + "/", StringComparison.OrdinalIgnoreCase);
    }

    private static string[] NormalizeIssueIds(IEnumerable<string>? rawIds)
    {
        if (rawIds is null)
        {
            return [];
        }

        return [.. rawIds
            .Where(static id => !string.IsNullOrWhiteSpace(id))
            .Select(static id => LinearKeys.NormalizeIssueKey(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static string NormalizeMilestoneSlug(string? slug)
    {
        if (string.IsNullOrWhiteSpace(slug))
        {
            return "default";
        }

        var clean = slug.Trim().Replace('\\', '/').Trim('/');
        if (clean.StartsWith("milestone/", StringComparison.OrdinalIgnoreCase))
        {
            clean = clean["milestone/".Length..].Trim('/');
        }

        return clean.Length == 0 ? "default" : clean;
    }

    private static string ExtractMilestoneSlugFromBranch(string? branch)
    {
        if (string.IsNullOrWhiteSpace(branch))
        {
            return "default";
        }

        var clean = branch.Trim().Replace('\\', '/').Trim('/');
        return clean.StartsWith("milestone/", StringComparison.OrdinalIgnoreCase)
            ? NormalizeMilestoneSlug(clean["milestone/".Length..])
            : NormalizeMilestoneSlug(clean);
    }

    private static bool IsLandedStatus(string? status) => status?.Trim().ToLowerInvariant() switch
    {
        "built" or "in review" or "land / qa" or "done" or "completed" => true,
        _ => false,
    };

    private static bool IsActiveStatus(string? status) => status?.Trim().ToLowerInvariant() switch
    {
        "assigned to agent" or "in progress" => true,
        _ => false,
    };

    private static bool IsTodoStatus(string? status) => status?.Trim().ToLowerInvariant() switch
    {
        "todo" or "ready" or "queue" or "queued" => true,
        _ => false,
    };

    private static bool IsBlockedStatus(string? status) => status?.Trim().ToLowerInvariant() switch
    {
        "blocked" => true,
        _ => false,
    };

    private static string NormalizeStatusCategory(string? status)
    {
        if (IsLandedStatus(status)) { return "landed"; }
        if (IsActiveStatus(status)) { return "active"; }
        if (IsTodoStatus(status)) { return "todo"; }
        if (IsBlockedStatus(status)) { return "blocked"; }
        return status?.Trim().ToLowerInvariant() ?? string.Empty;
    }

    private static bool IsBenignGitSetupError(Exception ex)
    {
        var msg = ex.Message ?? string.Empty;
        return msg.Contains("already exists", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("already checked out", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("already used by", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("not a valid object name", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("invalid reference", StringComparison.OrdinalIgnoreCase);
    }

    private static TrackedStory CloneStory(TrackedStory source) => new()
    {
        IssueId = source.IssueId,
        MilestoneSlug = source.MilestoneSlug,
        DevBoxId = source.DevBoxId,
        Status = source.Status,
        OwnedPaths = source.OwnedPaths,
        DependsOn = source.DependsOn,
        WorkerSlot = source.WorkerSlot,
        SpecSummary = source.SpecSummary,
        Order = source.Order,
    };

    private sealed class TrackedStory
    {
        public required string IssueId { get; init; }
        public required string MilestoneSlug { get; set; }
        public required string DevBoxId { get; set; }
        public string Status { get; set; } = "Todo";
        public string[] OwnedPaths { get; set; } = ["*"];
        public string[] DependsOn { get; set; } = [];
        public int? WorkerSlot { get; set; }
        public string? SpecSummary { get; set; }
        public long Order { get; init; }
    }
}
