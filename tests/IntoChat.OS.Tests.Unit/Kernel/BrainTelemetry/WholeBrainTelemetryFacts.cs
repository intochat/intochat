using System.Collections.Concurrent;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Graph;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using Grpc.Core;
using IntoChat.CreativeStudio;
using IntoChat.OS.Apps;
using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Kernel.Platform.BrainTelemetry;
using IntoChat.OS.Kernel.Platform.Proto;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.OS.Tests.Unit.Kernel.BrainTelemetry;

public sealed class WholeBrainTelemetryFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task BuildSnapshotAndStreamEmitThreeTierGraphLiveSignalFlightsAndTopologyDeltas()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var hub = new BrainActivityHub(clock);
        var relateGraphs = new FakeRelateGraphs(
            new RelateGraphSnapshot(
                Nodes:
                [
                    new RelateGraphNode("n1", ["Project"], new Dictionary<string, object?> { ["name"] = "WholeBrain3D" }),
                    new RelateGraphNode("n2", ["Module"], new Dictionary<string, object?> { ["name"] = "CreativeStudio" }),
                ],
                Relationships:
                [
                    new RelateGraphRelationship("r1", "USES", "n1", "n2", new Dictionary<string, object?>()),
                ],
                LabelCounts: new Dictionary<string, int> { ["Project"] = 1, ["Module"] = 1 },
                IsAvailable: true));

        await using var harness = CreateTelemetryHarness(clock, hub, relateGraphs, new VaultMaskingRedactor());
        using (harness.EnterOwner())
        {
            var memory = harness.Os.Get<IMemory>(new NeuronId(OwnerBrain, "ai.memory", IMemory.DefaultKey));
            _ = await memory.RememberRule("Architecture", "Always keep 3D brain telemetry reactive.", scope: "owner", importance: 9);
            _ = await memory.RememberFact("Stack", "Flutter custom RenderBox renders 3D neurons at 60fps.", importance: 8);
            _ = await memory.RecordEpisode("ino", "Inspected whole-brain causal chain.", importance: 7);
            _ = await memory.LinkEntities("WholeBrain3D", "renders", "CreativeStudio", weight: 0.9);

            const string scriptSource = """
                using DigitalBrain;
                using IntoChat.OS.Modules.Flutter.Conversations;

                await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
                {
                    if (ev.Signal.ExperienceId == "telemetry-probe")
                    {
                        var conv = Brain.Get<IConversation>(IConversation.KeyOf(ev.Signal.Id));
                        await conv.PostReply("telemetry-probe", "ok", ct: ct);
                    }
                }
                """;
            var host = harness.Os.Get<IBehaviorHost>(new NeuronId(OwnerBrain, "behavior.host", IBehaviorHost.DefaultKey));
            var mount = await host.Mount(
                "telemetry-probe",
                scriptSource,
                AppPackageCompiler.ComputeSha256(scriptSource),
                experienceId: "into-chat/telemetry",
                ct: Ct);
            Assert.True(mount.Succeeded, string.Join("; ", mount.Errors));
        }

        // 1. Build 3-tier snapshot and verify Tier 0 (cortical lobes), Tier 1 (twins + mounted & builtin behaviors), Tier 2 (Memory + RelateDB)
        var snapshot = await harness.GraphService.BuildSnapshotAsync("owner", includeTier2Constellations: true, Ct);
        Assert.True(snapshot.ServerTimeMs > 0);

        Assert.Contains(snapshot.Nodes, n => n.Tier == 0 && n.Id == "lobe:chat" && n.Kind == "lobe");
        Assert.Contains(snapshot.Nodes, n => n.Tier == 0 && n.Id == "lobe:memory" && n.Kind == "lobe");
        Assert.Contains(snapshot.Nodes, n => n.Tier == 0 && n.Id == "lobe:relatedb" && n.Kind == "lobe");

        Assert.Contains(snapshot.Nodes, n => n.Tier == 1 && n.Id == "behavior:telemetry-probe" && n.Kind == "behavior_script" && n.Active);
        Assert.Contains(snapshot.Nodes, n => n.Tier == 1 && n.Kind == "builtin_behavior");

        Assert.Contains(snapshot.Nodes, n => n.Tier == 2 && n.Kind == "memory_rule" && n.LobeId == "lobe:memory");
        Assert.Contains(snapshot.Nodes, n => n.Tier == 2 && n.Kind == "memory_fact" && n.LobeId == "lobe:memory");
        Assert.Contains(snapshot.Nodes, n => n.Tier == 2 && n.Kind == "memory_episode" && n.LobeId == "lobe:memory");
        Assert.Contains(snapshot.Nodes, n => n.Tier == 2 && n.Kind == "memory_entity" && n.Label == "WholeBrain3D");
        Assert.Contains(snapshot.Nodes, n => n.Tier == 2 && n.Id == "relate:n1" && n.Kind == "relate_node");
        Assert.Contains(snapshot.Edges, e => e.Kind == "relate_link" && e.Label == "USES");
        Assert.Contains(snapshot.Edges, e => e.Kind == "memory_link" && e.Label == "renders");

        // 2. Open live StreamAsync, record runtime BrainActivityEvents, and verify initial Snapshot + live SignalFlightProto batch emission
        var streamWriter = new CapturingStreamWriter();
        using var streamCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var streamTask = harness.GraphService.StreamAsync(
            new StreamBrainActivityRequest
            {
                BrainId = "owner",
                IncludeTier2Constellations = true,
                ReplaySeconds = 0,
            },
            streamWriter,
            streamCts.Token);

        var firstFrame = await streamWriter.WaitForFrameAsync(index: 0, Ct);
        Assert.Equal(BrainActivityFrameProto.PayloadOneofCase.Snapshot, firstFrame.PayloadCase);
        Assert.NotEmpty(firstFrame.Snapshot.Nodes);

        var sourceId = new NeuronId(OwnerBrain, "ino.router", "default");
        var targetId = new NeuronId(OwnerBrain, "ai.memory", "default");
        hub.Record(new BrainActivityEvent(
            Kind: BrainActivityKind.NeuronInvoke,
            BrainId: OwnerBrain,
            SourceNeuron: sourceId,
            TargetNeuron: targetId,
            ContractOrSignal: "IntoChat.OS.Modules.AI.Memory.IMemory",
            Method: "RecallPack",
            TraceId: "trace-live-42",
            DurationUs: 320,
            IsError: false,
            Timestamp: clock.GetUtcNow()));

        var flight = await streamWriter.WaitForFlightAsync("trace-live-42", Ct);
        Assert.Equal("neuron_invoke", flight.Kind);
        Assert.Equal(sourceId.ToString(), flight.SourceId);
        Assert.Equal(targetId.ToString(), flight.TargetId);
        Assert.Equal("IMemory.RecallPack", flight.Label);
        Assert.Equal("trace-live-42", flight.TraceId);
        Assert.Equal(320, flight.DurationUs);

        await streamCts.CancelAsync();
        try { await streamTask; }
        catch (OperationCanceledException) { }

        // 3. Verify 30s replay buffer, causal trace chain, and minimal topology delta calculation
        Assert.Contains(hub.GetReplay("owner", replaySeconds: 30), f => f.TraceId == "trace-live-42");
        Assert.Single(hub.GetTraceChain("owner", "trace-live-42"));

        var nextSnapshot = await harness.GraphService.BuildSnapshotAsync("owner", includeTier2Constellations: true, Ct);
        var delta = WholeBrainGraphService.ComputeDelta(snapshot, nextSnapshot, clock.GetUtcNow().ToUnixTimeMilliseconds());
        Assert.NotNull(delta);
        Assert.Contains(delta!.UpsertedEdges, e => e.Kind == "call" && e.SourceId == sourceId.ToString() && e.TargetId == targetId.ToString());
    }

    [Fact]
    public async Task InspectElementMasksAllVaultSecretsAcrossNeuronStateMemoryPayloadAndBehaviorSource()
    {
        const string openAiSecret = "sk-live-SUPER-SECRET-TOKEN-9988776655";
        const string githubSecret = "ghp_ULTRA_SECRET_PAT_112233445566";

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 13, 0, 0, TimeSpan.Zero));
        var hub = new BrainActivityHub(clock);
        var redactor = new VaultMaskingRedactor(openAiSecret, githubSecret);
        var relateGraphs = new FakeRelateGraphs(new RelateGraphSnapshot([], [], new Dictionary<string, int>(), IsAvailable: false));

        var scriptWithCommentSecret = $$"""
            using DigitalBrain;
            // Embedded test credential comment: {{githubSecret}} and {{openAiSecret}}
            await foreach (var _ in Brain.On<IntoChat.OS.Modules.Flutter.Conversations.ExperienceRequestRouted>(ct: ct))
            {
            }
            """;

        await using var harness = CreateTelemetryHarness(clock, hub, relateGraphs, redactor);
        harness.Os.Register<SecretBearingProbeNeuron>();

        var probeNeuronId = new NeuronId(OwnerBrain, "test.secret-probe", "default");

        string memoryNodeElementId;
        using (harness.EnterOwner())
        {
            await harness.Os.Get<ISecretBearingProbe>(probeNeuronId)
                .Seed($"Bearer {openAiSecret}", $"token={githubSecret}");

            var memory = harness.Os.Get<IMemory>(new NeuronId(OwnerBrain, "ai.memory", IMemory.DefaultKey));
            var savedNote = await memory.RememberRule(
                "API Config",
                $"Upstream header uses {openAiSecret} and pat {githubSecret}.",
                scope: "owner",
                importance: 5);
            memoryNodeElementId = $"mem:note:{savedNote.Id}";

            var host = harness.Os.Get<IBehaviorHost>(new NeuronId(OwnerBrain, "behavior.host", IBehaviorHost.DefaultKey));
            var mounted = await host.Mount(
                "telemetry-secret-check",
                scriptWithCommentSecret,
                AppPackageCompiler.ComputeSha256(scriptWithCommentSecret),
                ct: Ct);
            Assert.True(mounted.Succeeded, string.Join("; ", mounted.Errors));
        }

        hub.Record(new BrainActivityEvent(
            Kind: BrainActivityKind.NeuronInvoke,
            BrainId: OwnerBrain,
            SourceNeuron: new NeuronId(OwnerBrain, "ino.router", "default"),
            TargetNeuron: probeNeuronId,
            ContractOrSignal: "ISecretBearingProbe",
            Method: "Ping",
            TraceId: "trace-secret-1",
            DurationUs: 95,
            IsError: false,
            Timestamp: clock.GetUtcNow()));

        // NEG-1a: Inspect live neuron whose persisted state contains raw vault secrets
        var neuronInspection = await harness.GraphService.InspectElementAsync(
            new InspectBrainElementRequest
            {
                BrainId = "owner",
                ElementId = probeNeuronId.ToString(),
                TraceId = "trace-secret-1",
            },
            Ct);
        AssertNoRawSecrets(neuronInspection, openAiSecret, githubSecret);
        Assert.Contains("[REDACTED]", neuronInspection.StateJson, StringComparison.Ordinal);
        Assert.Single(neuronInspection.CausalChain);

        // NEG-1b: Inspect Tier 2 memory note whose body/stateJson contains raw vault secrets
        var memoryInspection = await harness.GraphService.InspectElementAsync(
            new InspectBrainElementRequest
            {
                BrainId = "owner",
                ElementId = memoryNodeElementId,
            },
            Ct);
        AssertNoRawSecrets(memoryInspection, openAiSecret, githubSecret);
        Assert.Contains("[REDACTED]", memoryInspection.StateJson, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", memoryInspection.PayloadJson, StringComparison.Ordinal);

        // NEG-1c: Inspect mounted behavior script whose C# source contains raw vault secrets
        var behaviorInspection = await harness.GraphService.InspectElementAsync(
            new InspectBrainElementRequest
            {
                BrainId = "owner",
                ElementId = "behavior:telemetry-secret-check",
            },
            Ct);
        AssertNoRawSecrets(behaviorInspection, openAiSecret, githubSecret);
        Assert.Contains("[REDACTED]", behaviorInspection.CsharpSource, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildSnapshotAndComputeDeltaIncludeObservatorySummaryAndResonanceMetadata()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 16, 8, 0, 0, TimeSpan.Zero));
        var hub = new BrainActivityHub(clock);
        var relateGraphs = new FakeRelateGraphs(new RelateGraphSnapshot([], [], new Dictionary<string, int>(), IsAvailable: false));

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["IntoChatOS:Topology"] = "sovereign",
                ["IntoChatOS:Kernel:Instance"] = "b",
            })
            .Build();
        var pinVaultReader = new PinVaultStatusReader(
            statusJsonReader: _ => Task.FromResult<string?>("""{"version":1,"entries":[{"name":"github-pat","receiver_present":true}]}"""),
            timeProvider: clock);
        var fakePool = new FakeCompartmentSlotPool(new CompartmentPoolSnapshot(
            Connected: true,
            Paused: false,
            PoolRamLimitBytes: 4096L * 1024 * 1024,
            LiveRamUsedBytes: 1024L * 1024 * 1024,
            PoolCpuLimitCores: 4.0,
            ActiveSlots: 2,
            ParkedSlots: 1,
            QueuedExecCount: 0,
            Slots: []));

        await using var harness = CreateTelemetryHarness(
            clock,
            hub,
            relateGraphs,
            new VaultMaskingRedactor(),
            services =>
            {
                services.AddSingleton<IConfiguration>(config);
                services.AddSingleton(pinVaultReader);
                services.AddSingleton<ICompartmentSlotPool>(fakePool);
            });

        var coordinator = harness.Services.GetRequiredService<BrainResonanceCoordinator>();
        _ = await coordinator.ObserveKnotAsync(
            OwnerBrain,
            new KnotObservation("knot:observatory-probe", KnotModality.ToolBinding, null, "kernel/telemetry", ["knot:anchor-a"], OutcomeScore: 0.9f, Summary: "Observatory probe knot"),
            Ct);
        var arena = coordinator.ArenaFor(OwnerBrain);
        arena.InhibitNode("knot:observatory-probe", "knot:anchor-a", -0.85f);
        _ = await coordinator.ResonateFromSensoryInputAsync(
            OwnerBrain,
            [new float[16]],
            extraSeeds: [("knot:observatory-probe", 0.9f), ("knot:anchor-a", 0.8f)],
            forceVizPublish: true,
            ct: Ct);

        var snap1 = await harness.GraphService.BuildSnapshotAsync("owner", includeTier2Constellations: true, Ct);
        Assert.NotNull(snap1.Observatory);
        Assert.Equal("Locked", snap1.Observatory.PinVaultStatus);
        Assert.Equal(2, snap1.Observatory.ActiveCompartments);
        Assert.Equal(1, snap1.Observatory.ParkedCompartments);
        Assert.Equal(1024.0, snap1.Observatory.PoolRamUsedMb, 1);
        Assert.Equal(4096.0, snap1.Observatory.PoolRamLimitMb, 1);
        Assert.Equal("os-a:ready,os-b:ready", snap1.Observatory.ReplicaStatus);
        Assert.Equal("os-b", snap1.Observatory.ActiveReplica);
        Assert.True(snap1.Observatory.KnotCount > 0);

        Assert.Contains(snap1.Nodes, n => n.Id == "res:knot:observatory-probe" && n.KnotModality == "rule");
        Assert.Contains(snap1.Nodes, n => n.Id == "res:gi:scorecard" && n.KnotModality == "abstraction" && n.IsStablePattern);
        Assert.Contains(snap1.Edges, e => e.Id.StartsWith("res:", StringComparison.Ordinal) && e.Kind == "hebbian" && e.Weight >= 0.1 && e.Weight <= 4.0);

        // Identical observatory emits no observatory delta; observatory change emits delta with updated summary.
        var snapWarm = await harness.GraphService.BuildSnapshotAsync("owner", includeTier2Constellations: true, Ct);
        var deltaNoObsChange = WholeBrainGraphService.ComputeDelta(snap1, snapWarm, clock.GetUtcNow().ToUnixTimeMilliseconds());
        Assert.Null(deltaNoObsChange?.Observatory);

        var snapSame = await harness.GraphService.BuildSnapshotAsync("owner", includeTier2Constellations: true, Ct);
        Assert.Null(WholeBrainGraphService.ComputeDelta(snapWarm, snapSame, clock.GetUtcNow().ToUnixTimeMilliseconds()));

        // Observatory change alone triggers a delta carrying the updated summary.
        fakePool.Snapshot = fakePool.Snapshot with { ActiveSlots = 3, LiveRamUsedBytes = 1536L * 1024 * 1024 };
        var snapUpdated = await harness.GraphService.BuildSnapshotAsync("owner", includeTier2Constellations: true, Ct);
        var delta = WholeBrainGraphService.ComputeDelta(snapSame, snapUpdated, clock.GetUtcNow().ToUnixTimeMilliseconds());
        Assert.NotNull(delta);
        Assert.NotNull(delta!.Observatory);
        Assert.Equal(3, delta.Observatory.ActiveCompartments);
        Assert.Equal(1536.0, delta.Observatory.PoolRamUsedMb, 1);
    }

    private static void AssertNoRawSecrets(InspectBrainElementReply reply, params string[] secrets)
    {
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, reply.StateJson, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, reply.PayloadJson, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, reply.CsharpSource, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, reply.FeatureSource, StringComparison.Ordinal);
        }
    }

    private static TelemetryTestHarness CreateTelemetryHarness(
        TimeProvider clock,
        BrainActivityHub hub,
        IRelateGraphs relateGraphs,
        ISecretRedactor redactor,
        Action<IServiceCollection>? configureOverrides = null)
    {
        TestOS? osRef = null;
        var config = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(clock);
        services.AddSingleton(hub);
        services.AddSingleton<IBrainActivityTap>(hub);
        services.AddSingleton(relateGraphs);
        services.AddSingleton(_ => osRef!.Edge);
        services.AddSingleton<INeuronProxies>(_ => osRef!.Proxies);

        CreativeStudioModule.ConfigureServices(services, config);
        ShippedShellAppsModule.ConfigureServices(services, config);
        AppsModule.ConfigureServices(services, config);
        AIModule.ConfigureServices(services, config);
        RoslynModule.ConfigureServices(services, config);

        services.RemoveAll<ISecretRedactor>();
        services.AddSingleton(redactor);
        configureOverrides?.Invoke(services);

        var provider = services.BuildServiceProvider();
        var os = TestOS.Local(options =>
        {
            options.DefaultBrain = OwnerBrain;
            options.Services = provider;
            options.Start = clock.GetUtcNow();
        });
        osRef = os;

        os.RegisterCatalog();
        os.Register(typeof(AppsModule).Assembly);
        os.Register(typeof(AIModule).Assembly);
        os.Register(typeof(CreativeStudioModule).Assembly);

        var graphService = new WholeBrainGraphService(os, provider, hub, clock);
        return new TelemetryTestHarness(os, provider, graphService);
    }

    [DigitalBrain.Contracts.NeuronAlias("test.secret-probe"), DigitalBrain.Contracts.DefaultNeuronType("test.secret-probe")]
    public interface ISecretBearingProbe
    {
        Task Seed(string authHeader, string backupToken);
    }

    private sealed record SecretBearingProbeState(string AuthHeader = "", string BackupToken = "")
    {
        public SecretBearingProbeState() : this("", "") { }
    }

    [Neuron("test.secret-probe")]
    private sealed class SecretBearingProbeNeuron : Neuron<SecretBearingProbeState>, ISecretBearingProbe
    {
        public Task Seed(string authHeader, string backupToken)
            => Store(new SecretBearingProbeState(authHeader, backupToken));
    }

    private sealed class TelemetryTestHarness(TestOS os, ServiceProvider services, WholeBrainGraphService graphService) : IAsyncDisposable
    {
        public TestOS Os { get; } = os;
        public IServiceProvider Services { get; } = services;
        public WholeBrainGraphService GraphService { get; } = graphService;

        public IDisposable EnterOwner() => Os.Edge.Enter(Os.Edge.Person("owner", "owner", OwnerBrain));

        public async ValueTask DisposeAsync()
        {
            await Os.DisposeAsync();
            await services.DisposeAsync();
        }
    }

    private sealed class FakeRelateGraphs(RelateGraphSnapshot snapshot) : IRelateGraphs
    {
        private readonly FakeRelateGraphStore _store = new(snapshot);
        public IRelateGraphStore For(BrainId brain) => _store;
    }

    private sealed class FakeRelateGraphStore(RelateGraphSnapshot snapshot) : IRelateGraphStore
    {
        public bool IsAvailable => snapshot.IsAvailable;
        public string? UnavailableReason => snapshot.UnavailableReason;

        public Task<RelateQueryResult> QueryAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, CancellationToken ct = default)
            => Task.FromResult(new RelateQueryResult([], [], 0));

        public Task<RelateQueryResult> QueryBoundedAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters, RelateQueryBounds bounds, CancellationToken ct = default)
            => Task.FromResult(new RelateQueryResult([], [], 0));

        public Task<RelateQueryResult> UpsertNodeAsync(string label, string keyProperty, object keyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
            => Task.FromResult(new RelateQueryResult([], [], 0));

        public Task<RelateQueryResult> UpsertRelationshipAsync(string fromLabel, string fromKeyProperty, object fromKeyValue, string relationshipType, string toLabel, string toKeyProperty, object toKeyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
            => Task.FromResult(new RelateQueryResult([], [], 0));

        public Task<RelateGraphSnapshot> SnapshotAsync(int maxNodes = 200, int maxRelationships = 400, CancellationToken ct = default)
            => Task.FromResult(snapshot);

        public void Dispose() { }
    }

    private sealed class VaultMaskingRedactor(params string[] secrets) : ISecretRedactor
    {
        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(text))
            {
                return ValueTask.FromResult(text);
            }

            var current = text;
            foreach (var secret in secrets)
            {
                if (!string.IsNullOrEmpty(secret))
                {
                    current = current.Replace(secret, "[REDACTED]", StringComparison.Ordinal);
                }
            }
            return ValueTask.FromResult<string?>(current);
        }

        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }

    private sealed class FakeCompartmentSlotPool(CompartmentPoolSnapshot snapshot) : ICompartmentSlotPool
    {
        public CompartmentPoolSnapshot Snapshot { get; set; } = snapshot;

        public Task<CompartmentPoolSnapshot> GetPoolSnapshotAsync(string? projectFilter = null, CancellationToken ct = default)
            => Task.FromResult(Snapshot);

        public Task<CompartmentSlotLease> AcquireAsync(string holder, string projectSlugOrPath, string? branchName = null, IReadOnlyList<string>? extraAllowedHosts = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<CompartmentExecResult> ExecAsync(string holder, string slotId, IReadOnlyList<string> command, string? workingDirectory = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<string> ReadReadOnlyMainFileAsync(string projectSlugOrPath, string relativePath, int? startLine = null, int? endLine = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<CompartmentSlotLease> ParkAsync(string holder, string slotId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<CompartmentSlotLease> ResumeAsync(string holder, string slotId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task ReleaseAsync(string holder, string slotId, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class CapturingStreamWriter : IServerStreamWriter<BrainActivityFrameProto>
    {
        private readonly ConcurrentQueue<BrainActivityFrameProto> _frames = new();
        private readonly SemaphoreSlim _signal = new(0);

        public WriteOptions? WriteOptions { get; set; }

        public Task WriteAsync(BrainActivityFrameProto message)
        {
            _frames.Enqueue(message);
            _signal.Release();
            return Task.CompletedTask;
        }

        public Task WriteAsync(BrainActivityFrameProto message, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return WriteAsync(message);
        }

        public async Task<BrainActivityFrameProto> WaitForFrameAsync(int index, CancellationToken ct)
        {
            while (_frames.Count <= index)
            {
                await _signal.WaitAsync(TimeSpan.FromSeconds(5), ct);
            }
            return _frames.ElementAt(index);
        }

        public async Task<SignalFlightProto> WaitForFlightAsync(string traceId, CancellationToken ct)
        {
            while (true)
            {
                var match = _frames
                    .Where(static f => f.PayloadCase == BrainActivityFrameProto.PayloadOneofCase.Flights)
                    .SelectMany(static f => f.Flights.Flights)
                    .FirstOrDefault(f => f.TraceId == traceId);
                if (match is not null)
                {
                    return match;
                }
                if (!await _signal.WaitAsync(TimeSpan.FromSeconds(5), ct))
                {
                    throw new TimeoutException($"Timed out waiting for Flight '{traceId}' from WholeBrainGraphService.StreamAsync.");
                }
            }
        }
    }
}
