using DigitalBrain;
using IntoChat.OS.Access;
using IntoChat.OS.Capabilities;
using IntoChat.OS.Capabilities.Connections.Broker;
using IntoChat.OS.Capabilities.Identity;
using IntoChat.OS.Capabilities.Secrets;
using IntoChat.OS.Capabilities.Storage;
using IntoChat.OS.Modules;
using IntoChat.OS.Host.Modules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Host.Runtime;

public sealed class HostSecretsCapability(
    ISecretVaultPort port,
    ILogger<HostSecretsCapability>? logger = null,
    ICallerAmbient? callers = null) : ISecrets
{
    private readonly ISecretVaultPort _port = port ?? throw new ArgumentNullException(nameof(port));
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;
    private readonly ICallerAmbient _callers = callers ?? OrleansCallerAmbient.Instance;

    public ModuleDeclarations Declarations { get; init; } = ModuleDeclarations.None;

    public async Task<SecretRef> Set(string name, string label, string value, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);
        _ = Required();
        var result = await _port.Set(name, label ?? string.Empty, value, cancellationToken).ConfigureAwait(false);
        return result.Status switch
        {
            SecretVaultStatus.Ok when result.Secret is not null => result.Secret,
            SecretVaultStatus.Denied => throw new SecretDenied(name),
            _ => throw new InvalidOperationException($"secrets@1: the vault port answered {result} to set {name}."),
        };
    }

    public async Task Remove(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _ = Required();
        var status = await _port.Remove(name, cancellationToken).ConfigureAwait(false);
        if (status == SecretVaultStatus.Denied) { throw new SecretDenied(name); }
    }

    public async Task<string> Resolve(SecretRef secret, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(secret);
        var caller = Required();
        var name = NameOf(secret);
        if (secret.IsNamed)
        {
            name = secret.Reference[SecretRef.NamedPrefix.Length..];
            RequireDeclared(caller, name);
        }

        var result = await _port.Resolve(secret, cancellationToken).ConfigureAwait(false);
        return result.Status switch
        {
            SecretVaultStatus.Ok when result.Value is not null => result.Value,
            SecretVaultStatus.Denied => throw new SecretDenied(name),
            _ => throw new SecretNotFound(name),
        };
    }

    public async Task<SealedSecret> Seal(string context, ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(context);
        _ = Required();
        return await _port.Seal(context, plaintext, cancellationToken).ConfigureAwait(false)
            ?? throw new SecretDenied(context);
    }

    public async Task<byte[]> Open(string context, SealedSecret sealedSecret, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(context);
        ArgumentNullException.ThrowIfNull(sealedSecret);
        _ = Required();
        return await _port.Open(context, sealedSecret, cancellationToken).ConfigureAwait(false)
            ?? throw new SecretDenied(context);
    }

    public async Task<SecretRef> Named(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var caller = Required();
        RequireDeclared(caller, name);
        var result = await _port.Named(name, cancellationToken).ConfigureAwait(false);
        return result.Status switch
        {
            SecretVaultStatus.Ok when result.Secret is not null => result.Secret,
            SecretVaultStatus.NotFound => SecretRef.Unset(SecretRef.NamedPrefix + name, name),
            _ => throw new SecretDenied(name),
        };
    }

    private Caller Required()
        => _callers.Current ?? throw new UnauthorizedAccessException($"{Capability.Secrets.V1Id}: the call carries no stamped caller.");

    private static string? ModuleOf(Caller caller) => caller.Actor switch
    {
        Actor.Module module => module.Id,
        Actor.App app => app.Key,
        _ => null,
    };

    private void RequireDeclared(Caller caller, string name)
    {
        if (caller.Actor is Actor.Kernel or Actor.Person or Actor.Agent) { return; }
        if (Declarations.DeclaresSecret(ModuleOf(caller), name)) { return; }
        _logger.LogInformation("secrets@1 denied {Name} to {Principal}.", name, caller.For?.Principal ?? string.Empty);
        throw new SecretDenied(name);
    }

    private static string NameOf(SecretRef secret)
    {
        var reference = secret.Reference ?? string.Empty;
        var slash = reference.LastIndexOf('/');
        var name = slash < 0 ? reference : reference[(slash + 1)..];
        return string.IsNullOrWhiteSpace(name) ? "(empty)" : name;
    }
}

