using DigitalBrain.Engine;

namespace IntoChat.OS.Custody;

public interface IAllowanceVetoPolicy
{
    (string SoftwareFullName, string Version)? ResolveSoftware(NeuronId target);
    SoftwareAllowanceClaims? ResolveAllowance();
}

public sealed class AllowanceVetoSynapse(
    IAllowanceVetoPolicy policy,
    TimeProvider clock) : IResonanceSynapse
{
    public SynapseId Id { get; } = new("os.custody.allowance-veto");

    public NeuronTarget Source => NeuronTarget.All;

    public NeuronTarget Target => NeuronTarget.All;

    public ResonanceSynapseEffect Evaluate(in ResonanceSynapseContext context)
    {
        if (context.Target.Brain.IsSystem)
        {
            return ResonanceSynapseEffect.None;
        }

        if (policy.ResolveSoftware(context.Target) is not var (softwareFullName, version))
        {
            return ResonanceSynapseEffect.None;
        }

        var claims = policy.ResolveAllowance();
        if (claims is null || claims.ExpiresAt <= clock.GetUtcNow())
        {
            return ResonanceSynapseEffect.Block;
        }

        return claims.Allows(softwareFullName, version)
            ? ResonanceSynapseEffect.None
            : ResonanceSynapseEffect.Block;
    }
}
