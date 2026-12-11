using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Apps.Debugger;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Trace;
using IntoChat.OS.Modules.UI;

namespace IntoChat.OS.Apps.Tests.Unit.Creator;

[Collection(nameof(CreatorSynapseProjectionFacts))]
public sealed class CreatorSynapseProjectionFacts
{
    private static readonly BrainId LocalBrain = new("local");
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);

    private const string IssueTriageSynapseSource = """
        using DigitalBrain;
        using DigitalBrain.Neurons;
        using IntoChat.OS.Modules.Microsoft.GitHub;
        using IntoChat.OS.Modules.Microsoft.GitHub.Signals;

        [State("triage.github.issues")]
        public sealed record IssueTriageState(int TriagedCount = 0, string LastIssue = "");

        [Signal("github.issue.triaged")]
        public sealed record GithubIssueTriaged(int IssueNumber, string Mode) : Signal;

        public sealed class GithubIssueTriageSynapse : Neuron<IssueTriageState>
        {
            protected override async Task OnActivate(CancellationToken ct)
            {
                await Follow<IRepository, IssueChanged>("connection/github/main");
            }

            [On]
            public async Task OnIssueChanged(IssueChanged changed)
            {
                await Policies.Guard("github.issue.comment", 1m, async ct =>
                {
                    var repo = Get<IRepository>("connection/github/main");
                    var issue = await repo.ReadIssue(new ReadIssue(changed.Number), ct);
                    await repo.CommentOnIssue(new CommentOnIssueRequest(changed.Number, Body: "Triaged: " + issue.Snapshot.Title, Labels: ["triage"]), ct);
                });
            }
        }
        """;

    [Fact]
    public async Task SelectingIssueChangedSynapse_ProjectsLive3DGraphWithTriggerGuardEdgesPassRateRingsAndSourceTab()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", LocalBrain));
        await using var os = CreateOs();
        var creator = await os.Install<CreatorApp>();

        await creator.Request("open", new CreatorOpen());
        await os.Idle();

        // Default Creator Skills Studio is clean 2-pane (no duplicate Synapses or right Inspector on idle)
        var initialShell = Assert.IsType<AppShellNode>(creator.App.Render().Root);
        Assert.Equal("creator-shell", initialShell.Key);
        Assert.Null(initialShell.Inspector);
        var leftCol = Assert.IsType<Column>(initialShell.Sidebar);
        Assert.DoesNotContain(leftCol.Children.OfType<Heading>(), h => h.Value == "Synapses");
        Assert.Contains(leftCol.Children.OfType<NavItemNode>(), n => n.Key == "behavior:triage.github.issues");

        // Select the deployed IssueChanged GitHub triage Synapse reaction unit
        await creator.Request("select", new CreatorSelect("synapse:reaction:triage.github.issues"));
        await os.Idle();

        var selectedShell = Assert.IsType<AppShellNode>(creator.App.Render().Root);
        var scene = Assert.IsType<BrainSceneNode>(selectedShell.Body);
        Assert.True(scene.PauseRotation);

        // 1. Trigger node (IssueChanged) -> State hub (IssueTriageState · 100%) -> Accepted & Candidate operations
        var triggerNode = Assert.Single(scene.Nodes, n => n.Id.StartsWith("trigger:", StringComparison.Ordinal) && n.Label == "IssueChanged");
        Assert.Contains("100%", triggerNode.Status, StringComparison.Ordinal);

        var hubNode = Assert.Single(scene.Nodes, n => n.Id == "state:IssueTriageState" && n.Kind == "initial");
        Assert.Contains("100%", hubNode.Status, StringComparison.Ordinal);

        Assert.Contains(scene.Nodes, n => n.Label.Contains("OnIssueChanged", StringComparison.Ordinal));

        // 2. Accordant edge metadata: accepted (Active=true) and refused ([refused: policy_guard] from real Policies.Guard call, no hardcoded IssueChanged sniffing)
        Assert.Contains(scene.Synapses, e => e.FromId == triggerNode.Id && e.ToId == hubNode.Id && e.Active);
        Assert.Contains(scene.Synapses, e => e.SignalLabel is { } lbl && lbl.Contains("[refused: policy_guard]", StringComparison.Ordinal) && !e.Active);
        Assert.DoesNotContain(scene.Synapses, e => e.SignalLabel is { } lbl && lbl.Contains("[refused: untrusted_evidence]", StringComparison.Ordinal));

        // 3. Switch the inspector's tab strip child to Source -> the live C# source from the inspected bundle is drawn as a code block
        await creator.Screen.Dispatch(new Command(CreatorView.InspectorTabsKey, "control.select", JsonSerializer.SerializeToElement(new { id = "source" })));
        await os.Idle();

        Assert.Equal("source", creator.App.State.InspectorTab);
        var source = Assert.Single(AllNodes(creator.App.Render()).OfType<Surface>(), s => s.Kind == "code:csharp");
        Assert.Equal("IssueTriager.cs", source.Title);
        Assert.Contains("Follow<IRepository, IssueChanged>", source.Subtitle, StringComparison.Ordinal);
        Assert.Contains("CommentOnIssue", source.Subtitle, StringComparison.Ordinal);

        // 4. Run scenario with 1 pass + 1 failure -> 3D progress ring updates dynamically from 100% to 50%
        creator.App.RunScenarios = (_, _, _, _) => Task.FromResult("✓ triages opened issue\n✗ blocks untrusted injection");
        await creator.Request("scenario", new CreatorScenario("triage.github.issues"));
        await os.Idle();

        var afterScenarioScene = Assert.IsType<BrainSceneNode>(Assert.IsType<AppShellNode>(creator.App.Render().Root).Body);
        var updatedHub = Assert.Single(afterScenarioScene.Nodes, n => n.Id == "state:IssueTriageState");
        Assert.Contains("50%", updatedHub.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SelectingIntrospectedAppAndWorkflowSynapse_Projects3DStateAndStageGraphsWithPreservedModeKeys()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", LocalBrain));
        await using var os = CreateOs();
        var creator = await os.Install<CreatorApp>();

        await creator.Request("open", new CreatorOpen());
        await os.Idle();

        // Default Skills Studio mounts the Studio lens tab strip selected on 'skills'; selecting an app node switches the lens to 'brain'.
        var initialSwitcher = Assert.Single(AllNodes(creator.App.Render()).OfType<NeuronRef>(), r => r.NeuronUri.EndsWith("/" + CreatorView.GraphModeKey, StringComparison.Ordinal));
        Assert.Equal("skills", initialSwitcher.Props!.Value.GetProperty("selectedId").GetString());
        Assert.Equal(
            ["skills", "brain", "state"],
            initialSwitcher.Props!.Value.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetString()).ToArray());

        // 1. Select compiled app node -> projects IUiIntrospector.ExploreStateGraph snapshot with 100% ring & [refused: ...] guard
        await creator.Request("select", new CreatorSelect(BrainGraph.NodeKey("local/apps/tasks")));
        await os.Idle();

        var switcher = Assert.Single(AllNodes(creator.App.Render()).OfType<NeuronRef>(), r => r.NeuronUri.EndsWith("/" + CreatorView.GraphModeKey, StringComparison.Ordinal));
        Assert.Equal("brain", switcher.Props!.Value.GetProperty("selectedId").GetString());
        var modes = switcher.Props!.Value.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetString()).ToArray();
        Assert.Equal(["skills", "brain", "state"], modes);

        var appScene = Assert.IsType<BrainSceneNode>(Assert.IsType<AppShellNode>(creator.App.Render().Root).Body);
        Assert.Contains(appScene.Nodes, n => n.Id == "s0" && n.Status.Contains("100%", StringComparison.Ordinal));
        Assert.Contains(appScene.Nodes, n => n.Id == "s1");
        Assert.Contains(appScene.Synapses, s => s.FromId == "s0" && s.ToId == "s1" && s.Active);
        Assert.Contains(appScene.Synapses, s => s.SignalLabel is { } lbl && lbl.Contains("[refused: empty_title]", StringComparison.Ordinal) && !s.Active);
    }

    private static TestOS CreateOs()
    {
        var os = TestOS.Local();
        os.Register(typeof(UiModule).Assembly, [typeof(UiModule)]);
        os.Register<ProjectionApprovals>();
        os.Register<ProjectionBehaviorHost>();
        os.Register<ProjectionApp>();
        os.Register<ProjectionReads>();
        os.Register<ProjectionTraces>();
        os.Register<ProjectionIntrospector>();
        return os;
    }

    private static IEnumerable<Node> AllNodes(object? value) => value switch
    {
        null or string => [],
        Node node => [node, .. node.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0).SelectMany(p => AllNodes(p.GetValue(node)))],
        View view => AllNodes(view.Root),
        System.Collections.IEnumerable items => items.Cast<object?>().SelectMany(AllNodes),
        _ => [],
    };

    [Neuron("approvals")]
    private sealed class ProjectionApprovals : Neuron, IApprovals
    {
        public Task<IReadOnlyList<Approval>> Pending(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Approval>>([]);
    }

    [Neuron("behavior.host")]
    private sealed class ProjectionBehaviorHost : Neuron, IBehaviorHost
    {
        public Task<BehaviorCapabilities> InspectCapabilities(string scriptId, string csharpSource, CancellationToken ct = default)
            => Task.FromResult(new BehaviorCapabilities(scriptId, "abcdef123456", [], ["github.issue.changed"], [], true, []));

        public Task<BehaviorMountResult> Mount(string scriptId, string csharpSource, string approvedSha256, string? experienceId = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> Unmount(string scriptId, CancellationToken ct = default) => Task.FromResult(false);

        public Task<BehaviorScriptManifest[]> ListMounted(CancellationToken ct = default) => Task.FromResult<BehaviorScriptManifest[]>(
        [
            new("triage.github.issues", "abcdef123456", [], ["github.issue.changed"], BehaviorMountStatus.Mounted, [], MountedAt: T0, ProcessedCount: 3),
        ]);
    }

    [Neuron("apps.app2")]
    private sealed class ProjectionApp : Neuron, IApp
    {
        public Task<AppSnapshot> Read() => throw new NotSupportedException();
        public Task<AppSnapshot> Create(AppManifest manifest, string spec) => throw new NotSupportedException();
        public Task<AppSnapshot> Configure(Dictionary<string, string> settings, Dictionary<string, string> connections) => throw new NotSupportedException();
        public Task<AppSnapshot> Rollback(string version) => throw new NotSupportedException();
        public Task<AppSnapshot> BeginBuild(string? instruction) => throw new NotSupportedException();
        public Task<Guid> CurrentBuildAttempt() => throw new NotSupportedException();
        public Task<AppSnapshot> CompleteUnitBuild(Guid attempt, string hash, InstallStatus status, string sentence) => throw new NotSupportedException();
        public Task<AppSnapshot> CompleteBuild(Guid attempt, Dictionary<string, string>? files, string? error, AppManifest? manifest = null) => throw new NotSupportedException();
        public Task<AppBundle> Export() => Task.FromResult(new AppBundle(
            "triage.github.issues",
            "1.0.0",
            new AppManifest("GitHub Issue Triager", "", [], [], []),
            string.Empty,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["IssueTriager.cs"] = IssueTriageSynapseSource,
                ["spec.md"] = "# GitHub Issue Triager",
                ["scenarios.json"] = "[]",
            }));
        public Task<AppSnapshot> Publish() => throw new NotSupportedException();
        public Task<AppBundle> ExportPublished() => throw new NotSupportedException();
        public Task<AppBundle> ExportRelease(string version, string digest) => throw new NotSupportedException();
        public Task<AppSnapshot> Import(AppBundle bundle, AppOrigin? origin = null, AppInstallReceipt? installation = null) => throw new NotSupportedException();
        public Task<AppSnapshot> Replace(AppBundle bundle, AppOrigin? origin = null) => throw new NotSupportedException();
        public Task Delete() => throw new NotSupportedException();
        public Task<Guid> Request(string operation, string input) => throw new NotSupportedException();
        public Task<Guid> Emit(string signal, string args) => throw new NotSupportedException();
    }

    [Neuron("creator.reads")]
    private sealed class ProjectionReads : Neuron, IDebuggerReads
    {
        public Task<string?> State(string alias) => Task.FromResult<string?>("""{"triagedCount":3,"lastIssue":"#42"}""");
        public Task<string?> View(string alias) => Task.FromResult<string?>(null);
        public Task<TracePage> Signals(string alias, string? publisher, int limit) => Task.FromResult(new TracePage([]));
        public Task<TracePage> Failures(string alias, int limit) => Task.FromResult(new TracePage([]));
        public Task<TraceEntry?> Failing(string alias) => Task.FromResult<TraceEntry?>(null);
        public Task<BrainTopology> Topology() => Task.FromResult(new BrainTopology(
            [
                new("local/triage.github.issues/default", "triage.github.issues", BrainGraph.Unit),
                new("local/apps/tasks", "Tasks", BrainGraph.App),
            ],
            []));
        public Task<bool> Loaded(string alias) => Task.FromResult(alias == "triage.github.issues");
        public Task<long> Head() => Task.FromResult(1L);
    }

    [Neuron("trace.reader")]
    private sealed class ProjectionTraces : Neuron, ITraceReader
    {
        public Task<TracePage> ReadTrace(string traceId, long since, int limit) => Task.FromResult(new TracePage([]));
    }

    [Neuron(IUiIntrospector.NeuronType)]
    private sealed class ProjectionIntrospector : Neuron, IUiIntrospector
    {
        public Task<UiScreenSnapshot?> InspectScreen(string appId) => Task.FromResult<UiScreenSnapshot?>(null);
        public Task<UiScreenSnapshot[]> InspectOpenScreens() => Task.FromResult<UiScreenSnapshot[]>([]);

        public Task<UiStateGraphSnapshot> ExploreStateGraph(string stateOrScreenTypeName, int maxStates = 32)
        {
            if (stateOrScreenTypeName == "app.tasks")
            {
                return Task.FromResult(new UiStateGraphSnapshot
                {
                    Name = "TasksWorkspaceState",
                    TypeName = stateOrScreenTypeName,
                    IsHealthy = true,
                    States =
                    [
                        new UiStateGraphNode("s0", 0, "board"),
                        new UiStateGraphNode("s1", 1, "table"),
                    ],
                    Transitions =
                    [
                        new UiStateGraphEdge { FromId = "s0", ToId = "s1", Command = "SelectTab(table)", Accepted = true },
                        new UiStateGraphEdge { FromId = "s0", ToId = "s0", Command = "AddTask", Accepted = false, BrokenRules = ["empty_title"] },
                    ],
                });
            }

            return Task.FromResult(new UiStateGraphSnapshot());
        }

        public Task PublishStateGraph(UiStateGraphSnapshot graph) => Task.CompletedTask;
        public Task<UiStateGraphSnapshot[]> ListStateGraphs() => Task.FromResult<UiStateGraphSnapshot[]>([]);
        public Task<UiIntrospectionReport> SyncContext(string contextKey = IUiIntrospector.DefaultContextKey) => Task.FromResult(new UiIntrospectionReport());
    }
}
