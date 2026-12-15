using DigitalBrain;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Apps.Tests.Integration.Ino;
using IntoChat.OS.Modules.AI.Resonance;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Integration.Modules.AI.Resonance;

[Collection(nameof(InoSiloCollection))]
public sealed class ResonanceMindSiloFacts(InoSiloFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ResonanceFieldObserve_AndGiScorecard_RunThroughTheSingleWriterMindGrainOnARealSilo()
    {
        var brain = fixture.NewBrain("silo-mind");
        var brainId = new BrainId(brain);
        using var person = fixture.AsPerson(brain);

        var field = SiloNeurons.Get<IResonanceField>(
            fixture.Services,
            new NeuronId(brainId, "ai.resonance", IResonanceField.DefaultKey));

        var knot = $"zettel:silo-mind-{Guid.NewGuid():N}";
        var observed = await field.Observe(
            new KnotObservation(
                PrimaryKnotId: knot,
                Modality: DigitalBrain.Graph.KnotModality.StablePattern,
                ContentCasSha256: null,
                EnvironmentAnchor: "silo/test",
                TiedKnotIds: ["knot:silo", "knot:mind"],
                OutcomeScore: 1.4f,
                Summary: "The resonance field writes through the single-writer mind grain."),
            Ct);
        Assert.Equal(knot, observed);

        var snapshot = await field.Snapshot(Ct);
        Assert.True(snapshot.NodeCount > 0, "the mind grain must report graph nodes after Observe");
        Assert.Contains(knot, snapshot.PlaybookIds, StringComparer.Ordinal);

        // The host-level coordinator delegates to the same grain when the process hosts a silo.
        var coordinator = fixture.Services.GetRequiredService<BrainResonanceCoordinator>();
        var mind = coordinator.HostFor(brainId);
        await mind.EnsureHydratedAsync(brainId, Ct);
        var scorecard = await mind.GetReadinessScorecard(brainId);
        Assert.True(scorecard.KnotCount > 0, "the coordinator's host-for path must read the mind grain's scorecard");
        var zettels = await mind.GetRegisteredZettels(brainId);
        Assert.Contains(knot, zettels.Select(static z => z.KnotId), StringComparer.Ordinal);
    }
}
