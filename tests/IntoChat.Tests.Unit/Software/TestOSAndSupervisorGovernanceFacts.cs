using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Testing;
using IntoChat.Generated;
using IntoChat.OS.Supervisor;
using IntoChat.Sdk.Testing;
using IntoChat.Sdk.Wire;
using IntoChat.Software;
using IntoChat.Software.IntoChat.Calculator;
using IntoChat.Software.IntoChat.Calls;
using IntoChat.Software.IntoChat.Memory;
using IntoChat.Software.IntoChat.Tasks;
using IntoChat.Software.Sqlite;
using IntoChat.SoftwarePackages.Postgres;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.Tests.Unit.Software;

public abstract class StorageSoftwareConformance<TStorageSoftware>(string expectedProviderId)
    where TStorageSoftware : ISoftware
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task MountsSwappableStateProviderAndPersistsSoftwareKeys()
    {
        await using var os = await TestOS.BootAsync<TStorageSoftware, TasksPackage>(ct: Ct);
        Assert.Equal(expectedProviderId, os.StateProvider.ProviderId);

        var owner = TasksPackage.Descriptor.Id;
        await os.StateProvider.WriteAsync(owner, "board/default", Encoding.UTF8.GetBytes("{\"items\":1}"), Ct);
        var loaded = await os.StateProvider.ReadAsync(owner, "board/default", Ct);
        Assert.NotNull(loaded);
        Assert.Equal("{\"items\":1}", Encoding.UTF8.GetString(loaded));

        var wave = await os.PropagateAsync(new TaskMoved("task-1", "Done"), Ct);
        var updated = wave.AssertEmitted<TaskBoardUpdated>();
        Assert.Equal("task-1", updated.TaskId);
        Assert.Equal("Done", updated.Column);
    }
}

public sealed class SqliteStorageSoftwareFacts() : StorageSoftwareConformance<SqliteSoftware>("sqlite/sqlite");

public sealed class PostgresStorageSoftwareFacts() : StorageSoftwareConformance<PostgresSoftware>("postgres/postgres");

