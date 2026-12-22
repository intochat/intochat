using DigitalBrain.Engine;
using DigitalBrain.Testing;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed class EngineReasoningAndLearningCapabilitiesFacts
{
    private sealed record OsCommand(int Index) : Signal;
    private sealed record LoadPullRequest(string Repo, int Number, string Host) : Signal;
    private sealed record AuthorizedHttpCall(string SecretHandle, string Endpoint) : Signal;
    private sealed record PullRequestLoaded(string Endpoint) : Signal;
    private sealed record AssocCue(string Tag) : Signal;
    private sealed record AssocDone(string Tag) : Signal;

    private sealed record PdeProblem(double StiffnessRatio) : Signal;
    private sealed record OdeCue(double StiffnessRatio) : Signal;
    private sealed record StiffCue(double StiffnessRatio) : Signal;
    private sealed record SolverFailed(string Solver) : Signal;
    private sealed record SolverConverged(string Solver) : Signal;

    private sealed record AnalyzeEquation(string Name) : Signal;
    private sealed record EquationAnalyzed(string Name) : Signal;

    private sealed class HostAllowlistGuardSynapse(SynapseId id, NeuronTarget source, NeuronTarget target, string allowedHost) : IResonanceSynapse
    {
        public SynapseId Id { get; } = id;
        public NeuronTarget Source { get; } = source;
        public NeuronTarget Target { get; } = target;

        public ResonanceSynapseEffect Evaluate(in ResonanceSynapseContext context)
            => context.Impulse.Signal is AuthorizedHttpCall call && !Uri.TryCreate(call.Endpoint, UriKind.Absolute, out _)
                ? ResonanceSynapseEffect.Block
                : context.Impulse.Signal is AuthorizedHttpCall valid && !string.Equals(new Uri(valid.Endpoint).Host, allowedHost, StringComparison.OrdinalIgnoreCase)
                    ? ResonanceSynapseEffect.Block
                    : ResonanceSynapseEffect.None;
    }

    [Fact]
    public async Task MyelinatedSyscallsSurviveTwoHundredFiftyRoutesAndStillObeyHardGuardVeto()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = new BrainOptions { Learning = new LearningOptions { Rate = 0.2f, RowExcitatoryBudget = 1.5f } };
        await using var host = TestBrainHost.Create("myelin-250", options);
        var http = await WireMyelinatedOsBrainAsync(host.Brain, ct);

        using var subCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var observedAuth = CaptureFirstAsync(host.Brain.On<AuthorizedHttpCall>(subCts.Token));
        var ok = await host.Brain.AskAsync<PullRequestLoaded>(new LoadPullRequest("intochat/intochat", 42, "api.github.com"), ct);
        var authCall = await observedAuth.WaitAsync(TimeSpan.FromSeconds(5), ct);
        subCts.Cancel();

        Assert.Equal("https://api.github.com/repos/intochat/intochat/pulls/42", ok.Signal.Endpoint);
        Assert.StartsWith("secret://", authCall.Signal.SecretHandle, StringComparison.Ordinal);
        Assert.DoesNotContain("ghp_", authCall.Signal.SecretHandle, StringComparison.Ordinal);

        var countBeforeVeto = http.ActivationCount;
        _ = await host.PropagateAndRecordAsync(new LoadPullRequest("intochat/intochat", 42, "evil.example.com"), ct);
        Assert.Equal(countBeforeVeto, http.ActivationCount);

        var assoc = await host.Brain.AskAsync<AssocDone>(new AssocCue("plastic-check"), ct);
        await host.Brain.LearnAsync(assoc.Cause, Outcome.Success, ct);
        await host.Brain.AssertPersonalDeltaPositiveAsync(new SynapseId("assoc:plastic"), ct);
    }

    [Fact]
    public async Task CounterfactualDeadEndCrossesZeroIntoHardVetoAndRoutesStiffPdeToImexLyapunov()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = new BrainOptions { Learning = new LearningOptions { Rate = 0.25f, HopDecay = 1f } };
        await using var host = TestBrainHost.Create("stiff-pde", options);
        var (rk4, imex, stiffCue) = await WireStiffPdeBrainAsync(host.Brain, ct);

        for (var i = 0; i < 3; i++)
        {
            var trialWave = await host.PropagateAndRecordAsync(new PdeProblem(1e6 + i), ct);
            await host.Brain.LearnAsync(trialWave[0].Cause, Outcome.Failure, ct);
        }

        Assert.True(await host.GetSynapseEffectiveWeightAsync(new SynapseId("stiff:rk4"), ct) <= -0.20f);
        await host.Brain.ConnectAsync(WeightedSynapse.Plastic<StiffCue>(new SynapseId("stiff:dormant-imex"), stiffCue.Id, imex.Id, 0f), ct);
        var (rk4Before, imexBefore) = (rk4.ActivationCount, imex.ActivationCount);
        var solved = await host.Brain.AskAsync<SolverConverged>(new PdeProblem(2e6), ct);
        Assert.Equal("imex-lyapunov", solved.Signal.Solver);
        Assert.Equal((rk4Before, imexBefore + 1), (rk4.ActivationCount, imex.ActivationCount));

        await host.Brain.LearnAsync(solved.Cause, Outcome.Success, ct);
        await host.Brain.AssertPersonalDeltaPositiveAsync(new SynapseId("stiff:dormant-imex"), ct);

        var rk4BeforeSmooth = rk4.ActivationCount;
        _ = await host.PropagateAndRecordAsync(new PdeProblem(10d), ct);
        Assert.Equal(rk4BeforeSmooth + 1, rk4.ActivationCount);
    }

    [Fact]
    public async Task FractalCorticalBrainNeuronForwardsSignalsAndHierarchicalLearningCredit()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var pdeCortex = new Brain(new BrainId("cortex-pde"));
        await using var parentBrain = new Brain(new BrainId("parent-brain"));

        var innerSolver = new DelegateNeuron(new NeuronId(pdeCortex.Id, "solver", "pde"), static s => s is AnalyzeEquation eq ? [new EquationAnalyzed(eq.Name)] : []);
        await pdeCortex.MountAsync(innerSolver, ct);
        await pdeCortex.ConnectAsync(WeightedSynapse.Plastic<AnalyzeEquation>(new SynapseId("inner:pde"), NeuronTarget.All, innerSolver.Id, 0.55f), ct);

        var cortexNeuron = new BrainNeuron(new NeuronId(parentBrain.Id, "cortex", "pde"), pdeCortex);
        await parentBrain.MountAsync(cortexNeuron, ct);
        await parentBrain.ConnectAsync(WeightedSynapse.Plastic<AnalyzeEquation>(new SynapseId("outer:pde"), NeuronTarget.All, cortexNeuron.Id, 0.65f), ct);

        var reply = await parentBrain.AskAsync<EquationAnalyzed>(new AnalyzeEquation("gray-scott"), ct);
        Assert.Equal("gray-scott", reply.Signal.Name);

        await parentBrain.LearnAsync(reply.Cause, Outcome.Success, ct);
        await parentBrain.AssertPersonalDeltaPositiveAsync(new SynapseId("outer:pde"), ct);
        await pdeCortex.AssertPersonalDeltaPositiveAsync(new SynapseId("inner:pde"), ct);
    }

    private static async ValueTask<DelegateNeuron> WireMyelinatedOsBrainAsync(Brain brain, CancellationToken ct)
    {
        var cmdSink = new DelegateNeuron(new NeuronId(brain.Id, "os", "cmd"), static _ => []);
        var auth = new DelegateNeuron(new NeuronId(brain.Id, "github", "auth"), static s => s is LoadPullRequest pr
            ? [new AuthorizedHttpCall("secret://user:alice/github-pat", $"https://{pr.Host}/repos/{pr.Repo}/pulls/{pr.Number}")] : []);
        var http = new DelegateNeuron(new NeuronId(brain.Id, "net", "http"), static s => s is AuthorizedHttpCall c ? [new PullRequestLoaded(c.Endpoint)] : []);
        var assoc = new DelegateNeuron(new NeuronId(brain.Id, "assoc", "n"), static s => s is AssocCue c ? [new AssocDone(c.Tag)] : []);

        await MountAllAsync(brain, [cmdSink, auth, http, assoc], ct);
        for (var i = 0; i < 250; i++)
        {
            await brain.ConnectAsync(WeightedSynapse.Pin<OsCommand>(new SynapseId($"os:cmd:{i}"), NeuronTarget.All, cmdSink.Id), ct);
        }

        await brain.ConnectAsync(WeightedSynapse.Pin<LoadPullRequest>(new SynapseId("gh:in"), NeuronTarget.All, auth.Id), ct);
        await brain.ConnectAsync(WeightedSynapse.Pin<AuthorizedHttpCall>(new SynapseId("gh:http"), auth.Id, http.Id), ct);
        await brain.ConnectAsync(new HostAllowlistGuardSynapse(new SynapseId("gh:allowlist"), auth.Id, http.Id, "api.github.com"), ct);
        await brain.ConnectAsync(WeightedSynapse.Plastic<AssocCue>(new SynapseId("assoc:plastic"), NeuronTarget.All, assoc.Id, 0.50f), ct);
        return http;
    }

    private static async ValueTask<(DelegateNeuron Rk4, DelegateNeuron Imex, DelegateNeuron StiffCue)> WireStiffPdeBrainAsync(Brain brain, CancellationToken ct)
    {
        var odeCue = new DelegateNeuron(new NeuronId(brain.Id, "cue", "ode"), static s => s is PdeProblem p ? [new OdeCue(p.StiffnessRatio)] : []);
        var stiffCue = new DelegateNeuron(new NeuronId(brain.Id, "cue", "stiff"), static s => s is PdeProblem { StiffnessRatio: >= 1e4 } p ? [new StiffCue(p.StiffnessRatio)] : []);
        var rk4 = new DelegateNeuron(new NeuronId(brain.Id, "solver", "rk4"), static _ => [new SolverFailed("rk4")]);
        var imex = new DelegateNeuron(new NeuronId(brain.Id, "solver", "imex"), static _ => [new SolverConverged("imex-lyapunov")]);

        await MountAllAsync(brain, [odeCue, stiffCue, rk4, imex], ct);
        await brain.ConnectAsync(WeightedSynapse.Pin<PdeProblem>(new SynapseId("in:ode"), NeuronTarget.All, odeCue.Id), ct);
        await brain.ConnectAsync(WeightedSynapse.Pin<PdeProblem>(new SynapseId("in:stiff"), NeuronTarget.All, stiffCue.Id), ct);
        await brain.ConnectAsync(WeightedSynapse.Pin<OdeCue>(new SynapseId("ode:rk4"), odeCue.Id, rk4.Id), ct);
        await brain.ConnectAsync(WeightedSynapse.Plastic<StiffCue>(new SynapseId("stiff:rk4"), stiffCue.Id, rk4.Id, 0.20f), ct);
        await brain.ConnectAsync(WeightedSynapse.For<StiffCue>(new SynapseId("stiff:imex"), stiffCue.Id, imex.Id, 0.65f, isPlastic: false), ct);
        return (rk4, imex, stiffCue);
    }

    private static async ValueTask MountAllAsync(Brain brain, INeuron[] neurons, CancellationToken ct)
    {
        for (var i = 0; i < neurons.Length; i++) { await brain.MountAsync(neurons[i], ct); }
    }

    private static async Task<Impulse<T>> CaptureFirstAsync<T>(IAsyncEnumerable<Impulse<T>> stream) where T : Signal
    {
        await foreach (var item in stream) { return item; }
        throw new InvalidOperationException("Stream completed without items.");
    }
}
