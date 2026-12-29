using IntoChat;
using IntoChat.Contracts;
using Orleans.Concurrency;

namespace IntoChat.Sdk.Identity;

public sealed record Owner(string AccountId);

public sealed record BrainState(Owner Owner, DateTimeOffset CreatedAt);

[NeuronAlias("brain"), DefaultNeuronType(Type), DefaultNeuronKey("main")]
public interface IBrainLifecycle
{
    const string Type = "brain";

    static string Key(string brainId) => $"{brainId}/main";

    Task Create(Owner owner);

    [ReadOnly] Task<BrainState> Read();
}
