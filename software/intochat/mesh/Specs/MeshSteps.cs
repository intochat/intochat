using IntoChat.Access;
using IntoChat.Sdk.Cloud.Mesh;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Software.Mesh.Contracts;
using IntoChat.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Runtime;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Mesh.Specs;

[Binding]
public sealed class MeshSteps : IAsyncDisposable
{
    private SoftwareTestHarness<MeshSoftware>? _harness;
    private string _brain = "brain-mesh";
    private MeshStatusSnapshot? _status;
    private MeshReplicationReport? _report;
    private DeltaEnvelope[]? _pulled;

    private IMesh Mesh => _harness!.Get<IMesh>(IMesh.DefaultKey);

    [Given("a MeshDirectory neuron for brain {string}")]
    public Task GivenMeshDirectory(string brainId) => StartHarnessAsync(brainId, maxRetainedDeltas: 512);

    [Given("a MeshDirectory neuron with MaxRetainedDeltas {int}")]
    public Task GivenMeshDirectoryWithCap(int maxRetained) => StartHarnessAsync("brain-mesh-bounded", maxRetained);

    private async Task StartHarnessAsync(string brainId, int maxRetainedDeltas)
    {
        _brain = brainId;
        _harness = await SoftwareTestHarness<MeshSoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: brainId,
            configureFakes: services =>
            {
                services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
                services.Configure<MeshOptions>(o => o.MaxRetainedDeltas = maxRetainedDeltas);
            });
    }

    [When("the owner registers peer {string} at {string}")]
    public async Task WhenOwnerRegistersPeer(string peerId, string endpoint)
    {
        using var scope = EnterOwnerCaller();
        using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var spki = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        _status = await Mesh.RegisterPeer(new MeshPeerTarget(peerId, endpoint, spki, ["chat"], 1024L * 1024, 1));
    }

    [Then("mesh status lists peer {string} at revocation epoch {long}")]
    public void ThenMeshStatusListsPeer(string peerId, long expectedEpoch)
    {
        Assert.NotNull(_status);
        Assert.Equal(expectedEpoch, _status!.RevocationEpoch);
        Assert.Contains(_status.Peers, p => p.PeerId == peerId);
    }

    [When("the owner revokes peer {string}")]
    public async Task WhenOwnerRevokesPeer(string peerId)
    {
        using var _ = EnterOwnerCaller();
        _status = await Mesh.RevokePeer(peerId);
    }

    [Then("mesh status excludes {string} and revocation epoch is {long}")]
    public void ThenMeshStatusExcludesPeer(string peerId, long expectedEpoch)
    {
        Assert.NotNull(_status);
        Assert.Equal(expectedEpoch, _status!.RevocationEpoch);
        Assert.DoesNotContain(_status.Peers, p => p.PeerId == peerId);
    }

    [Given("the owner bumps the revocation epoch")]
    public async Task GivenOwnerBumpsEpoch()
    {
        using var scope = EnterOwnerCaller();
        _ = await Mesh.BumpRevocationEpoch();
    }

    [When("a delta envelope with sequence {long} and epoch {long} is replicated")]
    public async Task WhenDeltaReplicated(long sequence, long epoch)
    {
        using var _ = EnterOwnerCaller();
        _report = await Mesh.ReplicateDeltas(
        [
            new DeltaEnvelope(sequence, epoch, "chat/main", [1, 2, 3], TimeProvider.System.GetUtcNow()),
        ]);
    }

    [Then("the replication report records {int} stale-epoch rejection")]
    public void ThenReportRecordsStaleRejection(int expected)
    {
        Assert.NotNull(_report);
        Assert.Equal(expected, _report!.RejectedStaleEpochCount);
    }

    [When("{int} sequential delta envelopes are appended")]
    public async Task WhenSequentialDeltasAppended(int count)
    {
        using var _ = EnterOwnerCaller();
        for (var i = 1; i <= count; i++)
        {
            _status = await Mesh.AppendDelta(new DeltaEnvelope(i, 0, "chat/main", [(byte)i], TimeProvider.System.GetUtcNow()));
        }
    }

    [Then("PullDeltas from {long} returns {int} envelopes starting at sequence {long}")]
    public async Task ThenPullDeltasReturns(long afterSeq, int expectedCount, long expectedFirstSeq)
    {
        using var _ = EnterOwnerCaller();
        _pulled = await Mesh.PullDeltas(afterSeq, maxCount: 256);
        Assert.Equal(expectedCount, _pulled.Length);
        Assert.Equal(expectedFirstSeq, _pulled[0].Sequence);
    }

    [Then("mesh status LastReplicatedSequence is {long}")]
    public void ThenLastReplicatedSequenceIs(long expected)
    {
        Assert.NotNull(_status);
        Assert.Equal(expected, _status!.LastReplicatedSequence);
    }

    private IDisposable EnterOwnerCaller()
        => OrleansCallerAmbient.Instance.Enter(Caller.OfPerson(new BrainId(_brain), "owner"));

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }
}
