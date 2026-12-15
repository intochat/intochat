using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Access;

namespace IntoChat.OS.Modules.Identity.Contracts.Accounts;

// Creates the brain neuron for a provisioned brain; idempotent.
[Internal]
public interface IBrainBirths
{
    Task<Member> Born(BrainProvision provision);

    Task<Member> BornEphemeral(Member owner, BrainResidency.Ephemeral residency)
        => throw new NotSupportedException("Implementations must explicitly provide BornEphemeral.");
}
