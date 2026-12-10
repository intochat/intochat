using DigitalBrain.Neurons;
using DigitalBrain.Kernel;

namespace DigitalBrain.Tests.Unit.Kernel;

public sealed class ReactionTableFacts
{
    public record BaseSignal : Signal;

    public record SpecificSignal : BaseSignal;

    [Signal("custom.alias")]
    public record AliasedSignal : Signal;

    public record UnhandledSignal : Signal;

    public class ReactionNeuron : Neuron
    {
        public bool HandledBase { get; private set; }
        public bool HandledSpecific { get; private set; }
        public bool HandledWithToken { get; private set; }
        public CancellationToken PassedToken { get; private set; }

        [On]
        public void OnBase(BaseSignal signal) => HandledBase = true;

        [On]
        public void OnSpecific(SpecificSignal signal) => HandledSpecific = true;

        [On]
        public Task OnAliased(AliasedSignal signal, CancellationToken ct)
        {
            HandledWithToken = true;
            PassedToken = ct;
            return Task.CompletedTask;
        }

        public int InvalidCalls { get; private set; }

        // Invalid signature: 2nd parameter is not a CancellationToken. Must be ignored!
        [On]
        public void OnInvalid(UnhandledSignal signal, int extraParameter)
        {
            InvalidCalls++;
            throw new InvalidOperationException("Must never be called");
        }
    }

    public class ThrowingNeuron : Neuron
    {
        public int ThrowsCount { get; private set; }

        [On]
        public void OnSignal(BaseSignal signal)
        {
            ThrowsCount++;
            throw new FormatException("Original domain error");
        }
    }

    [Fact]
    public void Find_selects_most_specific_parameter_type()
    {
        var method = ReactionTable.Find(typeof(ReactionNeuron), typeof(SpecificSignal));
        Assert.NotNull(method);
        Assert.Equal(nameof(ReactionNeuron.OnSpecific), method.Name);

        var baseMethod = ReactionTable.Find(typeof(ReactionNeuron), typeof(BaseSignal));
        Assert.NotNull(baseMethod);
        Assert.Equal(nameof(ReactionNeuron.OnBase), baseMethod.Name);
    }

    [Fact]
    public void Find_ignores_handlers_with_invalid_arity_or_non_token_second_parameter()
    {
        var method = ReactionTable.Find(typeof(ReactionNeuron), typeof(UnhandledSignal));
        Assert.Null(method);
    }

    [Fact]
    public async Task React_invokes_reaction_and_returns_true_or_returns_false_when_unhandled()
    {
        var neuron = new ReactionNeuron();
        using var cts = new CancellationTokenSource();

        var handled = await ReactionTable.React(neuron, new AliasedSignal(), cts.Token);
        Assert.True(handled);
        Assert.True(neuron.HandledWithToken);
        Assert.Equal(cts.Token, neuron.PassedToken);

        var unhandled = await ReactionTable.React(neuron, new UnhandledSignal(), CancellationToken.None);
        Assert.False(unhandled);
    }

    [Fact]
    public async Task Invoke_unwraps_TargetInvocationException_to_surface_original_exception()
    {
        var neuron = new ThrowingNeuron();
        var signal = new BaseSignal();
        var method = ReactionTable.Find(typeof(ThrowingNeuron), typeof(BaseSignal))!;

        var ex = await Assert.ThrowsAsync<FormatException>(() =>
            ReactionTable.Invoke(method, neuron, signal, CancellationToken.None));

        Assert.Equal("Original domain error", ex.Message);
    }

    [Fact]
    public void SignalAliases_Of_reads_the_signal_attribute_and_falls_back_to_the_type_name()
    {
        Assert.Equal("custom.alias", SignalAliases.Of(typeof(AliasedSignal)));
        Assert.Equal(nameof(SpecificSignal), SignalAliases.Of(typeof(SpecificSignal)));
    }

    [Fact]
    public void Subscription_Wants_matches_a_held_alias_and_a_signal_type_its_held_type_derives()
    {
        var subscriber = NeuronId.Parse("b1/sub/1");
        var publisher = NeuronId.Parse("b1/src/1");
        var other = NeuronId.Parse("b1/src/2");
        var entry = Subscriptions.None(subscriber)
            .Add(publisher, [nameof(BaseSignal)], new Position(0), DateTimeOffset.UtcNow)
            .Of(publisher)!;

        static Type? TypeOf(string alias) => alias switch
        {
            nameof(BaseSignal) => typeof(BaseSignal),
            nameof(SpecificSignal) => typeof(SpecificSignal),
            nameof(AliasedSignal) or "custom.alias" => typeof(AliasedSignal),
            _ => null,
        };

        Assert.True(entry.Wants(subscriber, publisher, nameof(BaseSignal), TypeOf));
        Assert.True(entry.Wants(subscriber, publisher, nameof(SpecificSignal), TypeOf));
        Assert.False(entry.Wants(subscriber, publisher, "custom.alias", TypeOf));
        Assert.False(entry.Wants(subscriber, other, nameof(BaseSignal), TypeOf));
    }
}
