using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Configuration;
using DigitalBrain.Plasticity;
using DigitalBrain.Specifications;
using DigitalBrain.Streams;
using DigitalBrain.Synapses;
using DigitalBrain.Vectors;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed class DigitalBrainSpecificationFacts
{
    [SignalContract("physics.thermal.gradient-anomaly-observed@1")]
    public sealed record ThermalGradientAnomalyObserved(string DatasetId, double SpikeMagnitude) : Signal;

    [SignalContract("physics.solver.hypothesis-proposed@1")]
    public sealed record SolverHypothesisProposed(string SolverName) : Signal;

    [SignalContract("os.shell.command-requested@1")]
    public sealed record ShellCommandExecutionRequested(string CommandLine) : Signal;

    [SignalContract("github.pull-request.opened@1")]
    public sealed record PullRequestOpened(string RepositorySlug, int PullRequestNumber) : Signal;

    [SignalContract("github.pull-request.review-completed@1")]
    public sealed record PullRequestReviewCompleted(int PullRequestNumber, string Verdict) : Signal;

    [SignalContract("deploy.canary.evidence-observed@1")]
    public sealed record ConvergingEvidenceObserved(string Aspect) : Signal;

    [SignalContract("deploy.canary.approved@1")]
    public sealed record CanaryDeploymentApproved(string TargetEnvironment) : Signal;

    [Fact]
    public async Task BrainOptions_Configures_DefaultActivationThreshold_Via_DI_And_SourceGenerated_OptionsValidator_Rejects_Invalid_Values()
    {
        Assert.Throws<OptionsValidationException>(() =>
            new BrainBuilder(BrainId.Parse("invalid-brain"))
                .Configure(opts => opts.Propagation.DefaultActivationThreshold = 1.5f)
                .Build());

        var services = new ServiceCollection();
        var brainId = BrainId.Parse("di-configured-brain");
        services.AddDigitalBrain(brainId, opts =>
        {
            opts.Propagation.DefaultActivationThreshold = 0.70f;
            opts.Propagation.MembraneHalfLife = TimeSpan.FromSeconds(20);
            opts.Plasticity.LearningRate = 0.25f;
        });

        await using var provider = services.BuildServiceProvider();
        var brain = provider.GetRequiredService<IBrain>();
        var solverId = new NeuronId(brain.Id, NeuronType.Parse("solver"), NeuronKey.Parse("high-threshold-default"));

        await brain.MountAsync(new InlineSolverNeuron(solverId, "ConfiguredThresholdSolver"));
        Assert.Equal(0.70f, brain.GetNeurons().Single().EffectiveThreshold.Value);
    }

    [Fact]
    public async Task ScientistA_Exports_Synapses_To_Json_And_ScientistB_Asks_And_Refines_LearnedDelta()
    {
        var navierSolverType = NeuronType.Parse("solver.navier");
        var naiveLinearType = NeuronType.Parse("solver.linear-naive");
        var navierSynapseId = SynapseId.Parse("synapse.thermal.navier-boundary");
        var deadEndSynapseId = SynapseId.Parse("synapse.thermal.inhibit-naive-linear-deadend");

        await using var aliceBrain = new BrainBuilder(BrainId.Parse("scientist-alice")).Build();

        await aliceBrain.ConnectAsync(new ExcitatorySynapse(
            id: navierSynapseId,
            source: NeuronSpecifications.Any(),
            target: NeuronSpecifications.ForType(navierSolverType),
            baseWeight: 0.84f,
            signalFilter: SignalSpecifications.OfType<ThermalGradientAnomalyObserved>()));

        await aliceBrain.ConnectAsync(new InhibitorySynapse(
            id: deadEndSynapseId,
            source: NeuronSpecifications.Any(),
            target: NeuronSpecifications.ForType(naiveLinearType),
            negativeBaseWeight: -0.95f,
            signalFilter: SignalSpecifications.OfType<ThermalGradientAnomalyObserved>()));

        var exportedSnapshots = aliceBrain.GetSynapses();
        var serializedJson = JsonSerializer.Serialize(exportedSnapshots);
        var importedSnapshots = JsonSerializer.Deserialize<SynapseSnapshot[]>(serializedJson)!;

        await using var bobBrain = new BrainBuilder(BrainId.Parse("scientist-bob")).Build();

        await bobBrain.MountAsync(new InlineSolverNeuron(
            new NeuronId(bobBrain.Id, navierSolverType, NeuronKey.Parse("bob-navier")),
            "Navier-Thermal-v2"));
        await bobBrain.MountAsync(new InlineSolverNeuron(
            new NeuronId(bobBrain.Id, naiveLinearType, NeuronKey.Parse("bob-linear-naive")),
            "Naive-Linear-DeadEnd"));

        foreach (var snapshot in importedSnapshots)
        {
            await bobBrain.ConnectAsync(snapshot.Materialize());
        }

        var experimentTraceId = CausalTraceId.Parse("trace:bob-experiment-001");
        var reply = await bobBrain.AskAsync<SolverHypothesisProposed>(
            new ThermalGradientAnomalyObserved("dataset-cern-7", 14.2),
            new StimulusOptions(TraceId: experimentTraceId));

        Assert.Equal("Navier-Thermal-v2", reply.SolverName);

        await bobBrain.FeedbackAsync(experimentTraceId, OutcomeValence.Positive);
        var refinedNavier = bobBrain.GetSynapses().OfType<ExcitatorySynapseSnapshot>().Single(s => s.Id == navierSynapseId);
        Assert.True(refinedNavier.LearnedDelta > 0f);
    }

    [Fact]
    public async Task VetoSynapse_Blocks_Target_Neuron_And_Reactive_On_Subscriber_And_Forbids_Duplicate_Connect()
    {
        await using var brain = new BrainBuilder(BrainId.Parse("sovereign-workstation")).Build();
        var shellType = NeuronType.Parse("tool.shell");
        var guardId = SynapseId.Parse("guard.block-destructive-rm");
        var shellWasInvoked = false;

        await brain.MountAsync(new InlineCallbackNeuron(
            new NeuronId(brain.Id, shellType, NeuronKey.Parse("powershell")),
            threshold: new ActivationThreshold(0.20f),
            callback: _ =>
            {
                shellWasInvoked = true;
                return [];
            }));

        await brain.ConnectAsync(new VetoSynapse(
            id: guardId,
            source: NeuronSpecifications.Any(),
            target: NeuronSpecifications.Any(),
            signalFilter: SignalSpecifications.Where<ShellCommandExecutionRequested>(
                static req => req.CommandLine.Contains("rm -rf", StringComparison.OrdinalIgnoreCase),
                "Blocks recursive force deletion commands."),
            vetoReason: "Destructive rm -rf blocked by VetoSynapse."));

        await brain.ConnectAsync(new ExcitatorySynapse(
            id: SynapseId.Parse("route.to-shell"),
            source: NeuronSpecifications.Any(),
            target: NeuronSpecifications.ForType(shellType),
            baseWeight: 1.0f,
            signalFilter: SignalSpecifications.OfType<ShellCommandExecutionRequested>()));

        await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await brain.ConnectAsync(new ExcitatorySynapse(
                id: guardId,
                source: NeuronSpecifications.Any(),
                target: NeuronSpecifications.ForType(shellType),
                baseWeight: 1.0f)));

        var vetoes = new List<SynapseVetoed>();
        await foreach (var envelope in brain.StimulateAsync(new ShellCommandExecutionRequested("rm -rf /prod/database")))
        {
            if (envelope.Payload is SynapseVetoed veto)
            {
                vetoes.Add(veto);
            }
        }

        Assert.False(shellWasInvoked);
        Assert.Single(vetoes);
        Assert.Equal(guardId, vetoes[0].SynapseId);
    }

    [Fact]
    public async Task EmbeddingVector_RoundTrips_Json_Uses_DotNet_TensorPrimitives_And_Matches_ISemanticNeuron()
    {
        var bgeSpace = VectorSpaceId.Parse("bge-small-en-v1.5");
        var audioSpace = VectorSpaceId.Parse("clap-audio-v1");

        var thermalConcept = new EmbeddingVector(bgeSpace, [0.80f, 0.60f, 0.00f]).ToUnitVector();
        var closeConcept = new EmbeddingVector(bgeSpace, [0.79f, 0.61f, 0.02f]).ToUnitVector();
        var incompatibleAudioVector = new EmbeddingVector(audioSpace, [0.80f, 0.60f, 0.00f]);

        var vectorJson = JsonSerializer.Serialize(thermalConcept);
        var roundTrippedVector = JsonSerializer.Deserialize<EmbeddingVector>(vectorJson)!;
        Assert.Equal(thermalConcept, roundTrippedVector);

        Assert.True(thermalConcept.CosineSimilarityTo(closeConcept) > 0.99f);
        Assert.Throws<IncompatibleVectorSpaceException>(() => thermalConcept.CosineSimilarityTo(incompatibleAudioVector));

        await using var brain = new BrainBuilder(BrainId.Parse("semantic-routing-brain")).Build();
        var matchedByMeaning = false;

        await brain.MountAsync(new SemanticExpertNeuron(
            new NeuronId(brain.Id, NeuronType.Parse("expert"), NeuronKey.Parse("thermodynamics")),
            closeConcept,
            () => matchedByMeaning = true));

        await brain.ConnectAsync(new ExcitatorySynapse(
            id: SynapseId.Parse("synapse.meaning-addressed"),
            source: NeuronSpecifications.Any(),
            target: NeuronSpecifications.NearMeaning(thermalConcept, minimumSimilarity: 0.95f),
            baseWeight: 0.90f));

        var snapshotJson = JsonSerializer.Serialize(brain.GetSynapses());
        Assert.Single(JsonSerializer.Deserialize<SynapseSnapshot[]>(snapshotJson)!);

        await brain.PublishAsync(new ThermalGradientAnomalyObserved("sensor-1", 4.2));
        Assert.True(matchedByMeaning);
    }

    [Fact]
    public async Task TimeBased_MembranePotentials_And_BrainOn_Support_MultiInput_Convergence_And_Durable_Cursors()
    {
        var signalStream = new InMemorySignalStream();
        await using var brain = new BrainBuilder(BrainId.Parse("reactive-convergence-brain"))
            .Configure(opts => opts.Propagation.MembraneHalfLife = TimeSpan.FromSeconds(30))
            .WithSignalStream(signalStream)
            .Build();

        var canaryNeuronId = new NeuronId(brain.Id, NeuronType.Parse("deployment"), NeuronKey.Parse("canary-gate"));
        var canaryApprovedCount = 0;
        await brain.MountAsync(new InlineCallbackNeuron(
            canaryNeuronId,
            threshold: new ActivationThreshold(0.65f),
            callback: _ =>
            {
                canaryApprovedCount++;
                return [new CanaryDeploymentApproved("production-eu")];
            }));

        await brain.ConnectAsync(new ExcitatorySynapse(
            id: SynapseId.Parse("synapse.converging-evidence"),
            source: NeuronSpecifications.Any(),
            target: NeuronSpecifications.ForNeuron(canaryNeuronId),
            baseWeight: 0.35f,
            signalFilter: SignalSpecifications.OfType<ConvergingEvidenceObserved>()));

        await brain.PublishAsync(new ConvergingEvidenceObserved("StaticAnalysisClean"));
        Assert.Equal(0, canaryApprovedCount);

        await brain.PublishAsync(new ConvergingEvidenceObserved("IntegrationSuiteGreen"));
        Assert.Equal(0, canaryApprovedCount);

        await brain.PublishAsync(new ConvergingEvidenceObserved("LatencyBudgetVerified"));
        Assert.Equal(1, canaryApprovedCount);

        var targetRepoId = new NeuronId(brain.Id, NeuronType.Parse("github.repository"), NeuronKey.Parse("intochat-core"));
        var otherRepoId = new NeuronId(brain.Id, NeuronType.Parse("github.repository"), NeuronKey.Parse("other-repo"));
        var subscriptionId = SubscriptionId.Parse("reactive.script:intochat-pr-reviewer");
        var reviewedPrNumbers = new List<int>();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var reactiveReviewerTask = Task.Run(async () =>
        {
            await foreach (var ev in brain.On<PullRequestOpened>(targetRepoId, subscriptionId, ct: cts.Token))
            {
                reviewedPrNumbers.Add(ev.Signal.PullRequestNumber);
                await brain.PublishAsync(new PullRequestReviewCompleted(ev.Signal.PullRequestNumber, "Approved"), cts.Token);
                if (reviewedPrNumbers.Count == 2) { break; }
            }
        }, cts.Token);

        await foreach (var _ in brain.StimulateAsync(
                           new PullRequestOpened("intochat/core", 401),
                           new StimulusOptions(Publisher: targetRepoId),
                           cts.Token))
        {
        }

        await foreach (var _ in brain.StimulateAsync(
                           new PullRequestOpened("intochat/other", 999),
                           new StimulusOptions(Publisher: otherRepoId),
                           cts.Token))
        {
        }

        await foreach (var _ in brain.StimulateAsync(
                           new PullRequestOpened("intochat/core", 402),
                           new StimulusOptions(Publisher: targetRepoId),
                           cts.Token))
        {
        }

        await reactiveReviewerTask;
        Assert.Equal([401, 402], reviewedPrNumbers);
        Assert.NotNull(await signalStream.GetCommittedCursorAsync(subscriptionId));
    }

    private sealed class InlineSolverNeuron(NeuronId id, string solverName) : NeuronBase(id)
    {
        public override async IAsyncEnumerable<Signal> ReactAsync(
            SignalEnvelope stimulus,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            yield return new SolverHypothesisProposed(solverName);
        }
    }

    private sealed class SemanticExpertNeuron(NeuronId id, EmbeddingVector meaning, Action onActivated)
        : NeuronBase(id, new ActivationThreshold(0.20f)), ISemanticNeuron
    {
        public EmbeddingVector Meaning { get; } = meaning;

        public override async IAsyncEnumerable<Signal> ReactAsync(
            SignalEnvelope stimulus,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            onActivated();
            yield break;
        }
    }

    private sealed class InlineCallbackNeuron(
        NeuronId id,
        ActivationThreshold threshold,
        Func<SignalEnvelope, IEnumerable<Signal>> callback)
        : NeuronBase(id, threshold)
    {
        public override async IAsyncEnumerable<Signal> ReactAsync(
            SignalEnvelope stimulus,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            foreach (var sig in callback(stimulus))
            {
                yield return sig;
            }
        }
    }
}
