using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.SoftwareEngineering.Contracts;
using Microsoft.Extensions.Logging;

namespace IntoChat.SoftwareEngineering;

/// <summary>Snapshot of one <c>@architect</c>-refined story tracked by the SWE Architect workbench.</summary>
public sealed record ArchitectRefinedStory(
    string IssueId,
    string MilestoneSlug,
    string[] OwnedPaths,
    string[] DependsOn,
    string SpecMarkdown,
    string FeatureSkeleton,
    string MermaidDiagram)
{
    public bool Equals(ArchitectRefinedStory? other)
        => other is not null
            && string.Equals(IssueId, other.IssueId, StringComparison.Ordinal)
            && string.Equals(MilestoneSlug, other.MilestoneSlug, StringComparison.Ordinal)
            && OwnedPaths.SequenceEqual(other.OwnedPaths, StringComparer.Ordinal)
            && DependsOn.SequenceEqual(other.DependsOn, StringComparer.Ordinal)
            && string.Equals(SpecMarkdown, other.SpecMarkdown, StringComparison.Ordinal)
            && string.Equals(FeatureSkeleton, other.FeatureSkeleton, StringComparison.Ordinal)
            && string.Equals(MermaidDiagram, other.MermaidDiagram, StringComparison.Ordinal);

    public override int GetHashCode()
        => HashCode.Combine(IssueId, MilestoneSlug, OwnedPaths.Length, DependsOn.Length, SpecMarkdown, FeatureSkeleton, MermaidDiagram);
}

/// <summary>One message in the 1:1 <c>@architect</c> workbench chat panel.</summary>
public sealed record ArchitectChatEntry(string Id, string Role, string Text);

/// <summary>Durable UI state for <c>app.swe-arch</c>.</summary>
public sealed record ArchitectWorkbenchState
{
    public const string DefaultMermaid = """
        flowchart LR
            AppHost["AppHost (.NET Aspire)"] --> Api["Api (REST + OTel)"]
            AppHost --> Web["Web (Frontend UI)"]
            Web --> Api
            Tests["Tests (Reqnroll BDD)"] --> Web
            Tests --> Api
        """;

    public const string DefaultSpecMarkdown = """
        # 5-Pillar Architecture Specification

        Invoke `@architect` or trigger `swe-arch.refine` on a story to generate:
        1. **Pillar 1:** Functional Requirements & Standing Owner Rules
        2. **Pillar 2:** Technical Design & Exclusive `OwnedPaths` Fence
        3. **Pillar 3:** Security & Trust Guardrails
        4. **Pillar 4:** Reqnroll BDD `.feature` Skeleton
        5. **Pillar 5:** Acceptance Criteria
        """;

    public const string DefaultFeatureSkeleton = """
        Feature: SWE Architecture Verification
          Scenario: Refined story enforces disjoint OwnedPaths and zero OTel error spans
            Given @architect has refined the story specification
            When parallel workers execute inside their OwnedPaths fence
            Then Reqnroll BDD specs pass with 0 OpenTelemetry error spans
        """;

    public string? ActiveIssueId { get; init; }
    public string MilestoneSlug { get; init; } = "swe-mvp";
    public string DevBoxId { get; init; } = SweExperienceDefaults.DefaultDevBoxKey;
    public string MermaidDiagram { get; init; } = DefaultMermaid;
    public string SpecMarkdown { get; init; } = DefaultSpecMarkdown;
    public string FeatureSkeleton { get; init; } = DefaultFeatureSkeleton;
    public string[] OwnedPaths { get; init; } = [];
    public string[] DependsOn { get; init; } = [];
    public string? SelectedNodeId { get; init; }
    public int GraphNodeCount { get; init; }
    public int GraphEdgeCount { get; init; }
    public bool DisjointFenceVerified { get; init; } = true;
    public ArchitectRefinedStory[] Stories { get; init; } = [];
    public ArchitectChatEntry[] ChatMessages { get; init; } = [];
    public string Status { get; init; } = "Ready for @architect 5-pillar refinement";

