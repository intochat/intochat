using DigitalBrain.Engine;

namespace IntoChat.OS.Custody;

public sealed class AllowanceVetoSynapse(
    Func<NeuronId, (string SoftwareFullName, string Version)?> resolveSoftware,
    Func<SoftwareAllowanceClaims?> resolveAllowance,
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

        if (resolveSoftware(context.Target) is not var (softwareFullName, version))
        {
            return ResonanceSynapseEffect.None;
        }

        var claims = resolveAllowance();
        if (claims is null || claims.ExpiresAt <= clock.GetUtcNow())
        {
            return ResonanceSynapseEffect.Block;
        }

        return claims.Allows(softwareFullName, version)
            ? ResonanceSynapseEffect.None
            : ResonanceSynapseEffect.Block;
    }
}
