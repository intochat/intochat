using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Identity.Local.Directory;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.Directory;

public sealed partial class OsIdentityDirectory : IIdentityDirectoryPort, IIdentityClient
{
    private readonly Func<IDirectory> _directory;
    private readonly TimeProvider _time;
    private readonly ICallerAmbient? _callers;
    private readonly EdgeAuthority? _edge;
    private readonly EphemeralBrainRegistry? _ephemeral;
    private readonly IBrainBirths? _births;
    private readonly IOptions<AuthOptions>? _auth;

    internal OsIdentityDirectory(
        AuthorityNeurons neurons,
        TimeProvider? time = null,
        ICallerAmbient? callers = null,
        EdgeAuthority? edge = null,
        EphemeralBrainRegistry? ephemeral = null,
        IBrainBirths? births = null,
        IOptions<AuthOptions>? auth = null)
        : this(neurons.Directory, time, callers, edge, ephemeral, births, auth)
    {
        ArgumentNullException.ThrowIfNull(neurons);
    }

    internal OsIdentityDirectory(
        Func<IDirectory> directory,
        TimeProvider? time = null,
        ICallerAmbient? callers = null,
        EdgeAuthority? edge = null,
        EphemeralBrainRegistry? ephemeral = null,
        IBrainBirths? births = null,
        IOptions<AuthOptions>? auth = null)
    {
        _directory = directory ?? throw new ArgumentNullException(nameof(directory));
        _time = time ?? TimeProvider.System;
        _callers = callers;
        _edge = edge;
        _ephemeral = ephemeral;
        _births = births;
        _auth = auth;
    }

    private IDirectory Directory => _directory();

    private async Task<T> AsPlatform<T>(Func<Task<T>> call)
    {
        if (_edge is null || (_callers?.Current ?? _edge.Current)?.Actor is Actor.Kernel)
        {
            return await call().ConfigureAwait(false);
        }

        using (_edge.Enter(_edge.Kernel(BrainId.Kernel)))
        {
            return await call().ConfigureAwait(false);
        }
    }

    private async Task AsPlatform(Func<Task> call)
    {
        if (_edge is null || (_callers?.Current ?? _edge.Current)?.Actor is Actor.Kernel)
        {
            await call().ConfigureAwait(false);
            return;
        }

        using (_edge.Enter(_edge.Kernel(BrainId.Kernel)))
        {
            await call().ConfigureAwait(false);
        }
    }

    private Caller Stamped()
        => _callers?.Current ?? _edge?.Current ?? throw new UnauthorizedAccessException("identity@1: the call carries no caller.");

    public Task<Account?> ReadAccount(string accountId, CancellationToken cancellationToken)
        => _ephemeral is not null && _ephemeral.TryGet(accountId, out var rec)
            ? Task.FromResult<Account?>(rec.Account)
            : AsPlatform(() => Directory.ReadAccount(accountId)).WaitAsync(cancellationToken);

    Task<Account?> IIdentityClient.ReadAccount(string accountId) => ReadAccount(accountId, CancellationToken.None);

    public Task<Account?> OwnerOfBrain(string brainScopeId, CancellationToken cancellationToken)
        => _ephemeral is not null && _ephemeral.TryGet(brainScopeId, out var rec)
            ? Task.FromResult<Account?>(rec.Account)
            : AsPlatform(() => Directory.OwnerOfBrain(brainScopeId)).WaitAsync(cancellationToken);

    Task<Account?> IIdentityClient.OwnerOfBrain(string brainScopeId) => OwnerOfBrain(brainScopeId, CancellationToken.None);

    public Task EnsureAccount(Account account, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        var stamped = account.CreatedAt == default ? account with { CreatedAt = _time.GetUtcNow() } : account;
        return AsPlatform(() => Directory.EnsureAccount(stamped)).WaitAsync(cancellationToken);
    }

    Task IIdentityClient.EnsureAccount(Account account) => EnsureAccount(account, CancellationToken.None);

