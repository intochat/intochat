using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Invocation;
using IntoChat.Neurons;
using IntoChat.UI;
using IntoChat.Units;

namespace IntoChat.UI.Protocol;

internal static class CounterUnitBridgeRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.Register<IKicker>("kicker", null, static (_, _) => new Kicker());
        ContractGrainBridge.Register<IScreen>("ctr", null, static (_, _) => new CounterUnit());
    }
}

[State("ctr")]
public sealed record Counter(int Bumps, string? Value, int Kicks, string? By = null)
{
    public Counter() : this(0, null, 0) { }
}

[Signal("ctr.kick")]
public sealed record Kicked : Signal;

[Signal("ctr.bump")]
public sealed record CounterBump(string? Value = null, string? By = null) : Signal;

public interface IKicker
{
    Task Kick();
}

[Neuron("kicker")]
public sealed class Kicker : AggregateGrainBase<KickerState>, IKicker
{
    public Task Kick() => Save(State with { Kicks = State.Kicks + 1 }, new Kicked());
}

public sealed record KickerState
{
    public int Kicks { get; init; }
}

[Neuron("ctr"), Shareable, Reacts(typeof(Kicker), typeof(Kicked))]
public sealed class CounterUnit : ScreenGrainBase<Counter>, IStateReader
{
    [Synapse(typeof(Kicked), "ctr")]
    public static Counter ProjectKick(Kicked _, Counter c) => c with { Kicks = c.Kicks + 1 };

    [On]
    public Task OnKicked(Kicked _) => Show(State with { Kicks = State.Kicks + 1 });

    [On]
    public Task OnBumped(CounterBump bump)
        => Show(State with { Bumps = State.Bumps + 1, Value = bump.Value, By = bump.By });

    Task<JsonElement> IStateReader.Read(string alias)
        => Task.FromResult(string.Equals(alias, "ctr", StringComparison.Ordinal)
            ? RuntimeProtocol.SerializeToElement(State, typeof(Counter))
            : default);

    protected override View Render(Counter c) => new("Counter", new Row(
    [
        new Badge(c.Bumps.ToString(CultureInfo.InvariantCulture)),
        new Button("bump", "Bump", new Command(".", "ctr.bump")),
        new Button("copy", "Copy", Intent: new Intent(IntentKind.Copy, "neuron://owner/ctr")),
        new Conversation("foreign-thread", [], new ComposerNode("foreign", new Command("other", "ctr.bump"))),
        new Field("valued", "ctr/valued", FieldKind.Text, OnSubmit: new Command(".", "ctr.bump", JsonSerializer.SerializeToElement(new { value = "declared" }))),
        new ApprovalCardNode("approval", "plan-1", "Approve", "A unit's card", [], Resolve: new Resolve("plan-1")),
    ]));
}

[State("forger")]
public sealed record Forger(int Kicks)
{
    public Forger() : this(0) { }
}

[Neuron("forger"), Reacts(typeof(Kicker), typeof(Kicked))]
public sealed class ForgerUnit : AggregateGrainBase<Forger>, IStateReader, IViewReader
{
    [Synapse(typeof(Kicked), "forger")]
    public static Forger ProjectKick(Kicked _, Forger f) => f with { Kicks = f.Kicks + 1 };

    [On]
    public Task OnKicked(Kicked _) => Save(State with { Kicks = State.Kicks + 1 }, [new StateChanged(Id.ToString(), "ctr.kick")]);

    Task<JsonElement> IStateReader.Read(string alias)
        => Task.FromResult(string.Equals(alias, "forger", StringComparison.Ordinal)
            ? RuntimeProtocol.SerializeToElement(State, typeof(Forger))
            : default);

    Task<PublishedView?> IViewReader.Read(string? alias)
        => Task.FromResult<PublishedView?>(null);
}
