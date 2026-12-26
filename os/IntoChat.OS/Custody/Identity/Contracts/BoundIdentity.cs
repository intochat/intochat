using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Capabilities.Identity;

public sealed class BoundIdentity : IIdentity, IGrants
{
    private readonly IIdentityDirectoryPort _port;
    private readonly ICallerAmbient _callers;

    public BoundIdentity(IIdentityDirectoryPort port, ICallerAmbient callers)
    {
        ArgumentNullException.ThrowIfNull(port);
        ArgumentNullException.ThrowIfNull(callers);
        _port = port;
        _callers = callers;
    }

    private Caller RequiredCaller()
        => _callers.Current ?? throw new UnauthorizedAccessException("identity@1: the call carries no caller.");

    public Task<Account?> ReadAccount(string accountId, CancellationToken cancellationToken = default)
        => _port.ReadAccount(accountId, cancellationToken);

    public Task<Account?> OwnerOfBrain(string brainId, CancellationToken cancellationToken = default)
        => _port.OwnerOfBrain(brainId, cancellationToken);

    public Task EnsureAccount(Account account, CancellationToken cancellationToken = default)
        => _port.EnsureAccount(account, cancellationToken);

    public Task<BrainProvision> CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind, CancellationToken cancellationToken = default)
        => _port.CreateBrain(accountId, principalId, operationId, displayName, kind, cancellationToken);

    public Task<BrainProvision> EnsureBrain(Member owner, CancellationToken cancellationToken = default)
        => _port.EnsureBrain(owner, cancellationToken);

    public Task<BrainProvision> ProvisionOwner(Member owner, CancellationToken cancellationToken = default)
        => _port.ProvisionOwner(owner, cancellationToken);

    public Task<bool> IsRegistered(string principalId, CancellationToken cancellationToken = default)
        => _port.IsRegistered(principalId, cancellationToken);

    public Task<BrainProvision> RegisterPrincipal(string principalId, string displayName, CancellationToken cancellationToken = default)
        => _port.RegisterPrincipal(principalId, displayName, cancellationToken);

    public Task<BrainProvision?> CompleteRegistration(string principalId, CancellationToken cancellationToken = default)
        => _port.CompleteRegistration(principalId, cancellationToken);

    public Task<IReadOnlyList<BrainEntry>> BrainsOf(string principalId, CancellationToken cancellationToken = default)
        => _port.BrainsOf(principalId, cancellationToken);

    public Task<BrainKind> KindOf(string brainScopeId, CancellationToken cancellationToken = default)
        => _port.KindOf(brainScopeId, cancellationToken);

    public Task<bool> BrainExists(string brainScopeId, CancellationToken cancellationToken = default)
        => _port.BrainExists(brainScopeId, cancellationToken);

    public Task<Member?> Membership(string brainScopeId, string principalId, CancellationToken cancellationToken = default)
        => _port.Membership(brainScopeId, principalId, cancellationToken);

    public Task<Member?> EnsureMember(Member member, CancellationToken cancellationToken = default)
    {
        RequiredCaller();
        return _port.EnsureMember(member, cancellationToken);
    }

    public Task RemoveMember(string brainScopeId, string accountId, CancellationToken cancellationToken = default)
    {
        RequiredCaller();
        return _port.RemoveMember(brainScopeId, accountId, cancellationToken);
    }

    public Task RemovePrincipalMember(string brainScopeId, string principalId, CancellationToken cancellationToken = default)
    {
        RequiredCaller();
        return _port.RemovePrincipalMember(brainScopeId, principalId, cancellationToken);
    }

    public Task<CallDecision?> Authorize(CallRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_callers.Current is null)
        {
            return Task.FromResult<CallDecision?>(CallDecision.Deny(CallDenial.NotAuthenticated, "identity@1: the call carries no caller."));
        }

        return _port.Authorize(request, cancellationToken);
    }

    public Task<IReadOnlyList<Grant>> ListGrants(string brainScopeId, CancellationToken cancellationToken = default)
        => _port.ListGrants(brainScopeId, cancellationToken);

    public async Task<Grant> GrantAsOwner(Grant grant, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(grant);
        var caller = RequiredCaller();
        var result = await _port.GrantAsOwner(grant, cancellationToken).ConfigureAwait(false);
        return result ?? throw new UnauthorizedAccessException($"{Who(caller)} is not the owner of {grant.WorkspaceId}.");
    }

    public async Task RevokeAsOwner(string appId, string semanticTypeId, GrantMode mode, CancellationToken cancellationToken = default)
    {
        var caller = RequiredCaller();
        var revoked = await _port.RevokeAsOwner(appId, semanticTypeId, mode, cancellationToken).ConfigureAwait(false);
        if (!revoked)
        {
            throw new UnauthorizedAccessException($"{Who(caller)} is not the owner of {caller.Brain}.");
        }
    }

    private static string Who(Caller caller) => caller.For?.Principal ?? caller.Actor.GetType().Name;
}
