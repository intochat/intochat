using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Apps.Skills;

public static class SwarmOrchestratorSkill
{
    public const string SkillId = "intochat/swarm-orchestrator";
    public const string MentionRouterScriptId = "swarm/mention-router";
    public const string WorkRollupScriptId = "swarm/work-rollup";

    private static readonly Lazy<SkillBundle> Cached = new(Build);

    public static SkillBundle Bundle => Cached.Value;

    private static SkillBundle Build() => ShippedSkillBuilder.CreateDecisionSkill(new DecisionSkillSpec(
        SkillId,
        "Swarm Orchestrator",
        "Reactive IWork + ISwarmBoard multi-agent orchestration with @mention wake routing, parent work rollup, DependencyBlock auto-unblocking, and live Swarm UI.",
        "git-branch",
        "Orchestration",
        ["ai.work", "ai.swarm-board"],
        [],
        BuildZettels(),
        BuildScripts(),
        BuildFeatures(),
        1.0,
        0.5,
        1.0,
        ["app.swarm"]));

    private static GiExportedZettel[] BuildZettels() =>
    [
        new("zettel:swarm-mention-routing", "Route swarm board posts reactively via Brain.On<SwarmBoardPosted>: wake only @mentioned members (or @all for every non-author member) with zero polling.", KnotModality.StablePattern, "skill:intochat/swarm-orchestrator", ["knot:swarm", "knot:mention-router", "knot:reactive", "contract:ai.swarm-board"], 1.25f),
        new("zettel:swarm-work-rollup-unblock", "Roll child IWork progress into the swarm root WorkId via Brain.On<WorkChanged> and automatically call IWork.Unblock on DependencyBlock children once every UpstreamWorkId is Completed.", KnotModality.StablePattern, "skill:intochat/swarm-orchestrator", ["knot:swarm", "knot:work-rollup", "knot:dependency-block", "contract:ai.work"], 1.25f),
    ];

    private static ExperienceBehaviorScript[] BuildScripts() =>
    [
        new(MentionRouterScriptId, MentionRouterScript(), string.Empty),
        new(WorkRollupScriptId, WorkRollupScript(), string.Empty),
    ];

    private static ExperienceFeatureFile[] BuildFeatures() =>
    [
        new("swarm/swarm-orchestrator.feature", """
            Feature: Reactive IWork Swarm Orchestration
              As an IntoChat OS user
              I want swarm members to wake reactively on @mentions and child work to roll up automatically
              So that multi-agent execution runs with zero polling and deterministic dependency unblocking

              Scenario: Mention router wakes only targeted members
                Given a swarm board with waiting members "worker-a" and "worker-b"
                When "coordinator" posts "@worker-a implement board"
                Then "worker-a" transitions to "working"
                And "worker-b" remains "waiting"

              Scenario: Work rollup unblocks DependencyBlock children and completes root work
                Given a root work item with two child tasks where task-2 depends on task-1
                When task-1 completes
                Then task-2 is automatically unblocked
                And when task-2 completes the root work item completes
            """),
    ];

    private static string MentionRouterScript() => """
        using System;
        using System.Linq;
        using DigitalBrain;
        using IntoChat.OS.Modules.AI.Swarm;

        await foreach (var ev in Brain.On<SwarmBoardPosted>(ct: ct))
        {
            var posted = ev.Signal;
            if (posted.Post.Mentions.Length == 0) { continue; }
            var board = Brain.Get<ISwarmBoard>(posted.SwarmId);
            var snapshot = await board.Snapshot(ct);
            var wakeAll = posted.Post.Mentions.Any(static m => string.Equals(m, "all", StringComparison.OrdinalIgnoreCase));
            foreach (var member in snapshot.Members)
            {
                if (string.Equals(member.Name, posted.Post.Author, StringComparison.OrdinalIgnoreCase)) { continue; }
                var targeted = wakeAll || posted.Post.Mentions.Any(m => string.Equals(m, member.Name, StringComparison.OrdinalIgnoreCase));
                if (!targeted || string.Equals(member.State, "working", StringComparison.OrdinalIgnoreCase)) { continue; }
                await board.UpsertMember(member with { State = "working", LastSeq = Math.Max(member.LastSeq, posted.Post.Seq) }, ct);
            }
        }
        """;

    private static string WorkRollupScript() => """
        using System;
        using System.Linq;
        using DigitalBrain;
        using IntoChat.OS.Modules.AI.Memory;

        await foreach (var ev in Brain.On<WorkChanged>(ct: ct))
        {
            var changed = ev.Signal;
            var work = Brain.Get<IWork>();
            var allRuns = await work.List(ct);
            if (string.Equals(changed.Phase, "completed", StringComparison.OrdinalIgnoreCase))
            {
                var completedIds = allRuns.Where(static r => r.IsCompleted).Select(static r => r.WorkId).ToHashSet(StringComparer.Ordinal);
                foreach (var run in allRuns.Where(r => r.TypedPhase is WorkPhaseState.BlockedPhase { Reason: WorkBlockReason.DependencyBlock dep } && dep.UpstreamWorkIds.Length > 0 && dep.UpstreamWorkIds.All(completedIds.Contains)))
                {
                    await work.Unblock(run.WorkId, $"upstream-completed:{changed.WorkId}", ct);
                }
            }
            if (!changed.Owner.StartsWith("swarm:", StringComparison.OrdinalIgnoreCase)) { continue; }
            var rootWorkId = changed.Owner["swarm:".Length..];
            var root = allRuns.FirstOrDefault(r => string.Equals(r.WorkId, rootWorkId, StringComparison.Ordinal));
            if (root is null || root.IsTerminal) { continue; }
            var children = allRuns.Where(r => string.Equals(r.Owner, changed.Owner, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (children.Length == 0) { continue; }
            if (children.FirstOrDefault(static c => string.Equals(c.Phase, "failed", StringComparison.OrdinalIgnoreCase)) is { } failed)
            {
                await work.Fail(root.WorkId, failed.Error ?? $"Child work '{failed.WorkId}' failed.", ct);
                continue;
            }
            var completedCount = children.Count(static c => c.IsCompleted);
            await work.Advance(root.WorkId, completedCount, completedCount, ct);
            if (completedCount >= children.Length && children.Length >= root.Total) { await work.Complete(root.WorkId, ct); }
        }
        """;
}
