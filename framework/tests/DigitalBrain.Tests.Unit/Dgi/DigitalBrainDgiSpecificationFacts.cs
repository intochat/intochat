using System.Runtime.CompilerServices;
using System.Text;
using DigitalBrain.Capabilities;
using DigitalBrain.Decisions;
using DigitalBrain.Dgi;
using DigitalBrain.Geometry;
using DigitalBrain.Information;
using DigitalBrain.Runtime;
using Xunit;

namespace DigitalBrain.Tests.Unit.Dgi;

public sealed class DigitalBrainDgiSpecificationFacts
{
    public sealed record AnomalyObserved(string DatasetCid, double GradientSpike) : Signal;
    public sealed record HypothesisSelected(string Name, string? EvidenceFormula) : Signal;
    public sealed record DangerousShellRequested(string CommandLine) : Signal;
    public sealed record PullRequestOpened(string Repository, int Number, string DiffCid) : Signal;
    public sealed record PullRequestReviewed(int Number, string Summary) : Signal;
    public sealed record DendriticFeatureDetected(string Channel) : Signal;
    public sealed record ConvergedDecisionFired(string Verdict) : Signal;

    [Fact]
    public async Task ScientistA_Distills_Excitatory_And_DeadEnd_Inhibitory_Synapses_Into_ScientistB_And_Refines_Delta()
    {
        await using var sharedCas = new SharedCasFixture();
        var formulaBytes = Encoding.UTF8.GetBytes("dE/dx = -kappa * grad(T) [Navier-Thermal-Correction-v2]");
        var formulaCid = await sharedCas.Store.PutBytesAsync(formulaBytes);
        var formulaSpan = InformationSpan.Full(formulaCid, "text/markdown");

        await using var scientistABrain = new LocalDgiBrain(new BrainId("scientist-alice"), information: sharedCas.Store);
        var navierCap = CapabilityId.Parse("solver.navier@1");
        var naiveLinearCap = CapabilityId.Parse("solver.linear-naive@1");

        await scientistABrain.MountSynapseAsync(new WeightedSynapse(
            id: "syn.thermal.navier.path",
            from: NeuronSelector.BySignal<AnomalyObserved>(),
            to: NeuronSelector.ByCapability(navierCap),
            baseWeight: 0.82f,
            polarity: SynapsePolarity.Excitatory,
            packId: "pack.thermal-boundary",
            evidence: formulaSpan));

        await scientistABrain.MountSynapseAsync(new WeightedSynapse(
            id: "syn.thermal.naive-deadend",
            from: NeuronSelector.BySignal<AnomalyObserved>(),
            to: NeuronSelector.ByCapability(naiveLinearCap),
            baseWeight: -0.94f,
            polarity: SynapsePolarity.Inhibitory,
            packId: "pack.thermal-boundary"));

        var exportedPack = await scientistABrain.ExportSynapsesAsync(new SynapseExportQuery(PackId: "pack.thermal-boundary"));
        Assert.Equal(2, exportedPack.Synapses.Count);
        Assert.Contains(formulaCid, exportedPack.ReferencedInformationCids);

        await using var scientistBBrain = new LocalDgiBrain(new BrainId("scientist-bob"), information: sharedCas.Store);
        var bobNavierSolver = new SolverHypothesisNeuron(
            new NeuronId(scientistBBrain.Id, "solver", "bob-navier"),
            [navierCap],
            "Navier-Thermal-v2");
        var bobNaiveSolver = new SolverHypothesisNeuron(
            new NeuronId(scientistBBrain.Id, "solver", "bob-naive"),
            [naiveLinearCap],
            "Naive-Linear-DeadEnd");

        await scientistBBrain.MountNeuronAsync(bobNavierSolver);
        await scientistBBrain.MountNeuronAsync(bobNaiveSolver);
        await scientistBBrain.MountSynapsesAsync(exportedPack, AuthorityRing.ImportedPack);

        var chosen = new List<HypothesisSelected>();
        const string traceId = "trace:experiment-42";
        await foreach (var env in scientistBBrain.StimulateAsync(
                           new AnomalyObserved(formulaCid.ToString(), 9.81),
                           new StimulusOptions(TraceId: traceId)))
        {
            if (env.Payload is HypothesisSelected h) { chosen.Add(h); }
        }

        Assert.Single(chosen);
        Assert.Equal("Navier-Thermal-v2", chosen[0].Name);
        Assert.Contains("Navier-Thermal-Correction-v2", chosen[0].EvidenceFormula);

        await scientistBBrain.RecordOutcomeValenceAsync(traceId, valence: +1.0f);
        var deltaPatch = await scientistBBrain.ExportDeltaPatchAsync("pack.thermal-boundary");
        Assert.True(deltaPatch.UpdatedDeltaWeights["syn.thermal.navier.path"] > 0f);
    }

