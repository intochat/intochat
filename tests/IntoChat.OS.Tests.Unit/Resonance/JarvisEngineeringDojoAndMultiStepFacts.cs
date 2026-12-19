using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.AI.Venn;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Sandbox.Roslyn;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Resonance;

/// <summary>
/// Focused Resonance persistence, <see cref="IResonanceField"/> neuron, <see cref="InoGiDojoService"/>,
/// and unplugged-LLM 3-step dataflow execution facts.
/// </summary>
public sealed class JarvisEngineeringDojoAndMultiStepFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TimedGiDojoSession_IndexesRepoAndFigCraft_PersistsToDisk_HydratesOnColdBoot_AndWakesSettingsPlaybook()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ic-gi-dojo-" + Guid.NewGuid().ToString("N"));
        var miniRepo = Path.Combine(tempDir, "repo");
        var designDir = Path.Combine(tempDir, "design");
        var stateRoot = Path.Combine(tempDir, "state");
        Directory.CreateDirectory(Path.Combine(miniRepo, "src", "IntoChat.OS.Apps", "Settings"));
        Directory.CreateDirectory(Path.Combine(miniRepo, "ui", "lib"));
        Directory.CreateDirectory(designDir);
        Directory.CreateDirectory(stateRoot);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(miniRepo, "src", "IntoChat.OS.Apps", "Settings", "SettingsApp.cs"),
                "namespace IntoChat.OS.Apps; public sealed class SettingsApp { public void RenderSettings() { } }",
                Ct);
            await File.WriteAllTextAsync(Path.Combine(miniRepo, "ui", "lib", "intochat_os_ui.dart"), "class UiInlineSave {}\nclass UiStatusChip {}\n", Ct);
            await File.WriteAllTextAsync(Path.Combine(designDir, "figcraft.connect.json"), """{"links":[{"component":"Control/InlineSave","name":"UiInlineSave","template":"InlineSaveField(...)"}]}""", Ct);
            await File.WriteAllTextAsync(Path.Combine(designDir, "DESIGN.md"), "# Design\n## Typography\nInter only, never monospace. Use .Tabular() for numbers.\n", Ct);

            var brainId = new BrainId("dojo-jarvis");
            var home = new SovereignHome(SovereignPersistenceMode.PortableStateful, stateRoot, IsInMemory: false, MasterKeyCustodyKind.Configured);
            var custody = new ConfiguredMasterKeyCustody(RandomNumberGenerator.GetBytes(32));

            {
                var vectorStore1 = new SlabBrainVectorStore(home, custody);
                var casStore1 = new SealedCasBlobStore(home, custody);
                var csrStore1 = new SovereignGraphBCsrStore(home, custody);
                var coordinator1 = new BrainResonanceCoordinator(vectorStore: vectorStore1, csrStore: csrStore1, casStore: casStore1);
                var teacherClient = new StubTeacherPlaybookClient();
                var report = await coordinator1.IngestSourceAsync(
                    brainId,
                    miniRepo,
                    focusTopic: "Settings",
                    maxFiles: 128,
                    teacherClient: teacherClient,
                    sovereignHome: home,
                    ct: Ct);

                Assert.True(report.IndexedFiles >= 2);
                Assert.True(report.DistilledZettels >= 1);
                Assert.NotNull(report.CommitCid);
            }

            {
                var vectorStore2 = new SlabBrainVectorStore(home, custody);
                var casStore2 = new SealedCasBlobStore(home, custody);
                var csrStore2 = new SovereignGraphBCsrStore(home, custody);
                var coordinator2 = new BrainResonanceCoordinator(vectorStore: vectorStore2, csrStore: csrStore2, casStore: casStore2);

                await coordinator2.EnsureHydratedAsync(brainId, Ct);
                Assert.True(coordinator2.GetRegisteredZettels(brainId).Count >= 1);

                const string query = "Redesign settings with InlineSaveField and Inter font";
                var decision = await coordinator2.TryResolveSystemOneTurnAsync(
                    brainId,
                    query,
                    [HybridMemoryEmbedder.LocalDeterministicEmbed(query)],
                    ct: Ct);

                Assert.False(decision.HitFastPath);
                Assert.NotNull(decision.ResonantTopologyBlock);
                Assert.Contains("InlineSaveField", decision.ResonantTopologyBlock, StringComparison.Ordinal);
                Assert.Contains("zettel:settings-inlinesave", decision.ResonantTopologyBlock, StringComparison.Ordinal);
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private sealed class StubTeacherPlaybookClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, """
                [
                  {"knotId":"zettel:settings-inlinesave","summary":"Use InlineSaveField and Inter font with Tabular numbers in SettingsApp.","tiedTokens":["settings","inlinesavefield","inter","redesign"],"refPath":"src/IntoChat.OS.Apps/Settings/SettingsApp.cs"}
                ]
                """)));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var r = await GetResponseAsync(messages, options, cancellationToken);
            yield return new ChatResponseUpdate(ChatRole.Assistant, r.Text);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class ScriptedMultiStepTeacherChatClient : IChatClient
    {
        private readonly Queue<Func<ChatResponse>> _steps = new();
        private volatile bool _unplugged;
        private int _calls;

        public int Invocations => Volatile.Read(ref _calls);
        public void Unplug() => _unplugged = true;

        public void Enqueue3StepChain(string module, string expectedWorktreeId, string expectedSha, string expectedBranch)
        {
            _steps.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("c1_" + Guid.NewGuid().ToString("N")[..6], "ino_workbench_prepare_worktree", new Dictionary<string, object?> { ["goal"] = module })])));
            _steps.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("c2_" + Guid.NewGuid().ToString("N")[..6], "ino_workbench_write_file", new Dictionary<string, object?> { ["relativePath"] = "HOTFIX.txt", ["content"] = expectedSha, ["worktreeId"] = expectedWorktreeId })])));
            _steps.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("c3_" + Guid.NewGuid().ToString("N")[..6], "ino_workbench_commit_and_push_worktree", new Dictionary<string, object?> { ["worktreeId"] = expectedWorktreeId, ["commitMessage"] = expectedBranch })])));
            _steps.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant, $"Shipped {expectedBranch} ({expectedSha}) on {expectedWorktreeId} ({module}).")));
        }

        public void EnqueueDirect(string text) => _steps.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant, text)));

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            if (_unplugged) { throw new InvalidOperationException("LLM was invoked while unplugged!"); }
            return Task.FromResult(_steps.Count > 0 ? _steps.Dequeue()() : new ChatResponse(new ChatMessage(ChatRole.Assistant, "Done.")));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var resp = await GetResponseAsync(messages, options, cancellationToken);
            foreach (var m in resp.Messages) { yield return new ChatResponseUpdate(m.Role, m.Contents); }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class AmbientCaller(EdgeAuthority edge) : ICallerAmbient
    {
        public Caller? Current => edge.Current;
    }

    private sealed class MiniBrainObserver(BrainType[] types) : IBrainObserver
    {
        public IAsyncEnumerable<BrainInstance> Instances<T>(CancellationToken cancellationToken) where T : class => AsyncEnumerable.Empty<BrainInstance>();
        public IAsyncEnumerable<BrainInstance> Instances(string? type, CancellationToken cancellationToken = default) => AsyncEnumerable.Empty<BrainInstance>();
        public Task<BrainType[]> Types(CancellationToken cancellationToken = default) => Task.FromResult(types);
        public Task<string[]> Brains(CancellationToken cancellationToken = default) => Task.FromResult<string[]>([]);
        public Task<ObservedWire[]> Wires(CancellationToken cancellationToken = default) => Task.FromResult<ObservedWire[]>([]);
        public IAsyncEnumerable<SignalDelivery> Deliveries(CancellationToken cancellationToken = default) => AsyncEnumerable.Empty<SignalDelivery>();
        public Task<System.Text.Json.JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default) => Task.FromResult<System.Text.Json.JsonElement?>(null);
    }
}
