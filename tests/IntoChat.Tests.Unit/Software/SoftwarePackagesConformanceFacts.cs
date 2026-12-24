using System.Text;
using DigitalBrain.Testing;
using IntoChat.Sdk.Testing;
using IntoChat.Sdk.Wire;
using IntoChat.Software;
using IntoChat.Software.IntoChat.Chat;
using IntoChat.Software.IntoChat.Ino;
using IntoChat.Software.IntoChat.Marketplace;
using IntoChat.Software.IntoChat.Memory;
using IntoChat.Software.IntoChat.Mesh;
using IntoChat.Software.IntoChat.Tasks;
using IntoChat.Software.Relatedb.Relate;
using IntoChat.Software.Sqlite;
using IntoChat.Software.Zaneris.Passenger;
using IntoChat.SoftwarePackages.Postgres;

namespace IntoChat.Tests.Unit.Software;

public abstract class SoftwarePackagesOnStorageConformance<TStorageSoftware>(string expectedProviderId)
    where TStorageSoftware : ISoftware
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RelatePackage_AppliesMonotonicDeltasIdempotentlyAndPersistsCheckpoint()
    {
        await using var os = await TestOS.BootAsync<TStorageSoftware, RelatePackage>(ct: Ct);
        Assert.Equal(expectedProviderId, os.StateProvider.ProviderId);

        var first = await os.PropagateAsync(new RelateDeltaApplyRequested(1, "user:vlad", "OWNS", "workspace:intochat"), Ct);
        var applied1 = first.AssertEmitted<RelateDeltaApplied>();
        Assert.True(applied1.Applied);
        Assert.Equal(1, applied1.TotalEdges);

        var duplicate = await os.PropagateAsync(new RelateDeltaApplyRequested(1, "user:vlad", "OWNS", "workspace:intochat"), Ct);
        var dupResult = duplicate.AssertEmitted<RelateDeltaApplied>();
        Assert.False(dupResult.Applied);
        Assert.Equal(1, dupResult.TotalEdges);

        var second = await os.PropagateAsync(new RelateDeltaApplyRequested(2, "workspace:intochat", "USES", "software:relate"), Ct);
        var applied2 = second.AssertEmitted<RelateDeltaApplied>();
        Assert.True(applied2.Applied);
        Assert.Equal(2, applied2.TotalEdges);

        var checkpoint = await os.StateProvider.ReadAsync(RelatePackage.PackageId, "checkpoint/seq", Ct);
        Assert.Equal("2", Encoding.UTF8.GetString(checkpoint!));
    }

    [Fact]
    public async Task InoAndChatPackages_ComposeAcrossSynapsesAndPersistTurnsAndMessages()
    {
        await using var os = await TestOS.BootAsync<TStorageSoftware, ChatPackage, InoPackage>(ct: Ct);
        Assert.Equal(expectedProviderId, os.StateProvider.ProviderId);

        var wave = await os.PropagateAsync(new InoPromptRequested("thread-ino", "vlad", "Verify Software-First architecture"), Ct);
        var reply = wave.AssertEmitted<InoReplyReady>();
        Assert.Contains("Verify Software-First architecture", reply.ReplyText, StringComparison.Ordinal);

        var committed = wave.AssertEmitted<ChatMessageCommitted>();
        Assert.Equal("thread-ino", committed.ThreadId);
        Assert.Equal("ino", committed.Author);
        Assert.Equal(1, committed.ThreadMessageCount);

        var turnBytes = await os.StateProvider.ReadAsync(InoPackage.PackageId, "turns/thread-ino/0001", Ct);
        Assert.NotNull(turnBytes);
        var chatBytes = await os.StateProvider.ReadAsync(ChatPackage.PackageId, "threads/thread-ino/0001", Ct);
        Assert.NotNull(chatBytes);
        Assert.StartsWith("ino:", Encoding.UTF8.GetString(chatBytes!), StringComparison.Ordinal);
    }

    [Fact]
    public async Task MemoryPackage_FlushesWindowedUtterancesAndPersistsDeltaEnvelopes()
    {
        await using var os = await TestOS.BootAsync<TStorageSoftware, MemoryPackage>(ct: Ct);
        Assert.Equal(expectedProviderId, os.StateProvider.ProviderId);

        var t0 = os.Clock.GetUtcNow();
        _ = await os.PropagateAsync(new UtteranceObserved("call-42", "vlad", "Every package mounts on TestOS.", t0), Ct);
        var flushed = await os.PropagateAsync(new MemoryWindowFlushRequested("call-42"), Ct);

        var committed = flushed.AssertEmitted<MemoryDeltaEnvelopeCommitted>();
        Assert.Equal("call-42", committed.CallId);
        Assert.Equal(1, committed.UtteranceCount);
        Assert.Contains("Every package mounts on TestOS.", committed.CombinedText, StringComparison.Ordinal);

        var stored = await os.StateProvider.ReadAsync(MemoryPackage.PackageId, "envelopes/call-42/0001", Ct);
        Assert.Equal(committed.CombinedText, Encoding.UTF8.GetString(stored!));
    }

    [Fact]
    public async Task MarketplacePackage_InstallsSoftwareAndPersistsCatalogState()
    {
        await using var os = await TestOS.BootAsync<TStorageSoftware, MarketplacePackage>(ct: Ct);
        Assert.Equal(expectedProviderId, os.StateProvider.ProviderId);

        var wave = await os.PropagateAsync(
            new MarketplaceInstallRequested(new SoftwareId("zaneris", "passenger"), "1.0.0"),
            Ct);
        var installed = wave.AssertEmitted<MarketplacePackageInstalled>();
        Assert.Equal("zaneris/passenger", installed.PackageId.FullName);
        Assert.Equal("1.0.0", installed.Version);
        Assert.Equal(1, installed.TotalInstalled);

        var storedVersion = await os.StateProvider.ReadAsync(MarketplacePackage.PackageId, "installed/zaneris/passenger", Ct);
        Assert.Equal("1.0.0", Encoding.UTF8.GetString(storedVersion!));
    }

    [Fact]
    public async Task TasksPackage_MovesTaskColumnsAndPersistsBoardState()
    {
        await using var os = await TestOS.BootAsync<TStorageSoftware, TasksPackage>(ct: Ct);
        Assert.Equal(expectedProviderId, os.StateProvider.ProviderId);

        var wave = await os.PropagateAsync(new TaskMoved("IC-404", "Shipped"), Ct);
        var updated = wave.AssertEmitted<TaskBoardUpdated>();
        Assert.Equal("IC-404", updated.TaskId);
        Assert.Equal("Shipped", updated.Column);

        var storedColumn = await os.StateProvider.ReadAsync(TasksPackage.PackageId, "tasks/IC-404/column", Ct);
        Assert.Equal("Shipped", Encoding.UTF8.GetString(storedColumn!));
    }

    [Fact]
    public async Task MeshPackage_PairsPeersAndPersistsTrustedEndpoints()
    {
        await using var os = await TestOS.BootAsync<TStorageSoftware, MeshPackage>(ct: Ct);
        Assert.Equal(expectedProviderId, os.StateProvider.ProviderId);

        var wave = await os.PropagateAsync(new MeshPeerPairRequested("peer-appliance-01", "https://10.42.0.10:7443"), Ct);
        var paired = wave.AssertEmitted<MeshPeerPaired>();
        Assert.Equal("peer-appliance-01", paired.PeerId);
        Assert.Equal(1, paired.TrustedPeerCount);

        var storedEndpoint = await os.StateProvider.ReadAsync(MeshPackage.PackageId, "peers/peer-appliance-01", Ct);
        Assert.Equal("https://10.42.0.10:7443", Encoding.UTF8.GetString(storedEndpoint!));
    }
}