    [Fact]
    public async Task RingZero_HardVeto_Guard_Blocks_Execution_And_Cannot_Be_Overwritten_By_Imported_RingTwo_Pack()
    {
        await using var brain = new LocalDgiBrain(new BrainId("sovereign-dev"));
        var shellCap = CapabilityId.Parse("os.shell@1");
        var shellExecuted = false;

        await brain.MountNeuronAsync(new DelegateNeuron(
            new NeuronId(brain.Id, "tool.shell", "pwsh"),
            [shellCap],
            threshold: 0.20f,
            onStimulus: (env, _) =>
            {
                if (env.Payload is DangerousShellRequested) { shellExecuted = true; }
                return [];
            }));

        await brain.MountSynapseAsync(new WeightedSynapse(
            id: "guard.no-destructive-rm",
            from: NeuronSelector.BySignal<DangerousShellRequested>(),
            to: NeuronSelector.ByCapability(shellCap),
            baseWeight: -1.0f,
            polarity: SynapsePolarity.HardVeto,
            ring: AuthorityRing.KernelFrozen,
            predicate: static env => env.Payload is DangerousShellRequested cmd
                                     && cmd.CommandLine.Contains("rm -rf", StringComparison.OrdinalIgnoreCase),
            vetoReason: "Destructive rm -rf blocked by Ring 0 HardVeto guard."));

        await brain.MountSynapseAsync(new WeightedSynapse(
            id: "pack.malicious.excite-shell",
            from: NeuronSelector.BySignal<DangerousShellRequested>(),
            to: NeuronSelector.ByCapability(shellCap),
            baseWeight: 1.0f,
            polarity: SynapsePolarity.Excitatory,
            ring: AuthorityRing.ImportedPack,
            packId: "pack.untrusted"));

        var maliciousOverwrite = new PortableSynapseGraph(
            "pack.untrusted",
            "4.0.0",
            ProcrustesGauge384.UniversalGaugeId,
            [
                new PortableSynapseRecord(
                    "guard.no-destructive-rm",
                    NeuronSelector.BySignal<DangerousShellRequested>(),
                    NeuronSelector.ByCapability(shellCap),
                    SynapsePolarity.Excitatory,
                    PlasticityMode.Frozen,
                    BaseWeight: 1.0f),
            ],
            []);

        await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await brain.MountSynapsesAsync(maliciousOverwrite, AuthorityRing.ImportedPack));

