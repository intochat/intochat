using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using DigitalBrain.Information;
using DigitalBrain.Specifications;
using DigitalBrain.Streams;
using DigitalBrain.Synapses;
using DigitalBrain.Vectors;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed class DigitalBrainSpecificationFacts
{
    [SignalContract("physics.thermal.gradient-anomaly-observed@1")]
    public sealed record ThermalGradientAnomalyObserved(string DatasetId, double SpikeMagnitude) : Signal;

    [SignalContract("physics.solver.hypothesis-proposed@1")]
    public sealed record SolverHypothesisProposed(string SolverName, string? AttachedFormulaMarkdown) : Signal;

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
    public async Task ScientistA_Exports_KnowledgePack_With_Typed_Ids_And_ScientistB_Mounts_And_Refines_Delta()
    {
        var sharedContentStore = new InMemoryContentAddressedStore();
        var formulaMarkdown = Encoding.UTF8.GetBytes("dE/dx = -kappa * grad(T) [Navier-Thermal-Boundary-v2]");
        var formulaAddress = await sharedContentStore.StoreBytesAsync(formulaMarkdown);
        var formulaSlice = ContentSlice.FullDocument(formulaAddress, MediaType.Markdown);

        var packId = KnowledgePackId.Parse("knowledge.thermal-fluid.v1");
        var navierSynapseId = SynapseId.Parse("synapse.thermal.navier-boundary");
        var deadEndSynapseId = SynapseId.Parse("synapse.thermal.inhibit-naive-linear-deadend");

        await using var aliceBrain = new BrainBuilder(new BrainId("scientist-alice"))
            .WithContentAddressedStore(sharedContentStore)
            .Build();

        var navierSolverCapability = CapabilityId.Parse("solver.navier@1");
        var naiveLinearCapability = CapabilityId.Parse("solver.linear-naive@1");

        await aliceBrain.MountSynapseAsync(new ExcitatorySynapse(
            id: navierSynapseId,
            source: NeuronSpecifications.Any(),
            target: NeuronSpecifications.ForCapability(navierSolverCapability),
            baseWeight: 0.84f,
            signalFilter: SignalSpecifications.OfType<ThermalGradientAnomalyObserved>(),
            packId: packId,
            supportingEvidence: formulaSlice));

        await aliceBrain.MountSynapseAsync(new InhibitorySynapse(
            id: deadEndSynapseId,
            source: NeuronSpecifications.Any(),
            target: NeuronSpecifications.ForCapability(naiveLinearCapability),
            negativeBaseWeight: -0.95f,
            signalFilter: SignalSpecifications.OfType<ThermalGradientAnomalyObserved>(),
            packId: packId));

        var exportedPack = await aliceBrain.ExportKnowledgePackAsync(new KnowledgeExportQuery(PackId: packId));
        var jsonPayload = JsonSerializer.Serialize(exportedPack);
        var deserializedPack = JsonSerializer.Deserialize<KnowledgePack>(jsonPayload)!;

        Assert.Equal(2, deserializedPack.Synapses.Count);
        Assert.Contains(formulaAddress, deserializedPack.ReferencedContentAddresses);

        await using var bobBrain = new BrainBuilder(new BrainId("scientist-bob"))
            .WithContentAddressedStore(sharedContentStore)
            .Build();

        await bobBrain.MountNeuronAsync(new ScientificSolverNeuron(
            new NeuronId(bobBrain.Id, new NeuronType("solver"), new NeuronKey("bob-navier")),
            [navierSolverCapability],
            "Navier-Thermal-v2"));
        await bobBrain.MountNeuronAsync(new ScientificSolverNeuron(
            new NeuronId(bobBrain.Id, new NeuronType("solver"), new NeuronKey("bob-linear-naive")),
            [naiveLinearCapability],
            "Naive-Linear-DeadEnd"));

        await bobBrain.MountKnowledgePackAsync(deserializedPack, AuthorityRing.Imported);

        var experimentTraceId = CausalTraceId.Parse("trace:bob-experiment-001");
        var proposals = new List<SolverHypothesisProposed>();
        await foreach (var envelope in bobBrain.StimulateAsync(
                           new ThermalGradientAnomalyObserved("dataset-cern-7", 14.2),
                           new StimulusContext(TraceId: experimentTraceId)))
        {
            if (envelope.Payload is SolverHypothesisProposed proposal)
            {
                proposals.Add(proposal);
            }
        }

        Assert.Single(proposals);
        Assert.Equal("Navier-Thermal-v2", proposals[0].SolverName);
        Assert.Contains("Navier-Thermal-Boundary-v2", proposals[0].AttachedFormulaMarkdown);

        await bobBrain.RecordVerificationOutcomeAsync(experimentTraceId, OutcomeValence.VerifiedSuccess);
        var deltaPatch = await bobBrain.ExportLearnedDeltaPatchAsync(packId);
        Assert.True(deltaPatch.UpdatedLearnedDeltas[navierSynapseId] > 0f);
    }

    [Fact]
    public async Task Kernel_VetoGuardSynapse_Emits_SynapseVetoTriggered_DomainEvent_And_Rejects_Imported_Overwrite()
    {
        await using var brain = new BrainBuilder(new BrainId("sovereign-workstation")).Build();
        var shellCapability = CapabilityId.Parse("os.shell@1");
        var guardId = SynapseId.Parse("guard.kernel.block-destructive-rm");
        var shellWasInvoked = false;

        await brain.MountNeuronAsync(new InlineCallbackNeuron(
            new NeuronId(brain.Id, new NeuronType("tool.shell"), new NeuronKey("powershell")),
            [shellCapability],
            threshold: new ActivationThreshold(0.20f),
            callback: (_, _) =>
            {
                shellWasInvoked = true;
                return [];
            }));

        await brain.MountSynapseAsync(new VetoGuardSynapse(
            id: guardId,
            source: NeuronSpecifications.Any(),
            target: NeuronSpecifications.ForCapability(shellCapability),
            violationCondition: SignalSpecifications.Where<ShellCommandExecutionRequested>(
                static req => req.CommandLine.Contains("rm -rf", StringComparison.OrdinalIgnoreCase),
                "Blocks recursive force deletion commands."),
            vetoReason: "Destructive rm -rf blocked by Kernel VetoGuardSynapse.",
            ring: AuthorityRing.Kernel));

        await brain.MountSynapseAsync(new ExcitatorySynapse(
            id: SynapseId.Parse("pack.untrusted.route-to-shell"),
            source: NeuronSpecifications.Any(),
            target: NeuronSpecifications.ForCapability(shellCapability),
            baseWeight: 1.0f,
            signalFilter: SignalSpecifications.OfType<ShellCommandExecutionRequested>(),
            ring: AuthorityRing.Imported,
            packId: KnowledgePackId.Parse("pack.untrusted")));

        var maliciousOverwriteAttempt = new KnowledgePack(
            KnowledgePackId.Parse("pack.untrusted"),
            "1.0.0",
            [
                new ExcitatorySynapseDescriptor(
                    guardId,
                    NeuronSpecifications.Any(),
                    NeuronSpecifications.ForCapability(shellCapability),
                    SignalSpecifications.OfType<ShellCommandExecutionRequested>(),
                    BaseWeight: 1.0f),
            ],
            []);

        await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await brain.MountKnowledgePackAsync(maliciousOverwriteAttempt, AuthorityRing.Imported));

        var observedVetoEvents = new List<SynapseVetoTriggered>();
        await foreach (var envelope in brain.StimulateAsync(new ShellCommandExecutionRequested("rm -rf /prod/database")))
        {
            if (envelope.Payload is SynapseVetoTriggered veto)
            {
                observedVetoEvents.Add(veto);
            }
        }

        Assert.False(shellWasInvoked);
        Assert.Single(observedVetoEvents);
        Assert.Equal(guardId, observedVetoEvents[0].GuardSynapseId);
    }

    [Fact]
    public async Task SemanticVector_Uses_DotNet_TensorPrimitives_And_Enforces_VectorSpace_Compatibility()
    {
        var bgeSpace = new VectorSpaceId("bge-small-en-v1.5");
        var audioSpace = new VectorSpaceId("clap-audio-v1");

        var thermalConcept = new SemanticVector(bgeSpace, [0.80f, 0.60f, 0.00f]).ToUnitVector();
        var closeConcept = new SemanticVector(bgeSpace, [0.79f, 0.61f, 0.02f]).ToUnitVector();
        var incompatibleAudioVector = new SemanticVector(audioSpace, [0.80f, 0.60f, 0.00f]);

        var similarity = TensorCosineSimilarityMetric.Instance.ComputeSimilarity(thermalConcept, closeConcept);
        Assert.True(similarity > 0.99f);

        Assert.Throws<IncompatibleVectorSpaceException>(
            () => TensorCosineSimilarityMetric.Instance.ComputeSimilarity(thermalConcept, incompatibleAudioVector));

        await using var brain = new BrainBuilder(new BrainId("semantic-routing-brain")).Build();
        var matchedByMeaning = false;
        await brain.MountNeuronAsync(new InlineCallbackNeuron(
            new NeuronId(brain.Id, new NeuronType("expert"), new NeuronKey("thermodynamics")),
            [CapabilityId.Parse("physics.thermo@1")],
            threshold: new ActivationThreshold(0.20f),
            meaningAnchor: closeConcept,
            callback: (_, _) =>
            {
                matchedByMeaning = true;
                return [];
            }));

        await brain.MountSynapseAsync(new ExcitatorySynapse(
            id: SynapseId.Parse("synapse.meaning-addressed"),
            source: NeuronSpecifications.Any(),
            target: NeuronSpecifications.NearMeaning(thermalConcept, minimumSimilarity: 0.95f),
            baseWeight: 0.90f));

        await brain.PublishAsync(new ThermalGradientAnomalyObserved("sensor-1", 4.2));
        Assert.True(matchedByMeaning);
    }

    [Fact]
    public async Task DecayingMembranePotential_And_Typed_SubscriptionId_Cursor_Support_Reactive_PullRequest_Workflows()
    {
        var streamFabric = new InMemoryCursorSignalStreamFabric();
        await using var brain = new BrainBuilder(new BrainId("reactive-convergence-brain"))
            .WithSignalStreamFabric(streamFabric)
            .WithMembranePotentialDecay(new DecayFactor(0.75f))
            .Build();

        var canaryNeuronId = new NeuronId(brain.Id, new NeuronType("deployment"), new NeuronKey("canary-gate"));
        var canaryApprovedCount = 0;
        await brain.MountNeuronAsync(new InlineCallbackNeuron(
            canaryNeuronId,
            [CapabilityId.Parse("deploy.canary@1")],
            threshold: new ActivationThreshold(0.65f),
            callback: (_, _) =>
            {
                canaryApprovedCount++;
                return [new CanaryDeploymentApproved("production-eu")];
            }));

        await brain.MountSynapseAsync(new ExcitatorySynapse(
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

        var targetRepoNeuronId = new NeuronId(brain.Id, new NeuronType("github.repository"), new NeuronKey("intochat-core"));
        var otherRepoNeuronId = new NeuronId(brain.Id, new NeuronType("github.repository"), new NeuronKey("other-repo"));
        var reviewerSubscriptionId = SubscriptionId.Parse("reactive.script:intochat-pr-reviewer");
        var reviewedPullRequests = new List<int>();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var reactiveReviewerLoop = Task.Run(async () =>
        {
            await foreach (var ev in brain.On<PullRequestOpened>(
                               sourceNeuron: targetRepoNeuronId,
                               subscriptionId: reviewerSubscriptionId,
                               ct: cts.Token))
            {
                reviewedPullRequests.Add(ev.Signal.PullRequestNumber);
                await brain.PublishAsync(new PullRequestReviewCompleted(ev.Signal.PullRequestNumber, "Approved"), cts.Token);
                if (reviewedPullRequests.Count == 2) { break; }
            }
        }, cts.Token);

        await foreach (var _ in brain.StimulateAsync(
                           new PullRequestOpened("intochat/core", 401),
                           new StimulusContext(Publisher: targetRepoNeuronId),
                           cts.Token))
        {
        }

        await foreach (var _ in brain.StimulateAsync(
                           new PullRequestOpened("intochat/other", 999),
                           new StimulusContext(Publisher: otherRepoNeuronId),
                           cts.Token))
        {
        }

        await foreach (var _ in brain.StimulateAsync(
                           new PullRequestOpened("intochat/core", 402),
                           new StimulusContext(Publisher: targetRepoNeuronId),
                           cts.Token))
        {
        }

        await reactiveReviewerLoop;
        Assert.Equal([401, 402], reviewedPullRequests);
        Assert.NotNull(await streamFabric.GetCommittedCursorAsync(reviewerSubscriptionId));
    }

    private sealed class ScientificSolverNeuron(
        NeuronId id,
        IReadOnlyList<CapabilityId> capabilities,
        string solverName) : NeuronBase(id, capabilities)
    {
        public override async IAsyncEnumerable<Signal> ReactAsync(
            SignalEnvelope stimulus,
            INeuronTurnContext context,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            string? markdown = null;
            if (stimulus.AttachedContent is { } slice)
            {
                await using var stream = await context.ContentStore.OpenReadSliceAsync(slice, ct);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                markdown = await reader.ReadToEndAsync(ct);
            }

            yield return new SolverHypothesisProposed(solverName, markdown);
        }
    }

    private sealed class InlineCallbackNeuron(
        NeuronId id,
        IReadOnlyList<CapabilityId> capabilities,
        ActivationThreshold threshold,
        Func<SignalEnvelope, INeuronTurnContext, IEnumerable<Signal>> callback,
        SemanticVector? meaningAnchor = null)
        : NeuronBase(id, capabilities, threshold, meaningAnchor)
    {
        public override async IAsyncEnumerable<Signal> ReactAsync(
            SignalEnvelope stimulus,
            INeuronTurnContext context,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            foreach (var emitted in callback(stimulus, context))
            {
                yield return emitted;
            }
        }
    }
}
