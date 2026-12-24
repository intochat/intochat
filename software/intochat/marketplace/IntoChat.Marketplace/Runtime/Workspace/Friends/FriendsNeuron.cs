using System.Security.Cryptography;
using System.Text.Json.Serialization;
using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Invocation;
using IntoChat.Modules.Invites.Contracts;
using IntoChat.State;
using IntoChat.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Modules.Apps;

[GenerateSerializer, Alias("friends.record")]
[ExportableState]
internal sealed class FriendsRecord
{
    [Id(0)] public PendingFriendCode[] Pending { get; set; } = [];
    [Id(1)] public int Refused { get; set; }
    [Id(2)] public Friend[]? Friends { get; set; }
    [Id(3)] public int Misses { get; set; }
    [Id(4)] public DateTimeOffset MissesSince { get; set; }
}

[GenerateSerializer, Alias("friends.pending-code")]
internal sealed record PendingFriendCode(
    [property: Id(0)] string Hash,
    [property: Id(1)] DateTimeOffset ExpiresAt,
    [property: Id(2), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CloudCodeHash = null,
    [property: Id(3), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Code = null,
    [property: Id(4), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsShortCode = false);

internal interface IFriendsGrain : IFriends, IGrainWithStringKey;

[GrainType(FriendsDefaults.TypeName)]
internal sealed partial class FriendsNeuron(
    [PersistentState("friends", "brain-state")] IPersistentState<FriendsRecord> state,
    IServiceProvider services,
    IBrainOwners owners,
    ICodeBook codeBook,
    ILogger<FriendsNeuron> logger) : AggregateGrainBase<FriendsRecord>(state), IFriendsGrain
{
    private const string FriendsModule = "apps.friends";

    static FriendsNeuron() => RuntimeProtocol.Register(FriendsJson.Default);

    private IBrainKeySigner KeySigner => services.GetRequiredService<IBrainKeySigner>();
    private IBrainKeyDirectory? KeyDirectory => services.GetService<IBrainKeyDirectory>();
    private IResourceGrantStore? ResourceGrants => services.GetService<IResourceGrantStore>();
    private IBrainRelayClient? RelayClient => services.GetService<IBrainRelayClientProvider>()?.TryGetClient() ?? services.GetService<IBrainRelayClient>();
    private string? RelayHint => services.GetService<IBrainRelayClientProvider>()?.RelayBaseUri?.GetLeftPart(UriPartial.Authority);

    public Task<Code> Mint() => MintCoreAsync(Code.Validity, isShortCode: false);

    public Task<Code> MintShortCode() => MintCoreAsync(FriendRoster.ShortCodeValidity, isShortCode: true);

    public async Task Revoke(Code code)
    {
        await RequireOwnerAsync();
        if (!Code.TryParse(code.Value, out var normalized)) { return; }

        var localHash = await codeBook.HashOf(normalized);
        var cloudHash = FriendCodeBundleSigner.ComputeCodeHash(normalized.Value);
        var roster = new FriendRoster(State);
        if (roster.RevokePending(localHash, cloudHash)) { await Save(roster.Snapshot(), [new FriendsChanged("revoke")]); }
        await codeBook.Spend(localHash);
        if (RelayClient is { } relay) { await relay.RevokeFriendCodeAsync(cloudHash); }
    }

    public async Task<Friend> Redeem(Code code)
    {
        var owner = await RequireOwnerAsync();
        var now = Clock.GetUtcNow();
        var roster = new FriendRoster(State);
        roster.EnsureNotLockedOut(now);

        var (targetBrain, acceptedHash, bundleKeys, bundleRelayHint) = await ResolveRedeemTargetAsync(roster, code, now);
        var theirs = await AcceptWithPeerAsync(roster, targetBrain, acceptedHash, bundleKeys, owner, now);
        var added = await BuildRedeemedFriendAsync(targetBrain, bundleKeys, bundleRelayHint, theirs, now);

        var latest = new FriendRoster(State);
        var signals = latest.Upsert(added);
        await Save(latest.Snapshot(), signals);
        if (added.PublicKeys is not null && KeyDirectory is { } keyDir) { await keyDir.PinForAsync(Id.Brain, targetBrain, added.PublicKeys); }
        return added;
    }

    public async Task<Friend> Accepted(string codeHash, string name, BrainPublicKeys? publicKeys = null, string? relayHint = null, string? avatarUrl = null)
    {
        var (account, brain) = await FriendRelay.Require(Caller, FriendsDefaults.TypeName, owners, ResolveFriendAccountAsync, allowVerifiedRemoteHandshake: true, logger: logger);
        if (brain == Id.Brain) { throw PersonActs.Refused(); }
        if (publicKeys is not null) { BrainPublicKeyValidation.ValidateNistP256(publicKeys); }

        var now = Clock.GetUtcNow();
        var roster = new FriendRoster(State);
        var match = roster.TryConsumeCode(codeHash, now);
        if (match is null)
        {
            using (AsFriendsModule()) { await Store(roster.Snapshot()); }
            throw PersonActs.Refused();
        }

        var myKeys = await KeySigner.GetPublicKeysAsync(Id.Brain);
        var added = new Friend(new AccountId(account), brain, !string.IsNullOrWhiteSpace(name) ? name : account, now, publicKeys,
            string.IsNullOrWhiteSpace(relayHint) ? null : relayHint.Trim(), string.IsNullOrWhiteSpace(avatarUrl) ? null : avatarUrl.Trim());
        var signals = roster.Upsert(added);
        using (AsFriendsModule())
        {
            await Save(roster.Snapshot(), signals);
            if (publicKeys is not null && KeyDirectory is { } keyDir) { await keyDir.PinForAsync(Id.Brain, brain, publicKeys); }
        }
        await ConsumeCloudCodeBestEffortAsync(match);
        return await BuildOwnCardAsync(myKeys, now);
    }

    public async Task Unfriend(AccountId friend)
    {
        await RequireOwnerAsync();
        ArgumentException.ThrowIfNullOrWhiteSpace(friend.Value);
        var roster = new FriendRoster(State);
        var (removed, signals) = roster.Remove(friend);
        if (removed is null) { return; }

        await Save(roster.Snapshot(), signals);
        if (ResourceGrants is { } grants) { await grants.RevokeAllForGranteeAsync(Id.Brain, friend); }
        try { await GetAnyBrain<IFriends>(FriendsDefaults.Id(removed.Brain.Value)).Unfriended(); }
        catch (UnauthorizedAccessException refused) { LogPeerUnfriendRefused(logger, refused, removed.Brain.Value); }
    }

    public async Task Unfriended()
    {
        var (account, brain) = await FriendRelay.Require(Caller, FriendsDefaults.TypeName, owners, ResolveFriendAccountAsync, logger: logger);
        if (brain == Id.Brain) { throw PersonActs.Refused(); }

        var target = new AccountId(account);
        using var _ = AsFriendsModule();
        var roster = new FriendRoster(State);
        var (removed, signals) = roster.Remove(target);
        if (removed is not null) { await Save(roster.Snapshot(), signals); }
        if (ResourceGrants is { } grants) { await grants.RevokeAllForGranteeAsync(Id.Brain, target); }
    }

    [Orleans.Concurrency.ReadOnly]
    public Task<Friend[]> List() { RequireSameBrain(PersonActs.Refused); return Task.FromResult(State.Friends ?? []); }

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    public Task<bool> IsFriend(AccountId account) { RequireIsFriendCaller(account); return Task.FromResult(new FriendRoster(State).IsFriend(account)); }

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    public Task<AccountId?> AccountOf(BrainId brain) { RequireSameBrain(PersonActs.Refused); return Task.FromResult(new FriendRoster(State).AccountOf(brain)); }

    public async Task<BrainPublicKeys> PublicKeys(CancellationToken ct = default) { RequireSameBrain(PersonActs.Refused); return await KeySigner.GetPublicKeysAsync(Id.Brain, ct); }

    private async Task<Code> MintCoreAsync(TimeSpan validity, bool isShortCode)
    {
        await RequireOwnerAsync();
        await KeySigner.GetPublicKeysAsync(Id.Brain);
        var now = Clock.GetUtcNow();
        var code = Code.New();
        var expires = now + validity;
        var hash = await codeBook.Bind(code, CodePurpose.Friend, Id.Brain, "", expires);

        string? cloudHash = null;
        if (RelayClient is { } relay && services.GetService<IBrainKeySigner>() is { } signer)
        {
            cloudHash = FriendCodeBundleSigner.ComputeCodeHash(code.Value);
            var bundle = await FriendCodeBundleSigner.SignAsync(cloudHash, Id.Brain, signer, expires, RelayHint);
            await relay.PublishFriendCodeAsync(bundle);
        }

        var roster = new FriendRoster(State);
        var signals = roster.RecordMinted(new PendingFriendCode(hash, expires, cloudHash, code.Value, isShortCode), now);
        await Save(roster.Snapshot(), signals);
        return code;
    }

    private async Task<(BrainId Brain, string AcceptedHash, BrainPublicKeys? BundleKeys, string? BundleRelayHint)> ResolveRedeemTargetAsync(
        FriendRoster roster, Code code, DateTimeOffset now)
    {
        if (!Code.TryParse(code.Value, out var normalized)) { throw await RecordMissAsync(roster, now); }
        var hash = await codeBook.HashOf(normalized);
        var target = await codeBook.Find(CodePurpose.Friend, hash);
        if (target is not null && target.Brain != Id.Brain) { return (target.Brain, hash, null, null); }
        if (target is null && RelayClient is { } relay)
        {
            var cloudHash = FriendCodeBundleSigner.ComputeCodeHash(normalized.Value);
            FriendCodeBundle? bundle;
            try { bundle = await relay.ResolveFriendCodeAsync(cloudHash); }
            catch (CryptographicException) { throw await RecordMissAsync(roster, now); }

            if (bundle is not null && string.Equals(bundle.CodeHash, cloudHash, StringComparison.Ordinal)
                && bundle.BrainId != Id.Brain && FriendCodeBundleSigner.Verify(bundle, now))
            {
                return (bundle.BrainId, cloudHash, bundle.ToPublicKeys(), string.IsNullOrWhiteSpace(bundle.RelayOrigin) ? null : bundle.RelayOrigin.Trim());
            }
        }
        throw await RecordMissAsync(roster, now);
    }

    private async Task<Friend> AcceptWithPeerAsync(
        FriendRoster roster, BrainId targetBrain, string acceptedHash, BrainPublicKeys? bundleKeys, string owner, DateTimeOffset now)
    {
        var (myName, myAvatar) = await ReadSelfProfileAsync(owner);
        var myKeys = await KeySigner.GetPublicKeysAsync(Id.Brain);
        using var transientScope = bundleKeys is not null && KeyDirectory is { } dir
            ? await dir.BeginTransientHandshakeKeyAsync(Id.Brain, targetBrain, bundleKeys)
            : null;
        try { return await GetAnyBrain<IFriends>(FriendsDefaults.Id(targetBrain.Value)).Accepted(acceptedHash, myName, myKeys, RelayHint, myAvatar); }
        catch (UnauthorizedAccessException) { await RecordMissAsync(roster, now); throw; }
    }

    private async Task<Friend> BuildRedeemedFriendAsync(
        BrainId targetBrain, BrainPublicKeys? bundleKeys, string? bundleRelayHint, Friend theirs, DateTimeOffset now)
    {
        if (theirs.PublicKeys is not null)
        {
            BrainPublicKeyValidation.ValidateNistP256(theirs.PublicKeys);
            if (bundleKeys is not null && !bundleKeys.Matches(theirs.PublicKeys))
            {
                throw new CryptographicException($"Accepted friend keys from '{targetBrain.Value}' did not match the signed rendezvous bundle.");
            }
        }
        var account = await owners.OwnerAccount(targetBrain);
        if (string.IsNullOrWhiteSpace(account)) { account = theirs.Account.Value; }
        if (string.IsNullOrWhiteSpace(account)) { throw PersonActs.Refused(); }

        return new Friend(
            new AccountId(account), targetBrain, !string.IsNullOrWhiteSpace(theirs.Name) ? theirs.Name : account, now,
            theirs.PublicKeys ?? bundleKeys,
            !string.IsNullOrWhiteSpace(theirs.RelayHint) ? theirs.RelayHint.Trim() : bundleRelayHint,
            string.IsNullOrWhiteSpace(theirs.AvatarUrl) ? null : theirs.AvatarUrl.Trim());
    }

    private async Task ConsumeCloudCodeBestEffortAsync(PendingFriendCode match)
    {
        await codeBook.Spend(match.Hash);
        if (match.CloudCodeHash is null || RelayClient is not { } relay) { return; }
        try { await relay.RevokeFriendCodeAsync(match.CloudCodeHash); }
        catch (Exception error) when (error is not OperationCanceledException) { LogCloudConsumeFailed(logger, error, Id.Brain.Value); }
    }

    private async Task<Friend> BuildOwnCardAsync(BrainPublicKeys myKeys, DateTimeOffset now)
    {
        var (myName, myAvatar) = await ReadSelfProfileAsync(Id.Brain.Value);
        var myAccount = await owners.OwnerAccount(Id.Brain) ?? Id.Brain.Value;
        return new Friend(new AccountId(myAccount), Id.Brain, myName, now, myKeys, RelayHint, myAvatar);
    }

    private async Task<(string Name, string? Avatar)> ReadSelfProfileAsync(string fallback)
    {
        if (!HasContract("os.profile")) { return (fallback, null); }
        using var _ = AsFriendsModule();
        var me = await Get<IProfile>(new NeuronId(Id.Brain, "os.profile", "profile")).Read();
        var name = !string.IsNullOrWhiteSpace(me.DisplayName) ? me.DisplayName : !string.IsNullOrWhiteSpace(me.Handle) ? me.Handle : fallback;
        return (name, string.IsNullOrWhiteSpace(me.AvatarUrl) ? null : me.AvatarUrl.Trim());
    }

    private async Task<Exception> RecordMissAsync(FriendRoster roster, DateTimeOffset now)
    {
        roster.RecordMiss(now);
        await Store(roster.Snapshot());
        return PersonActs.Refused();
    }

    private IDisposable? AsFriendsModule()
    {
        var edge = services.GetService<CallerAuthority>();
        return edge?.Enter(edge.Module(FriendsModule, Id.Brain));
    }

    private ValueTask<string?> ResolveFriendAccountAsync(BrainId peerBrain, CancellationToken ct)
        => ValueTask.FromResult(new FriendRoster(State).AccountOf(peerBrain)?.Value);

    private async Task<string> RequireOwnerAsync()
    {
        var (account, brain) = await PersonActs.Require(Caller, owners, logger);
        return brain == Id.Brain ? account : throw PersonActs.Refused();
    }

    private void RequireIsFriendCaller(AccountId account)
    {
        var caller = RequireCaller();
        if (IsSameBrainCaller() || caller.Via?.Brain == Id.Brain) { return; }
        if (caller.Actor is Actor.Person person && string.Equals(person.Account, account.Value, StringComparison.Ordinal)) { return; }
        throw PersonActs.Refused();
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Best-effort cloud friend-code consume after acceptance failed for brain '{Brain}'.")]
    private static partial void LogCloudConsumeFailed(ILogger logger, Exception error, string brain);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Peer brain '{PeerBrain}' refused the unfriend notice.")]
    private static partial void LogPeerUnfriendRefused(ILogger logger, Exception error, string peerBrain);
}

internal sealed class FriendsFriendCheck(INeuronProxies proxies) : IFriendCheck, IFriendPeerDirectory
{
    public Task<bool> IsFriend(BrainId owner, string account, CancellationToken ct = default)
        => proxies.Get<IFriends>(FriendsDefaults.Id(owner.Value)).IsFriend(new AccountId(account));

    public Task<AccountId?> AccountOf(BrainId owner, BrainId peerBrain, CancellationToken ct = default)
        => proxies.Get<IFriends>(FriendsDefaults.Id(owner.Value)).AccountOf(peerBrain);
}
