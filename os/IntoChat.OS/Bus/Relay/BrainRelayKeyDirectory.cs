using System.Collections.Concurrent;
using System.Security.Cryptography;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.AI.Ino;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host;
using IntoChat.Identity;
using IntoChat.Neurons;
using Microsoft.Extensions.Options;

namespace IntoChat.Runtime.Relay;

public sealed class BrainRelayKeyDirectory(
    IServiceProvider services,
    ICallerAmbient? callers = null,
    IOptionsMonitor<BrainRelayOptions>? options = null) : IBrainKeyDirectory
{
    private const string DefaultScopeKey = "*";

    private readonly ConcurrentDictionary<string, InMemoryPinnedBrainKeyDirectory> _scopedPins = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(string Scope, string RemoteBrain), string> _pinnedAccounts = new();

    public void PinAccount(BrainId remoteBrain, string accountId)
        => PinAccountFor(ResolveActiveLocalBrain(), remoteBrain, accountId);

    public void PinAccountFor(BrainId? localBrain, BrainId remoteBrain, string accountId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(remoteBrain.Value);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        var scope = ScopeKey(localBrain);
        var existing = _pinnedAccounts.GetOrAdd((scope, remoteBrain.Value), accountId);
        if (!string.Equals(existing, accountId, StringComparison.Ordinal))
        {
            throw new CryptographicException($"Account for brain '{remoteBrain.Value}' (scope '{scope}') is already pinned and cannot be silently reassigned.");
        }
    }

    public ValueTask<bool> VerifyCallerAccountAsync(BrainId senderBrain, string callerAccount, CancellationToken ct = default)
        => VerifyCallerAccountForAsync(ResolveActiveLocalBrain() ?? default, senderBrain, callerAccount, ct);

    public async ValueTask<bool> VerifyCallerAccountForAsync(
        BrainId targetBrain, BrainId senderBrain, string callerAccount, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(senderBrain.Value) || string.IsNullOrWhiteSpace(callerAccount)) { return false; }

        var localScope = ResolveScopeBrain(targetBrain);
        var scopeKey = ScopeKey(localScope);
        if (_pinnedAccounts.TryGetValue((scopeKey, senderBrain.Value), out var scopedAccount))
        {
            return string.Equals(scopedAccount, callerAccount, StringComparison.Ordinal);
        }

        if (scopeKey != DefaultScopeKey && _pinnedAccounts.TryGetValue((DefaultScopeKey, senderBrain.Value), out var defaultAccount))
        {
            return string.Equals(defaultAccount, callerAccount, StringComparison.Ordinal);
        }

        if (services.GetService<IBrainOwners>() is { } owners
            && await owners.OwnerAccount(senderBrain, ct).ConfigureAwait(false) is { Length: > 0 } ownerAccount)
        {
            return string.Equals(ownerAccount, callerAccount, StringComparison.Ordinal);
        }

        var friend = await TryPinFriendFromRosterAsync(localScope, senderBrain, ct).ConfigureAwait(false);
        return friend is not null && string.Equals(friend.Account.Value, callerAccount, StringComparison.Ordinal);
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

        if (scopeKey != DefaultScopeKey
            && _scopedPins.TryGetValue(DefaultScopeKey, out var defaultDir)
            && await defaultDir.GetPinnedKeysAsync(remoteBrain, ct).ConfigureAwait(false) is { } defaultKeys)
        {
            return defaultKeys;
        }

        var friend = await TryPinFriendFromRosterAsync(scopeBrain, remoteBrain, ct).ConfigureAwait(false);
        return friend?.PublicKeys;
    }

    public ValueTask PinForAsync(BrainId? localBrain, BrainId remoteBrain, BrainPublicKeys publicKeys, CancellationToken ct = default)
        => ScopeDirectory(localBrain).PinAsync(remoteBrain, publicKeys, ct);

    public ValueTask<IDisposable> BeginTransientHandshakeKeyAsync(
        BrainId localBrain, BrainId remoteBrain, BrainPublicKeys candidateKeys, CancellationToken ct = default)
        => ScopeDirectory(ResolveScopeBrain(localBrain)).BeginTransientHandshakeKeyAsync(localBrain, remoteBrain, candidateKeys, ct);

    public ValueTask RotateForAsync(BrainId? localBrain, BrainKeyRotationProof proof, CancellationToken ct = default)
        => ScopeDirectory(localBrain).RotateAsync(proof, ct);

    public ValueTask<BrainPublicKeys?> GetPinnedKeysAsync(BrainId brainId, CancellationToken ct = default)
        => GetPinnedKeysForAsync(ResolveActiveLocalBrain() ?? default, brainId, ct);

    public ValueTask PinAsync(BrainId brainId, BrainPublicKeys publicKeys, CancellationToken ct = default)
        => PinForAsync(ResolveActiveLocalBrain(), brainId, publicKeys, ct);

    public ValueTask RotateAsync(BrainKeyRotationProof proof, CancellationToken ct = default)
        => RotateForAsync(ResolveActiveLocalBrain(), proof, ct);

    private InMemoryPinnedBrainKeyDirectory ScopeDirectory(BrainId? localBrain)
        => _scopedPins.GetOrAdd(ScopeKey(localBrain), static _ => new InMemoryPinnedBrainKeyDirectory());

    private async ValueTask<Friend?> TryPinFriendFromRosterAsync(BrainId? scopeBrain, BrainId remoteBrain, CancellationToken ct)
    {
        if (scopeBrain is not { IsSystem: false } target || string.IsNullOrWhiteSpace(target.Value)) { return null; }
        if (services.GetService<INeuronProxies>() is not { } proxies) { return null; }

        Friend? match;
        try
        {
            var edge = services.GetService<CallerAuthority>();
            using var scope = edge?.Enter(edge.Module(IdentityModule.Id, target));
            var friends = await proxies.Get<IFriends>(FriendsDefaults.Id(target.Value)).List().ConfigureAwait(false);
            match = friends.FirstOrDefault(friend => friend.Brain == remoteBrain);
        }
        catch (InvalidOperationException)
        {
            return null;
        }

        if (match is null) { return null; }
        if (match.PublicKeys is { } keys) { await PinForAsync(target, remoteBrain, keys, ct).ConfigureAwait(false); }
        if (!string.IsNullOrWhiteSpace(match.Account.Value)) { PinAccountFor(target, remoteBrain, match.Account.Value); }
        return match;
    }

    private BrainId? ResolveActiveLocalBrain()
    {
        if (callers?.Current?.Brain is { IsSystem: false } active && !string.IsNullOrWhiteSpace(active.Value)) { return active; }
        return options?.CurrentValue.LocalBrainId is { Length: > 0 } configured ? new BrainId(configured) : null;
    }

    private BrainId? ResolveScopeBrain(BrainId explicitBrain)
        => !explicitBrain.IsSystem && !string.IsNullOrWhiteSpace(explicitBrain.Value) ? explicitBrain : ResolveActiveLocalBrain();

    private static string ScopeKey(BrainId? localBrain)
        => localBrain is { IsSystem: false } b && !string.IsNullOrWhiteSpace(b.Value) ? b.Value : DefaultScopeKey;
}