    public Task<BrainProvision> CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind, CancellationToken cancellationToken)
        => AsPlatform(() => Directory.CreateBrain(accountId, principalId, operationId, displayName, kind)).WaitAsync(cancellationToken);

    Task<BrainProvision> IIdentityClient.CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind)
        => CreateBrain(accountId, principalId, operationId, displayName, kind, CancellationToken.None);

    public Task<BrainProvision> EnsureBrain(Member owner, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return AsPlatform(() => Directory.EnsureBrain(owner)).WaitAsync(cancellationToken);
    }

    Task<BrainProvision> IIdentityClient.EnsureBrain(Member owner) => EnsureBrain(owner, CancellationToken.None);

    public Task<BrainProvision> ProvisionOwner(Member owner, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return AsPlatform(() => Directory.ProvisionOwner(owner)).WaitAsync(cancellationToken);
    }

    Task<BrainProvision> IIdentityClient.ProvisionOwner(Member owner) => ProvisionOwner(owner, CancellationToken.None);

    public Task<bool> IsRegistered(string principalId, CancellationToken cancellationToken)
        => AsPlatform(() => Directory.IsRegistered(principalId)).WaitAsync(cancellationToken);

    Task<bool> IIdentityClient.IsRegistered(string principalId) => IsRegistered(principalId, CancellationToken.None);

    public async Task<BrainProvision> RegisterPrincipal(string principalId, string displayName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(principalId);
        var provision = await AsPlatform(() => Directory.RegisterPrincipal(principalId, displayName)).WaitAsync(cancellationToken).ConfigureAwait(false);
        if (_births is not null) { await _births.Born(provision).WaitAsync(cancellationToken).ConfigureAwait(false); }
        return provision;
    }

    Task<BrainProvision> IIdentityClient.RegisterPrincipal(string principalId, string displayName)
        => AsPlatform(() => Directory.RegisterPrincipal(principalId, displayName));

    public async Task<BrainProvision?> CompleteRegistration(string principalId, CancellationToken cancellationToken)
    {
        var provision = await AsPlatform(() => Directory.CompleteRegistration(principalId)).WaitAsync(cancellationToken).ConfigureAwait(false);
        if (provision is not null && _births is not null) { await _births.Born(provision).WaitAsync(cancellationToken).ConfigureAwait(false); }
        return provision;
    }

    Task<BrainProvision?> IIdentityClient.CompleteRegistration(string principalId)
        => AsPlatform(() => Directory.CompleteRegistration(principalId));

    private Task<BrainEntry[]> BrainsOfArray(string principalId)
        => _ephemeral is not null && _ephemeral.TryGet(principalId, out var rec)
            ? Task.FromResult<BrainEntry[]>([new BrainEntry(rec.BrainId, BrainKind.Personal)])
            : AsPlatform(() => Directory.BrainsOf(principalId));

    public async Task<IReadOnlyList<BrainEntry>> BrainsOf(string principalId, CancellationToken cancellationToken)
        => await BrainsOfArray(principalId).WaitAsync(cancellationToken).ConfigureAwait(false);

    Task<BrainEntry[]> IIdentityClient.BrainsOf(string principalId) => BrainsOfArray(principalId);

    public Task<BrainKind> KindOf(string brainScopeId, CancellationToken cancellationToken)
        => _ephemeral is not null && _ephemeral.Contains(brainScopeId)
            ? Task.FromResult(BrainKind.Personal)
            : AsPlatform(() => Directory.KindOf(brainScopeId)).WaitAsync(cancellationToken);

    Task<BrainKind> IIdentityClient.KindOf(string brainScopeId) => KindOf(brainScopeId, CancellationToken.None);

    public Task<bool> BrainExists(string brainScopeId, CancellationToken cancellationToken)
        => _ephemeral is not null && _ephemeral.Contains(brainScopeId)
            ? Task.FromResult(true)
            : AsPlatform(() => Directory.BrainExists(brainScopeId)).WaitAsync(cancellationToken);

    Task<bool> IIdentityClient.BrainExists(string brainScopeId) => BrainExists(brainScopeId, CancellationToken.None);

    public Task<Member?> Membership(string brainScopeId, string principalId, CancellationToken cancellationToken)
        => _ephemeral is not null && _ephemeral.TryGet(brainScopeId, out var rec)
            ? Task.FromResult<Member?>(string.Equals(rec.Owner.PrincipalId, principalId, StringComparison.Ordinal) ? rec.Owner : null)
            : AsPlatform(() => Directory.Membership(brainScopeId, principalId)).WaitAsync(cancellationToken);

    Task<Member?> IIdentityClient.Membership(string brainScopeId, string principalId) => Membership(brainScopeId, principalId, CancellationToken.None);
}

public static class OsDirectoryHosting
{
    public static IServiceCollection AddOsDirectoryPort(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(sp => new OsIdentityDirectory(
            sp.GetRequiredService<AuthorityNeurons>(),
            sp.GetService<TimeProvider>(),
            sp.GetService<ICallerAmbient>(),
            sp.GetService<EdgeAuthority>(),
            sp.GetService<EphemeralBrainRegistry>(),
            sp.GetService<IBrainBirths>(),
            sp.GetService<IOptions<AuthOptions>>()));
        services.TryAddSingleton<IIdentityDirectoryPort>(sp => sp.GetRequiredService<OsIdentityDirectory>());
        services.TryAddSingleton<IIdentityClient>(sp => sp.GetRequiredService<OsIdentityDirectory>());
        return services;
    }
}
