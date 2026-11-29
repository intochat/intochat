using IntoChat.OS.Apps.Desktop;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using IntoChat.OS.Modules.Microsoft.Roslyn;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Flows;

// The edit gates belong to the pipeline, not to a harness: an edit from the Claude CLI harness is judged exactly as an
// InoNative edit is, before anything is committed.
public sealed class EngineerEditGateFacts : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _tree = Path.Combine(Path.GetTempPath(), "intochat-edit-gate-" + Guid.NewGuid().ToString("N")[..8]);

    public EngineerEditGateFacts() => Directory.CreateDirectory(Path.Combine(_tree, "screens"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tree, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task ACliHarnessEditThatBreaksAScreensStateGraphFailsImplementTasksBeforeAnyCommit()
    {
        var screen = typeof(DesktopApp);
        var workTree = new CommitCountingWorkTree();
        var roslyn = new ScreenSymbolRoslyn(screen, errors: []);
        var introspector = new UnhealthyIntrospector("dead-end state 'Closing' has no way out");
        var cli = new ExternalCliHarness(EngineeringHarnessKind.ClaudeCli, sandboxRunner: new ScreenWritingCli(screen), roslyn: roslyn);

        var outcome = await EngineerPipelineStages.ImplementAsync(Run(cli, workTree, roslyn, introspector), Instance(), Ct);

        Assert.Equal("failed", outcome.Status);
        Assert.Contains(screen.FullName!, outcome.FailureDetail, StringComparison.Ordinal);
        Assert.Contains("dead-end state 'Closing'", outcome.FailureDetail, StringComparison.Ordinal);
        Assert.Equal([screen.FullName!], introspector.Explored);
        Assert.Null(outcome.Commit);
        Assert.Equal(0, workTree.Commits);
    }

    [Fact]
    public async Task ACliHarnessEditWithARoslynErrorFailsImplementTasksBeforeAnyCommit()
    {
        var screen = typeof(DesktopApp);
        var workTree = new CommitCountingWorkTree();
        var roslyn = new ScreenSymbolRoslyn(screen, errors: [new WorktreeDiagnostic("CS1002", "Error", "; expected", "screens/Screen.cs", 3)]);
        var introspector = new UnhealthyIntrospector("unused");
        var cli = new ExternalCliHarness(EngineeringHarnessKind.ClaudeCli, sandboxRunner: new ScreenWritingCli(screen), roslyn: roslyn);

        var outcome = await EngineerPipelineStages.ImplementAsync(Run(cli, workTree, roslyn, introspector), Instance(), Ct);

        Assert.Equal("failed", outcome.Status);
        Assert.Equal("Roslyn error CS1002 in screens/Screen.cs:3: ; expected", outcome.FailureDetail);
        Assert.Empty(introspector.Explored);
        Assert.Equal(0, workTree.Commits);
    }

    [Fact]
    public void EveryKindResolvesToTheHarnessThatDeclaresItAndALaterRegistrationReplacesTheBuiltIn()
    {
        var roslyn = UnavailableWorktreeRoslyn.Instance;
        var builtIn = new ExternalCliHarness(EngineeringHarnessKind.CodexCli, roslyn: roslyn);
        var replacement = new ExternalCliHarness(EngineeringHarnessKind.CodexCli, roslyn: roslyn);
        var harnesses = new EngineeringHarnesses([new ExternalCliHarness(EngineeringHarnessKind.ClaudeCli, roslyn: roslyn), builtIn, replacement]);

        Assert.Equal(EngineeringHarnessKind.ClaudeCli, harnesses.For(EngineeringHarnessKind.ClaudeCli).Kind);
        Assert.Same(replacement, harnesses.For(EngineeringHarnessKind.CodexCli));
        Assert.Throws<InvalidOperationException>(() => harnesses.For(EngineeringHarnessKind.InoNative));
    }

    private EngineerInstanceRun Run(IEngineeringHarness harness, IWorkTree workTree, IWorktreeRoslyn roslyn, IUiIntrospector introspector)
        => new(
            FlowId: "owner/flow.engineer/gate1",
            RunId: "gate1",
            Brain: null,
            Repository: RepositoryId.Parse("os"),
            Goal: "Add a closing state to the desktop",
            RequestedBaseBranch: null,
            HarnessKind: harness.Kind,
            TotalInstances: 1,
            Plan: new RatifiedPlan("Add a closing state to the desktop", "One CLI edit", [], []),
            BrainContext: string.Empty,
            Harness: harness,
            WorkTree: workTree,
            Gates: new EngineerEditGates(roslyn, introspector, ChangePolicy.Default),
            OnProgress: null);

    private EngineerInstance Instance() => new(
        0,
        new WorkTreeLease("gate1", "os", _tree, _tree, _tree, new string('b', 64), "main", new string('a', 40), "ino/gate1"),
        []);

    // Stands in for the claude CLI: it rewrites one aggregate screen in the worktree.
    private sealed class ScreenWritingCli(Type screen) : ISandboxCommandRunner
    {
        public IReadOnlyList<string> BuildContainerArguments(WorkTreeLease lease, SandboxCommandRequest request) => [request.Executable];

        public async Task<SandboxCommandResult> ExecuteAsync(WorkTreeLease lease, SandboxCommandRequest request, CancellationToken ct = default)
        {
            await File.WriteAllTextAsync(
                Path.Combine(lease.TreePath, "screens", "Screen.cs"),
                $"namespace {screen.Namespace};\npublic sealed partial class {screen.Name} : AggregateScreen<object> {{ }}\n",
                ct);
            return new SandboxCommandResult(0, """{"type":"result","result":"Added a closing state."}""", string.Empty, SandboxExecutionMode.ConfinedHost, [request.Executable], 5);
        }
    }

    private sealed class ScreenSymbolRoslyn(Type screen, WorktreeDiagnostic[] errors) : IWorktreeRoslyn
    {
        public Task<IReadOnlyList<WorktreeSymbolInfo>> InspectSymbolsAsync(string worktreeRoot, string? relativeFilter = null, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<WorktreeSymbolInfo>>([new WorktreeSymbolInfo(screen.Name, screen.Namespace!, "class", "screens/Screen.cs", 2, [])]);

        public Task<IReadOnlyList<WorktreeDiagnostic>> AnalyzeAsync(string worktreeRoot, IReadOnlyList<string>? relativePaths = null, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<WorktreeDiagnostic>>(errors);

        public Task<WorktreeEditSummary> ApplyEditsAsync(string worktreeRoot, IReadOnlyList<WorktreeCSharpEdit> edits, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class UnhealthyIntrospector(string violation) : IUiIntrospector
    {
        public List<string> Explored { get; } = [];

        public Task<UiStateGraphSnapshot> ExploreStateGraph(string stateOrScreenTypeName, int maxStates = 32)
        {
            Explored.Add(stateOrScreenTypeName);
            return Task.FromResult(new UiStateGraphSnapshot { TypeName = stateOrScreenTypeName, IsHealthy = false, Violations = [violation] });
        }

        public Task<UiScreenSnapshot?> InspectScreen(string appId) => throw new NotSupportedException();

        public Task<UiScreenSnapshot[]> InspectOpenScreens() => throw new NotSupportedException();

        public Task PublishStateGraph(UiStateGraphSnapshot graph) => throw new NotSupportedException();

        public Task<UiStateGraphSnapshot[]> ListStateGraphs() => throw new NotSupportedException();

        public Task<UiIntrospectionReport> SyncContext(string contextKey = IUiIntrospector.DefaultContextKey) => throw new NotSupportedException();
    }

    // Any commit is a gate the edit got past; these facts expect none.
    private sealed class CommitCountingWorkTree : IWorkTree
    {
        public int Commits { get; private set; }

        public Task<ChangeSet> VerifyAndCommitAsync(WorkTreeLease lease, string commitMessage, CancellationToken ct = default)
        {
            Commits++;
            throw new InvalidOperationException("The edit gates should have refused this edit before a commit.");
        }

        public IReadOnlyList<RegisteredRepository> ListRepositories() => throw new NotSupportedException();
        public void RegisterRepository(RegisteredRepository repository) => throw new NotSupportedException();
        public RegisteredRepository ResolveRepository(RepositoryId repositoryId) => throw new NotSupportedException();
        public Task<WorkTreeLease> PrepareAsync(RepositoryId repositoryId, string runId, string goal, BranchName? baseBranch = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string> PushAsync(WorkTreeLease lease, CommitSha approvedSha, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string?> CreateDraftPullRequestAsync(WorkTreeLease lease, string prTitle, string prBody, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<PublishedPrResult> PublishAsync(WorkTreeLease lease, CommitSha approvedSha, string prTitle, string prBody, CancellationToken ct = default) => throw new NotSupportedException();
        public Task CleanupAsync(WorkTreeLease lease, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
