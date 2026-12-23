using IntoChat.Contracts;
using IntoChat.State;

namespace IntoChat;

public sealed record Owner(string AccountId);

[ExportableState]
public sealed record BrainState(Owner Owner, DateTimeOffset CreatedAt);

[NeuronAlias("brain"), DefaultNeuronType(Type), DefaultNeuronKey("main")]
public interface IBrainLifecycle
{
    const string Type = "brain";

    static string Key(string brainId) => $"{brainId}/main";

    Task Create(Owner owner);

    [Orleans.Concurrency.ReadOnly] Task<BrainState> Read();
}
