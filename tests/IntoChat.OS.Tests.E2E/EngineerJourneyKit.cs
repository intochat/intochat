using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Flows;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using IntoChat.OS.Modules.UI;
using IntoChat.OS.Tests.Support;
using IntoChat.OS.Tests.Support.Fakes;
using IntoChat.OS.Tests.Support.Fakes.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Tests.E2E;

// What the Engineer journeys share: a seeded MathKit repository with a bare origin, the engineering services with the scripted
// @engineer specialist on the shared agent engine, and the polls a person does while a run works.
internal static class EngineerJourneyKit
{
    public const string CalculatorPath = "modules/MathKit/Calculator.cs";
    public const string VectorPath = "modules/MathKit/Vector2Int.cs";
    public const string LegacyPath = "modules/MathKit/LegacyObsoleteMath.cs";

    public const string Calculator = """
        namespace MathKit;

        public static class Calculator
        {
            public static int Add(int a, int b) => a + b;
        }
        """;

    public static IConfiguration Configuration() => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["IntoChatOS:Engineer:RunTestSuites"] = "false" })
        .Build();

    public static (string BareOrigin, string SourceRepo, string WorkTreeHome, string VolumeRoot) SeedMathKit(string baseDir, bool withVectorAndLegacy = false)
    {
        var bareOrigin = Path.Combine(baseDir, "origin.git");
        var sourceRepo = Path.Combine(baseDir, "repo");
        var wtHome = Path.Combine(baseDir, "wt-home");
        var volRoot = Path.Combine(baseDir, "volumes");
        foreach (var dir in new[] { bareOrigin, sourceRepo, wtHome, volRoot })
        {
            Directory.CreateDirectory(dir);
        }

        RunGit(bareOrigin, ["init", "--bare", "--initial-branch=main"]);
        RunGit(sourceRepo, ["init", "--initial-branch=main"]);
        RunGit(sourceRepo, ["config", "user.name", "OS Owner"]);
        RunGit(sourceRepo, ["config", "user.email", "owner@intochat.test"]);

        var projDir = Path.Combine(sourceRepo, "modules", "MathKit");
        Directory.CreateDirectory(projDir);
        File.WriteAllText(Path.Combine(sourceRepo, ".gitignore"), "bin/\nobj/\nartifacts/\n");
        File.WriteAllText(
            Path.Combine(projDir, "MathKit.csproj"),
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <ImplicitUsings>enable</ImplicitUsings>
                <Nullable>enable</Nullable>
                <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(projDir, "Calculator.cs"), Calculator);
        if (withVectorAndLegacy)
        {
            File.WriteAllText(Path.Combine(projDir, "Vector2Int.cs"), "namespace MathKit;\n\npublic readonly record struct Vector2Int(int X, int Y);\n");
            File.WriteAllText(
                Path.Combine(projDir, "LegacyObsoleteMath.cs"),
                "namespace MathKit;\n\npublic static class LegacyObsoleteMath\n{\n    public static int Obsolete() => -1;\n}\n");
        }

        RunGit(sourceRepo, ["add", "."]);
        RunGit(sourceRepo, ["commit", "-m", "Initial compilable MathKit library"]);
        RunGit(sourceRepo, ["remote", "add", "origin", bareOrigin]);
        RunGit(sourceRepo, ["push", "-u", "origin", "main"]);
        return (bareOrigin, sourceRepo, wtHome, volRoot);
    }

    public static WorkTreeService WorkTree(IConfiguration configuration, string sourceRepo, string bareOrigin, string workTreeHome, string volumeRoot, WorkTreeBackendKind backend = WorkTreeBackendKind.ContainerVolume)
    {
        var workTree = new WorkTreeService(
            configuration: configuration,
            options: new WorkTreeOptions
            {
                HomeDirectory = workTreeHome,
                VolumeMountRoot = volumeRoot,
                Backend = backend,
                VerifyFormatting = false,
            });
        workTree.RegisterRepository(new RegisteredRepository(Id: "os", LocalPath: sourceRepo, DefaultBaseBranch: "main", RemoteCloneUrl: bareOrigin));
        return workTree;
    }

    // The engineering services with the run's collaborators the journey registers, and the scripted specialist on the shared agent
    // engine (FakeSet.Llm). Every model turn is also recorded so a journey can read the seat's instructions.
    public static ServiceProvider Services(EngineerSpecialistScript script, ModelCalls calls, Action<IServiceCollection> register)
    {
        var services = new ServiceCollection();
        TestOSSlot.AddTo(services);
        register(services);
        services.AddEngineering();
        new FakeSet().Llm(script.Script).Apply(services);
        services.RemoveAll<IChatClient>();
        services.AddSingleton<IChatClient>(new RecordingScriptedClient(new ScriptedChatClient(script.Script), calls));
        return services.BuildServiceProvider();
    }

    public static TestOS RegisterEngineering(this TestOS os, params Type[] extraAssemblies)
    {
        TestOSSlot.Bind(os);
        os.Register(typeof(AIModule).Assembly);
        os.RegisterCatalog();
        os.Register(typeof(IntoChat.OS.Modules.Runs.RunsModule).Assembly);
        os.Register(typeof(IntoChat.OS.Modules.Authoring.AuthoringModule).Assembly);
        os.Register(typeof(IntoChat.OS.Modules.Diagnostics.DiagnosticsModule).Assembly);
        os.Register(typeof(UiModule).Assembly);
        foreach (var type in extraAssemblies)
        {
            os.Register(type.Assembly);
        }

        return os;
    }

    // Polls the run the way a person watching it would, until `done` holds or the run ends.
    public static async Task<EngineerRunSummary> Until(TestOS os, IEngineerRuns runs, string flowId, Func<EngineerRunSummary, bool> done, CancellationToken ct)
    {
        EngineerRunSummary last = await runs.InspectEngineerRun(flowId, ct);
        for (var poll = 0; poll < 400; poll++)
        {
            await os.Idle();
            last = await runs.InspectEngineerRun(flowId, ct);
            if (done(last) || last.Status is FlowStatus.Failed or FlowStatus.Completed)
            {
                return last;
            }

            await Task.Delay(50, ct);
        }

        return last;
    }

    public static Task<EngineerRunSummary> UntilApprovalGate(TestOS os, IEngineerRuns runs, string flowId, CancellationToken ct)
        => Until(os, runs, flowId, static s => s.Status == FlowStatus.Waiting && s.CurrentStage == "approval-gate", ct);

    public static Task<EngineerRunSummary> UntilEnded(TestOS os, IEngineerRuns runs, string flowId, CancellationToken ct)
        => Until(os, runs, flowId, static _ => false, ct);

    public static async Task<JsonElement[]> Instances(TestOS os, string flowId)
    {
        var head = await os.Get<IFlowStarter>(NeuronId.Parse(flowId)).Head();
        using var doc = JsonDocument.Parse(head.InnerJson);
        return [.. doc.RootElement.GetProperty("instances").EnumerateArray().Select(static i => i.Clone())];
    }

    // One AST-safe member edit through engineer_worktree_roslyn_batch_edit.
    public static EngineerSpecialistScript AddMember(this EngineerSpecialistScript script, int candidate, string path, string typeName, string memberName, string source)
        => script.Call(EngineerSpecialistScript.Worktree + "roslyn_batch_edit", new
        {
            key = script.RunKey,
            candidate,
            edits = new[] { new { kind = "add_or_replace_member", path, typeName, memberName, source } },
        });

    // Commit, build, live-verify, self-review and ask for approval of the candidate's head commit.
    public static EngineerSpecialistScript ShipsForApproval(this EngineerSpecialistScript script, int candidate, string summary)
        => script.Commit(candidate, summary).Build(candidate).VerifyLive(candidate).SelfReview(candidate).RequestApproval(candidate);

    // What each gate rule tells the model when it refuses a call (the rule's own message in EngineerGates).
    public static class Gate
    {
        public const string OwnConversation = "only this run's own Engineer conversation calls its workbench";
        public const string PlanRatified = "a person has not ratified the plan yet";
        public const string NoWorktree = "has no worktree on this run";
        public const string CandidateCommitted = "has no commit yet";
        public const string BuildNotRun = "build-and-test has not run for the head commit";
        public const string LiveFailed = "live verification failed for the head commit";
        public const string EditPassesGates = "the edit does not pass the gates";
    }

    // A refused call comes back to the model as a tool error carrying the broken rule's message.
    public static void AssertRefused(string toolResult, string gateMessage)
    {
        Assert.Contains("\"isError\":true", toolResult, StringComparison.Ordinal);
        Assert.Contains(gateMessage, toolResult, StringComparison.Ordinal);
    }

    public static void AssertAccepted(string toolResult)
        => Assert.DoesNotContain("\"isError\":true", toolResult, StringComparison.Ordinal);

    public static void ClearReadOnlyAttributes(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            try
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    public static string RunGit(string workingDirectory, IReadOnlyList<string> args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start git.");
        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed ({proc.ExitCode}): {stderr}\n{stdout}");
        }

        return stdout;
    }

    // The services the run's planner sees: the scripted model belongs to the @engineer seat, so the planner drafts with its own
    // model (an Architect + Critic fake) or, with none, synthesizes the plan from the live CodeGraph.
    public static IServiceProvider PlannerServices(IServiceProvider services, IModelInference? plannerModel = null)
        => new PlannerView(services, plannerModel);

    private sealed class PlannerView(IServiceProvider inner, IModelInference? plannerModel) : IServiceProvider
    {
        public object? GetService(Type serviceType)
            => serviceType == typeof(IModelInference) ? plannerModel : inner.GetService(serviceType);
    }

    // The TestOS the services were built for, as the shared runtime fixture wires it: its proxies, edge and callers are resolved
    // from the service root once the TestOS exists (the AI module's neuron surface asks the root for them).
    internal sealed class TestOSSlot
    {
        private TestOS? _os;

        private TestOS Os => _os ?? throw new InvalidOperationException("The TestOS was not bound; call RegisterEngineering first.");

        public static void AddTo(IServiceCollection services)
        {
            var slot = new TestOSSlot();
            services.AddSingleton(slot);
            services.AddSingleton<INeuronProxies>(_ => slot.Os.Proxies);
            services.AddSingleton(_ => slot.Os.Edge);
            services.AddSingleton<ICallerAmbient>(_ => slot.Os.Callers);
        }

        public static void Bind(TestOS os)
        {
            if (os.Services.GetService(typeof(TestOSSlot)) is TestOSSlot slot)
            {
                slot._os = os;
            }
        }
    }

    // What every model turn was given: the instructions and the messages, in order.
    internal sealed class ModelCalls
    {
        private readonly ConcurrentQueue<RecordedChatCall> _calls = new();

        public IReadOnlyList<RecordedChatCall> All => [.. _calls];

        public void Add(RecordedChatCall call) => _calls.Enqueue(call);

        // The instructions, system and user text every model turn read.
        public string Context() => string.Join(
            "\n",
            _calls.SelectMany(static c => new[] { c.Instructions ?? string.Empty }
                .Concat(c.Messages.Where(static m => m.Role == ChatRole.System || m.Role == ChatRole.User).Select(static m => m.Text))));
    }

    private sealed class RecordingScriptedClient(ScriptedChatClient inner, ModelCalls calls) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var list = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
            calls.Add(new RecordedChatCall([.. list], options?.Instructions, [.. (options?.Tools ?? []).Select(static tool => tool.Name)]));
            return inner.GetResponseAsync(list, options, cancellationToken);
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var list = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
            calls.Add(new RecordedChatCall([.. list], options?.Instructions, [.. (options?.Tools ?? []).Select(static tool => tool.Name)]));
            await foreach (var update in inner.GetStreamingResponseAsync(list, options, cancellationToken).ConfigureAwait(false))
            {
                yield return update;
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
            => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : inner.GetService(serviceType, serviceKey);

        public void Dispose()
        {
            // Registered as a singleton across turns.
        }
    }
}
