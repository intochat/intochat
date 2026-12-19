using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections.Broker;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Secrets;

namespace DigitalBrain.Runtime.Orleans.Capabilities;

internal sealed class DeniedCapabilityConnections : ICapabilityConnections
{
    public static readonly DeniedCapabilityConnections Instance = new();

    public Task<IReadOnlyList<BrainConnection>> ListInOrder(BrainId brain, CancellationToken ct)
        => Task.FromResult<IReadOnlyList<BrainConnection>>([]);

    public Task<TCapability> Bind<TCapability>(BrainId brain, string key, string callerApp, CancellationToken ct) where TCapability : class
        => throw new UnauthorizedAccessException("connections@1: no connections service is registered on this host.");

    public Task RequestConnection(BrainId brain, CapabilityId capability, string callerApp, CancellationToken ct)
        => Task.CompletedTask;
}

internal sealed class DeniedIdentityDirectoryPort : IIdentityDirectoryPort
{
    public static readonly DeniedIdentityDirectoryPort Instance = new();

    private static UnauthorizedAccessException Denied()
        => new("identity@1: no identity directory port is registered on this host.");

    public Task<Account?> ReadAccount(string accountId, CancellationToken cancellationToken) => throw Denied();
    public Task<Account?> OwnerOfBrain(string brainId, CancellationToken cancellationToken) => throw Denied();
    public Task EnsureAccount(Account account, CancellationToken cancellationToken) => throw Denied();
    public Task<BrainProvision> CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind, CancellationToken cancellationToken) => throw Denied();
    public Task<BrainProvision> EnsureBrain(Member owner, CancellationToken cancellationToken) => throw Denied();
    public Task<BrainProvision> ProvisionOwner(Member owner, CancellationToken cancellationToken) => throw Denied();
    public Task<bool> IsRegistered(string principalId, CancellationToken cancellationToken) => throw Denied();
    public Task<BrainProvision> RegisterPrincipal(string principalId, string displayName, CancellationToken cancellationToken) => throw Denied();
    public Task<BrainProvision?> CompleteRegistration(string principalId, CancellationToken cancellationToken) => throw Denied();
    public Task<IReadOnlyList<DigitalBrain.Capabilities.Identity.BrainEntry>> BrainsOf(string principalId, CancellationToken cancellationToken) => throw Denied();
    public Task<BrainKind> KindOf(string brainScopeId, CancellationToken cancellationToken) => throw Denied();
    public Task<bool> BrainExists(string brainScopeId, CancellationToken cancellationToken) => throw Denied();
    public Task<Member?> Membership(string brainScopeId, string principalId, CancellationToken cancellationToken) => throw Denied();
    public Task<Member?> EnsureMember(Member member, CancellationToken cancellationToken) => throw Denied();
    public Task RemoveMember(string brainScopeId, string accountId, CancellationToken cancellationToken) => throw Denied();
    public Task RemovePrincipalMember(string brainScopeId, string principalId, CancellationToken cancellationToken) => throw Denied();
    public Task<CallDecision?> Authorize(CallRequest request, CancellationToken cancellationToken)
        => Task.FromResult<CallDecision?>(CallDecision.Deny(CallDenial.NotAuthenticated, "identity@1: no identity directory port is registered on this host."));
    public Task<IReadOnlyList<Grant>> ListGrants(string brainScopeId, CancellationToken cancellationToken) => throw Denied();
    public Task<Grant?> GrantAsOwner(Grant grant, CancellationToken cancellationToken) => throw Denied();
    public Task<bool> RevokeAsOwner(string appId, string semanticTypeId, GrantMode mode, CancellationToken cancellationToken) => throw Denied();
}

internal sealed class DeniedSecretVaultPort : ISecretVaultPort
{
    public static readonly DeniedSecretVaultPort Instance = new();

    public Task<SecretVaultResult> Set(string name, string label, string value, CancellationToken cancellationToken)
        => Task.FromResult(SecretVaultResult.Denied);

    public Task<SecretVaultStatus> Remove(string name, CancellationToken cancellationToken)
        => Task.FromResult(SecretVaultStatus.Denied);

    public Task<SecretVaultResult> Resolve(SecretRef secret, CancellationToken cancellationToken)
        => Task.FromResult(SecretVaultResult.Denied);
}

internal sealed class DeniedIdentitySessionPort : IIdentitySessionPort
{
    public static readonly DeniedIdentitySessionPort Instance = new();

    private static UnauthorizedAccessException Denied()
        => new("identity@1: no identity session port is registered on this host.");

    public Task<SessionIssued> Issue(SessionRequest request, CancellationToken cancellationToken) => throw Denied();
    public Task End(string sessionId, CancellationToken cancellationToken) => throw Denied();
    public Task<Member?> Validate(string sessionId, CancellationToken cancellationToken) => throw Denied();
    public IdentityProviderDescriptor Describe() => throw Denied();
}
