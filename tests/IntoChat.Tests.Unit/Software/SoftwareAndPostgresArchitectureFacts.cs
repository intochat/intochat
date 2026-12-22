using System.Security;
using System.Text;
using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Persistence;
using IntoChat.Host.Custody;
using IntoChat.Host.Observability;
using IntoChat.Host.Persistence;
using IntoChat.Host.Provisioning;
using IntoChat.Host.Runtime;
using IntoChat.Host.Strategies;
using IntoChat.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.Modules.Infrastructure.Storage;
using IntoChat.Modules.Workspace.DevBox;
using IntoChat.Software;
using IntoChat.State;
using Npgsql;

namespace IntoChat.Tests.Unit.Software;

public sealed class SoftwareAndPostgresArchitectureFacts : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "ic-soft-pg-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void SoftwareProvisioner_DiscoversAll23PackagesAndWritesAtomicStageZeroLock()
    {
        var repoRoot = FindRepoRoot();
        var lockPath = Path.Combine(_tempDir, "state", "software.lock");
        var softwareLock = new StageZeroSoftwareLock(lockPath);
        var provisioner = new SoftwareProvisioner(softwareLock);

        var discovered = provisioner.Discover(Path.Combine(repoRoot, "software"));
        Assert.True(discovered.Count >= 23, $"Expected >= 23 packages, found {discovered.Count}.");
        Assert.Contains(discovered, static p => p.Descriptor.Id.FullName == "postgres/postgres");
        Assert.Contains(discovered, static p => p.Descriptor.Id.FullName == "hanzhad/pin-vault");
        Assert.Contains(discovered, static p => p.Descriptor.Id.FullName == "zaneris/passenger" && p.Descriptor.Isolation == SoftwareIsolation.DevContainer);
        Assert.Contains(discovered, static p => p.Descriptor.Id.FullName == "intochat/calculator");

        var written = provisioner.SyncLock(discovered);
        var reloaded = softwareLock.Read();
        Assert.Equal(written.Count, reloaded.Count);
    }

    [Fact]
    public void KnowledgeMerger_PreservesNonWeightedSynapsesAndHandlesMultiSynapseRouteCollisions()
    {
        var brain = new BrainId("test");
        var from = new NeuronId(brain, "call", "c1");
        var to = new NeuronId(brain, "memory", "m1");
        var custom = new CustomPassthroughSynapse(new SynapseId("custom-1"), from, to);
        var existingA = WeightedSynapse.Plastic<TestCallSignal>(new SynapseId("w-a"), from, to, baseWeight: 0.5f, personalDelta: 0.2f);
        var existingB = WeightedSynapse.Pin<TestCallSignal>(new SynapseId("w-b"), from, to);
        var incoming = new[] { WeightedSynapse.Plastic<TestCallSignal>(new SynapseId("w-a"), from, to, baseWeight: 0.7f, personalDelta: 0.0f) };

        var report = KnowledgeMerger.Merge([custom, existingA, existingB], incoming);
        Assert.Equal(3, report.PreservedSynapses.Count);
        Assert.Contains(report.PreservedSynapses, static s => s is CustomPassthroughSynapse);
        Assert.Equal(2, report.MergedSynapses.Count);
        var mergedA = Assert.Single(report.MergedSynapses, static s => s.Id.Value == "w-a");
        Assert.Equal(0.7f, mergedA.BaseWeight);
        Assert.Equal(0.2f, mergedA.PersonalDelta);
    }

    [Fact]
    public void SignalCircuitBreaker_TripsOnHopCountOver16OrRateBurstAndRecordsFlightEntry()
    {
        var logPath = Path.Combine(_tempDir, "logs", "flight.jsonl");
        var recorder = new LocalFlightRecorder(logPath);
        var breaker = new SignalCircuitBreaker(recorder, ratePerSecond: 2, burstCapacity: 2);

        Assert.True(breaker.Evaluate("intochat/calls", hopCount: 4, causeId: "c1").Allowed);
        Assert.False(breaker.Evaluate("intochat/calls", hopCount: 17, causeId: "c2").Allowed);

        _ = breaker.Evaluate("intochat/memory", hopCount: 1, causeId: "c3");
        _ = breaker.Evaluate("intochat/memory", hopCount: 1, causeId: "c4");
        Assert.False(breaker.Evaluate("intochat/memory", hopCount: 1, causeId: "c5").Allowed);
        Assert.Contains(recorder.Snapshot(), static e => e.EventType == SignalCircuitBreaker.ScriptCircuitTrippedEvent);
    }

    [Fact]
    public void SlotProxyAuthBridge_EnforcesHttpsAndSniDestinationHostAllowlist()
    {
        var bridge = new SlotProxyAuthBridge([]);
        var secret = new VaultSecretRef("pinvault://github-pat");

        _ = Assert.Throws<SecurityException>(() =>
            bridge.RegisterRoute(new SlotProxyApiRoute("bad-http", new Uri("http://api.github.com"), secret)));
        _ = Assert.Throws<SecurityException>(() =>
            bridge.RegisterRoute(new SlotProxyApiRoute("bad-loopback", new Uri("https://localhost:8443"), secret)));
        _ = Assert.Throws<SecurityException>(() =>
            bridge.RegisterRoute(new SlotProxyApiRoute("bad-sni", new Uri("https://evil.example.com"), secret, AllowedDestinationHosts: ["api.github.com"])));

        bridge.RegisterRoute(new SlotProxyApiRoute("api.github.com", new Uri("https://api.github.com"), secret, AllowedDestinationHosts: ["*.github.com"]));
    }

    [Fact]
    public async Task EmbeddedPostgresRuntime_BootsNativePostgres17AndPersistsConcurrentOrleansAndBrainState()
    {
        var home = new SovereignHome(SovereignPersistenceMode.PortableAmnesic, _tempDir, IsInMemory: true, MasterKeyCustodyKind.EphemeralRam);
        await using var pg = await EmbeddedPostgresRuntime.StartAsync(home, ct: Ct);
        Assert.True(pg.IsEmbedded);
        await OrleansPostgresSchemaInitializer.EnsureOrleansAndDigitalBrainSchemaAsync(pg.ConnectionString, Ct);

        var brain = new BrainId("pg17-live");
        await using var stateStore = new PostgresBrainStateStore(pg.ConnectionString);
        var parallelWrites = Enumerable.Range(0, 16).Select(i =>
            stateStore.WriteRecordAsync(brain, "Default", $"neuron/pg17-live/n{i}", "state", Encoding.UTF8.GetBytes($"{{\"i\":{i}}}"), "TestState", new BrainRecordStamp(false, 0, null), Ct).AsTask());
        var stamps = await Task.WhenAll(parallelWrites);
        Assert.Equal(16, stamps.Length);

        var loaded = await stateStore.ReadRecordAsync(brain, "Default", "neuron/pg17-live/n15", "state", Ct);
        Assert.NotNull(loaded);
        Assert.Equal(stamps[15].ETag, loaded.Stamp.ETag);

        await using var ds = NpgsqlDataSource.Create(pg.ConnectionString);
        var graphPersist = new PostgresBrainPersistenceStore(ds);
        var neuronId = new NeuronId(brain, "calculator", "main");
        await graphPersist.UpsertNeuronAsync(brain, new PersistedNeuronRecord(neuronId, 0.5f), Ct);
        await graphPersist.CommitStreamCursorAsync("stream:a", "sub:1", 99, Ct);
        _ = Assert.Single(await graphPersist.LoadNeuronsAsync(brain, Ct));
        Assert.Equal(99L, await graphPersist.GetStreamCursorAsync("stream:a", "sub:1", Ct));
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "IntoChat.slnx"))) { return dir.FullName; }
        }
        throw new InvalidOperationException("IntoChat.slnx not found.");
    }

    private sealed record TestCallSignal(string CallId) : Signal;

    private sealed record CustomPassthroughSynapse(SynapseId Id, NeuronTarget Source, NeuronTarget Target) : ISynapse;
}
