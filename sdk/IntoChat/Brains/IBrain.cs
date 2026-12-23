using IntoChat.Contracts;

namespace IntoChat.Brains;

[NeuronAlias("brain"), DefaultNeuronType(Type), DefaultNeuronKey("main")]
public interface IBrain
{
    const string Type = "brain";

    static string Key(string brainId) => $"{brainId}/main";

    Task Create(Owner owner);

    Task<BrainState> Claim(string ownerPrincipalId, string? accountId = null);

    [Orleans.Concurrency.ReadOnly] Task<BrainState> Read();
}
