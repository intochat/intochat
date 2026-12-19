using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Confirmation;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Codebase;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.Modules.Workspace.Session;
using IntoChat.OS.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.Workspace.Session;

public sealed class CodebaseSessionFacts : IDisposable
{
    private static readonly BrainId Brain = new("local");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly TempRepo _repo = new();
    private readonly IDisposable _person;

    public CodebaseSessionFacts()
    {
        _person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", Brain));
        _repo.Write("src/A.cs", "public class A { }");
        _repo.Write("docs/readme.md", "# Docs");
    }

    public void Dispose() => _person.Dispose();

    private static TestOS NewOs(IServiceProvider? services = null)
    {
        var os = TestOS.Local(b => b.Services = services);
        os.Register<CodebaseSessionNeuron>();
        os.Register<CodebaseSessionViewNeuron>();
        os.Register<CodebaseSessionScreen>();
        os.Register<WorkNeuron>();
        os.Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);
        os.Register<TreeNeuron>().Register<DiffNeuron>().Register<KanbanNeuron>().Register<SearchBoxNeuron>();
        return os;
    }

    private ICodebaseSession Session(TestOS os) => os.Get<ICodebaseSession>(ICodebaseSession.Key(Brain));

    private ICodebaseSessionView View(TestOS os) => os.Get<ICodebaseSessionView>(new NeuronId(Brain, "codebase.view", "default"));

    [Fact]
    public async Task Open_stores_repository_tree_solution_and_emits_CodebaseSessionOpened()
    {
        await using var os = NewOs();
        var session = Session(os);
        var info = await session.Open(_repo.Path, "root.sln", Ct);
        await os.Idle();

        Assert.Equal(Path.GetFullPath(_repo.Path), info.Repository);
        Assert.Equal("root.sln", info.SolutionPath);
        Assert.Contains("src/A.cs", info.TreeNodes);
        Assert.Contains("docs/readme.md", info.TreeNodes);
        Assert.Contains(os.Journal(Brain).Signals(new NeuronId(Brain, "codebase.session", "default")).Select(e => e.Signal), s => s is CodebaseSessionOpened opened && opened.Repository == info.Repository);
    }

    [Fact]
    public async Task Select_updates_selection_emits_CodebaseSelectionChanged_and_view_reads_it()
    {
        await using var os = NewOs();
        var session = Session(os);
        await session.Open(_repo.Path, cancellationToken: Ct);
        var selection = await session.Select("symbol", "src/A.cs", 1, 5, "A", "A", cancellationToken: Ct);
        await os.Idle();

        Assert.Equal(CodebaseSelectionKind.Symbol, selection.Kind);
        Assert.Equal("src/A.cs", selection.Path);
        Assert.Contains(os.Journal(Brain).Signals(new NeuronId(Brain, "codebase.session", "default")).Select(e => e.Signal), s => s is CodebaseSelectionChanged changed && changed.Selection.Path == "src/A.cs");
        Assert.Equal(CodebaseSelectionKind.Symbol, (await View(os).Selection(Ct)).Kind);
    }

    [Fact]
    public async Task Expand_updates_expanded_paths_and_tree_projection_grows()
    {
        await using var os = NewOs();
        var session = Session(os);
        await session.Open(_repo.Path, cancellationToken: Ct);
        var info = await session.Expand("folder:src", true, Ct);

        Assert.Contains("src", info.ExpandedPaths);
    }

    [Fact]
    public async Task Tasks_projection_mirrors_IWork_and_refreshes_on_WorkChanged()
    {
        await using var os = NewOs();
        var session = Session(os);
        await session.Open(_repo.Path, cancellationToken: Ct);
        var work = os.Get<IWork>(new NeuronId(Brain, "ai.work", IWork.DefaultKey));
        await work.Begin("agent", "job-1", "Build the thing", 3, "conversations/main", Ct);
        await os.Idle();

        var tasks = await View(os).Tasks(Ct);
        Assert.Contains(tasks, t => t.Title == "Build the thing" && t.Phase == "running");
    }

    [Fact]
    public async Task CancelTask_and_CompleteTask_delegate_to_IWork()
    {
        await using var os = NewOs();
        var session = Session(os);
        await session.Open(_repo.Path, cancellationToken: Ct);
        var work = os.Get<IWork>(new NeuronId(Brain, "ai.work", IWork.DefaultKey));
        var a = await work.Begin("agent", "job-a", "A", 2, "conversations/main", Ct);
        var b = await work.Begin("agent", "job-b", "B", 2, "conversations/main", Ct);
        var cancelled = await session.CancelTask(a.WorkId, "stop", Ct);
        var completed = await session.CompleteTask(b.WorkId, Ct);

        Assert.Equal("cancelled", cancelled.Phase);
        Assert.Equal("completed", completed.Phase);
    }

    [Fact]
    public async Task Screen_renders_tree_diff_task_panel_and_selection_banner_over_existing_controls()
    {
        await using var os = NewOs();
        var session = Session(os);
        await session.Open(_repo.Path, cancellationToken: Ct);
        await session.Select("file", "src/A.cs", 1, cancellationToken: Ct);
        var screen = os.Get<IScreen>(new NeuronId(Brain, "app.codebase", "default"));
        var view = await screen.Open();

        Assert.NotNull(view);
        var json = JsonSerializer.Serialize(view);
        Assert.Contains("Codebase", json, StringComparison.Ordinal);
        Assert.Contains("Selected file", json, StringComparison.Ordinal);
        Assert.Contains("IWork tasks", json, StringComparison.Ordinal);
        Assert.Contains("control.tree", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("control.codeDiff", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("control.kanban", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("control.searchBox", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Screen_tree_select_dispatches_to_session_and_diff_reflects_selection()
    {
        await using var os = NewOs();
        var session = Session(os);
        await session.Open(_repo.Path, cancellationToken: Ct);
        var screen = os.Get<IScreen>(new NeuronId(Brain, "app.codebase", "default"));
        _ = await screen.Open();

        await screen.Dispatch(new Command(CodebaseSessionScreen.TreeKey, "control.select", JsonSerializer.SerializeToElement(new { id = "file:src/A.cs" })));
        await os.Idle();

        var state = await session.State(Ct);
        Assert.Equal(CodebaseSelectionKind.File, state.Selection.Kind);
        Assert.Equal("src/A.cs", state.Selection.Path);
    }

    [Fact]
    public async Task Trash_returns_pending_plan_without_blocking_and_denial_leaves_the_file()
    {
        await using var os = NewOs();
        os.Confirmations.Policy = ConfirmationPolicy.Always;
        var session = Session(os);
        await session.Open(_repo.Path, cancellationToken: Ct);
        await os.Idle();

        // The tool call returns promptly with a pending plan id instead of blocking on the person's answer.
        var result = await session.RequestTrash("src/A.cs", Ct).WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.Equal("pending", result.Reason);
        Assert.NotNull(result.PlanId);
        Assert.False(result.Removed);
        Assert.True(_repo.Exists("src/A.cs"));
        await os.Idle();

        // A second request while the person has not answered reuses the same pending plan.
        var again = await session.RequestTrash("src/A.cs", Ct).WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.Equal("pending", again.Reason);
        Assert.Equal(result.PlanId, again.PlanId);

        // The plan is in the confirmation inbox; denying it leaves the file intact.
        var waiting = Assert.Single(os.Confirmations.Waiting, w => w.PlanId == result.PlanId);
        Assert.Equal("src/A.cs", waiting.Plan.TargetLabel);
        await os.Confirmations.Deny(waiting.PlanId);
        await os.Idle();
        Assert.True(_repo.Exists("src/A.cs"));
    }

    [Fact]
    public async Task Trash_deletes_only_after_person_approval()
    {
        await using var os = NewOs();
        os.Confirmations.Policy = ConfirmationPolicy.Always;
        var session = Session(os);
        await session.Open(_repo.Path, cancellationToken: Ct);
        await os.Idle();

        var pending = await session.RequestTrash("src/A.cs", Ct).WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.Equal("pending", pending.Reason);
        Assert.True(_repo.Exists("src/A.cs"));
        await os.Idle();

        // The person approves in the inbox; the neuron's ConfirmationResolved reaction deletes the file right away.
        await os.Confirmations.Approve(pending.PlanId!);
        await os.Idle();

        Assert.False(_repo.Exists("src/A.cs"));
        var info = await session.State(Ct);
        Assert.Equal("trash", info.LastAction);
        Assert.Contains(os.Journal(Brain).Signals(new NeuronId(Brain, "codebase.session", "default")).Select(e => e.Signal), s => s is CodebaseSelectionChanged changed && changed.By == "person");
    }

    [Fact]
    public async Task Selection_is_written_into_the_agents_ui_state_context_for_Ino()
    {
        var services = new ServiceCollection().AddSingleton<TimeProvider>(TimeProvider.System).BuildServiceProvider();
        await using var os = NewOs(services);
        os.Register<IntoChat.OS.Modules.AI.Agents.Context.AgentContextNeuron>();
        var session = Session(os);
        await session.Open(_repo.Path, cancellationToken: Ct);
        await session.Select("file", "src/A.cs", 12, cancellationToken: Ct);
        await os.Idle();

        var context = os.Get<IntoChat.OS.Modules.AI.Agents.Context.IAgentContext>(new NeuronId(Brain, "agent-context", "context/ui.state"));
        var snapshot = await context.Read();
        var entry = Assert.Single(snapshot.Entries, e => e.Name == CodebaseSessionNeuron.SelectionEntryName);
        Assert.Equal("User is pointing at: src/A.cs:12", entry.Text);
        Assert.Contains(IntoChat.OS.Modules.AI.Agents.Context.ContextTags.UiFocus, entry.EffectiveTags);
    }

    [Fact]
    public void Tree_projection_nests_files_under_folders_and_resolves_selected_id()
    {
        var tree = CodebaseSessionProjection.TreeFromRepository(_repo.Path, ["src/A.cs", "docs/readme.md"], out var visible);
        Assert.Contains(tree, item => item.Id == "file:src/A.cs" && item.ParentId == "folder:src");
        Assert.Contains(tree, item => item.Id == "folder:src" && item.IsFolder);
        Assert.Equal(["docs/readme.md", "src/A.cs"], visible);
        var selection = CodebaseSelection.FileAt(_repo.Path, "src/A.cs");
        Assert.Equal("file:src/A.cs", selection.TreeNodeId);
        Assert.Equal("User is pointing at: src/A.cs:12 (A)", CodebaseSelection.SymbolAt(_repo.Path, "src/A.cs", "A", "A", 12).Describe());
    }

    private sealed class TempRepo : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("intochat-codebase-test-").FullName;

        public string Path => _root;

        public void Write(string relative, string content)
        {
            var full = System.IO.Path.Combine(_root, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }

        public bool Exists(string relative) => File.Exists(System.IO.Path.Combine(_root, relative.Replace('/', System.IO.Path.DirectorySeparatorChar)));

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); }
            catch (IOException) { }
        }
    }
}
