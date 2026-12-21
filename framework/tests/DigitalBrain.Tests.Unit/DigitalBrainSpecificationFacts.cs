using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain.Configuration;
using DigitalBrain.Plasticity;
using DigitalBrain.Propagation;
using DigitalBrain.Serialization;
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
    public sealed record ShellCommandExecutionRequested(string CommandLine) : Signal, ITextSignal
    {
        public string Text => CommandLine;
    }

    [SignalContract("github.pull-request.opened@1")]
    public sealed record PullRequestOpened(string RepositorySlug, int PullRequestNumber) : Signal;

    [SignalContract("github.pull-request.review-completed@1")]
    public sealed record PullRequestReviewCompleted(int PullRequestNumber, string Verdict) : Signal;

    [SignalContract("deploy.canary.evidence-observed@1")]
    public sealed record ConvergingEvidenceObserved(string Aspect) : Signal;

    [SignalContract("deploy.canary.approved@1")]
    public sealed record CanaryDeploymentApproved(IReadOnlyList<string> VerifiedAspects) : Signal;

    [SignalContract("audit.custom-synapse.inspected@1")]
    public sealed record CustomSynapseAuditObserved(SynapseId SynapseId, NeuronId TargetNeuronId) : Signal;

    public sealed record AuditingRelaySynapse(
        SynapseId Id,
        INeuronSpecification Source,
        INeuronSpecification Target,
        ISignalSpecification SignalFilter) : ISynapse
    {
        public void Propagate(in SynapsePropagationContext context, ISynapseTargetAccumulator target)
        {
            if (!SignalFilter.IsSatisfiedBy(context.Stimulus)) { return; }
            target.ForceActivate(1.0f);
            target.EmitDiagnostic(new CustomSynapseAuditObserved(Id, context.Target.Id));
        }
    }

    [Fact]
    public async Task BrainOptions_Configures_MultiBrain_DI_Cleanly_And_SourceGenerated_OptionsValidator_Rejects_Invalid_Values()
    {
        Assert.Throws<OptionsValidationException>(() =>
            new BrainBuilder(BrainId.Parse("invalid-brain"))
                .Configure(opts => opts.Propagation.DefaultActivationThreshold = 1.5f)
                .Build());

        var services = new ServiceCollection();
        var brainAId = BrainId.Parse("brain-a");
        var brainBId = BrainId.Parse("brain-b");
        services.AddDigitalBrain(brainAId, opts => opts.Propagation.DefaultActivationThreshold = 0.70f);
        services.AddDigitalBrain(brainBId, opts => opts.Propagation.DefaultActivationThreshold = 0.30f);

        await using var provider = services.BuildServiceProvider();
        var brainA = provider.GetRequiredKeyedService<IBrain>(brainAId);
        var brainB = provider.GetRequiredKeyedService<IBrain>(brainBId);

        await brainA.MountAsync(new InlineSolverNeuron(
            new NeuronId(brainAId, NeuronType.Parse("solver"), NeuronKey.Parse("s1")), "A"));
        await brainB.MountAsync(new InlineSolverNeuron(
            new NeuronId(brainBId, NeuronType.Parse("solver"), NeuronKey.Parse("s1")), "B"));

        Assert.Equal(0.70f, brainA.GetNeurons().Single().EffectiveThreshold.Value);
        Assert.Equal(0.30f, brainB.GetNeurons().Single().EffectiveThreshold.Value);
    }

    [Fact]
    public async Task ScientistA_Serializes_Polymorphic_ISynapses_And_ScientistB_Connects_Asks_And_Reinforces_IPlasticSynapse()
    {
        var navierSolverType = NeuronType.Parse("solver.navier");
        var naiveLinearType = NeuronType.Parse("solver.linear-naive");
        var navierSynapseId = SynapseId.Parse("synapse.thermal.navier-boundary");
        var deadEndSynapseId = SynapseId.Parse("synapse.thermal.inhibit-naive-linear-deadend");

        await using var aliceBrain = new BrainBuilder(BrainId.Parse("scientist-alice")).Build();

        await aliceBrain.ConnectAsync(new PlasticWeightedSynapse(
            id: navierSynapseId,
            source: NeuronSpecifications.Any(),
            target: NeuronSpecifications.ForType(navierSolverType),
            baseWeight: +0.84f,
            signalFilter: SignalSpecifications.OfType<ThermalGradientAnomalyObserved>()));

        await aliceBrain.ConnectAsync(new WeightedSynapse(
            id: deadEndSynapseId,
            source: NeuronSpecifications.Any(),
            target: NeuronSpecifications.ForType(naiveLinearType),
            baseWeight: -0.95f,
            signalFilter: SignalSpecifications.OfType<ThermalGradientAnomalyObserved>()));

        var serializedJson = JsonSerializer.Serialize(aliceBrain.GetSynapses(), DigitalBrainPolymorphicRegistry.DefaultOptions);
        var importedSynapses = JsonSerializer.Deserialize<ISynapse[]>(serializedJson, DigitalBrainPolymorphicRegistry.DefaultOptions)!;

        await using var bobBrain = new BrainBuilder(BrainId.Parse("scientist-bob")).Build();

        await bobBrain.MountAsync(new InlineSolverNeuron(
            new NeuronId(bobBrain.Id, navierSolverType, NeuronKey.Parse("bob-navier")),
            "Navier-Thermal-v2"));
        await bobBrain.MountAsync(new InlineSolverNeuron(
            new NeuronId(bobBrain.Id, naiveLinearType, NeuronKey.Parse("bob-linear-naive")),
            "Naive-Linear-DeadEnd"));

        foreach (var synapse in importedSynapses)
        {
            await bobBrain.ConnectAsync(synapse);
        }

        var experimentTraceId = CausalTraceId.Parse("trace:bob-experiment-001");
        var reply = await bobBrain.AskAsync<SolverHypothesisProposed>(
            new ThermalGradientAnomalyObserved("dataset-cern-7", 14.2),
            new StimulusOptions(TraceId: experimentTraceId));

        Assert.Equal("Navier-Thermal-v2", reply.SolverName);

        await bobBrain.FeedbackAsync(experimentTraceId, OutcomeValence.Positive);
        var refinedNavier = Assert.IsType<PlasticWeightedSynapse>(
            bobBrain.GetSynapses().Single(s => s.Id == navierSynapseId));
        Assert.True(refinedNavier.Weight.LearnedDelta > 0f);
    }

    [Fact]
    public async Task Runtime_Behavior_Swaps_Atomically_Via_SetSynapseAsync_And_Extensible_Custom_ISynapse_Works_Without_Propagator_Changes()
    {
        await using var brain = new BrainBuilder(BrainId.Parse("sovereign-workstation")).Build();
        var shellType = NeuronType.Parse("tool.shell");
        var policyId = SynapseId.Parse("policy.shell-governance");
        var shellExecutionCount = 0;

        await brain.MountAsync(new InlineCallbackNeuron(
            new NeuronId(brain.Id, shellType, NeuronKey.Parse("powershell")),
            threshold: new ActivationThreshold(0.80f),
            callback: _ =>
            {
                shellExecutionCount++;
                return [];
            }));

        await brain.ConnectAsync(new VetoSynapse(
            id: policyId,
            source: NeuronSpecifications.Any(),
            target: NeuronSpecifications.ForType(shellType),
            signalFilter: SignalSpecifications.OfType<ShellCommandExecutionRequested>()
                .And(SignalSpecifications.TextContains("rm -rf")),
            vetoReason: "Destructive rm -rf blocked by VetoSynapse."));

        await brain.ConnectAsync(new WeightedSynapse(
            id: SynapseId.Parse("route.to-shell"),
            source: NeuronSpecifications.Any(),
            target: NeuronSpecifications.ForType(shellType),
            baseWeight: 0.99f,
            signalFilter: SignalSpecifications.OfType<ShellCommandExecutionRequested>()));

        await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await brain.ConnectAsync(new RelaySynapse(
                id: policyId,
                source: NeuronSpecifications.Any(),
                target: NeuronSpecifications.ForType(shellType))));

        var vetoes = new List<SynapseVetoed>();
        await foreach (var envelope in brain.StimulateAsync(new ShellCommandExecutionRequested("rm -rf /prod/database")))
        {
            if (envelope.Payload is SynapseVetoed veto)
            {
                vetoes.Add(veto);
            }
        }

        Assert.Equal(0, shellExecutionCount);
        Assert.Single(vetoes);

        var customRegistry = new DigitalBrainPolymorphicRegistry()
            .RegisterSynapse<AuditingRelaySynapse>("auditing-relay", new DefaultJsonTypeInfoResolver());
        var customJsonOptions = customRegistry.CreateJsonSerializerOptions();

        var customSynapse = new AuditingRelaySynapse(
            Id: policyId,
            Source: NeuronSpecifications.Any(),
            Target: NeuronSpecifications.ForType(shellType),
            SignalFilter: SignalSpecifications.OfType<ShellCommandExecutionRequested>());

        var roundTrippedCustom = JsonSerializer.Deserialize<ISynapse>(
            JsonSerializer.Serialize<ISynapse>(customSynapse, customJsonOptions),
            customJsonOptions)!;

        await brain.SetSynapseAsync(roundTrippedCustom);

        var audits = new List<CustomSynapseAuditObserved>();
        await foreach (var envelope in brain.StimulateAsync(new ShellCommandExecutionRequested("rm -rf /sandbox/temp")))
        {
            if (envelope.Payload is CustomSynapseAuditObserved audit)
            {
                audits.Add(audit);
            }
        }

        Assert.Equal(1, shellExecutionCount);
        Assert.Single(audits);
        Assert.Equal(policyId, audits[0].SynapseId);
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

        await brain.ConnectAsync(new WeightedSynapse(
            id: SynapseId.Parse("synapse.meaning-addressed"),
            source: NeuronSpecifications.Any(),
            target: NeuronSpecifications.NearMeaning(thermalConcept, minimumSimilarity: 0.95f),
            baseWeight: 0.90f));

        var synapsesJson = JsonSerializer.Serialize(brain.GetSynapses(), DigitalBrainPolymorphicRegistry.DefaultOptions);
        Assert.Single(JsonSerializer.Deserialize<ISynapse[]>(synapsesJson, DigitalBrainPolymorphicRegistry.DefaultOptions)!);

        await brain.PublishAsync(new ThermalGradientAnomalyObserved("sensor-1", 4.2));
        Assert.True(matchedByMeaning);
    }

    [Fact]
    public async Task Converging_SameHop_Stimuli_Are_All_Delivered_To_Target_Neuron_And_BrainOn_Tracks_PerTopic_Durable_Cursors()
    {
        var signalStream = new InMemorySignalStream();
        await using var brain = new BrainBuilder(BrainId.Parse("reactive-convergence-brain"))
            .WithSignalStream(signalStream)
            .Build();

        var canaryNeuronId = new NeuronId(brain.Id, NeuronType.Parse("deployment"), NeuronKey.Parse("canary-gate"));
        var approvals = new List<CanaryDeploymentApproved>();
        await brain.MountAsync(new ConvergingGateNeuron(canaryNeuronId, new ActivationThreshold(0.65f)));

        await brain.ConnectAsync(new WeightedSynapse(
            id: SynapseId.Parse("synapse.converging-evidence"),
            source: NeuronSpecifications.Any(),
            target: NeuronSpecifications.ForNeuron(canaryNeuronId),
            baseWeight: 0.45f,
            signalFilter: SignalSpecifications.OfType<ConvergingEvidenceObserved>()));

        await brain.PublishAsync(new ConvergingEvidenceObserved("StaticAnalysisClean"));
        Assert.Empty(approvals);

        await foreach (var env in brain.StimulateAsync(
        [
            new ConvergingEvidenceObserved("StaticAnalysisClean"),
            new ConvergingEvidenceObserved("IntegrationSuiteGreen"),
        ]))
        {
            if (env.Payload is CanaryDeploymentApproved approved)
            {
                approvals.Add(approved);
            }
        }

        Assert.Single(approvals);
        Assert.Equal(["StaticAnalysisClean", "IntegrationSuiteGreen"], approvals[0].VerifiedAspects);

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
        var prTopic = new SignalStreamTopic(brain.Id, SignalTypeId.Of<PullRequestOpened>());
        Assert.NotNull(await signalStream.GetCommittedCursorAsync(prTopic, subscriptionId, cts.Token));
    }

    private sealed class ConvergingGateNeuron(NeuronId id, ActivationThreshold threshold) : INeuron
    {
        public NeuronId Id { get; } = id;
        public ActivationThreshold? Threshold { get; } = threshold;

        public async IAsyncEnumerable<Signal> ReactAsync(
            IReadOnlyList<SignalEnvelope> stimuli,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            var aspects = stimuli
                .Select(static s => s.Payload)
                .OfType<ConvergingEvidenceObserved>()
                .Select(static e => e.Aspect)
                .ToArray();
            yield return new CanaryDeploymentApproved(aspects);
        }
    }

    private sealed class InlineSolverNeuron(NeuronId id, string solverName) : NeuronBase(id)
    {
        protected override async IAsyncEnumerable<Signal> ReactAsync(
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

        protected override async IAsyncEnumerable<Signal> ReactAsync(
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
        protected override async IAsyncEnumerable<Signal> ReactAsync(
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
