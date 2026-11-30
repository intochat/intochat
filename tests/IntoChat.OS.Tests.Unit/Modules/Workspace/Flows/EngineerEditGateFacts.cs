using DigitalBrain.Flows;
using IntoChat.OS.Apps.Desktop;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Tests.Support.Fakes.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Flows;

// The edit gates belong to the run, not to a harness: an edit the Claude CLI harness made through the workbench
// (run_external_harness) is judged at commit exactly as the specialist's own edit is (EditPassesGates), before anything is committed.
public sealed class EngineerEditGateFacts : IDisposable
{
    private const string ScreenFile = "screens/Screen.cs";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "intochat-edit-gate-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        try
        {
            if (!Directory.Exists(_root)) { return; }
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(file, FileAttributes.Normal); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }

            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public async Task ACliHarnessEditThatBreaksAScreensStateGraphIsRefusedAtCommitBeforeAnyCommit()
    {
        var screen = typeof(DesktopApp);
        var introspector = new UnhealthyIntrospector("dead-end state 'Closing' has no way out");
        var (run, host, _, waited) = await RunCliEdit("gate01", screen, new ScreenSymbolRoslyn(screen, errors: []), introspector);
        await using var _host = host;

        Assert.True(waited.Status == FlowStatus.Failed, host.Describe(waited));
        var commit = Assert.Single(host.Results(EngineerSpecialistScript.Workbench + "commit"));
        Assert.Contains("the edit does not pass the gates", commit, StringComparison.Ordinal);
        Assert.Contains(screen.FullName!, commit, StringComparison.Ordinal);
        Assert.Contains("dead-end state 'Closing'", commit, StringComparison.Ordinal);
        Assert.Equal([screen.FullName!], introspector.Explored);
        var candidate = Assert.Single(run.Instances);
        Assert.Null(candidate.Commit);
        Assert.Equal([ScreenFile], candidate.Touched ?? []);
        // Build, live and approval were never reached: each was refused for the missing commit.
        Assert.Contains("has no commit yet", Assert.Single(host.Results(EngineerSpecialistScript.Workbench + "build")), StringComparison.Ordinal);
        Assert.Contains("has no commit yet", Assert.Single(host.Results(EngineerSpecialistScript.Workbench + "request_approval")), StringComparison.Ordinal);
        Assert.DoesNotContain(EngineerFlow.ApprovalGate, waited.Done);
    }

    [Fact]
    public async Task ACliHarnessEditWithARoslynErrorIsRefusedAtCommitBeforeAnyCommit()
    {
        var screen = typeof(DesktopApp);
        var introspector = new UnhealthyIntrospector("unused");
        var (run, host, _, waited) = await RunCliEdit(
            "gate02", screen, new ScreenSymbolRoslyn(screen, errors: [new WorktreeDiagnostic("CS1002", "Error", "; expected", ScreenFile, 3)]), introspector);
        await using var _host = host;

        Assert.True(waited.Status == FlowStatus.Failed, host.Describe(waited));
        var commit = Assert.Single(host.Results(EngineerSpecialistScript.Workbench + "commit"));
        Assert.Contains($"the edit does not pass the gates: Roslyn error CS1002 in {ScreenFile}:3: ; expected", commit, StringComparison.Ordinal);
        Assert.Empty(introspector.Explored);
        Assert.Null(Assert.Single(run.Instances).Commit);
    }

    // A run on the Claude CLI harness whose one slice owns the screen file: the specialist hands the slice to the CLI, then tries to
    // commit, build and ask for approval. The run ends when the seat does; its state is read before the worktrees are cleaned.
    private async Task<(EngineerRun Run, EngineerSpecialistHost Host, string FlowId, FlowView Ended)> RunCliEdit(
        string runKey, Type screen, IWorktreeRoslyn roslyn, UnhealthyIntrospector introspector)
    {
        var (_, _, workTree) = EngineerSpecialistHost.Repository(Path.Combine(_root, runKey));
        var script = new EngineerSpecialistScript(runKey)
            .RunExternalHarness(0, "s-screen")
            .Commit(0, "Added a closing state.")
            .Build(0)
            .RequestApproval(0)
            .Done("The edit did not pass the gates.");
        var host = EngineerSpecialistHost.Start(script, new(
            workTree,
            new EngineerSpecialistHost.GreenBuild(),
            new EngineerSpecialistHost.GreenLive(),
            Roslyn: roslyn,
            More: services =>
            {
                services.AddSingleton<IConfinedProcessRunner>(ScreenWritingCli(screen));
                services.AddSingleton<IUiIntrospector>(introspector);
            }));
        var flowId = await host.Start(
            "Add a closing state to the desktop",
            harness: EngineeringHarnessKind.ClaudeCli,
            slices: [new EngineerTaskSlice("s-screen", "Add a closing state", [ScreenFile], [])]);
        var ended = await host.Settled(flowId);
        script.Script.ShouldBeFinished();
        return (await host.Run(flowId), host, flowId, ended);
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

    // Stands in for the claude CLI: it rewrites one aggregate screen in the worktree.
    private static ScriptedConfinedRunner ScreenWritingCli(Type screen)
        => new(async (spec, ct) =>
        {
            Directory.CreateDirectory(Path.Combine(spec.WorkingDirectory, "screens"));
            await File.WriteAllTextAsync(
                Path.Combine(spec.WorkingDirectory, "screens", "Screen.cs"),
                $"namespace {screen.Namespace};\npublic sealed partial class {screen.Name} : AggregateScreen<object> {{ }}\n",
                ct);
            return ScriptedConfinedRunner.Result(standardOutput: """{"type":"result","result":"Added a closing state."}""");
        });

    private sealed class ScreenSymbolRoslyn(Type screen, WorktreeDiagnostic[] errors) : IWorktreeRoslyn
    {
        public Task<IReadOnlyList<WorktreeSymbolInfo>> InspectSymbolsAsync(string worktreeRoot, string? relativeFilter = null, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<WorktreeSymbolInfo>>([new WorktreeSymbolInfo(screen.Name, screen.Namespace!, "class", "screens/Screen.cs", 2, [])]);

        public Task<IReadOnlyList<WorktreeDiagnostic>> AnalyzeAsync(string worktreeRoot, IReadOnlyList<string>? relativePaths = null, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<WorktreeDiagnostic>>(errors);

        public Task<WorktreeEditSummary> ApplyEditsAsync(string worktreeRoot, IReadOnlyList<WorktreeCSharpEdit> edits, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    internal sealed class UnhealthyIntrospector(string violation) : IUiIntrospector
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
}
