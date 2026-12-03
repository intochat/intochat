/*
# SWE Architect Workbench
Role: Operator
Shipped: true
Operations: open, refine, import-mermaid, select-node, ask-architect

Interactive Software Engineering Architect workbench (`app.swe-arch`) projecting refined stories,
OwnedPaths fences, live Markdraw canvas, 5-Pillar specifications, and 1:1 @architect chat.
*/
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Host.Apps;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using IntoChat.SoftwareEngineering.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.SoftwareEngineering.Screens;

[Signal("swe-arch.open")]
public sealed record SweArchOpen(string? IssueId = null, string? MilestoneSlug = null, string? DevBoxId = null) : Signal;

[Signal("swe-arch.refine")]
public sealed record SweArchRefine(string? IssueId = null, string? Goal = null, string? MilestoneSlug = null, string? DevBoxId = null) : Signal;

[Signal("swe-arch.import-mermaid")]
public sealed record SweArchImportMermaid(string? MermaidSource = null, string? IssueId = null) : Signal;

[Signal("swe-arch.select-node")]
public sealed record SweArchSelectNode(string? NodeId = null) : Signal;

[Signal("swe-arch.ask-architect")]
public sealed record SweArchAskArchitect(string? Prompt = null, string? IssueId = null) : Signal;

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

/// <summary>Durable UI projection state for <c>app.swe-arch</c>.</summary>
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
        hash.Add(DisjointFenceVerified);
        hash.Add(Stories.Length);
        hash.Add(ChatMessages.Length);
        hash.Add(Status);
        return hash.ToHashCode();
    }

    public ArchitectWorkbenchState WithRefined(IssueRefined refined)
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
            DisjointFenceVerified = AreFencesDisjoint(nextStories),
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
            return this with { SelectedNodeId = trimmed, Status = $"Selected node `{trimmed}`" };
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

    private static bool AreFencesDisjoint(IReadOnlyList<ArchitectRefinedStory> stories)
    {
        for (var i = 0; i < stories.Count; i++)
        {
            for (var j = i + 1; j < stories.Count; j++)
            {
                foreach (var a in stories[i].OwnedPaths)
                {
                    var normA = a.Replace('\\', '/').Trim().TrimStart('/');
                    foreach (var b in stories[j].OwnedPaths)
                    {
                        var normB = b.Replace('\\', '/').Trim().TrimStart('/');
                        if (string.Equals(normA, normB, StringComparison.OrdinalIgnoreCase)
                            || (normA.EndsWith('/') && normB.StartsWith(normA, StringComparison.OrdinalIgnoreCase))
                            || (normB.EndsWith('/') && normA.StartsWith(normB, StringComparison.OrdinalIgnoreCase)))
                        {
                            return false;
                        }
                    }
                }
            }
        }

        return true;
    }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ArchitectWorkbenchState))]
[JsonSerializable(typeof(SweArchOpen))]
[JsonSerializable(typeof(SweArchRefine))]
[JsonSerializable(typeof(SweArchImportMermaid))]
[JsonSerializable(typeof(SweArchSelectNode))]
[JsonSerializable(typeof(SweArchAskArchitect))]
public sealed partial class ArchitectWorkbenchJsonContext : JsonSerializerContext;

[Neuron("app.swe-arch")]
[Screen("app.swe-arch", Title = "SWE Architect", Icon = "compass", Category = "Engineering", Launch = AppLaunch.Maximized)]
[Reacts(typeof(object), typeof(IssueRefined))]
public sealed class ArchitectWorkbenchScreen : AggregateScreen<ArchitectWorkbenchState>
{
    public const string AppName = SweExperienceDefaults.ArchitectAppKey;
    public const string TreeChildKey = "arch-tree";
    public const string CanvasChildKey = "arch-canvas";
    public const string ChatChildKey = "arch-chat";

    private readonly ILogger<ArchitectWorkbenchScreen>? _logger;

    static ArchitectWorkbenchScreen()
    {
        RuntimeProtocol.Register(ArchitectWorkbenchJsonContext.Default);
    }

    public ArchitectWorkbenchScreen() : this(null) { }

    [ActivatorUtilitiesConstructor]
    public ArchitectWorkbenchScreen(ILogger<ArchitectWorkbenchScreen>? logger = null)
    {
        _logger = logger;
    }