    public bool Equals(ArchitectWorkbenchState? other)
        => other is not null
            && string.Equals(ActiveIssueId, other.ActiveIssueId, StringComparison.Ordinal)
            && string.Equals(MilestoneSlug, other.MilestoneSlug, StringComparison.Ordinal)
            && string.Equals(DevBoxId, other.DevBoxId, StringComparison.Ordinal)
            && string.Equals(MermaidDiagram, other.MermaidDiagram, StringComparison.Ordinal)
            && string.Equals(SpecMarkdown, other.SpecMarkdown, StringComparison.Ordinal)
            && string.Equals(FeatureSkeleton, other.FeatureSkeleton, StringComparison.Ordinal)
            && OwnedPaths.SequenceEqual(other.OwnedPaths, StringComparer.Ordinal)
            && DependsOn.SequenceEqual(other.DependsOn, StringComparer.Ordinal)
            && string.Equals(SelectedNodeId, other.SelectedNodeId, StringComparison.Ordinal)
            && GraphNodeCount == other.GraphNodeCount
            && GraphEdgeCount == other.GraphEdgeCount
            && DisjointFenceVerified == other.DisjointFenceVerified
            && Stories.SequenceEqual(other.Stories)
            && ChatMessages.SequenceEqual(other.ChatMessages)
            && string.Equals(Status, other.Status, StringComparison.Ordinal);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(ActiveIssueId);
        hash.Add(MilestoneSlug);
        hash.Add(DevBoxId);
        hash.Add(MermaidDiagram);
        hash.Add(SpecMarkdown);
        hash.Add(FeatureSkeleton);
        hash.Add(OwnedPaths.Length);
        hash.Add(DependsOn.Length);
        hash.Add(SelectedNodeId);
        hash.Add(GraphNodeCount);
        hash.Add(GraphEdgeCount);
        hash.Add(DisjointFenceVerified);
        hash.Add(Stories.Length);
        hash.Add(ChatMessages.Length);
        hash.Add(Status);
        return hash.ToHashCode();
    }

    public ArchitectWorkbenchState WithRefined(IssueRefined refined, int nodeCount, int edgeCount)
    {
        ArgumentNullException.ThrowIfNull(refined);
        var ownedPaths = refined.OwnedPaths ?? [];
        var dependsOn = refined.DependsOn ?? [];
        var mermaid = string.IsNullOrWhiteSpace(refined.MermaidDiagram) ? MermaidDiagram : refined.MermaidDiagram;
        var spec = string.IsNullOrWhiteSpace(refined.SpecMarkdown) ? SpecMarkdown : refined.SpecMarkdown;
        var feature = string.IsNullOrWhiteSpace(refined.FeatureSkeleton) ? FeatureSkeleton : refined.FeatureSkeleton;
        var story = new ArchitectRefinedStory(
            refined.LinearIssueId,
            refined.MilestoneSlug ?? MilestoneSlug,
            ownedPaths,
            dependsOn,
            spec,
            feature,
            mermaid);

        var nextStories = Stories
            .Where(s => !string.Equals(s.IssueId, refined.LinearIssueId, StringComparison.OrdinalIgnoreCase))
            .Append(story)
            .ToArray();

        var disjoint = ArchitectSupport.AreFencesDisjoint(nextStories);
        return this with
        {
            ActiveIssueId = refined.LinearIssueId,
            MilestoneSlug = string.IsNullOrWhiteSpace(refined.MilestoneSlug) ? MilestoneSlug : refined.MilestoneSlug,
            DevBoxId = string.IsNullOrWhiteSpace(refined.DevBoxId) ? DevBoxId : refined.DevBoxId,
            MermaidDiagram = mermaid,
            SpecMarkdown = spec,
            FeatureSkeleton = feature,
            OwnedPaths = ownedPaths,
            DependsOn = dependsOn,
            SelectedNodeId = $"story:{refined.LinearIssueId}",
            GraphNodeCount = nodeCount,
            GraphEdgeCount = edgeCount,
            DisjointFenceVerified = disjoint,
            Stories = nextStories,
            Status = $"Refined {refined.LinearIssueId} ({ownedPaths.Length} fenced path(s)) · {nextStories.Length} story/stories",
        };
    }

    public ArchitectWorkbenchState SelectNode(string nodeId)
    {
        if (string.IsNullOrWhiteSpace(nodeId))
        {
            return this;
        }

        var trimmed = nodeId.Trim();
        var issueKey = trimmed.StartsWith("story:", StringComparison.OrdinalIgnoreCase)
            ? trimmed["story:".Length..]
            : trimmed;
        var match = Stories.FirstOrDefault(s => string.Equals(s.IssueId, issueKey, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            return this with
            {
                SelectedNodeId = trimmed,
                Status = $"Selected node `{trimmed}`",
            };
        }

        return this with
        {
            ActiveIssueId = match.IssueId,
            MilestoneSlug = match.MilestoneSlug,
            MermaidDiagram = match.MermaidDiagram,
            SpecMarkdown = match.SpecMarkdown,
            FeatureSkeleton = match.FeatureSkeleton,
            OwnedPaths = match.OwnedPaths,
            DependsOn = match.DependsOn,
            SelectedNodeId = trimmed,
            Status = $"Inspecting {match.IssueId} ({match.OwnedPaths.Length} owned path(s))",
        };
    }
}

