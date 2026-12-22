using IntoChat.OS.Contracts;

namespace IntoChat.OS.Brains;

[NeuronAlias("brain"), DefaultNeuronType(Type), DefaultNeuronKey("main")]
public interface IBrain
{
    const string Type = "brain";

    static string Key(string brainId) => $"{brainId}/main";

    Task Create(Owner owner);

    Task<BrainState> Claim(string ownerPrincipalId, string? accountId = null);

    [ReadOnlyCall] Task<BrainState> Read();
}