    public static AppBundle Bundle => AppBundle.FromScreen<ArchitectWorkbenchScreen>(
        AppName,
        "1.0.0",
        description: "Software Engineering Architect workbench with Markdraw diagramming, dependency tree, 5-Pillar specs, and @architect chat.",
        operations:
        [
            new("open", "Open the SWE Architect workbench for an issue or milestone."),
            new("refine", "Dispatch a story to @architect for 5-Pillar refinement and disjoint OwnedPaths fencing."),
            new("import-mermaid", "Import a Mermaid flowchart architecture diagram onto the live Markdraw canvas."),
            new("select-node", "Select an architecture component or fenced OwnedPaths story node."),
            new("ask-architect", "Ask @architect a question or request an architectural adjustment in the 1:1 thread."),
        ],
        toolbar:
        [
            new("open", Icon: "compass", Label: "Open Workbench"),
            new("import-mermaid", Icon: "git-branch", Label: "Sync Diagram"),
        ]);

    public new ArchitectWorkbenchState State => base.State;

    public View Render() => PreviewView(State);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        AppActivationScope.Notify(this);
        await base.OnActivate(cancellationToken);

        await TryOptionalChildAsync(async () =>
        {
            if (Context.ClassOf("control.tree") is not null)
            {
                await FollowChild<ISweTreeMount, SelectionChanged>(TreeChildKey);
            }
            if (Context.ClassOf("control.canvas") is not null)
            {
                await FollowChild<ISweCanvasMount, SelectionChanged>(CanvasChildKey);
                await FollowChild<ISweCanvasMount, CanvasSceneImported>(CanvasChildKey);
            }
            if (Context.ClassOf("control.chatThread") is not null)
            {
                await FollowChild<ISweChatThreadMount, Submitted>(ChatChildKey);
            }
        });
    }

    [On]
    public async Task Open(SweArchOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var next = State with
        {
            ActiveIssueId = string.IsNullOrWhiteSpace(request.IssueId) ? State.ActiveIssueId : request.IssueId.Trim(),
            MilestoneSlug = string.IsNullOrWhiteSpace(request.MilestoneSlug) ? State.MilestoneSlug : request.MilestoneSlug.Trim(),
            DevBoxId = string.IsNullOrWhiteSpace(request.DevBoxId) ? State.DevBoxId : request.DevBoxId.Trim(),
            Status = string.IsNullOrWhiteSpace(request.IssueId)
                ? $"Opened SWE Architect ({State.Stories.Length} refined story/stories)"
                : $"Opened SWE Architect for {request.IssueId.Trim()}",
        };
        await Show(next);
        await SyncCanvasMermaidAsync(next.MermaidDiagram);
    }

    [On]
    public async Task Refine(SweArchRefine request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.IssueId))
        {
            await Show(State);
            return;
        }

        var issueId = request.IssueId.Trim();
        var devBoxId = string.IsNullOrWhiteSpace(request.DevBoxId) ? State.DevBoxId : request.DevBoxId.Trim();
        var milestone = string.IsNullOrWhiteSpace(request.MilestoneSlug) ? State.MilestoneSlug : request.MilestoneSlug.Trim();
        var goal = string.IsNullOrWhiteSpace(request.Goal) ? $"Refine 5-pillar architecture for {issueId}" : request.Goal.Trim();

        _ = ct;
        await Publish(new StoryRefinementRequested(issueId, devBoxId, goal, milestone));
        await Show(State with
        {
            ActiveIssueId = issueId,
            MilestoneSlug = milestone,
            DevBoxId = devBoxId,
            Status = $"Dispatched {issueId} to @architect for 5-pillar refinement",
        });
    }

    [On]
    public async Task ImportMermaid(SweArchImportMermaid request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.MermaidSource))
        {
            await Show(State);
            return;
        }

        var mermaid = request.MermaidSource.Trim();
        var next = State with
        {
            ActiveIssueId = string.IsNullOrWhiteSpace(request.IssueId) ? State.ActiveIssueId : request.IssueId.Trim(),
            MermaidDiagram = mermaid,
            Status = "Synchronized Mermaid architecture diagram to Markdraw canvas",
        };
        await Show(next);
        await SyncCanvasMermaidAsync(mermaid);
    }

    [On]
    public Task SelectNode(SweArchSelectNode request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State.SelectNode(request.NodeId ?? string.Empty));
    }

    [On]
    public Task AskArchitect(SweArchAskArchitect request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return string.IsNullOrWhiteSpace(request.Prompt)
            ? Show(State)
            : HandleAskArchitectAsync(request.Prompt, request.IssueId, ct);
    }

    [On]
    public async Task OnIssueRefined(IssueRefined refined)
    {
        ArgumentNullException.ThrowIfNull(refined);
        if (string.IsNullOrWhiteSpace(refined.LinearIssueId))
        {
            return;
        }

        var ownedPaths = refined.OwnedPaths ?? [];
        var next = State.WithRefined(refined);
        var msgId = $"arch-{refined.LinearIssueId}-{next.ChatMessages.Length + 1}";
        var summary = $"Refined `{refined.LinearIssueId}` (`{refined.MilestoneSlug}`) with {ownedPaths.Length} exclusive OwnedPaths: {string.Join(", ", ownedPaths)}.";
        next = next with
        {
            ChatMessages = [.. next.ChatMessages, new ArchitectChatEntry(msgId, "assistant", summary)],
        };

        await Show(next);
        await SyncCanvasMermaidAsync(next.MermaidDiagram);
        await SyncChatMessagesAsync(next.ChatMessages);
    }

    [On]
    public Task OnSelectionChanged(SelectionChanged selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        return SignalChild is TreeChildKey or CanvasChildKey
            ? Show(State.SelectNode(selection.Id))
            : Task.CompletedTask;
    }

    [On]
    public Task OnCanvasSceneImported(CanvasSceneImported imported)
    {
        ArgumentNullException.ThrowIfNull(imported);
        return SignalChild != CanvasChildKey
            ? Task.CompletedTask
            : Show(State with
            {
                Status = $"Canvas rendered {imported.NodeCount} component(s) and {imported.EdgeCount} edge(s) (rev {imported.Revision})",
            });
    }

    [On]
    public Task OnChatSubmitted(Submitted submitted, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(submitted);
        if (SignalChild != ChatChildKey || submitted.Values is null)
        {
            return Task.CompletedTask;
        }

        return submitted.Values.TryGetValue("text", out var text) && !string.IsNullOrWhiteSpace(text)
            ? HandleAskArchitectAsync(text, State.ActiveIssueId, ct)
            : Task.CompletedTask;
    }

    protected override Node Render(ArchitectWorkbenchState state)
    {
        var fencePill = StatusPill(
            state.DisjointFenceVerified ? StatusKind.Done : StatusKind.Error,
            state.DisjointFenceVerified ? "Disjoint Fence OK" : "Fence Overlap");

        var toolbar = HeaderBar(
            "SWE Architect",
            state.Status,
            fencePill,
            Button("Sync Diagram", "git-branch").Key("swe-arch-sync-mermaid").Small()
                .Sends(new SweArchImportMermaid(state.MermaidDiagram, state.ActiveIssueId)));

        var ownedNodes = state.OwnedPaths.Length == 0
            ? [MutedText("No OwnedPaths fence selected yet.").ToNode()]
            : state.OwnedPaths.Select(p => (Node)StatusPill(StatusKind.Done, p)).ToArray();

        var depsNodes = state.DependsOn.Length == 0
            ? [MutedText("Unblocked (no upstream dependencies)").ToNode()]
            : state.DependsOn.Select(d => (Node)StatusPill(StatusKind.Working, d)).ToArray();

        var sidebar = VStack(Space.Md)[
            Grid(2, Space.Sm)[
                StatCard("kpi-swe-stories", "Refined", $"{state.Stories.Length}", state.MilestoneSlug, BadgeTone.Accent, "layers"),
                StatCard("kpi-swe-fence", "Fences", $"{state.OwnedPaths.Length}", state.DisjointFenceVerified ? "Disjoint" : "Overlap", BadgeTone.Done, "shield-check")
            ],
            Card("Architecture & OwnedPaths", $"{state.Stories.Length} refined story/stories")[
                Child<ISweTreeMount, TreeProps>(
                    TreeChildKey,
                    new TreeProps(
                        BuildTreeItems(state),
                        AutomationName: "SWE Architecture Tree",
                        SelectedId: state.SelectedNodeId,
                        ExpandedIds: ["root:arch"]))
            ],
            Card("Exclusive OwnedPaths Fence", state.ActiveIssueId ?? "No story selected")[
                VStack(Space.Xs, [
                    .. ownedNodes,
                    Divider("Upstream Dependencies"),
                    .. depsNodes,
                ])
            ]
        ];

        var body = VStack(Space.Md)[
            Child<ISweCanvasMount, CanvasProps>(
                CanvasChildKey,
                new CanvasProps(
                    Title: $"Architecture · {state.MilestoneSlug}",
                    Document: $"/work/{state.MilestoneSlug}.markdraw",
                    ShowGrid: true,
                    IsEnabled: true,
                    AutomationName: "SWE Architecture Canvas",
                    SelectedElementId: state.SelectedNodeId)),
            Card("5-Pillar Specification", state.ActiveIssueId ?? state.MilestoneSlug)[
                Markdown(state.SpecMarkdown)
            ],
            Card("Reqnroll BDD .feature Skeleton", state.MilestoneSlug)[
                CodeBlock("Feature Skeleton", state.FeatureSkeleton, "gherkin", maxHeight: 260)
            ]
        ];

        var inspector = Child<ISweChatThreadMount, ChatThreadProps>(
            ChatChildKey,
            new ChatThreadProps(
                Placeholder: "Ask @architect about boundaries, OwnedPaths, or refine a story...",
                Title: "@architect",
                Presence: "ready",
                AvatarKind: "agent",
                ActiveContextLabel: state.ActiveIssueId ?? state.MilestoneSlug,
                AutomationName: "Architect 1:1 Chat"));

        return AppShell(
            "swe-arch-shell",
            sidebar: sidebar,
            body: body,
            toolbar: toolbar,
            inspector: inspector,
            automationName: "SWE Architect Workbench");
    }

    private async Task HandleAskArchitectAsync(string prompt, string? issueId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(prompt))
        {
            return;
        }

        var cleanPrompt = prompt.Trim();
        var activeIssue = string.IsNullOrWhiteSpace(issueId) ? State.ActiveIssueId : issueId.Trim();
        var userEntry = new ArchitectChatEntry($"user-{State.ChatMessages.Length + 1}", "user", cleanPrompt);
        var nextMessages = State.ChatMessages.Concat([userEntry]).ToArray();

        _ = ct;
        await Publish(new SweRolePromptRequested("architect", cleanPrompt, State.MilestoneSlug, activeIssue));
        await Show(State with
        {
            ActiveIssueId = activeIssue,
            ChatMessages = nextMessages,
            Status = "@architect request published",
        });
        await SyncChatMessagesAsync(nextMessages);
    }

    private async Task SyncCanvasMermaidAsync(string mermaid)
    {
        if (string.IsNullOrWhiteSpace(mermaid))
        {
            return;
        }

        await TryOptionalChildAsync(async () =>
        {
            if (Context.ClassOf("control.canvas") is null)
            {
                return;
            }

            await Send(new Command(
                CanvasChildKey,
                "control.importMermaid",
                RuntimeProtocol.SerializeToElement(new ImportMermaid(mermaid), typeof(ImportMermaid))));
        });
    }

    private async Task SyncChatMessagesAsync(IReadOnlyList<ArchitectChatEntry> entries)
    {
        await TryOptionalChildAsync(async () =>
        {
            if (Context.ClassOf("control.chatThread") is null)
            {
                return;
            }

            var messages = entries.Select(static e => new ThreadMessage(e.Id, e.Role, e.Text)).ToArray();
            await Send(new Command(
                ChatChildKey,
                "control.importMessages",
                RuntimeProtocol.SerializeToElement(new ImportMessages(messages, Replace: true), typeof(ImportMessages))));
        });
    }

    private async Task TryOptionalChildAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.LogDebug(ex, "Optional child control skipped in unattached or background screen context.");
        }
    }

    private static IReadOnlyList<TreeItem> BuildTreeItems(ArchitectWorkbenchState state)
    {
        var items = new List<TreeItem>
        {
            new("root:arch", $"Architecture · {state.MilestoneSlug}", ParentId: null, Icon: "compass", IsFolder: true),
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
}
