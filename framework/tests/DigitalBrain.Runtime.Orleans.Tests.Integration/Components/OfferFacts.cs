using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Modules;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Components;

[Shareable, Offered]
[NeuronAlias("facts.offered.note"), DefaultNeuronType("facts.offered.note")]
public interface IOfferedNote
{
    [Shared, ReadOnlyCall] Task<string> Read();
    [Shared] Task Write(string text);
}

public sealed record OfferedNoteState(string Text)
{
    public OfferedNoteState() : this(string.Empty) { }
}

[Signal("facts.offered.note-changed")]
public sealed record OfferedNoteChanged(string Text) : Signal;

[Neuron("facts.offered.note")]
public sealed class OfferedNoteNeuron : Neuron<OfferedNoteState>, IOfferedNote
{
    [ReadOnlyCall]
    public Task<string> Read() => Task.FromResult(State.Text);

    public async Task Write(string text)
    {
        await Save(new OfferedNoteState(text), new OfferedNoteChanged(text)).ConfigureAwait(true);
    }
}

[Module("facts-offers")]
public sealed class OffersFactsModule : Module
{
    public static ModuleManifest Manifest { get; } = new([], [], [], [], []);
}

public sealed class OfferFacts
{
    [Theory]
    [MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task OffersEnforceHomeBrainOwnershipViewerReadOnlyEditorWriteAndRevocation(NeuronRuntimeKind kind)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var os = await JourneyOS.Start(kind, [typeof(OffersFactsModule)], ct: ct);

        var ada = os.Person("ada");
        var bob = os.Person("bob");
        var bobsNote = new NeuronId(bob.Brain, "facts.offered.note", "n1");
        var adasNote = new NeuronId(ada.Brain, "facts.offered.note", "n1");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ada.Offers.Offer(bobsNote, bob.Account, Role.Viewer, ct));
        await AssertViewerAndEditorGrantAsync(ada, bob, adasNote, ct);
        await ada.Offers.Revoke(adasNote, bob.Account, ct);
        var revoked = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => bob.Get<IOfferedNote>(adasNote).Read());
        Assert.Contains("offer.none", revoked.Message, StringComparison.Ordinal);
    }

    private static async Task AssertViewerAndEditorGrantAsync(DigitalBrain.Testing.Person ada, DigitalBrain.Testing.Person bob, NeuronId adasNote, CancellationToken ct)
    {
        await ada.Get<IOfferedNote>(adasNote).Write("hello");
        var noOffer = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => bob.Get<IOfferedNote>(adasNote).Read());
        Assert.Contains("offer.none", noOffer.Message, StringComparison.Ordinal);

        await ada.Offers.Offer(adasNote, bob.Account, Role.Viewer, ct);
        Assert.Equal("hello", await bob.Get<IOfferedNote>(adasNote).Read());

        var readOnlyError = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => bob.Get<IOfferedNote>(adasNote).Write("tamper"));
        Assert.Contains("offer.read-only", readOnlyError.Message, StringComparison.Ordinal);

        await ada.Offers.Offer(adasNote, bob.Account, Role.Editor, ct);
        await bob.Get<IOfferedNote>(adasNote).Write("v2");
        Assert.Equal("v2", await ada.Get<IOfferedNote>(adasNote).Read());
    }
}
