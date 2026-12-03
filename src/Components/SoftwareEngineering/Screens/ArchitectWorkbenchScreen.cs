/*
# SWE Architect Workbench
Role: Operator
Shipped: true
Operations: open, refine, import-mermaid, select-node, ask-architect

Interactive Software Engineering Architect workbench (`app.swe-arch`) combining a CodeGraph/OwnedPaths tree,
live Markdraw architecture canvas, 5-Pillar specification + Reqnroll .feature preview, and 1:1 @architect chat.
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
        description: "Software Engineering Architect workbench with Markdraw diagramming, RelateDB dependency tree, 5-Pillar specs, and @architect chat.",
        operations:
        [
            new("open", "Open the SWE Architect workbench for an issue or milestone."),
            new("refine", "Dispatch a story to @architect for 5-Pillar refinement, disjoint OwnedPaths fencing, and RelateDB sync."),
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

        var (nodes, edges) = await ArchitectSupport.RefreshGraphStatsAsync(Brain, Context, cancellationToken);
        if (nodes != State.GraphNodeCount || edges != State.GraphEdgeCount)
        {
            await Show(State with { GraphNodeCount = nodes, GraphEdgeCount = edges });
        }
    }

    [On]
    public async Task Open(SweArchOpen request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (nodes, edges) = await ArchitectSupport.RefreshGraphStatsAsync(Brain, Context, ct);
        var next = State with
        {
            ActiveIssueId = string.IsNullOrWhiteSpace(request.IssueId) ? State.ActiveIssueId : request.IssueId.Trim(),
            MilestoneSlug = string.IsNullOrWhiteSpace(request.MilestoneSlug) ? State.MilestoneSlug : request.MilestoneSlug.Trim(),
            DevBoxId = string.IsNullOrWhiteSpace(request.DevBoxId) ? State.DevBoxId : request.DevBoxId.Trim(),
            GraphNodeCount = nodes,
            GraphEdgeCount = edges,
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

        await ArchitectSupport.RequestRefinementAsync(Brain, issueId, devBoxId, goal, milestone, ct);
        await Show(State with
        {
            ActiveIssueId = issueId,
            MilestoneSlug = milestone,
            DevBoxId = devBoxId,
            Status = $"Dispatched {issueId} to @architect for 5-pillar refinement",
        });
    }

    [On]
    public async Task ImportMermaid(SweArchImportMermaid request, CancellationToken ct = default)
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
        await ArchitectSupport.SyncStandaloneCanvasAsync(Brain, Context, mermaid, ct);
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
    public async Task OnIssueRefined(IssueRefined refined, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(refined);
        if (string.IsNullOrWhiteSpace(refined.LinearIssueId))
        {
            return;
        }

        var ownedPaths = refined.OwnedPaths ?? [];
        var (nodes, edges) = await ArchitectSupport.RefreshGraphStatsAsync(Brain, Context, ct);
        var next = State.WithRefined(refined, nodes, edges);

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
        if (SignalChild is not (TreeChildKey or CanvasChildKey))
        {
            return Task.CompletedTask;
        }

        return Show(State.SelectNode(selection.Id));
    }

    [On]
    public Task OnCanvasSceneImported(CanvasSceneImported imported)
    {
        ArgumentNullException.ThrowIfNull(imported);
        if (SignalChild != CanvasChildKey)
        {
            return Task.CompletedTask;
        }

        return Show(State with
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
        var graphPill = StatusPill(
            StatusKind.Done,
            $"RelateDB: {state.GraphNodeCount} nodes / {state.GraphEdgeCount} edges");

        var toolbar = HeaderBar(
            "SWE Architect",
            state.Status,
            fencePill,
            graphPill,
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
                StatCard("kpi-swe-graph", "Graph", $"{state.GraphEdgeCount}", $"{state.GraphNodeCount} nodes", BadgeTone.Done, "git-fork")
            ],
            Card("Architecture & OwnedPaths", $"{state.Stories.Length} refined story/stories")[
                Child<ISweTreeMount, TreeProps>(
                    TreeChildKey,
                    new TreeProps(
                        ArchitectSupport.BuildTreeItems(state),
                        AutomationName: "SWE Architecture Tree",
                        SelectedId: state.SelectedNodeId,
                        ExpandedIds: ["root:arch", "root:graph"]))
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
        var userId = $"user-{State.ChatMessages.Length + 1}";
        var userEntry = new ArchitectChatEntry(userId, "user", cleanPrompt);

        var replyText = await ArchitectSupport.AskArchitectAsync(
            Brain,
            Context,
            cleanPrompt,
            activeIssue,
            State.DevBoxId,
            State.MilestoneSlug,
            ct);

        var assistantId = $"arch-{State.ChatMessages.Length + 2}";
        var assistantEntry = new ArchitectChatEntry(assistantId, "assistant", replyText);
        var nextMessages = State.ChatMessages.Concat([userEntry, assistantEntry]).ToArray();

        await Show(State with
        {
            ActiveIssueId = activeIssue,
            ChatMessages = nextMessages,
            Status = "@architect responded",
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

            var messages = ArchitectSupport.ToThreadMessages(entries);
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
}
