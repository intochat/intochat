using System.Runtime.CompilerServices;
using IntoChat.Invocation;
using IntoChat.Neurons;

namespace IntoChat.Host;

internal static class OsBrainLifecycleBridgeRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.Register<IBrainLifecycle>(
            IBrainLifecycle.Type,
            siloResolver: null,
            inMemoryFactory: static (sp, id) => new OsBrainLifecycleService(id, sp));
    }
}

internal sealed class OsBrainLifecycleRecord
{
    public string AccountId { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
}

[Neuron(IBrainLifecycle.Type)]
internal sealed class OsBrainLifecycleService(NeuronId id, IServiceProvider services)
    : OsStateServiceBase<OsBrainLifecycleRecord>(id, services), IBrainLifecycle
{
    public async Task Create(Owner owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (!string.IsNullOrEmpty(State.AccountId))
        {
            return;
        }

        await Store(new OsBrainLifecycleRecord
        {
            AccountId = owner.AccountId,
            CreatedAt = Clock.GetUtcNow(),
        });
    }

    public Task<BrainState> Read()
    {
        if (string.IsNullOrEmpty(State.AccountId))
        {
            throw new InvalidOperationException($"Brain '{Id.Brain.Value}' does not exist.");
        }

        return Task.FromResult(new BrainState(new Owner(State.AccountId), State.CreatedAt));
    }
}
