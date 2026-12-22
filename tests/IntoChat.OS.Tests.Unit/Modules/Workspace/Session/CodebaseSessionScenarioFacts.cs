using System.Text.Json;
using DigitalBrain;
using IntoChat.OS.Testing;
using IntoChat.OS.Testing.Scenarios;
using IntoChat.OS.UI;
using IntoChat.OS.Apps.Codebase;
using IntoChat.OS.Apps.Tests.Unit;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.Modules.Workspace.Session;
using IntoChat.OS.Tests.Support;

namespace IntoChat.OS.Tests.Unit.Modules.Workspace.Session;

/// <summary>
/// Runs the CodebaseScenarios (same code-first UiScenario set the Flutter driver reads through ScenarioJson) against
/// <see cref="CodebaseSessionScreen"/> on TestOS: an Act is the command the edge /act sends by key path; a Read is the visible
/// text of the target's subtree, children drawn in place.
/// </summary>
public sealed class CodebaseSessionScenarioFacts : IDisposable
{
    private static readonly BrainId Brain = new("local");
    private readonly IDisposable _person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", Brain));
    private readonly TempRepo _repo = new();

    public CodebaseSessionScenarioFacts()
    {
        _repo.Write("src/A.cs", "public class A { }");
        _repo.Write("docs/readme.md", "# Docs");
    }

    public void Dispose() => _person.Dispose();

    private sealed class CodebaseDriver(TestOS os, IScreen screen, BrainId brain) : IScenarioDriver
    {
        private string _last = "";
        public string Name => "kernel";

        public async Task Act(Act step, CancellationToken ct)
        {
            using (os.Edge.Enter(os.Edge.Person("local", "local", brain)))
            {
                await screen.Dispatch(new Command(step.Target, step.Signal, step.Args ?? JsonSerializer.SerializeToElement(new { })));
            }
            await os.Idle();
        }

        public async Task<string> Read(string target, CancellationToken ct)
        {
            using var person = os.Edge.Enter(os.Edge.Person("local", "local", brain));
            var view = await screen.Read() ?? throw new InvalidOperationException("The codebase screen has no view.");
            var texts = new List<string>();
            Collect(view.View, target, texts, inTarget: target == ".");
            if (texts.Count == 0 && target != ".")
            {
                throw new InvalidOperationException($"The codebase screen shows no text under '{target}'.");
            }
            _last = JsonSerializer.Serialize(new { target, texts });
            return string.Join("\n", texts);
        }

        // Reads the strings a node shows; a non-root target matches by key (the screen's tree/diff/tasks/search children).
        private static void Collect(JsonElement json, string target, List<string> texts, bool inTarget)
        {
            switch (json.ValueKind)
            {
                case JsonValueKind.Object:
                    var key = json.TryGetProperty("key", out var keyValue) && keyValue.ValueKind == JsonValueKind.String ? keyValue.GetString() : null;
                    var nextInTarget = inTarget || (target != "." && string.Equals(key, target, StringComparison.Ordinal));
                    foreach (var prop in json.EnumerateObject())
                    {
                        if (prop.Name is "key" or "kind" or "refKind" or "neuronUri" or "icon" or "tone" or "args" or "intent" or "resolve" or "onSubmit")
                        {
                            continue;
                        }
                        Collect(prop.Value, target, texts, nextInTarget);
                    }
                    if (nextInTarget && key is { Length: > 0 } && target == ".")
                    {
                        texts.Add(key);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var item in json.EnumerateArray()) { Collect(item, target, texts, inTarget); }
                    break;
                case JsonValueKind.String:
                    if (inTarget && json.GetString() is { Length: > 0 } text) { texts.Add(text); }
                    break;
            }
        }

        public Task<string?> Evidence(int stepIndex, CancellationToken ct)
            => Task.FromResult<string?>(_last.Length == 0 ? null : _last);
    }

    [Fact]
    public async Task Open_select_and_search_scenario_runs_on_the_kernel()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var os = NewOs();
        await os.Install<CodebaseSessionScreen>();
        var screen = os.Get<IScreen>(new NeuronId(Brain, "app.codebase", "default"));
        var driver = new CodebaseDriver(os, screen, Brain);
        var scenario = CodebaseScenarios.OpenSelectAndSearch(_repo.Path);
        var run = os.Get<IRun>(new NeuronId(Brain, "test.run", scenario.Name));

        RunVerdict verdict;
        using (os.Edge.Enter(os.Edge.Person("local", "local", Brain)))
        {
            verdict = await ScenarioRunner.Run(scenario, driver, run, ct);
        }

        Assert.True(verdict.Passed, $"{scenario.Name} failed at step {verdict.FailedStep}: {verdict.Reason}");
        var state = await os.Get<ICodebaseSession>(ICodebaseSession.Key(Brain)).State(ct);
        Assert.Equal(CodebaseSelectionKind.File, state.Selection.Kind);
        Assert.Equal("src/A.cs", state.Selection.Path);
    }

    [Fact]
    public async Task Task_panel_scenario_projects_work_into_the_board()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var os = NewOs();
        await os.Install<CodebaseSessionScreen>();
        var orchId = OrchestrationId.From("agent", "job-1").Value;
        var orch = os.Get<IOrchestrator>(new NeuronId(Brain, "ai.orchestrator", orchId));
        await orch.Start("agent", "job-1", "Fix the bug", "conversations/main", ct: ct);
        var screen = os.Get<IScreen>(new NeuronId(Brain, "app.codebase", "default"));
        var driver = new CodebaseDriver(os, screen, Brain);
        var scenario = CodebaseScenarios.TaskPanelProjection();
        var run = os.Get<IRun>(new NeuronId(Brain, "test.run", scenario.Name));

        RunVerdict verdict;
        using (os.Edge.Enter(os.Edge.Person("local", "local", Brain)))
        {
            verdict = await ScenarioRunner.Run(scenario, driver, run, ct);
        }

        Assert.True(verdict.Passed, $"{scenario.Name} failed at step {verdict.FailedStep}: {verdict.Reason}");
        var state = await os.Get<ICodebaseSession>(ICodebaseSession.Key(Brain)).State(ct);
        Assert.Contains(state.Tasks, t => t.Title == "Fix the bug");
    }

    [Fact]
    public void Scenarios_round_trip_through_ScenarioJson_for_the_Flutter_driver()
    {
        var scenarios = CodebaseScenarios.All(_repo.Path);
        var json = ScenarioJson.Write(scenarios);
        var read = ScenarioJson.Read(json);
        Assert.Equal(scenarios.Count, read.Count);
        Assert.Equal(scenarios[0].Name, read[0].Name);
        Assert.Equal("codebase", read[0].AppId);
        Assert.IsType<Act>(read[0].Steps[0]);
    }

    private static TestOS NewOs(IServiceProvider? services = null)
    {
        var os = TestOS.Local(b => b.Services = services);
        os.Register<CodebaseSessionNeuron>();
        os.Register<CodebaseSessionViewNeuron>();
        os.Register<OrchestratorNeuron>();
        os.Register<RunNeuron>();
        os.Register<TreeNeuron>().Register<DiffNeuron>().Register<KanbanNeuron>().Register<SearchBoxNeuron>();
        return os;
    }

    private sealed class TempRepo : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("intochat-codebase-scenario-").FullName;

        public string Path => _root;

        public void Write(string relative, string content)
        {
            var full = System.IO.Path.Combine(_root, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); }
            catch (IOException) { }
        }
    }
}
