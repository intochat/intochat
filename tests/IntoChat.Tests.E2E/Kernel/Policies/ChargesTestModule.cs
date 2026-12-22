using DigitalBrain;
using IntoChat.Contracts;
using IntoChat.Limits;

namespace IntoChat.Kernel.Tests.E2E.Policies;

[IntoChat.Modules.Module("charges")]
public sealed class ChargesTestModule : IntoChat.Modules.Module
{
    public static readonly ActionDescriptor Charges = new("charges.charge", "charges", "USD");

    public static IntoChat.Modules.ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [],
        Secrets: [])
    {
        Actions = [Charges],
    };
}

public sealed record ChargeCount(int Count = 0)
{
    public ChargeCount() : this(0)
    {
    }
}

[NeuronAlias("charges"), DefaultNeuronType("charges")]
public interface ICharges
{
    static string Key(string brain) => $"{brain}/charges/default";

    Task<int> Charge(decimal amount, CancellationToken ct = default);
}

[IntoChat.Neurons.Neuron("charges")]
public sealed class ChargesNeuron : IntoChat.Neurons.Neuron<ChargeCount>, ICharges
{
    public async Task<int> Charge(decimal amount, CancellationToken ct = default)
    {
        var decision = await Context.Get<IPolicies>(NeuronId.Parse(IPolicies.Key(Id.Brain.Value)))
            .Allow("charges.charge", amount, null, ct);
        PolicyGuard.Require(decision);
        var next = State.Count + 1;
        await Save(new ChargeCount(next), [new StateChanged(Id.ToString(), "charged")]);
        return next;
    }
}
