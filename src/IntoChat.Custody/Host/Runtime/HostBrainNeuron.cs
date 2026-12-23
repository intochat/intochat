using IntoChat.Access;
using IntoChat.Brains;
using IntoChat.Contracts;
using IntoChat.Neurons;
using IntoChat.Signals;
using IntoChat.State;
using Microsoft.Extensions.Logging;

namespace IntoChat.Host.Runtime;

[ExportableState]
public sealed record HostBrainStorage
{
    public Owner? Owner { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public BrainResidency? Residency { get; init; }
}

[NeuronAlias("kernel.announcer"), DefaultNeuronType(IntoChat.Brains.IBrain.Type), Internal]
public interface IHostBrainAnnouncer
{
    [global::Orleans.Concurrency.OneWay] Task InstanceCreated(string type, string key);
    [global::Orleans.Concurrency.OneWay] Task InstanceRetired(string type, string key);
    [global::Orleans.Concurrency.OneWay] Task TypeAdded(string name);
}

[Neuron(IntoChat.Brains.IBrain.Type, State = "brain")]
public sealed class HostBrainNeuron(
    IEnumerable<ICreationHandler> creation,
    ILogger<HostBrainNeuron> logger,
    IBrainResidencyStorage? residencyStorage = null,
    IBrainResidencyRegistry? residencyRegistry = null)
    : Neuron<HostBrainStorage>, IntoChat.Brains.IBrain, IHostBrainAnnouncer
{
    private static readonly Action<ILogger, string, string, Exception?> CreationHandlerFailed =
        LoggerMessage.Define<string, string>(
            LogLevel.Warning,
            new EventId(1, nameof(CreationHandlerFailed)),
            "Creation handler {Handler} failed for brain {Brain}.");

    private string BrainId => Id.Brain.Value;

    public Task<BrainState> Read()
        => State.Owner is { } owner
            ? Task.FromResult(new BrainState(owner, State.CreatedAt)
            {
                Residency = State.Residency ?? new BrainResidency.Persistent(owner.AccountId),
            })
            : throw new InvalidOperationException("This brain has not been created.");

    public Task Create(Owner owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var residency = residencyRegistry is not null && residencyRegistry.TryGetEphemeral(BrainId, out var ephemeral)
            ? (BrainResidency)ephemeral
            : new BrainResidency.Persistent(owner.AccountId);
        return CreateCore(owner, residency);
    }

    public async Task<BrainState> Claim(string ownerPrincipalId, string? accountId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerPrincipalId);
        if (residencyRegistry?.TryGetEphemeral(ownerPrincipalId, out _) == true
            || (State.Residency is BrainResidency.Ephemeral && string.Equals(ownerPrincipalId, BrainId, StringComparison.Ordinal)))
        {
            throw new ArgumentException("An ephemeral identity cannot claim a brain into persistent storage.", nameof(ownerPrincipalId));
        }

        RequireClaimer(ownerPrincipalId, accountId);
        var currentOwner = State.Owner ?? throw new InvalidOperationException("This brain has not been created.");
        if (TryClaimExisting(currentOwner, ownerPrincipalId, accountId, out var existingState))
        {
            return existingState;
        }

        return await PromoteAndClaimAsync(ownerPrincipalId, accountId);
    }

    private bool TryClaimExisting(Owner currentOwner, string ownerPrincipalId, string? accountId, out BrainState result)
    {
        if (State.Residency is BrainResidency.Persistent existing)
        {
            if (string.Equals(existing.OwnerPrincipalId, ownerPrincipalId, StringComparison.Ordinal))
            {
                result = new BrainState(currentOwner, State.CreatedAt) { Residency = existing };
                return true;
            }
            throw new UnauthorizedAccessException("This brain is already claimed by another principal.");
        }

        if (State.Residency is null)
        {
            var effectiveAccountId = !string.IsNullOrWhiteSpace(accountId)
                ? accountId
                : Context.Caller?.Actor is Actor.Person callerPerson ? callerPerson.Account : null;
            if (!string.IsNullOrWhiteSpace(effectiveAccountId) && string.Equals(currentOwner.AccountId, effectiveAccountId, StringComparison.Ordinal))
            {
                result = new BrainState(currentOwner, State.CreatedAt) { Residency = new BrainResidency.Persistent(ownerPrincipalId) };
                return true;
            }
            throw new UnauthorizedAccessException("This brain is already persistent and belongs to another principal.");
        }

        result = null!;
        return false;
    }

    private async Task<BrainState> PromoteAndClaimAsync(string ownerPrincipalId, string? accountId)
    {
        if (residencyStorage is not null) { await residencyStorage.PromoteAsync(BrainId, CancellationToken.None); }
        var resolvedAccountId = !string.IsNullOrWhiteSpace(accountId)
            ? accountId
            : Context.Caller?.Actor is Actor.Person claimingPerson && !string.IsNullOrWhiteSpace(claimingPerson.Account)
                ? claimingPerson.Account
                : ownerPrincipalId;
        var nextOwner = new Owner(resolvedAccountId);
        var persistent = new BrainResidency.Persistent(ownerPrincipalId);
        var updated = new HostBrainStorage { Owner = nextOwner, CreatedAt = State.CreatedAt, Residency = persistent };
        await Save(updated, new Claimed(nextOwner, ownerPrincipalId));
        residencyRegistry?.MarkPromoted(BrainId, ownerPrincipalId);
        return new BrainState(nextOwner, updated.CreatedAt) { Residency = persistent };
    }

    private async Task CreateCore(Owner owner, BrainResidency residency)
    {
        RequireCreator(owner);
        if (State.Owner is not null) { return; }
        var created = new Created(owner);
        await Save(new HostBrainStorage { Owner = owner, CreatedAt = DateTimeOffset.UtcNow, Residency = residency }, created);
        foreach (var handler in creation)
        {
            try { await handler.Created(BrainId, created, CancellationToken.None); }
            catch (Exception error) when (error is not OperationCanceledException)
            { CreationHandlerFailed(logger, handler.GetType().Name, BrainId, error); }
        }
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

    private void RequireClaimer(string ownerPrincipalId, string? accountId)
    {
        var caller = Context.Caller ?? throw new UnauthorizedAccessException("Only the platform or the claiming principal may claim a brain.");
        if (caller.Actor is Actor.Kernel
            || (caller.Actor is Actor.Person person
                && caller.IsPersonInPerson(Id.Brain)
                && string.Equals(person.Principal, ownerPrincipalId, StringComparison.Ordinal)
                && (string.IsNullOrWhiteSpace(accountId) || string.Equals(person.Account, accountId, StringComparison.Ordinal))))
        {
            return;
        }
        throw new UnauthorizedAccessException("Only the platform or the claiming principal may claim a brain.");
    }
}