public sealed class SqliteSoftwarePackagesConformanceFacts()
    : SoftwarePackagesOnStorageConformance<SqliteSoftware>("sqlite/sqlite");

public sealed class PostgresSoftwarePackagesConformanceFacts()
    : SoftwarePackagesOnStorageConformance<PostgresSoftware>("postgres/postgres");

public sealed class StandaloneSoftwarePackagesConformanceFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task PassengerPackage_BootsStandaloneOnInMemoryTestOSAndEmitsSemanticInspectionPlan()
    {
        await using var os = await TestOS.BootAsync<PassengerPackage>(ct: Ct);
        Assert.Equal("memory/in-memory", os.StateProvider.ProviderId);

        var wave = await os.PropagateAsync(new SymbolEditRequested("SoftwareDescriptor", "sdk/IntoChat/Software/ISoftware.cs"), Ct);
        var plan = wave.AssertEmitted<SymbolInspectionPlanReady>();
        Assert.Equal("SoftwareDescriptor", plan.SymbolName);
        Assert.Equal(
            ["find_symbol", "usages", "edit", "diagnostics:sdk/IntoChat/Software/ISoftware.cs"],
            plan.OrderedSteps);

        await os.RestartSoftwareAsync<PassengerPackage>(Ct);
        var afterRestart = await os.PropagateAsync(new SymbolEditRequested("TestOS", "sdk/IntoChat.Sdk.Testing/TestOS.cs"), Ct);
        Assert.Equal("TestOS", afterRestart.AssertEmitted<SymbolInspectionPlanReady>().SymbolName);
    }

    [Fact]
    public async Task MultiPackageComposition_EnforcesAllowancePolicyBeforeMounting()
    {
        var lockedClaims = new SoftwareAllowanceClaims(
            Issuer: "cloud-root",
            AccountId: "acc-1",
            OrganisationId: "org-1",
            Tier: "pro",
            ClosedOrgMode: true,
            AllowedSoftwarePatterns: ["intochat/*"],
            RevokedSoftwareVersions: [],
            Jti: "jti-1",
            ExpiresAt: DateTimeOffset.UtcNow.AddHours(1));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
        {
            await using var _ = await TestOS.BootAsync<MarketplacePackage, PassengerPackage>(
                opts => opts.AllowancePolicy = lockedClaims,
                Ct);
        });
    }
}
