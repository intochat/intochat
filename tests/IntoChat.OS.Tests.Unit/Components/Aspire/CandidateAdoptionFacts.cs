using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Cluster;
using IntoChat.Aspire.Candidates;
using IntoChat.Aspire.Deployment;
using IntoChat.OS.Host.Brains;
using Microsoft.Extensions.DependencyInjection;
using IntoChat.Aspire;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Tests.Support.Fakes;

namespace IntoChat.OS.Tests.Unit.Components.Aspire;

public sealed class CandidateAdoptionFacts
{
    private static readonly BrainId Brain = new("owner");

    [Fact]
    public async Task Promote_MovesLiveRef_RestartsCluster_AndFinishes()
    {
        const string oldSha = "0dd0001";
        const string newSha = "0ee0002";

        using var caller = IntoChat.OS.Tests.TestEdge.Authority.Enter(
            IntoChat.OS.Tests.TestEdge.Authority.Person("owner", "owner", Brain));

        var git = new FakeCandidateGit(oldSha);
        var workspace = Workspace(git);
        var verifier = new FakeCandidateMcp();
        var clusterHost = new FakeClusterHost(oldSha);
        var runtime = new ScriptedCandidateSandbox(workspace, port: 6100, cluster: clusterHost);

        await using var os = CreateOs(workspace, runtime, verifier, clusterHost);

        // Initial deployment activation observes oldSha.
        var deploymentId = new NeuronId(Brain, "aspire.deployment", IDeployment.Relative);
        var initialDeployment = await os.Get<IDeployment>(deploymentId).Read();
        Assert.Equal(oldSha, initialDeployment.CurrentSha);
        Assert.Equal(DeploymentStage.Steady, initialDeployment.Stage);

        var candidateId = new NeuronId(Brain, "aspire.candidate", ICandidate.Relative(newSha));
        var candidate = os.Get<ICandidate>(candidateId);
        var plan = new VerificationPlan([], ["smoke"], TimeSpan.FromSeconds(10));

        // Propose -> Start -> Verify -> Promote.
        var proposed = await candidate.Propose("feat/loop-fix", "Fix loop issue", plan);
        Assert.Equal(CandidateStage.Proposed, proposed.Stage);

        var started = await candidate.Start();
        Assert.Equal(CandidateStage.Healthy, started.Stage);

        var verified = await candidate.Verify();
        Assert.Equal(CandidateStage.Verified, verified.Stage);

        var promoting = await candidate.Promote();
        Assert.Equal(CandidateStage.Promoting, promoting.Stage);

        // Commit moved live ref to newSha, and deployment called SetLive + RestartSilos.
        Assert.Equal(newSha, git.Live);
        Assert.Contains(newSha, git.Committed);
        Assert.Contains(newSha, clusterHost.SetLiveCalls);
        Assert.Equal(1, clusterHost.RestartSilosCount);

        // Simulate cluster restart onto newSha: Reactivating DeploymentNeuron runs Reconcile,
        // sees CurrentSha == newSha, settles DeploymentStage.Steady, and calls CandidateNeuron.Finish().
        await os.Restart();

        var settledDeployment = await os.Get<IDeployment>(deploymentId).Read();
        await os.Idle();
        Assert.Equal(DeploymentStage.Steady, settledDeployment.Stage);
        Assert.Equal(newSha, settledDeployment.CurrentSha);

        var promoted = await os.Get<ICandidate>(candidateId).Read();
        Assert.Equal(CandidateStage.Promoted, promoted.Stage);
        Assert.Contains(newSha, runtime.RemovedShas);
        Assert.Contains("neurons_context", verifier.Calls);
    }

