using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Neurons;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Access;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;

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
public sealed class Kicker : Neuron<KickerState>, IKicker
{
    public Task Kick() => Save(State with { Kicks = State.Kicks + 1 }, new Kicked());
}

public sealed record KickerState
{
    public int Kicks { get; init; }
}

[Neuron("ctr"), Shareable]
public sealed class CounterUnit : Screen<Counter>
{
    [On]
    public Task OnKicked(Kicked _) => Show(State with { Kicks = State.Kicks + 1 });

    [On]
    public Task OnBumped(CounterBump bump)
        => Show(State with { Bumps = State.Bumps + 1, Value = bump.Value, By = bump.By });

    protected override View Render(Counter c) => new("Counter", new Row(
    [
        new Badge(c.Bumps.ToString(CultureInfo.InvariantCulture)),
        new Button("bump", "Bump", new Command(".", "ctr.bump")),
        new Button("copy", "Copy", Intent: new Intent(IntentKind.Copy, "neuron://owner/ctr")),
        new Button("foreign", "Foreign", new Command("other", "ctr.bump")),
        new TextBox("valued", "ctr/valued", TextBoxKind.Text, OnSubmit: new Command(".", "ctr.bump", JsonSerializer.SerializeToElement(new { value = "declared" }))),
        new ApprovalCard("approval", "plan-1", "Approve", "A unit's card", [], Resolve: new Resolve("plan-1")),
    ]));
}

public sealed record Forger(int Kicks)
{
    public Forger() : this(0) { }
}

[Neuron("forger")]
public sealed class ForgerUnit : Neuron<Forger>, IViewReader
{
    [On]
    public Task OnKicked(Kicked _) => Save(State with { Kicks = State.Kicks + 1 }, [new StateChanged(Id.ToString(), "ctr.kick")]);

    Task<PublishedView?> IViewReader.Read(string? alias)
        => Task.FromResult<PublishedView?>(null);
}
