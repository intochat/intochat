using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Flows;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Apps.Tests.Unit.Ino;

// The person-acting paths Ino drives, run against the real callees whose gates accept a person only through app.ino.
public sealed class InoRealCalleeFacts
{
    private static readonly BrainId Brain = new("local");

    private const string NotificationScript = """
        using System.Collections.Generic;
        using System.Threading;
        using System.Threading.Tasks;
        using IntoChat.Sdk;

        public static class OrchestrationScript
        {
            public static async Task<OrchestrationResult> RunAsync(ISandboxBrain os, string inputJson, CancellationToken ct)
            {
                await os.Notifications.NotifyAsync("Digest", "Ready", NotificationPriority.Normal, ct);
                return new OrchestrationResult(
                    Status: "succeeded",
                    Summary: "Notified",
                    Artifacts: [],
                    Metrics: new Dictionary<string, double> { ["count"] = 1 });
            }
        }
        """;

    [Fact]
    public async Task A_person_answers_a_task_question_through_ino_against_the_real_tasks_neuron()
    {
        await using var os = TestOS.Local();
        os.RegisterCatalog();
        os.Register<TasksNeuron>();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
        var tasks = os.Get<ITasks>(new NeuronId(Brain, "tasks", ITasks.DefaultKey));
        var task = await tasks.Create("Deploy budget app", "Pick an environment");
        await tasks.Ask(task.TaskId, new TaskAskPrompt("Which environment should I deploy to?", ["Sandbox", "Production"], 0));

        var ino = await os.Install<InoApp>();
        await ino.Request("answer-task-ask", new InoAnswerTaskAsk(TaskId: task.TaskId, Option: "Sandbox", OptionIndex: 0));

        var answered = await tasks.Read(task.TaskId);
        Assert.NotNull(answered);
        Assert.Null(answered.PendingAsk);
    }

    [Fact]
    public async Task A_person_pins_a_code_orchestration_through_ino_against_the_real_synapse()
    {
        var bridge = new SucceedingSandboxBridge();
        var services = new ServiceCollection()
            .AddSingleton(new AppPackageCompiler())
            .AddSingleton<ICodeOrchestrationAstSanitizer>(new CodeOrchestrationAstSanitizer())
            .AddSingleton<ISandboxRuntimeBridge>(bridge)
            .AddSingleton<IWorkspaceSandbox>(bridge)
            .AddSingleton<WorkspaceSandboxRouter>()
            .BuildServiceProvider();
        await using var os = TestOS.Local(o => o.Services = services);
        os.RegisterCatalog();
        os.Register<CodeOrchestrationSynapse>();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));

        var flowId = new NeuronId(Brain, CodeOrchestrationSynapse.Alias, "run-ino-pin");
        _ = await os.Get<ICodeOrchestration>(flowId).RunAsync("Digest", "Run digest", allowedContracts: ["notifications"], preauthoredScript: NotificationScript, ct: TestContext.Current.CancellationToken);
        await os.Idle();

        var ino = await os.Install<InoApp>();
        var screen = os.Get<IScreen>(new NeuronId(Brain, "app.ino", "default"));
        var pin = JsonSerializer.SerializeToElement(new InoPinArtifact(FlowId: flowId.ToString(), Alias: "daily.digest", Title: "Daily Digest"), JsonSerializerOptions.Web);

        // An agent acting for the same person pins nothing.
        using (os.Edge.Enter(os.Edge.Agent(new DigitalBrain.Access.Actor.Person("local", "local"), Brain, conversation: "main")))
        {
            try { await screen.Request("pin-artifact", pin); }
            catch (UnauthorizedAccessException) { }
            await os.Idle();
        }
        Assert.Null(ino.App.State.ActiveArtifact?.PinnedAppAlias);

        await ino.Request("pin-artifact", new InoPinArtifact(FlowId: flowId.ToString(), Alias: "daily.digest", Title: "Daily Digest"));

        var pinned = ino.App.State.ActiveArtifact;
        Assert.NotNull(pinned);
        Assert.Null(pinned.PinError);
        Assert.False(string.IsNullOrWhiteSpace(pinned.PinnedAppAlias));
    }

    private sealed class SucceedingSandboxBridge : ISandboxRuntimeBridge
    {
        public Task<SandboxDeploymentResult> DeployPackageAsync(
            string brainId, AppPackage package, byte[] assemblyBytes, string? stateJson, string? settingsJson, CancellationToken cancellationToken = default)
            => Task.FromResult(new SandboxDeploymentResult(true, null, [], [], [CodeOrchestrationScriptWrapper.Command], null));

        public Task<SandboxDeploymentResult> DeployScopedPackageAsync(
            BrainId brainId, AppPackage package, byte[] assemblyBytes, string? stateJson, string? settingsJson, IReadOnlyList<string> allowedContracts, CancellationToken cancellationToken = default)
            => Task.FromResult(new SandboxDeploymentResult(true, null, [], [], [CodeOrchestrationScriptWrapper.Command], null));

        public Task<SandboxDispatchResult> DispatchSignalAsync(string brainId, string appKey, string signalName, string payloadJson, CancellationToken cancellationToken = default)
            => Task.FromResult(new SandboxDispatchResult(false, null, null, null, "not used"));

        public Task<SandboxDispatchResult> DispatchScheduleAsync(string brainId, string appKey, string cron, CancellationToken cancellationToken = default)
            => Task.FromResult(new SandboxDispatchResult(false, null, null, null, "not used"));

        public Task<SandboxDispatchResult> DispatchCommandAsync(string brainId, string appKey, string command, string? payloadJson = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new SandboxDispatchResult(true, JsonSerializer.Serialize("""{"status":"succeeded","summary":"ok","artifacts":[],"metrics":{}}"""), null, null, null));

        public Task<DigitalBrain.UI.View?> RenderAsync(string brainId, string appKey, CancellationToken cancellationToken = default)
            => Task.FromResult<DigitalBrain.UI.View?>(null);

        public Task ForwardSignalAsync(string brainId, string signalName, string payloadJson, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task UnloadAsync(string brainId, string appKey, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }
}