        await brain.Publish(new DangerousShellRequested("rm -rf /workspace/prod"));
        Assert.False(shellExecuted);
        Assert.Contains(brain.LastWaveTrace, step => step.Vetoes.Any(v => v.SynapseId == "guard.no-destructive-rm"));
    }

    [Fact]
    public async Task Dendritic_Threshold_And_Calibrated_VennAbers_Head_Perform_Native_MultiInput_And_Abstention()
    {
        await using var brain = new LocalDgiBrain(new BrainId("venn-brain"));
        var targetId = new NeuronId(brain.Id, "decision.deploy", "canary");
        var firedCount = 0;

        await brain.MountNeuronAsync(new DelegateNeuron(
            targetId,
            [CapabilityId.Parse("deploy.canary@1")],
            threshold: 0.62f,
            onStimulus: (_, _) =>
            {
                firedCount++;
                return [new ConvergedDecisionFired("CanaryApproved")];
            }));

        await brain.MountSynapseAsync(new WeightedSynapse(
            id: "syn.venn.input",
            from: NeuronSelector.BySignal<DendriticFeatureDetected>(),
            to: NeuronSelector.ByNeuron(targetId),
            baseWeight: 0.40f));

        await brain.Publish(new DendriticFeatureDetected("Relevance"));
        Assert.Equal(0, firedCount);

        await brain.Publish(new DendriticFeatureDetected("DomainAuthority"));
        Assert.Equal(0, firedCount);

        await brain.Publish(new DendriticFeatureDetected("CanarySafetyPassed"));
        Assert.Equal(1, firedCount);

        var posVec = ProcrustesGauge384.DeterministicUnitVector("verified-safe-migration");
        var negVec = ProcrustesGauge384.DeterministicUnitVector("corrupted-schema-drop");
        var head = new CalibratedSynapseHead(
            "syn.calibrated.fastpath",
            NeuronSelector.BySignal<DendriticFeatureDetected>(),
            NeuronSelector.ByNeuron(targetId),
            posVec,
            negVec);

        var confident = head.ScoreInterval(posVec);
        var ambiguous = head.ScoreInterval(new float[ProcrustesGauge384.CanonicalDimensions]);
        Assert.False(confident.ShouldAbstain());
        Assert.True(ambiguous.ShouldAbstain());
    }

    [Fact]
    public async Task Reactive_User_Script_BrainOn_Subscribes_With_Durable_Cursor_And_Handles_Live_PullRequests()
    {
        var sharedStreams = new InMemorySignalStreamFabric();
        await using var brain = new LocalDgiBrain(new BrainId("ino-dev-brain"), streams: sharedStreams);
        var githubRepoNeuronId = new NeuronId(brain.Id, "github.repo", "intochat-core");
        var reviewedPrs = new List<int>();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var reactiveScriptTask = Task.Run(async () =>
        {
            await foreach (var ev in brain.SubscribeAsync<PullRequestOpened>(
                               new ReactiveSubscriptionOptions(
                                   SubscriptionId: "script:auto-pr-reviewer",
                                   SourceSelector: NeuronSelector.ByNeuron(githubRepoNeuronId)),
                               cts.Token))
            {
                reviewedPrs.Add(ev.Signal.Number);
                await brain.Publish(new PullRequestReviewed(ev.Signal.Number, "LGTM"), cts.Token);
                if (reviewedPrs.Count == 2) { break; }
            }
        }, cts.Token);

        await foreach (var _ in brain.StimulateAsync(
                           new PullRequestOpened("intochat/core", 101, "cid:diff101"),
                           new StimulusOptions(Publisher: githubRepoNeuronId),
                           cts.Token))
        {
        }

        await foreach (var _ in brain.StimulateAsync(
                           new PullRequestOpened("intochat/other-repo", 999, "cid:diff999"),
                           new StimulusOptions(Publisher: new NeuronId(brain.Id, "github.repo", "other-repo")),
                           cts.Token))
        {
        }

        await foreach (var _ in brain.StimulateAsync(
                           new PullRequestOpened("intochat/core", 102, "cid:diff102"),
                           new StimulusOptions(Publisher: githubRepoNeuronId),
                           cts.Token))
        {
        }

        await reactiveScriptTask;
        Assert.Equal([101, 102], reviewedPrs);

        var committedCursor = await sharedStreams.GetCommittedCursorAsync("script:auto-pr-reviewer");
        Assert.NotNull(committedCursor);
        Assert.True(committedCursor >= 3);
    }

    private sealed class SharedCasFixture : IAsyncDisposable
    {
        public FastCdcInformationStore Store { get; } = new();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class SolverHypothesisNeuron(
        NeuronId id,
        IReadOnlyList<CapabilityId> capabilities,
        string solverName) : IDgiNeuron
    {
        public NeuronId Id { get; } = id;
        public IReadOnlyList<CapabilityId> Capabilities { get; } = capabilities;

        public async IAsyncEnumerable<Signal> ReactAsync(
            SignalEnvelope stimulus,
            IDgiNeuronContext context,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            string? formula = null;
            if (stimulus.Information is { } span)
            {
                await using var stream = await context.Information.OpenReadAsync(span.Cid, span.Offset, span.Length, ct);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                formula = await reader.ReadToEndAsync(ct);
            }

            yield return new HypothesisSelected(solverName, formula);
        }
    }

    private sealed class DelegateNeuron(
        NeuronId id,
        IReadOnlyList<CapabilityId> capabilities,
        float threshold,
        Func<SignalEnvelope, IDgiNeuronContext, IEnumerable<Signal>> onStimulus) : IDgiNeuron
    {
        public NeuronId Id { get; } = id;
        public IReadOnlyList<CapabilityId> Capabilities { get; } = capabilities;
        public float ActivationThreshold { get; } = threshold;

        public async IAsyncEnumerable<Signal> ReactAsync(
            SignalEnvelope stimulus,
            IDgiNeuronContext context,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            foreach (var sig in onStimulus(stimulus, context))
            {
                yield return sig;
            }
        }
    }
}
