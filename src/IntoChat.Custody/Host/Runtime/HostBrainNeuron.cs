using IntoChat.Access;
using IntoChat.Contracts;
using IntoChat.Neurons;
using IntoChat.Signals;
using IntoChat.State;

namespace IntoChat.Host.Runtime;

[ExportableState]
public sealed record HostBrainStorage
{
    public Owner? Owner { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}

[NeuronAlias("kernel.announcer"), DefaultNeuronType(IBrainLifecycle.Type), Internal]
public interface IHostBrainAnnouncer
{
    [global::Orleans.Concurrency.OneWay] Task InstanceCreated(string type, string key);
    [global::Orleans.Concurrency.OneWay] Task InstanceRetired(string type, string key);
    [global::Orleans.Concurrency.OneWay] Task TypeAdded(string name);
}

[Neuron(IBrainLifecycle.Type, State = "brain")]
public sealed class HostBrainNeuron
    : Neuron<HostBrainStorage>, IBrainLifecycle, IHostBrainAnnouncer
{
    public Task<BrainState> Read()
        => State.Owner is { } owner
            ? Task.FromResult(new BrainState(owner, State.CreatedAt))
            : throw new InvalidOperationException("This brain has not been created.");

    public async Task Create(Owner owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        RequireCreator(owner);
        if (State.Owner is not null) { return; }
        var created = new Created(owner);
        await Save(new HostBrainStorage { Owner = owner, CreatedAt = DateTimeOffset.UtcNow }, created);
        await Publish(new Activated(owner));
    }

    protected override Task OnActivate(CancellationToken cancellationToken)
        => State.Owner is { } owner ? Publish(new Activated(owner)) : Task.CompletedTask;

    public Task InstanceCreated(string type, string key) => Announce(new InstanceCreated(type, key));
    public Task InstanceRetired(string type, string key) => Announce(new InstanceRetired(type, key));
    public Task TypeAdded(string name) => Announce(new TypeAdded(name));

    private Task Announce(DigitalBrain.Signal signal)
        => Context.Caller?.Actor is Actor.Kernel
            ? Publish(signal)
            : throw new UnauthorizedAccessException("Only the kernel announces a brain's instances and types.");

    private void RequireCreator(Owner owner)
    {
        var caller = Context.Caller ?? throw new UnauthorizedAccessException("Only the platform or the owner may create a brain.");
        if (caller.Actor is Actor.Kernel
            || (caller.Actor is Actor.Person person && caller.IsPersonInPerson(Id.Brain) && person.Account == owner.AccountId))
        {
            return;
        }
        throw new UnauthorizedAccessException("Only the platform or the owner may create a brain.");
    }
}
