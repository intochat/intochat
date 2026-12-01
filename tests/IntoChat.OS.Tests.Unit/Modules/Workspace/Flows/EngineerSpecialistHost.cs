using System.Diagnostics;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using DigitalBrain.Flows;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Tests.Support.Fakes;
using IntoChat.OS.Tests.Support.Fakes.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Flows;

// One engineering run on TestOS worked by the scripted Engineer specialist: the catalog family, the AI module (conversations and
// the shared agent engine) and the engineering ports a fact hands in. The model is the script; nothing reaches a network.
internal sealed class EngineerSpecialistHost : IAsyncDisposable
{
    public static readonly BrainId Brain = new("owner");

    private readonly ServiceProvider _services;
    private readonly IDisposable _person;

    private EngineerSpecialistHost(TestOS os, ServiceProvider services, EngineerSpecialistScript script, RecordingChatClient chat)
    {
        Os = os;
        _services = services;
        Script = script;
        Chat = chat;
        _person = os.Edge.Enter(DigitalBrain.Testing.TestCallers.Stand(os.Edge.Person("owner", "owner", Brain), DigitalBrain.Access.Standing.Owner));
    }

    public TestOS Os { get; }

    public EngineerSpecialistScript Script { get; }

    // Every model turn the seats took, with the model the seat asked for.
    public RecordingChatClient Chat { get; }

    public IFlows Flows => Os.Get<IFlows>(IFlows.Key(Brain.Value));

    public IEngineerRuns Runs => Os.Get<IEngineerRuns>(IEngineerRuns.Key(Brain.Value));

    public IConfirmationInbox Inbox => Os.Get<IConfirmationInbox>(new NeuronId(Brain, "runtime.confirmations", IConfirmations.ConfirmationsNeuronKey));

    public sealed record Ports(
        IWorkTree WorkTree,
        IWorkspaceSandbox Build,
        ILiveVerifier Live,
        IEngineerPlanner? Planner = null,
        IWorktreeRoslyn? Roslyn = null,
        IReadOnlyDictionary<string, string?>? Settings = null,
        Action<IServiceCollection>? More = null);

    public static EngineerSpecialistHost Start(EngineerSpecialistScript script, Ports ports)
    {
        TestOS? os = null;
        var chat = new RecordingChatClient(new ScriptedChatClient(script.Script));
        var services = new ServiceCollection();
        services.AddOptions();
        services.AddSingleton(_ => os!.Edge);
        services.AddSingleton(_ => os!.Callers);
        services.AddSingleton(_ => os!.Proxies);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(ports.Settings ?? new Dictionary<string, string?>()).Build());
        new FakeSet().Llm(script.Script).Apply(services);
        services.AddSingleton<IChatClient>(chat);
        services.AddSingleton(ports.WorkTree);
        services.AddSingleton(ports.Planner ?? new OneSlicePlanner());
        services.AddSingleton(ports.Build);
        services.AddSingleton(ports.Live);
        services.AddSingleton(ports.Roslyn ?? new WorktreeRoslynAnalyzer());
        ports.More?.Invoke(services);
        services.AddEngineering();
        services.AddSingleton<TimeProvider>(_ => os!.Clock);
        var root = services.BuildServiceProvider();
        os = TestOS.Local(options => options.Services = root);
        os.Register(typeof(Signal).Assembly);
        foreach (var assembly in new[] { typeof(AppsModule), typeof(IntoChat.OS.Modules.AI.AIModule), typeof(IntoChat.OS.Modules.Flutter.FlutterModule) }
                     .Concat(CatalogFamily.Modules).Select(static m => m.Assembly).Distinct())
        {
            os.Register(assembly);
        }

