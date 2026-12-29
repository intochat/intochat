using System.Collections.Concurrent;
using IntoChat.Access;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Sdk.Identity;

public enum AccessRole : short
{
    Viewer = 1,
    Editor = 2,
}

public readonly record struct ResourceGrant(
    BrainId OwnerBrain,
    NeuronId Resource,
    AccountId Grantee,
    AccessRole Role,
    DateTimeOffset GrantedAt);

public interface IResourceGrantStore
{
    Task GrantAsync(ResourceGrant grant, CancellationToken ct = default);

    Task RevokeAsync(BrainId ownerBrain, NeuronId resource, AccountId grantee, CancellationToken ct = default);

    Task RevokeAllForGranteeAsync(BrainId ownerBrain, AccountId grantee, CancellationToken ct = default);

    Task<ResourceGrant[]> ListAsync(BrainId ownerBrain, CancellationToken ct = default);

    Task<AccessRole?> GetRoleAsync(NeuronId resource, AccountId grantee, CancellationToken ct = default);
}

public sealed class InMemoryResourceGrantStore : IResourceGrantStore
{
    private readonly ConcurrentDictionary<(BrainId Owner, NeuronId Resource, string Grantee), ResourceGrant> _grants = new();

    public Task GrantAsync(ResourceGrant grant, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (grant.Resource.Brain != grant.OwnerBrain)
        {
            throw new UnauthorizedAccessException(
                $"Cannot grant resource '{grant.Resource}' belonging to brain '{grant.Resource.Brain.Value}' from brain '{grant.OwnerBrain.Value}'.");
        }

        _grants[(grant.OwnerBrain, grant.Resource, grant.Grantee.Value)] = grant;
        return Task.CompletedTask;
    }

    public Task RevokeAsync(BrainId ownerBrain, NeuronId resource, AccountId grantee, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = _grants.TryRemove((ownerBrain, resource, grantee.Value), out _);
        return Task.CompletedTask;
    }

    public Task RevokeAllForGranteeAsync(BrainId ownerBrain, AccountId grantee, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        foreach (var key in _grants.Keys)
        {
            if (key.Owner == ownerBrain && string.Equals(key.Grantee, grantee.Value, StringComparison.Ordinal))
            {
                _ = _grants.TryRemove(key, out _);
            }
        }

        return Task.CompletedTask;
    }

    public Task<ResourceGrant[]> ListAsync(BrainId ownerBrain, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var items = _grants.Values.Where(g => g.OwnerBrain == ownerBrain).ToArray();
        return Task.FromResult(items);
    }

    public Task<AccessRole?> GetRoleAsync(NeuronId resource, AccountId grantee, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult<AccessRole?>(
            _grants.TryGetValue((resource.Brain, resource, grantee.Value), out var grant) ? grant.Role : null);
    }
}
