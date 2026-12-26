using System.Security.Cryptography;
using System.Text.Json.Serialization;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Neurons;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Software.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Shell;
using IntoChat.Software.Marketplace.Runtime.Workspace.Apps;
using IntoChat.Software.Marketplace.Runtime.Workspace.Friends;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Friends;

[GenerateSerializer, Alias("friends.record")]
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
    IBrainOwners owners,
    ICodeBook codeBook,
    ILogger<FriendsNeuron> logger,
    FriendsRuntimePorts? ports = null) : Neuron<FriendsRecord>(state), IFriendsGrain
{
    private const string FriendsModule = "apps.friends";

    static FriendsNeuron() => RuntimeProtocol.Register(FriendsJson.Default);

    private IBrainKeySigner KeySigner => ports?.KeySigner ?? throw new InvalidOperationException("No IBrainKeySigner is registered.");
    private IBrainKeyDirectory? KeyDirectory => ports?.KeyDirectory;
    private IResourceGrantStore? ResourceGrants => ports?.ResourceGrants;
    private IBrainRelayClient? RelayClient => ports?.RelayProvider?.TryGetClient() ?? ports?.RelayClient;
    private string? RelayHint => ports?.RelayProvider?.RelayBaseUri?.GetLeftPart(UriPartial.Authority);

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
        var (account, brain) = await FriendRelay.Require(this.Caller, FriendsDefaults.TypeName, owners, ResolveFriendAccountAsync, allowVerifiedRemoteHandshake: true, logger: logger);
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
        try { await ResolveAnyBrain<IFriends>(FriendsDefaults.Id(removed.Brain.Value)).Unfriended(); }
        catch (UnauthorizedAccessException refused) { LogPeerUnfriendRefused(logger, refused, removed.Brain.Value); }
    }

    private T ResolveAnyBrain<T>(NeuronId id) where T : class
        => ContractGrainBridge.TryResolve(Services, typeof(T), id, out var resolved) && resolved is T typed
            ? typed
            : Services.GetRequiredService<INeuronProxies>().Get<T>(id);

    public async Task Unfriended()
    {
        var (account, brain) = await FriendRelay.Require(this.Caller, FriendsDefaults.TypeName, owners, ResolveFriendAccountAsync, logger: logger);
        if (brain == Id.Brain) { throw PersonActs.Refused(); }

        var target = new AccountId(account);
        using var _ = AsFriendsModule();
        var roster = new FriendRoster(State);
        var (removed, signals) = roster.Remove(target);
        if (removed is not null) { await Save(roster.Snapshot(), signals); }
        if (ResourceGrants is { } grants) { await grants.RevokeAllForGranteeAsync(Id.Brain, target); }
    }

    [Orleans.Concurrency.ReadOnly]
    public Task<Friend[]> List() { this.RequireSameBrain(PersonActs.Refused); return Task.FromResult(State.Friends ?? []); }

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    public Task<bool> IsFriend(AccountId account) { RequireIsFriendCaller(account); return Task.FromResult(new FriendRoster(State).IsFriend(account)); }

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    public Task<AccountId?> AccountOf(BrainId brain) { this.RequireSameBrain(PersonActs.Refused); return Task.FromResult(new FriendRoster(State).AccountOf(brain)); }

    public async Task<BrainPublicKeys> PublicKeys(CancellationToken ct = default) { this.RequireSameBrain(PersonActs.Refused); return await KeySigner.GetPublicKeysAsync(Id.Brain, ct); }

    private async Task<Code> MintCoreAsync(TimeSpan validity, bool isShortCode)
    {
        await RequireOwnerAsync();
        await KeySigner.GetPublicKeysAsync(Id.Brain);
        var now = Clock.GetUtcNow();
        var code = Code.New();
        var expires = now + validity;
        var hash = await codeBook.Bind(code, CodePurpose.Friend, Id.Brain, "", expires);

        string? cloudHash = null;
        if (RelayClient is { } relay && ports?.KeySigner is { } signer)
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

    private async Task<Exception> RecordMissAsync(FriendRoster roster, DateTimeOffset now)
    {
        roster.RecordMiss(now);
        await Store(roster.Snapshot());
        return PersonActs.Refused();
    }

    private IDisposable? AsFriendsModule()
    {
        var edge = ports?.CallerAuthority;
        return edge?.Enter(edge.Module(FriendsModule, Id.Brain));
    }

    private ValueTask<string?> ResolveFriendAccountAsync(BrainId peerBrain, CancellationToken ct)
    {
        _ = ct;
        return ValueTask.FromResult(new FriendRoster(State).AccountOf(peerBrain)?.Value);
    }

    private async Task<string> RequireOwnerAsync()
    {
        var (account, brain) = await PersonActs.Require(this.Caller, owners, logger);
        return brain == Id.Brain ? account : throw PersonActs.Refused();
    }

    private void RequireIsFriendCaller(AccountId account)
    {
        var caller = this.RequireCaller();
        if (this.IsSameBrainCaller() || caller.Via?.Brain == Id.Brain) { return; }
        if (caller.Actor is Actor.Person person && string.Equals(person.Account, account.Value, StringComparison.Ordinal)) { return; }
        throw PersonActs.Refused();
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Best-effort cloud friend-code consume after acceptance failed for brain '{Brain}'.")]
    private static partial void LogCloudConsumeFailed(ILogger logger, Exception error, string brain);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Peer brain '{PeerBrain}' refused the unfriend notice.")]
    private static partial void LogPeerUnfriendRefused(ILogger logger, Exception error, string peerBrain);
}