/// <summary>
/// Cross-module twin helpers for <c>ArchitectWorkbenchScreen</c> so <c>Screens/ArchitectWorkbenchScreen.cs</c>
/// stays 100% compliant with <c>ComponentFacts.ScreenMayUse</c>.
/// </summary>
internal static class ArchitectSupport
{
    private static readonly ILogger Log = OsConsoleLog.For(typeof(ArchitectSupport));

    public static TContract? OptionalNeuron<TContract>(IBrain brain, INeuronContext context, string? key = null)
        where TContract : class
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(context);
        try
        {
            var type = DefaultNeuronTypeAttribute.Of(typeof(TContract));
            if (type is null || context.ClassOf(type) is null)
            {
                return null;
            }

            var resolvedKey = key ?? DefaultNeuronKeyAttribute.Of(typeof(TContract)) ?? "default";
            return brain.Get<TContract>(resolvedKey);
        }
        catch (InvalidOperationException error)
        {
            Log.LogDebug(error, "Optional neuron {Contract} unavailable in unattached context.", typeof(TContract).Name);
            return null;
        }
    }

    public static async Task<(int Nodes, int Edges)> RefreshGraphStatsAsync(
        IBrain brain,
        INeuronContext context,
        CancellationToken ct = default)
    {
        if (OptionalNeuron<ISweRelateGraphProxy>(brain, context, ISweRelateGraphProxy.DefaultKey) is not { } graph)
        {
            return (0, 0);
        }

        try
        {
            var snapshot = await graph.SnapshotAsync(maxNodes: 250, maxRelationships: 500, ct: ct).ConfigureAwait(true);
            if (snapshot.IsAvailable)
            {
                return (snapshot.Nodes.Count, snapshot.Relationships.Count);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogDebug(error, "RelateDB snapshot skipped.");
        }

        return (0, 0);
    }

    public static async Task SyncStandaloneCanvasAsync(
        IBrain brain,
        INeuronContext context,
        string mermaid,
        CancellationToken ct = default)
    {
        _ = ct;
        if (string.IsNullOrWhiteSpace(mermaid))
        {
            return;
        }

        if (OptionalNeuron<ISweCanvasMount>(brain, context, SweExperienceDefaults.StandaloneCanvasKey) is not { } canvas)
        {
            return;
        }

        try
        {
            await canvas.Dispatch(new Command(
                ".",
                "control.importMermaid",
                RuntimeProtocol.SerializeToElement(new ImportMermaid(mermaid), typeof(ImportMermaid)))).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogDebug(error, "Standalone SWE architecture canvas sync skipped.");
        }
    }

    public static Task RequestRefinementAsync(
        IBrain brain,
        string issueId,
        string devBoxId,
        string goal,
        string? milestoneSlug,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentException.ThrowIfNullOrWhiteSpace(issueId);
        return brain.Publish(
            new StoryRefinementRequested(
                LinearIssueId: issueId.Trim(),
                DevBoxId: string.IsNullOrWhiteSpace(devBoxId) ? SweExperienceDefaults.DefaultDevBoxKey : devBoxId.Trim(),
                Goal: string.IsNullOrWhiteSpace(goal) ? $"Refine architecture for {issueId}" : goal.Trim(),
                MilestoneSlug: milestoneSlug),
            ct).AsTask();
    }

    public static async Task<string> AskArchitectAsync(
        IBrain brain,
        INeuronContext context,
        string prompt,
        string? activeIssueId,
        string devBoxId,
        string milestoneSlug,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(brain);
        var cleanPrompt = prompt.Trim();

        try
        {
            await brain.Publish(
                new ExperienceRequestRouted(
                    ConversationId.New(),
                    new EntryId("e-" + Guid.NewGuid().ToString("N")),
                    "architect",
                    cleanPrompt),
                ct).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogDebug(error, "Failed to publish ExperienceRequestRouted for @architect.");
        }

        string ownerRules = string.Empty;
        if (OptionalNeuron<IMemory>(brain, context, IMemory.DefaultKey) is { } memory)
        {
            try
            {
                var pack = await memory.RecallPack(cleanPrompt, SweExperienceDefaults.MemoryScope, limit: 5).ConfigureAwait(true);
                ownerRules = string.Join("; ", pack.OwnerRules.Select(r => r.Body).Where(b => !string.IsNullOrWhiteSpace(b)));
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Log.LogDebug(error, "Memory recall skipped for @architect prompt.");
            }
        }

        if (OptionalNeuron<ILLM>(brain, context, ILLM.DefaultKey) is { } llm)
        {
            try
            {
                var system = $"You are @architect for {milestoneSlug} (active issue: {activeIssueId ?? "none"}, devbox: {devBoxId}). " +
                             $"Standing rules: {(string.IsNullOrWhiteSpace(ownerRules) ? "none" : ownerRules)}. " +
                             "Answer concisely with architectural boundaries, OwnedPaths fences, and dependency guidance.";
                var reply = await llm.Ask(cleanPrompt, system, cancellationToken: ct).ConfigureAwait(true);
                if (!string.IsNullOrWhiteSpace(reply))
                {
                    return reply.Trim();
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Log.LogDebug(error, "ILLM fallback triggered in @architect workbench chat.");
            }
        }

        return $"@architect routed your request for `{milestoneSlug}`" +
               (string.IsNullOrWhiteSpace(activeIssueId) ? string.Empty : $" (active story `{activeIssueId}`)") +
               $": \"{cleanPrompt}\".";
    }

    public static bool AreFencesDisjoint(IReadOnlyList<ArchitectRefinedStory> stories)
    {
        if (stories.Count <= 1)
        {
            return true;
        }

        for (var i = 0; i < stories.Count; i++)
        {
            for (var j = i + 1; j < stories.Count; j++)
            {
                foreach (var a in stories[i].OwnedPaths)
                {
                    var normA = NormalizePath(a);
                    foreach (var b in stories[j].OwnedPaths)
                    {
                        var normB = NormalizePath(b);
                        if (string.Equals(normA, normB, StringComparison.OrdinalIgnoreCase)
                            || IsDirectoryOverlap(normA, normB)
                            || IsDirectoryOverlap(normB, normA))
                        {
                            return false;
                        }
                    }
                }
            }
        }

        return true;
    }

    public static IReadOnlyList<TreeItem> BuildTreeItems(ArchitectWorkbenchState state)
    {
        var items = new List<TreeItem>
        {
            new("root:arch", $"Architecture · {state.MilestoneSlug}", ParentId: null, Icon: "compass", IsFolder: true),
            new("root:graph", $"RelateDB ({state.GraphNodeCount} nodes · {state.GraphEdgeCount} edges)", ParentId: null, Icon: "git-fork", IsFolder: true),
            new("graph:milestone", $"Milestone: {state.MilestoneSlug}", ParentId: "root:graph", Icon: "milestone", IsFolder: false),
        };

        foreach (var story in state.Stories)
        {
            var storyNodeId = $"story:{story.IssueId}";
            items.Add(new TreeItem(storyNodeId, $"{story.IssueId} ({story.OwnedPaths.Length} fence)", ParentId: "root:arch", Icon: "layers", IsFolder: true));
            foreach (var path in story.OwnedPaths)
            {
                items.Add(new TreeItem($"fence:{story.IssueId}:{path}", path, ParentId: storyNodeId, Icon: "folder-lock", IsFolder: false));
            }
        }

        return items;
    }

    public static ThreadMessage[] ToThreadMessages(IReadOnlyList<ArchitectChatEntry> entries)
        => [.. entries.Select(e => new ThreadMessage(e.Id, e.Role, e.Text))];

    private static string NormalizePath(string path)
        => (path ?? string.Empty).Replace('\\', '/').Trim().TrimStart('/');

    private static bool IsDirectoryOverlap(string parent, string child)
        => parent.EndsWith('/') && child.StartsWith(parent, StringComparison.OrdinalIgnoreCase);
}
