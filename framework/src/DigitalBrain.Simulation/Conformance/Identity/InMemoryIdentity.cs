using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Modules;

namespace DigitalBrain.Testing.Conformance.Identity;

public class InMemoryIdentity : IIdentity, IGrants, ISessions, IIdentityProvider
{
    public static readonly TimeSpan DefaultSessionLifetime = TimeSpan.FromHours(8);

    private readonly AmbientCallerScope _callers;
    private readonly InMemoryIdentityDirectory _directory;
    private readonly BoundIdentity _identity;
    private readonly BoundSessions _sessions;
    private ModuleDeclarations _declarations = ModuleDeclarations.None;
    private BoundSessions? _boundSessions;

    public InMemoryIdentity(AmbientCallerScope? callers = null, TimeProvider? time = null)
    {
        _callers = callers ?? new AmbientCallerScope();
        _directory = new InMemoryIdentityDirectory(time, _callers);
        _identity = new BoundIdentity(_directory, _callers);
        _sessions = new BoundSessions(_directory, _callers, Declarations.RequirePrivileged);
    }

    public ModuleDeclarations Declarations
    {
        get => _declarations;
        init
        {
            _declarations = value;
            _boundSessions = new BoundSessions(_directory, _callers, value.RequirePrivileged);
        }
    }

    public IdentityProviderDescriptor Descriptor
    {
        get => _directory.Descriptor;
        init => _directory.Descriptor = value;
    }

    private BoundSessions SessionsDelegate => _boundSessions ?? _sessions;

    protected virtual void OnCall(string member) { }

    public void AddSignInHandler(ISignInHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _directory.AddSignInHandler(handler);
    }

    public Task<Member> SignIn(string principalId, CancellationToken cancellationToken)
    {
        OnCall(nameof(SignIn));
        return _directory.SignIn(principalId, cancellationToken);
    }

    public Task<Account?> ReadAccount(string accountId, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(ReadAccount));
        return _identity.ReadAccount(accountId, cancellationToken);
    }

    public Task<Account?> OwnerOfBrain(string brainId, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(OwnerOfBrain));
        return _identity.OwnerOfBrain(brainId, cancellationToken);
    }

    public Task EnsureAccount(Account account, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(EnsureAccount));
        return _identity.EnsureAccount(account, cancellationToken);
    }

    public Task<BrainProvision> CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(CreateBrain));
        return _identity.CreateBrain(accountId, principalId, operationId, displayName, kind, cancellationToken);
    }

    public Task<BrainProvision> EnsureBrain(Member owner, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(EnsureBrain));
        return _identity.EnsureBrain(owner, cancellationToken);
    }

    public Task<BrainProvision> ProvisionOwner(Member owner, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(ProvisionOwner));
        return _identity.ProvisionOwner(owner, cancellationToken);
    }

    public Task<bool> IsRegistered(string principalId, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(IsRegistered));
        return _identity.IsRegistered(principalId, cancellationToken);
    }

    public Task<BrainProvision> RegisterPrincipal(string principalId, string displayName, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(RegisterPrincipal));
        return _identity.RegisterPrincipal(principalId, displayName, cancellationToken);
    }

    public Task<BrainProvision?> CompleteRegistration(string principalId, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(CompleteRegistration));
        return _identity.CompleteRegistration(principalId, cancellationToken);
    }

    public Task<IReadOnlyList<BrainEntry>> BrainsOf(string principalId, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(BrainsOf));
        return _identity.BrainsOf(principalId, cancellationToken);
    }

    public Task<BrainKind> KindOf(string brainScopeId, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(KindOf));
        return _identity.KindOf(brainScopeId, cancellationToken);
    }

    public Task<bool> BrainExists(string brainScopeId, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(BrainExists));
        return _identity.BrainExists(brainScopeId, cancellationToken);
    }

    public Task<Member?> Membership(string brainScopeId, string principalId, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(Membership));
        return _identity.Membership(brainScopeId, principalId, cancellationToken);
    }

    public Task<Member?> EnsureMember(Member member, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(EnsureMember));
        return _identity.EnsureMember(member, cancellationToken);
    }

    public Task RemoveMember(string brainScopeId, string accountId, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(RemoveMember));
        return _identity.RemoveMember(brainScopeId, accountId, cancellationToken);
    }

    public Task RemovePrincipalMember(string brainScopeId, string principalId, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(RemovePrincipalMember));
        return _identity.RemovePrincipalMember(brainScopeId, principalId, cancellationToken);
    }

    public Task<CallDecision?> Authorize(CallRequest request, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(Authorize));
        return _identity.Authorize(request, cancellationToken);
    }

    public Task<IReadOnlyList<Grant>> ListGrants(string brainScopeId, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(ListGrants));
        return _identity.ListGrants(brainScopeId, cancellationToken);
    }

    public Task<Grant> GrantAsOwner(Grant grant, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(GrantAsOwner));
        return _identity.GrantAsOwner(grant, cancellationToken);
    }

    public Task RevokeAsOwner(string appId, string semanticTypeId, GrantMode mode, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(RevokeAsOwner));
        return _identity.RevokeAsOwner(appId, semanticTypeId, mode, cancellationToken);
    }

    public Task<SessionIssued> Issue(SessionRequest request, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(Issue));
        return SessionsDelegate.Issue(request, cancellationToken);
    }

    public Task End(string sessionId, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(End));
        return SessionsDelegate.End(sessionId, cancellationToken);
    }

    public Task<Member?> Validate(string sessionId, CancellationToken cancellationToken = default)
    {
        OnCall(nameof(Validate));
        return SessionsDelegate.Validate(sessionId, cancellationToken);
    }

    public IdentityProviderDescriptor Describe()
    {
        OnCall(nameof(Describe));
        return SessionsDelegate.Describe();
    }
}
