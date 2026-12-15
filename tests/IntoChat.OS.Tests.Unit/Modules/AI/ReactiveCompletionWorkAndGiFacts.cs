using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using DigitalBrain;
using DigitalBrain.Components;
using DigitalBrain.Signals.Watch;
using DigitalBrain.Testing;
using DigitalBrain.State;
using IntoChat.Aspire.Hosting;
using IntoChat.OS.Kernel.Mcp.Tools;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.AI.Tests;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Tests.Unit.Modules.AI;

public sealed class ReactiveCompletionWorkAndGiFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void YarpFrontRaisesActivityTimeoutToThirtyMinutes()
    {
        Assert.Equal(TimeSpan.FromMinutes(30), AspireModuleHosting.FrontActivityTimeout);
    }

    [Fact]
    public void AppToolNameMatchesOperationToolBuildToolName()
    {
        Assert.Equal("markdraw_sync_scene", AppToolName.For("app.markdraw", "sync-scene"));
        Assert.Equal("markdraw_sync_scene", OperationTool.BuildToolName("app.markdraw", "sync-scene"));
        Assert.Equal("markdraw_save", AppToolName.For("apps/markdraw", "save"));
        Assert.Equal(OperationTool.BuildToolName("app.markdraw", "save"), AppToolName.For("markdraw", "save"));
    }

    [Fact]
    public void AppBundleFromScreenPopulatesTypedComponentManifestOperationsAndKnotModalityAcceptsStringJson()
    {
        _ = IntoChat.Markdraw.Screens.MarkdrawApp.Bundle;
        var manifest = ComponentManifests.Of(new ComponentId("app.markdraw"));
        Assert.NotNull(manifest);
        Assert.Contains(manifest!.Operations, static op => op.Name == "sync-scene" && op.SignalAlias == "markdraw.sync-scene" && op.ParametersJson is { Length: > 2 });
        Assert.Contains(manifest.Operations, static op => op.Name == "save" && op.SignalAlias == "markdraw.save");

        var obs = System.Text.Json.JsonSerializer.Deserialize<KnotObservation>(
            """{"PrimaryKnotId":"zettel:test","Modality":"StablePattern","ContentCasSha256":null,"EnvironmentAnchor":"main","TiedKnotIds":[]}""");
        Assert.NotNull(obs);
        Assert.Equal(DigitalBrain.Graph.KnotModality.StablePattern, obs!.Modality);
    }

    [Fact]
    public void KnotIngestionPrioritizesContractsAndNeuronsOverRootDotfiles()
    {
        Assert.Equal(0, KnotSourceIngestionPipeline.ScoreSampleForTeacherDistillation(".gitignore"));
        Assert.Equal(0, KnotSourceIngestionPipeline.ScoreSampleForTeacherDistillation(".editorconfig"));

        var contractScore = KnotSourceIngestionPipeline.ScoreSampleForTeacherDistillation("src/Modules/AI/Contracts/Memory/IWork.cs");
        var neuronScore = KnotSourceIngestionPipeline.ScoreSampleForTeacherDistillation("src/Modules/AI/Memory/WorkNeuron.cs");
        var plainMdScore = KnotSourceIngestionPipeline.ScoreSampleForTeacherDistillation("docs/notes.md");

        Assert.True(contractScore > neuronScore);
        Assert.True(neuronScore > plainMdScore);
    }

    [Fact]
    public async Task WorkAwaitResolvesImmediatelyViaSignalWatchWithoutPolling()
    {
        var brain = new BrainId("reactive-work");
        await using var os = TestOS.Local(o => o.DefaultBrain = brain);
        os.Register<WorkNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        var work = os.Brain.Get<IWork>(IWork.DefaultKey);
        var started = await work.Begin("ino.workbench", "build-1", "dotnet build", total: 2, "conversations/main", Ct);

        var awaitTask = ReactiveWaitTools.AwaitWorkCoreAsync(
            work,
            new ClusterSignalWatch(os.ClusterListeners),
            started.WorkId,
            timeoutSeconds: 10,
            stopOnBlocked: true,
            NullLogger.Instance,
            Ct);

        await work.Advance(started.WorkId, 1, 1, Ct);
        await work.Complete(started.WorkId, Ct);

        var outcome = await awaitTask;
        Assert.True(outcome.Settled);
        Assert.False(outcome.TimedOut);
        Assert.Equal("completed", outcome.Phase);
        Assert.Equal(2, outcome.Done);
    }

    [Fact]
    public async Task ClosedInstalledAppOperationsStayOffInitialActiveToolsButUnlockViaToolsSearch()
    {
        ComponentManifests.Register(new ComponentManifest(
            Id: new ComponentId("app.markdraw_probe"),
            Face: new ComponentFace("Markdraw Probe"),
            Operations:
            [
                new OperationSpec("open", "Open a .markdraw architecture canvas"),
                new OperationSpec("sync-scene", "Sync markdraw scene elements"),
            ]));

        var brain = new BrainId("tool-search-probe");
        TestOS? osRef = null;
        var step = 0;
        List<string[]> seenPerStep = [];

        var client = new SteppedChatClient((messages, options) =>
        {
            var currentStep = Interlocked.Increment(ref step);
            var activeNames = (options?.Tools ?? []).OfType<AIFunction>().Select(static t => t.Name).ToArray();
            seenPerStep.Add(activeNames);

            if (currentStep == 1)
            {
                return new ChatResponse(new ChatMessage(ChatRole.Assistant, [
                    new FunctionCallContent("call-1", AgentToolSet.ToolsSearchName, new Dictionary<string, object?> { ["query"] = "markdraw_probe sync" }),
                ]));
            }

            return new ChatResponse(new ChatMessage(ChatRole.Assistant, "Unlocked markdraw_probe."));
        });

        var services = new ServiceCollection();
        services.AddOptions<AIOptions>();
        services.AddSingleton<IAiCredentials>(new FixedAiCredentials());
        services.AddSingleton<ModelCatalog>();
        services.AddSingleton<IChatClient>(client);
        services.AddSingleton<DigitalBrain.Neurons.INeuronProxies>(_ => osRef!.Proxies);
        services.AddSingleton(_ => osRef!.Edge);
        services.AddSingleton<DigitalBrain.Runtime.Http.Surface.NeuronSurface>(_ => new DigitalBrain.Runtime.Http.Surface.NeuronSurface(
            osRef!.Proxies,
            osRef!,
            callers: osRef!.Callers));
        await using var sp = services.BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = brain;
            o.Services = sp;
        });
        osRef = os;
        os.Register<WorkNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        var loop = new AgentTurnLoop(sp);
        var plan = new TurnPlan(
            ScopeId: brain.Value,
            Conversation: $"{brain.Value}/conversations/main",
            RunId: "run-search-1",
            Transcript: [],
            Summary: null,
            Input: new AiMessage("user", [new AiText("Sketch architecture in markdraw")]),
            Instructions: "Be concise.",
            Contexts: [],
            Model: null,
            Options: null,
            MaxModelCalls: 4,
            Streaming: false)
        {
            IncludeComponentOperations = true,
            RequestedContracts = [typeof(IWork).FullName!],
        };

        await foreach (var _ in loop.Run(plan, Ct)) { }

        Assert.Equal(2, seenPerStep.Count);
        // Step 1: closed app is NOT in initial activeTools, keeping initial prompt lean.
        Assert.DoesNotContain("markdraw_probe_sync_scene", seenPerStep[0]);
        // Step 2: tools_search("markdraw_probe sync") discovered and activated the closed app's operation in 1 step!
        Assert.Contains("markdraw_probe_sync_scene", seenPerStep[1]);
    }

    [Fact]
    public async Task ResonanceFieldReactivelyObservesPassingCommitsAndInhibitsFailedCommands()
    {
        var brain = new BrainId("gi-closed-loop");
        var coordinator = new BrainResonanceCoordinator();
        var services = new ServiceCollection()
            .AddSingleton(coordinator)
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = brain;
            o.Services = services;
        });
        os.Register<ResonanceFieldNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        var field = os.Brain.Get<IResonanceField>(IResonanceField.DefaultKey);

        // Directly invoke reactive handlers via brain signal dispatch through a stub publisher neuron
        os.Register<StubDevBoxSignalEmitter>();
        var emitter = os.Brain.Get<IStubDevBoxEmitter>("main");

        await emitter.EmitCommit("ino/fast-loop", "abc123456789", Ct);
        await os.Idle();
        var snapAfterCommit = await field.Snapshot(Ct);
        Assert.True(snapAfterCommit.ActivePlaybookCount >= 1);
        Assert.Contains(snapAfterCommit.PlaybookIds, static id => id.Contains("abc123456789", StringComparison.Ordinal));

        await emitter.EmitFailedCommand("dotnet test Broken.csproj", 1, Ct);
        await os.Idle();
        var arena = coordinator.ArenaFor(brain);
        Assert.True(arena.TotalEdgeCount > 0);
    }

    [DigitalBrain.Contracts.DefaultNeuronType("devbox"), DigitalBrain.Contracts.DefaultNeuronKey("main")]
    public interface IStubDevBoxEmitter
    {
        Task EmitCommit(string branch, string sha, CancellationToken ct = default);
        Task EmitFailedCommand(string target, int exitCode, CancellationToken ct = default);
    }

    [DigitalBrain.Neurons.Neuron("devbox")]
    private sealed class StubDevBoxSignalEmitter : DigitalBrain.Neurons.Neuron, IStubDevBoxEmitter, IDevBox
    {
        public async Task EmitCommit(string branch, string sha, CancellationToken ct = default)
            => await Publish(new DevBoxGitChanged("main", "git-commit", branch, sha, "wt-1", DateTimeOffset.UtcNow));

        public async Task EmitFailedCommand(string target, int exitCode, CancellationToken ct = default)
            => await Publish(new DevBoxWorkspaceMutated("main", "exec", target, "wt-1", exitCode, DateTimeOffset.UtcNow));

        public Task<DevBoxInfo> EnsureReady(DevBoxSpec? spec = null, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<DevBoxInfo> Status(CancellationToken ct = default) => throw new NotImplementedException();
        public Task Hibernate(CancellationToken ct = default) => throw new NotImplementedException();
        public Task GitInit(string defaultBranch = "main", CancellationToken ct = default) => throw new NotImplementedException();
        public Task GitClone(string repoSlugOrUrl, string? branch = null, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<WorktreeLease> ForkWorktree(string branchName, string baseRef = "main", CancellationToken ct = default) => throw new NotImplementedException();
        public Task<string> GitDiff(string? worktreeId = null, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<string> GitCommit(string message, string? worktreeId = null, CancellationToken ct = default) => throw new NotImplementedException();
        public Task GitPush(string branch, string expectedCommitSha, string? worktreeId = null, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<string[]> ListFiles(string relativeDir = ".", string? worktreeId = null, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<string> ReadFile(string relativePath, string? worktreeId = null, CancellationToken ct = default) => throw new NotImplementedException();
        public Task WriteFile(string relativePath, string content, string? worktreeId = null, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<DevBoxCommandResult> Exec(string executable, string[] args, string? workingSubdir = null, string? worktreeId = null, int timeoutSeconds = 300, CancellationToken ct = default) => throw new NotImplementedException();
    }

    private sealed class ClusterSignalWatch(DigitalBrain.Kernel.IClusterListeners listeners) : DigitalBrain.Signals.Watch.ISignalWatch
    {
        public async IAsyncEnumerable<T> On<T>(
            object neuron,
            Func<Task> onSubscribed,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
            where T : DigitalBrain.Signal
        {
            _ = neuron;
            var ch = System.Threading.Channels.Channel.CreateUnbounded<T>();
            await using var reg = await listeners.Listen<T>(
                "test-watch-" + Guid.NewGuid().ToString("N"),
                (_, sig, _) =>
                {
                    ch.Writer.TryWrite(sig);
                    return Task.CompletedTask;
                });
            await onSubscribed();
            await foreach (var item in ch.Reader.ReadAllAsync(cancellationToken))
            {
                yield return item;
            }
        }
    }

    private sealed class SteppedChatClient(Func<IEnumerable<ChatMessage>, ChatOptions?, ChatResponse> handler) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(handler(messages, options));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var resp = await GetResponseAsync(messages, options, cancellationToken);
            foreach (var u in resp.ToChatResponseUpdates())
            {
                yield return u;
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