internal static class HostCapabilityHosting
{
    public static void AddHostCapabilitiesAndCallerPropagation(this IServiceCollection services)
    {
        services.TryAddSingleton<ICallerAmbient>(OrleansCallerAmbient.Instance);
        services.TryAddSingleton<ICallerCarrier>(OrleansCallerAmbient.Instance);
        services.TryAddSingleton(new EdgeAuthority(OrleansCallerAmbient.Instance));
        services.TryAddSingleton<HostCallerEdgeFilter>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<global::Orleans.IIncomingGrainCallFilter, HostCallerEdgeFilter>(static sp => sp.GetRequiredService<HostCallerEdgeFilter>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<global::Orleans.IOutgoingGrainCallFilter, HostCallerEdgeFilter>(static sp => sp.GetRequiredService<HostCallerEdgeFilter>()));
        IntoChat.OS.Brains.CallerAdmission.Register(OrleansCallerAmbient.Instance);

        services.TryAddSingleton<HostCapabilityRegistry>();
        AddKeyedFallback(services, typeof(IIdentity), Capability.Identity.V1Id, static (sp, _) =>
            new BoundIdentity(sp.GetService<IIdentityDirectoryPort>() ?? DeniedIdentityDirectoryPort.Instance, sp.GetRequiredService<ICallerAmbient>()));
        AddKeyedFallback(services, typeof(IGrants), Capability.Identity.V1Id, static (sp, _) =>
            new BoundIdentity(sp.GetService<IIdentityDirectoryPort>() ?? DeniedIdentityDirectoryPort.Instance, sp.GetRequiredService<ICallerAmbient>()));
        AddKeyedFallback(services, typeof(ISecrets), Capability.Secrets.V1Id, static (sp, _) =>
            new HostSecretsCapability(
                sp.GetService<ISecretVaultPort>() ?? DeniedSecretVaultPort.Instance,
                sp.GetService<ILogger<HostSecretsCapability>>(),
                sp.GetRequiredService<ICallerAmbient>())
            {
                Declarations = ResolveDeclarations(sp),
            });

        services.TryAddSingleton<IIdentity>(static sp => sp.GetRequiredKeyedService<IIdentity>(Capability.Identity.V1Id));
        services.TryAddSingleton<IGrants>(static sp => sp.GetRequiredKeyedService<IGrants>(Capability.Identity.V1Id));
        services.TryAddSingleton<ISecrets>(static sp => sp.GetRequiredKeyedService<ISecrets>(Capability.Secrets.V1Id));

        services.TryAddSingleton(static sp => new HostCapabilityBroker(
            sp.GetRequiredService<HostCapabilityRegistry>(),
            sp.GetService<ICapabilityConnections>() ?? DeniedCapabilityConnections.Instance,
            sp,
            sp.GetServices<ICapabilityBindingInterceptor>()));
        services.TryAddSingleton<ICapabilityBroker>(static sp => sp.GetRequiredService<HostCapabilityBroker>());
        services.TryAddSingleton<IStorageOwnerSource>(static sp => new HostBrokerStorageOwners(sp.GetRequiredService<HostCapabilityBroker>()));
        services.TryAddSingleton(static sp => new AccessGate(
            sp.GetRequiredService<ICallerAmbient>(),
            roleLookup: null,
            () => sp.GetServices<IAccessAdmissionStage>()));
        services.AddHostOperationsAndSynapses();
    }

    private static ModuleDeclarations ResolveDeclarations(IServiceProvider sp)
    {
        var inventory = sp.GetService<ModuleInventory>();
        if (inventory is null) { return ModuleDeclarations.None; }
        var manifests = inventory.Modules
            .Where(static m => m.Type.IsDefined(typeof(ModuleAttribute), inherit: false))
            .Select(static m => ModuleManifest.Of(m.Type));
        return new ModuleDeclarations(manifests);
    }

    private static void AddKeyedFallback(IServiceCollection services, Type serviceType, string key, Func<IServiceProvider, object?, object> factory)
    {
        if (!services.Any(d => d.IsKeyedService && d.ServiceType == serviceType && key.Equals(d.ServiceKey as string, StringComparison.Ordinal)))
        {
            _ = services.AddKeyedSingleton(serviceType, key, factory);
        }
    }

    private sealed class DeniedCapabilityConnections : ICapabilityConnections
    {
        public static readonly DeniedCapabilityConnections Instance = new();
        public Task<IReadOnlyList<BrainConnection>> ListInOrder(BrainId brain, CancellationToken ct) => Task.FromResult<IReadOnlyList<BrainConnection>>([]);
        public Task<TCapability> Bind<TCapability>(BrainId brain, string key, string callerApp, CancellationToken ct) where TCapability : class
            => throw new UnauthorizedAccessException("connections@1: no connections service is registered on this host.");
        public Task RequestConnection(BrainId brain, CapabilityId capability, string callerApp, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class DeniedSecretVaultPort : ISecretVaultPort
    {
        public static readonly DeniedSecretVaultPort Instance = new();
        public Task<SecretVaultResult> Set(string name, string label, string value, CancellationToken cancellationToken) => Task.FromResult(SecretVaultResult.Denied);
        public Task<SecretVaultStatus> Remove(string name, CancellationToken cancellationToken) => Task.FromResult(SecretVaultStatus.Denied);
        public Task<SecretVaultResult> Resolve(SecretRef secret, CancellationToken cancellationToken) => Task.FromResult(SecretVaultResult.Denied);
    }

    private sealed class DeniedIdentityDirectoryPort : IIdentityDirectoryPort
    {
        public static readonly DeniedIdentityDirectoryPort Instance = new();
        private static UnauthorizedAccessException Denied() => new("identity@1: no identity directory port is registered on this host.");
        public Task<Account?> ReadAccount(string accountId, CancellationToken cancellationToken) => throw Denied();
        public Task<Account?> OwnerOfBrain(string brainId, CancellationToken cancellationToken) => throw Denied();
        public Task EnsureAccount(Account account, CancellationToken cancellationToken) => throw Denied();
        public Task<BrainProvision> CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind, CancellationToken cancellationToken) => throw Denied();
        public Task<BrainProvision> EnsureBrain(Member owner, CancellationToken cancellationToken) => throw Denied();
        public Task<BrainProvision> ProvisionOwner(Member owner, CancellationToken cancellationToken) => throw Denied();
        public Task<bool> IsRegistered(string principalId, CancellationToken cancellationToken) => throw Denied();
        public Task<BrainProvision> RegisterPrincipal(string principalId, string displayName, CancellationToken cancellationToken) => throw Denied();
        public Task<BrainProvision?> CompleteRegistration(string principalId, CancellationToken cancellationToken) => throw Denied();
        public Task<IReadOnlyList<IntoChat.OS.Capabilities.Identity.BrainEntry>> BrainsOf(string principalId, CancellationToken cancellationToken) => throw Denied();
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
}
