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
    public sealed record ThermalGradientAnomalyObserved(string DatasetId, double SpikeMagnitude) : Signal;
    public sealed record SolverHypothesisProposed(string SolverName, string? AttachedFormulaMarkdown) : Signal;
    public sealed record ShellCommandExecutionRequested(string CommandLine) : Signal;
    public sealed record PullRequestOpened(string RepositorySlug, int PullRequestNumber) : Signal;
    public sealed record PullRequestReviewCompleted(int PullRequestNumber, string Verdict) : Signal;
    public sealed record ConvergingEvidenceObserved(string Aspect) : Signal;
    public sealed record CanaryDeploymentApproved(string TargetEnvironment) : Signal;

    [Fact]
    public async Task ScientistA_Exports_Excitatory_And_DeadEnd_Inhibitory_Synapses_To_Json_And_ScientistB_Mounts_And_Refines_Deltas()
    {
        var sharedContentStore = new InMemoryContentAddressedStore();
        var formulaMarkdown = Encoding.UTF8.GetBytes("dE/dx = -kappa * grad(T) [Navier-Thermal-Boundary-v2]");
        var formulaAddress = await sharedContentStore.StoreBytesAsync(formulaMarkdown);
        var formulaSlice = ContentSlice.FullDocument(formulaAddress, "text/markdown");

        await using var aliceBrain = new BrainBuilder("scientist-alice")
            .WithContentAddressedStore(sharedContentStore)
            .Build();

        var navierSolverCapability = CapabilityId.Parse("solver.navier@1");
        var naiveLinearCapability = CapabilityId.Parse("solver.linear-naive@1");

        await aliceBrain.MountSynapseAsync(new ExcitatorySynapse(
            id: "synapse.thermal.navier-boundary",
            source: NeuronSpecifications.Any(),
            target: NeuronSpecifications.ForCapability(navierSolverCapability),
            baseWeight: 0.84f,
            signalFilter: SignalSpecifications.OfType<ThermalGradientAnomalyObserved>(),
            knowledgePackId: "knowledge.thermal-fluid.v1",
            supportingEvidence: formulaSlice));

        await aliceBrain.MountSynapseAsync(new InhibitorySynapse(
            id: "synapse.thermal.inhibit-naive-linear-deadend",
            source: NeuronSpecifications.Any(),
            target: NeuronSpecifications.ForCapability(naiveLinearCapability),
            negativeBaseWeight: -0.95f,
            signalFilter: SignalSpecifications.OfType<ThermalGradientAnomalyObserved>(),
            knowledgePackId: "knowledge.thermal-fluid.v1"));

        var exportedPackage = await aliceBrain.ExportKnowledgeGraphAsync(
            new KnowledgeExportQuery(KnowledgePackId: "knowledge.thermal-fluid.v1"));
        var jsonPayload = JsonSerializer.Serialize(exportedPackage);
        var deserializedPackage = JsonSerializer.Deserialize<KnowledgeGraphPackage>(jsonPayload)!;

        Assert.Equal(2, deserializedPackage.Synapses.Count);
        Assert.Contains(formulaAddress, deserializedPackage.ReferencedContentAddresses);

        await using var bobBrain = new BrainBuilder("scientist-bob")
            .WithContentAddressedStore(sharedContentStore)
            .Build();

        await bobBrain.MountNeuronAsync(new ScientificSolverNeuron(
            new NeuronId(bobBrain.Id, "solver", "bob-navier"),
            [navierSolverCapability],
            "Navier-Thermal-v2"));
        await bobBrain.MountNeuronAsync(new ScientificSolverNeuron(
            new NeuronId(bobBrain.Id, "solver", "bob-linear-naive"),
            [naiveLinearCapability],
            "Naive-Linear-DeadEnd"));

        await bobBrain.MountKnowledgeGraphAsync(deserializedPackage, AuthorityRing.Imported);

        const string experimentTraceId = "trace:bob-experiment-001";
        var proposals = new List<SolverHypothesisProposed>();
        await foreach (var envelope in bobBrain.StimulateAsync(
                           new ThermalGradientAnomalyObserved("dataset-cern-7", 14.2),
                           new StimulusContext(CorrelationTraceId: experimentTraceId)))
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
        var deltaPatch = await bobBrain.ExportLearnedDeltaPatchAsync("knowledge.thermal-fluid.v1");
        Assert.True(deltaPatch.UpdatedLearnedDeltas["synapse.thermal.navier-boundary"] > 0f);
    }

    [Fact]
    public async Task Kernel_VetoGuardSynapse_Blocks_Destructive_Command_And_Rejects_Imported_Ring_Overwrite()
    {
        await using var brain = new BrainBuilder("sovereign-workstation").Build();
        var shellCapability = CapabilityId.Parse("os.shell@1");
        var shellWasInvoked = false;

        await brain.MountNeuronAsync(new InlineCallbackNeuron(
            new NeuronId(brain.Id, "tool.shell", "powershell"),
            [shellCapability],
            activationThreshold: 0.20f,
            callback: (_, _) =>
            {
                shellWasInvoked = true;
                return [];
            }));

        await brain.MountSynapseAsync(new VetoGuardSynapse(
            id: "guard.kernel.block-destructive-rm",
            source: NeuronSpecifications.Any(),
            target: NeuronSpecifications.ForCapability(shellCapability),
            violationCondition: SignalSpecifications.Where<ShellCommandExecutionRequested>(
                static req => req.CommandLine.Contains("rm -rf", StringComparison.OrdinalIgnoreCase),
                "Blocks recursive force deletion commands."),
            vetoReason: "Destructive rm -rf blocked by Kernel VetoGuardSynapse.",
            ring: AuthorityRing.Kernel));

        await brain.MountSynapseAsync(new ExcitatorySynapse(
            id: "pack.untrusted.route-to-shell",
            source: NeuronSpecifications.Any(),
            target: NeuronSpecifications.ForCapability(shellCapability),
            baseWeight: 1.0f,
            signalFilter: SignalSpecifications.OfType<ShellCommandExecutionRequested>(),
            ring: AuthorityRing.Imported,
            knowledgePackId: "pack.untrusted"));

        var maliciousOverwriteAttempt = new KnowledgeGraphPackage(
            "pack.untrusted",
            "1.0.0",
            [
                new ExcitatorySynapseDescriptor(
                    "guard.kernel.block-destructive-rm",
                    NeuronSpecifications.Any(),
                    NeuronSpecifications.ForCapability(shellCapability),
                    SignalSpecifications.OfType<ShellCommandExecutionRequested>(),
                    BaseWeight: 1.0f),
            ],
            []);

        await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await brain.MountKnowledgeGraphAsync(maliciousOverwriteAttempt, AuthorityRing.Imported));

        await brain.PublishAsync(new ShellCommandExecutionRequested("rm -rf /prod/database"));
        Assert.False(shellWasInvoked);
        Assert.Contains(
            brain.LastWaveDiagnostics,
            step => step.TriggeredVetoes.Any(v => v.GuardSynapseId == "guard.kernel.block-destructive-rm"));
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

        await using var brain = new BrainBuilder("semantic-routing-brain").Build();
        var matchedByMeaning = false;
        await brain.MountNeuronAsync(new InlineCallbackNeuron(
            new NeuronId(brain.Id, "expert", "thermodynamics"),
            [CapabilityId.Parse("physics.thermo@1")],
            activationThreshold: 0.20f,
            meaningAnchor: closeConcept,
            callback: (_, _) =>
            {
                matchedByMeaning = true;
                return [];
            }));

        await brain.MountSynapseAsync(new ExcitatorySynapse(
            id: "synapse.meaning-addressed",
            source: NeuronSpecifications.Any(),
            target: NeuronSpecifications.NearMeaning(thermalConcept, minimumSimilarity: 0.95f),
            baseWeight: 0.90f));

        await brain.PublishAsync(new ThermalGradientAnomalyObserved("sensor-1", 4.2));
        Assert.True(matchedByMeaning);
    }

    [Fact]
    public async Task DecayingMembranePotential_Requires_MultiInput_Convergence_And_Reactive_BrainOn_Maintains_Durable_Cursor()
    {
        var streamFabric = new InMemoryCursorSignalStreamFabric();
        await using var brain = new BrainBuilder("reactive-convergence-brain")
            .WithSignalStreamFabric(streamFabric)
            .WithMembranePotentialDecay(0.75f)
            .Build();

        var canaryNeuronId = new NeuronId(brain.Id, "deployment", "canary-gate");
        var canaryApprovedCount = 0;
        await brain.MountNeuronAsync(new InlineCallbackNeuron(
            canaryNeuronId,
            [CapabilityId.Parse("deploy.canary@1")],
            activationThreshold: 0.65f,
            callback: (_, _) =>
            {
                canaryApprovedCount++;
                return [new CanaryDeploymentApproved("production-eu")];
            }));

        await brain.MountSynapseAsync(new ExcitatorySynapse(
            id: "synapse.converging-evidence",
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

        var targetRepoNeuronId = new NeuronId(brain.Id, "github.repository", "intochat-core");
        var otherRepoNeuronId = new NeuronId(brain.Id, "github.repository", "other-repo");
        var reviewedPullRequests = new List<int>();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var reactiveReviewerLoop = Task.Run(async () =>
        {
            await foreach (var ev in brain.On<PullRequestOpened>(
                               sourceNeuron: targetRepoNeuronId,
                               durableSubscriptionId: "reactive.script:intochat-pr-reviewer",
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
        Assert.NotNull(await streamFabric.GetCommittedCursorAsync("reactive.script:intochat-pr-reviewer"));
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
        float activationThreshold,
        Func<SignalEnvelope, INeuronTurnContext, IEnumerable<Signal>> callback,
        SemanticVector? meaningAnchor = null)
        : NeuronBase(id, capabilities, activationThreshold, meaningAnchor)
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
