using System.Collections.Concurrent;
using System.Security.Cryptography;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Kernel.Platform;

public sealed class KernelBrainKeyDirectory(
    IServiceProvider services,
    ICallerAmbient? callers = null,
    IOptions<BrainRelayOptions>? options = null) : IBrainKeyDirectory
{
    private const string DefaultScopeKey = "*";

    private readonly ConcurrentDictionary<string, InMemoryPinnedBrainKeyDirectory> _scopedPins = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(string LocalBrain, string RemoteBrain), string> _pinnedAccounts = new();
    private readonly Lock _accountGate = new();

    public void PinAccount(BrainId remoteBrain, string accountId)
        => PinAccountFor(ResolveActiveLocalBrain(), remoteBrain, accountId);

    public void PinAccountFor(BrainId? localBrain, BrainId remoteBrain, string accountId)
    {
        if (string.IsNullOrWhiteSpace(remoteBrain.Value))
        {
            throw new ArgumentException("Remote BrainId must be non-empty.", nameof(remoteBrain));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        var scope = ScopeKey(localBrain);
        var key = (scope, remoteBrain.Value);
        lock (_accountGate)
        {
            if (_pinnedAccounts.TryGetValue(key, out var existing))
            {
                if (!string.Equals(existing, accountId, StringComparison.Ordinal))
                {
                    throw new CryptographicException($"Account for brain '{remoteBrain.Value}' (scope '{scope}') is already pinned and cannot be silently reassigned.");
                }

                return;
            }

            _pinnedAccounts[key] = accountId;
        }
    }

    public ValueTask<bool> VerifyCallerAccountAsync(BrainId senderBrain, string callerAccount, CancellationToken ct = default)
        => VerifyCallerAccountForAsync(ResolveActiveLocalBrain() ?? default, senderBrain, callerAccount, ct);

    public async ValueTask<bool> VerifyCallerAccountForAsync(
        BrainId targetBrain,
        BrainId senderBrain,
        string callerAccount,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(senderBrain.Value) || string.IsNullOrWhiteSpace(callerAccount)) { return false; }
        var localScope = ResolveScopeBrain(targetBrain);
        if (TryVerifyPinnedAccount(ScopeKey(localScope), senderBrain.Value, callerAccount) is { } pinned) { return pinned; }
        if (services.GetService<IBrainOwners>() is { } owners
            && await owners.OwnerAccount(senderBrain, ct).ConfigureAwait(false) is { Length: > 0 } ownerAccount)
        {
            return string.Equals(ownerAccount, callerAccount, StringComparison.Ordinal);
        }

        return await TryVerifyFriendRosterAccountAsync(localScope, senderBrain, callerAccount, ct).ConfigureAwait(false);
    }

    private bool? TryVerifyPinnedAccount(string scopeKey, string senderBrain, string callerAccount)
    {
        if (_pinnedAccounts.TryGetValue((scopeKey, senderBrain), out var scopedAccount))
        {
            return string.Equals(scopedAccount, callerAccount, StringComparison.Ordinal);
        }

        if (!string.Equals(scopeKey, DefaultScopeKey, StringComparison.Ordinal)
            && _pinnedAccounts.TryGetValue((DefaultScopeKey, senderBrain), out var defaultAccount))
        {
            return string.Equals(defaultAccount, callerAccount, StringComparison.Ordinal);
        }

        return null;
    }

    private async ValueTask<bool> TryVerifyFriendRosterAccountAsync(
        BrainId? localScope,
        BrainId senderBrain,
        string callerAccount,
        CancellationToken ct)
    {
        if (localScope is not { IsSystem: false } target || string.IsNullOrWhiteSpace(target.Value)) { return false; }
        var match = await TryFindFriendInRosterAsync(target, senderBrain).ConfigureAwait(false);
        if (match is null || string.IsNullOrWhiteSpace(match.Account.Value)) { return false; }
        PinAccountFor(target, senderBrain, match.Account.Value);
        if (match.PublicKeys is { } friendKeys)
        {
            await PinForAsync(target, senderBrain, friendKeys, ct).ConfigureAwait(false);
        }

        return string.Equals(match.Account.Value, callerAccount, StringComparison.Ordinal);
    }

    public async ValueTask<BrainPublicKeys?> GetPinnedKeysForAsync(BrainId localBrain, BrainId remoteBrain, CancellationToken ct = default)
    {
        var scopeBrain = ResolveScopeBrain(localBrain);
        var scopeKey = ScopeKey(scopeBrain);
        if (_scopedPins.TryGetValue(scopeKey, out var scopedDir)
            && await scopedDir.GetPinnedKeysAsync(remoteBrain, ct).ConfigureAwait(false) is { } scopedKeys)
        {
            return scopedKeys;
        }

        if (!string.Equals(scopeKey, DefaultScopeKey, StringComparison.Ordinal)
            && _scopedPins.TryGetValue(DefaultScopeKey, out var defaultDir)
            && await defaultDir.GetPinnedKeysAsync(remoteBrain, ct).ConfigureAwait(false) is { } defaultKeys)
        {
            return defaultKeys;
        }

        return await TryPinFriendFromRosterAsync(scopeBrain, remoteBrain, ct).ConfigureAwait(false);
    }

    private async ValueTask<BrainPublicKeys?> TryPinFriendFromRosterAsync(BrainId? scopeBrain, BrainId remoteBrain, CancellationToken ct)
    {
        if (scopeBrain is not { IsSystem: false } target || string.IsNullOrWhiteSpace(target.Value)) { return null; }
        var match = await TryFindFriendInRosterAsync(target, remoteBrain).ConfigureAwait(false);
        if (match?.PublicKeys is not { } friendKeys) { return null; }
        await PinForAsync(target, remoteBrain, friendKeys, ct).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(match.Account.Value)) { PinAccountFor(target, remoteBrain, match.Account.Value); }
        return friendKeys;
    }

    public ValueTask PinForAsync(BrainId? localBrain, BrainId remoteBrain, BrainPublicKeys publicKeys, CancellationToken ct = default)
        => _scopedPins.GetOrAdd(ScopeKey(localBrain), static _ => new InMemoryPinnedBrainKeyDirectory()).PinAsync(remoteBrain, publicKeys, ct);

    public ValueTask<IDisposable> BeginTransientHandshakeKeyAsync(
        BrainId localBrain,
        BrainId remoteBrain,
        BrainPublicKeys candidateKeys,
        CancellationToken ct = default)
        => _scopedPins.GetOrAdd(ScopeKey(ResolveScopeBrain(localBrain)), static _ => new InMemoryPinnedBrainKeyDirectory())
            .BeginTransientHandshakeKeyAsync(localBrain, remoteBrain, candidateKeys, ct);

    public ValueTask RotateForAsync(BrainId? localBrain, BrainKeyRotationProof proof, CancellationToken ct = default)
        => _scopedPins.GetOrAdd(ScopeKey(localBrain), static _ => new InMemoryPinnedBrainKeyDirectory()).RotateAsync(proof, ct);

    public ValueTask<BrainPublicKeys?> GetPinnedKeysAsync(BrainId brainId, CancellationToken ct = default)
        => GetPinnedKeysForAsync(ResolveActiveLocalBrain() ?? default, brainId, ct);

    public ValueTask PinAsync(BrainId brainId, BrainPublicKeys publicKeys, CancellationToken ct = default)
        => PinForAsync(ResolveActiveLocalBrain(), brainId, publicKeys, ct);

    public ValueTask RotateAsync(BrainKeyRotationProof proof, CancellationToken ct = default)
        => RotateForAsync(ResolveActiveLocalBrain(), proof, ct);

    private async Task<Friend?> TryFindFriendInRosterAsync(BrainId localBrain, BrainId remoteBrain)
    {
        if (services.GetService<INeuronProxies>() is not { } proxies) { return null; }
        var edge = services.GetService<EdgeAuthority>();
        try
        {
            using var scope = edge?.Enter(edge.Module(IdentityModule.Id, localBrain));
            var friends = await proxies.Get<IFriends>(FriendsDefaults.Id(localBrain.Value)).List().ConfigureAwait(false);
            return friends.FirstOrDefault(friend => friend.Brain == remoteBrain);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private BrainId? ResolveActiveLocalBrain()
    {
        if (callers?.Current?.Brain is { IsSystem: false } active && !string.IsNullOrWhiteSpace(active.Value)) { return active; }
        return options?.Value.LocalBrainId is { Length: > 0 } configured ? new BrainId(configured) : null;
    }

    private BrainId? ResolveScopeBrain(BrainId explicitBrain)
        => !explicitBrain.IsSystem && !string.IsNullOrWhiteSpace(explicitBrain.Value) ? explicitBrain : ResolveActiveLocalBrain();

    private static string ScopeKey(BrainId? localBrain)
        => localBrain is { IsSystem: false } b && !string.IsNullOrWhiteSpace(b.Value) ? b.Value : DefaultScopeKey;
}