        return new EngineerSpecialistHost(os, root, script, chat);
    }

    public async Task<string> Start(
        string goal,
        int candidates = 1,
        bool requireRatification = false,
        EngineerVerificationPolicy? verification = null,
        EngineeringHarnessKind harness = EngineeringHarnessKind.InoNative,
        string[]? cleanupTargets = null,
        EngineerTaskSlice[]? slices = null,
        string backend = "LocalGit")
    {
        var started = await Runs.StartEngineerRun(new EngineerDelegationRequest(
            RepoSlug: "os",
            Goal: goal,
            ParallelInstances: candidates,
            Backend: backend,
            RunId: Script.RunKey,
            RequirePlanRatification: requireRatification,
            Harness: harness,
            CleanupTargets: cleanupTargets,
            Slices: slices,
            Verification: verification), TestContext.Current.CancellationToken);
        // Started is all Start proves: a scripted seat can end a run that is meant to fail (a refused plan, a refused edit) before
        // the start summary is taken, so the run's own outcome is asserted by the fact from Settled, not here.
        Assert.False(string.IsNullOrWhiteSpace(started.FlowId), started.SummaryText);
        return started.FlowId;
    }

    // Where a run settles: it ended, or it waits for a person at the approval gate or for the plan's ratification in work.
    public async Task<FlowView> Settled(string flowId)
    {
        var ct = TestContext.Current.CancellationToken;
        FlowView? view = null;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(60))
        {
            await Os.Idle();
            view = await Flows.Read(flowId, ct);
            if (view is { Status: FlowStatus.Failed or FlowStatus.Completed or FlowStatus.Cancelled }
                || view is { Status: FlowStatus.Waiting, WaitingStep: not null and not EngineerFlow.Work }
                || view is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.Work, ConfirmationPlanId: { } plan } && plan.StartsWith("plan:ratify:", StringComparison.Ordinal))
            {
                return view;
            }

            await Task.Delay(20, ct);
        }

        throw new TimeoutException($"The run did not settle: {(view is null ? "no view" : Describe(view))}");
    }

    public async Task<EngineerRun> Run(string flowId)
        => JsonSerializer.Deserialize<EngineerRun>((await Os.Get<IFlowStarter>(NeuronId.Parse(flowId)).Head()).InnerJson, EngineerFlow.Json)!;

    // What each call to the tool answered, as readable text: a JSON answer is unescaped (a refusal's quotes and apostrophes read
    // as written) and a JSON string answer is unwrapped.
    public IReadOnlyList<string> Results(string tool) => [.. Script.Results(tool).Select(Readable)];

    private static readonly JsonSerializerOptions ReadableJson = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Readable(string result)
    {
        for (var depth = 0; depth < 3; depth++)
        {
            try
            {
                using var doc = JsonDocument.Parse(result);
                if (doc.RootElement.ValueKind == JsonValueKind.String)
                {
                    result = doc.RootElement.GetString()!;
                    continue;
                }

                return JsonSerializer.Serialize(doc.RootElement, ReadableJson);
            }
            catch (JsonException)
            {
                return result;
            }
        }

        return result;
    }

    public string Describe(FlowView view)
        => $"{view.Status} at {view.WaitingStep ?? view.Current}: {view.Detail}" + Environment.NewLine
            + string.Join(Environment.NewLine, Script.Script.Calls.Select(static call => $"{call.Name} -> {call.ResultText}"));

    public async ValueTask DisposeAsync()
    {
        _person.Dispose();
        await Os.DisposeAsync();
        await _services.DisposeAsync();
    }

    // A throwaway repository with a bare origin; the worktrees lease from it and publish to the origin.
    public static (string BareOrigin, string Checkout, WorkTreeService WorkTree) Repository(
        string root,
        WorkTreeBackendKind backend = WorkTreeBackendKind.LocalGit,
        IReadOnlyDictionary<string, string>? seed = null)
    {
        var bareOrigin = Path.Combine(root, "origin.git");
        var checkout = Path.Combine(root, "source-repo");
        var home = Path.Combine(root, "home");
        Directory.CreateDirectory(bareOrigin);
        Directory.CreateDirectory(checkout);
        Directory.CreateDirectory(home);

        Git(bareOrigin, "init", "--bare", "--initial-branch=main");
        Git(checkout, "init", "--initial-branch=main");
        Git(checkout, "config", "user.name", "Repo Owner");
        Git(checkout, "config", "user.email", "owner@example.test");
        Directory.CreateDirectory(Path.Combine(checkout, "code"));
        File.WriteAllText(Path.Combine(checkout, "code", "Calculator.cs"), Calculator());
        foreach (var (path, content) in seed ?? new Dictionary<string, string>())
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(checkout, path))!);
            File.WriteAllText(Path.Combine(checkout, path), content);
        }

        Git(checkout, "add", ".");
        Git(checkout, "commit", "-m", "Initial commit");
        Git(checkout, "remote", "add", "origin", bareOrigin);
        Git(checkout, "push", "-u", "origin", "main");

        var workTree = new WorkTreeService(options: new WorkTreeOptions
        {
            HomeDirectory = home,
            Backend = backend,
            VolumeMountRoot = Path.Combine(root, "volumes"),
            VerifyFormatting = false,
        });
        workTree.RegisterRepository(new RegisteredRepository("os", checkout, DefaultBaseBranch: "main", RemoteCloneUrl: bareOrigin));
        return (bareOrigin, checkout, workTree);
    }

    public static string Calculator(string members = "") => $$"""
        namespace Demo;

        public static class Calculator
        {
            public static int Add(int a, int b) => a + b;
        {{members}}
        }
        """;

    public static string Git(string workingDirectory, params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args) { psi.ArgumentList.Add(arg); }
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start git.");
        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        if (proc.ExitCode != 0) { throw new InvalidOperationException($"git {string.Join(' ', args)} failed ({proc.ExitCode}): {stderr}\n{stdout}"); }
        return stdout;
    }

    // The planner the run asks when the specialist has not drafted a plan: one slice owning Calculator.cs.
    internal sealed class OneSlicePlanner : IEngineerPlanner
    {
        public Task<EngineerTaskPlan> PlanAsync(string repositoryId, string goal, IReadOnlyList<string> allowedExtensions, int maxChangedFiles, CancellationToken ct = default)
            => Task.FromResult(new EngineerTaskPlan(
                Goal: goal,
                ArchitectureSummary: "Update Calculator.cs.",
                CriticReview: "Approved.",
                Transcript: [],
                Tasks: [new("t1", "Change Calculator", "csharp", ["code/Calculator.cs"], [], goal)]));
    }

    internal sealed class GreenBuild : IWorkspaceSandbox
    {
        private int _calls;

        public WorkspaceSandboxKind Kind => WorkspaceSandboxKind.LocalSlot;

        public int Calls => Volatile.Read(ref _calls);

        // Red for the worktrees whose path a fact names; green otherwise.
        public Func<string, bool> Fails { get; set; } = static _ => false;

        public Task<EngineerBuildReport?> Build(string worktreePath, IReadOnlyList<string> changedFiles, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult<EngineerBuildReport?>(Fails(worktreePath)
                ? new EngineerBuildReport(false, true, false, false, 4, 1, 0, 0, ["CalculatorFacts.Multiplies"], 10, "1 test failed: CalculatorFacts.Multiplies.")
                : new EngineerBuildReport(true, true, true, true, 4, 0, 0, 0, [], 10, "Build & tests passed."));
        }
    }

    internal sealed class GreenLive : ILiveVerifier
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task<EngineerLiveReport> VerifyLiveAsync(string worktreePath, string goal, IReadOnlyList<string> changedFiles, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult(new EngineerLiveReport(true, true, true, true, 0, 0, 0, 0, [], [], "Live verify green."));
        }
    }

    // The scripted chat client, recording the model each seat's turn asked for.
    internal sealed class RecordingChatClient(IChatClient inner) : IChatClient
    {
        private readonly Lock _gate = new();
        private readonly List<string?> _models = [];

        public IReadOnlyList<string?> Models
        {
            get
            {
                lock (_gate) { return [.. _models]; }
            }
        }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            lock (_gate) { _models.Add(options?.ModelId); }
            return inner.GetResponseAsync(messages, options, cancellationToken);
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            lock (_gate) { _models.Add(options?.ModelId); }
            return inner.GetStreamingResponseAsync(messages, options, cancellationToken);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => inner.GetService(serviceType, serviceKey);

        public void Dispose() { }
    }
}