    [Fact]
    public async Task FailedHealthCheckAfterPromote_AbandonsAndRestoresPreviousLiveRef()
    {
        const string oldSha = "0dd0001";
        const string newSha = "0ee0002";

        using var caller = IntoChat.OS.Tests.TestEdge.Authority.Enter(
            IntoChat.OS.Tests.TestEdge.Authority.Person("owner", "owner", Brain));

        var git = new FakeCandidateGit(oldSha);
        var workspace = Workspace(git);
        var verifier = new FakeCandidateMcp();
        var clusterHost = new FakeClusterHost(oldSha);
        var runtime = new ScriptedCandidateSandbox(workspace, port: 6100, cluster: clusterHost);

        await using var os = CreateOs(workspace, runtime, verifier, clusterHost);

        var deploymentId = new NeuronId(Brain, "aspire.deployment", IDeployment.Relative);
        var initialDeployment = await os.Get<IDeployment>(deploymentId).Read();
        Assert.Equal(oldSha, initialDeployment.CurrentSha);

        var candidateId = new NeuronId(Brain, "aspire.candidate", ICandidate.Relative(newSha));
        var candidate = os.Get<ICandidate>(candidateId);
        var plan = new VerificationPlan([], ["smoke"], TimeSpan.FromSeconds(10));

        await candidate.Propose("feat/loop-broken", "Broken candidate", plan);
        await candidate.Start();
        await candidate.Verify();

        var promoting = await candidate.Promote();
        Assert.Equal(CandidateStage.Promoting, promoting.Stage);
        Assert.Equal(newSha, git.Live);
        Assert.Equal(1, clusterHost.RestartSilosCount);

        // Simulate a failed post-promote health check: the cluster comes back on oldSha instead of newSha.
        clusterHost.Current = oldSha;
        await os.Restart();

        var recoveredDeployment = await os.Get<IDeployment>(deploymentId).Read();
        await os.Idle();
        Assert.Equal(DeploymentStage.Steady, recoveredDeployment.Stage);
        Assert.Equal(oldSha, recoveredDeployment.CurrentSha);

        // Reconcile called Abandon -> Uncommit, restoring the live ref back to oldSha and marking candidate Failed.
        var abandoned = await os.Get<ICandidate>(candidateId).Read();
        Assert.Equal(CandidateStage.Failed, abandoned.Stage);
        Assert.Contains(newSha, git.Uncommitted);
        Assert.Equal(oldSha, git.Live);
        Assert.Contains(newSha, runtime.RemovedShas);
        Assert.Contains("neurons_context", verifier.Calls);
    }

    private static TestOS CreateOs(
        CandidateWorkspace workspace,
        ScriptedCandidateSandbox runtime,
        FakeCandidateMcp verifier,
        FakeClusterHost clusterHost)
    {
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(workspace)
            .AddSingleton<CandidateSandbox>(runtime)
            .AddSingleton<IIntoChatOSBrains>(verifier)
            .AddSingleton<IClusterHost>(clusterHost)
            .AddSingleton<IClusterMembershipFeed>(new FakeClusterMembershipFeed());
        services.AddOptions<AspireOptions>();

        var provider = services.BuildServiceProvider();
        var os = TestOS.Local(options => options.Services = provider);
        os.Register<CandidateNeuron>();
        os.Register<CandidateQueueNeuron>();
        os.Register<DeploymentNeuron>();
        return os;
    }

    private static CandidateWorkspace Workspace(FakeCandidateGit git)
        => new(git, _ => Task.FromResult(Path.Combine(Path.GetTempPath(), "intochat-adoption", ".intochat-os")));

    private sealed class FakeClusterHost(string initialSha) : IClusterHost
    {
        public string Current { get; set; } = initialSha;
        public List<string> SetLiveCalls { get; } = [];
        public int RestartSilosCount { get; private set; }

        public Task<string> CurrentSha(CancellationToken ct) => Task.FromResult(Current);

        public Task SetLive(string sha, CancellationToken ct)
        {
            SetLiveCalls.Add(sha);
            Current = sha;
            return Task.CompletedTask;
        }

        public Task RestartSilos(CancellationToken ct)
        {
            RestartSilosCount++;
            return Task.CompletedTask;
        }

        public Task RestartInstance(string name, CancellationToken ct) => Task.CompletedTask;
        public Task DrainInstance(string name, CancellationToken ct) => Task.CompletedTask;
        public Task WaitOutOfFront(string name, TimeSpan budget, CancellationToken ct) => Task.CompletedTask;
        public Task WaitInstance(string name, DateTimeOffset since, TimeSpan budget, CancellationToken ct) => Task.CompletedTask;
        public Task<string[]> Instances(CancellationToken ct) => Task.FromResult(new[] { "OperatingSystem-0" });
        public string? Self => "OperatingSystem-0";
        public DateTimeOffset SelfStarted => DateTimeOffset.UtcNow;
        public Task<DateTimeOffset?> StartedAt(string name, CancellationToken ct) => Task.FromResult<DateTimeOffset?>(DateTimeOffset.UtcNow);
        // The plan's spans were each seen once; the candidate reported no error spans.
        public Task<int> Spans(string service, string span, CancellationToken ct) => Task.FromResult(span == "error" ? 0 : 1);
    }

    private sealed class FakeClusterMembershipFeed : IClusterMembershipFeed
    {
        public ClusterSnapshot Current => new([], 1);
        public IAsyncDisposable Subscribe(Func<ClusterSnapshot?, Task> changed) => new NoopSubscription();

        private sealed class NoopSubscription : IAsyncDisposable
        {
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