public sealed class TestOSAndSupervisorGovernanceFacts : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "ic-os-gov-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void CompiledSoftwareCatalogGeneratorDiscoversAllCompiledSoftwarePackagesWithZeroFakeAliases()
    {
        var all = CompiledSoftwareCatalog_IntoChat_Software.All;
        Assert.True(all.Count >= 36, $"Expected >= 36 compiled ISoftware descriptors, found {all.Count}.");
        Assert.Contains(all, static d => d.Id.FullName == "intochat/ui" && d.BuildRequires.Contains(new SoftwareId("flutter", "flutter")));
        Assert.Contains(all, static d => d.Id.FullName == "flutter/flutter" && d.Category == SoftwareCategory.Toolchain);
        Assert.Contains(all, static d => d.Id.FullName == "sqlite/sqlite" && d.Category == SoftwareCategory.Storage);
        Assert.DoesNotContain(all, static d => d.Id.FullName == "intochat/shell");
        Assert.All(all, static d => Assert.Empty(d.ProvidesNeuronAliases));
    }

    [Fact]
    public async Task TestOS_BootsCalculatorAndCallsMemoryReactivePipelineAndSupportsHotRestart()
    {
        await using var os = await TestOS.BootAsync<CalculatorPackage, CallsPackage, MemoryPackage>(ct: Ct);

        var calcWave = await os.PropagateAsync(new CalcEvaluateRequested(21, "*", 2), Ct);
        var calcResult = calcWave.AssertEmitted<CalcResultReady>();
        Assert.Equal(42d, calcResult.Value);

        await os.RestartSoftwareAsync<CalculatorPackage>(Ct);
        var afterRestart = await os.PropagateAsync(new CalcEvaluateRequested(100, "-", 58), Ct);
        Assert.Equal(42d, afterRestart.AssertEmitted<CalcResultReady>().Value);

        _ = await os.PropagateAsync(new CallStarted("call-9", "space-1", ["vlad", "ino"]), Ct);
        var segWave = await os.PropagateAsync(new CallAudioSegment("call-9", "vlad", "cid:audio1", "Ship IntoChat.OS cleanly."), Ct);
        var speech = segWave.AssertEmitted<SpeechTranscribed>();
        Assert.Equal("Ship IntoChat.OS cleanly.", speech.Text);

        var t0 = os.Clock.GetUtcNow();
        _ = await os.PropagateAsync(new UtteranceObserved("call-9", "vlad", speech.Text, t0), Ct);
        os.AdvanceTime(TimeSpan.FromSeconds(95));
        var memWave = await os.PropagateAsync(new UtteranceObserved("call-9", "ino", "Locked and verified.", os.Clock.GetUtcNow()), Ct);
        var committed = memWave.AssertEmitted<MemoryDeltaEnvelopeCommitted>();
        Assert.Equal(2, committed.UtteranceCount);
    }

    [Fact]
    public async Task CloudAllowanceToken_EnforcesClosedOrgLockdownRevocationAndRollingRollback()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 23, 23, 0, 0, TimeSpan.Zero));
        using var rootKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        const string keyId = "intochat-cloud-root-v1";

        var token = SoftwareAllowanceToken.Sign(
            new SoftwareAllowanceClaims(
                Issuer: keyId,
                AccountId: "acc-acme-1",
                OrganisationId: "acme",
                Tier: "enterprise",
                ClosedOrgMode: true,
                AllowedSoftwarePatterns: ["intochat/*", "acme/*"],
                RevokedSoftwareVersions: ["acme/erp-sync@1.0.1"],
                Jti: "jti-123",
                ExpiresAt: clock.GetUtcNow().AddHours(12)),
            rootKey,
            clock);

        var verified = SoftwareAllowanceToken.Verify(token, id => id == keyId ? rootKey : null, clock);
        Assert.NotNull(verified);
        Assert.True(verified.Allows("intochat/calculator", "1.0.0"));
        Assert.True(verified.Allows("acme/erp-sync", "1.0.0"));
        Assert.False(verified.Allows("acme/erp-sync", "1.0.1"));
        Assert.False(verified.Allows("unapproved/tool", "1.0.0"));

        var lockStore = new AtomicSoftwareLockStore(Path.Combine(_tempDir, "state"), clock);
        var probeHealthy = true;
        var driver = new StubLifecycleDriver(() => probeHealthy);
        var updater = new RollingSoftwareUpdater(lockStore, driver, id => id == keyId ? rootKey : null);

        var v1 = new SoftwareReleaseEnvelope("acme", "erp-sync", "1.0.0", SoftwareCategory.App, SoftwareDeliveryKind.WasiModule, "cid:v1", SizeBytes: 1024)
            .SignWithP256(keyId, rootKey);
        var r1 = await updater.ApplyUpdateAsync(v1, Path.Combine(_tempDir, "v1.wasm"), verified, Ct);
        Assert.True(r1.Succeeded);
        Assert.Equal("rev-1.0.0", r1.ActiveRevision);

        var revokedV101 = new SoftwareReleaseEnvelope("acme", "erp-sync", "1.0.1", SoftwareCategory.App, SoftwareDeliveryKind.WasiModule, "cid:v101", SizeBytes: 1024)
            .SignWithP256(keyId, rootKey);
        var rRevoked = await updater.ApplyUpdateAsync(revokedV101, Path.Combine(_tempDir, "v101.wasm"), verified, Ct);
        Assert.False(rRevoked.Succeeded);
        Assert.Equal("rev-1.0.0", lockStore.Find(new SoftwareId("acme", "erp-sync"))?.ActiveRevision);

        probeHealthy = false;
        var brokenV2 = new SoftwareReleaseEnvelope("acme", "erp-sync", "2.0.0", SoftwareCategory.App, SoftwareDeliveryKind.WasiModule, "cid:v2", SizeBytes: 2048)
            .SignWithP256(keyId, rootKey);
        var rRollback = await updater.ApplyUpdateAsync(brokenV2, Path.Combine(_tempDir, "v2.wasm"), verified, Ct);
        Assert.False(rRollback.Succeeded);
        Assert.True(rRollback.RolledBack);
        Assert.Equal("rev-1.0.0", rRollback.ActiveRevision);
        Assert.Equal("rev-1.0.0", lockStore.Find(new SoftwareId("acme", "erp-sync"))?.ActiveRevision);
    }

    private sealed class StubLifecycleDriver(Func<bool> probe) : ISoftwareLifecycleDriver
    {
        public Task<bool> VerifyCandidateAsync(SoftwareReleaseEnvelope release, string stagedArtifactPath, CancellationToken ct)
            => Task.FromResult(true);

        public Task DrainAsync(SoftwareId id, CancellationToken ct)
            => Task.CompletedTask;

        public Task<bool> ActivateAndProbeAsync(SoftwareId id, string revision, string artifactPath, CancellationToken ct)
            => Task.FromResult(probe());
    }
}
