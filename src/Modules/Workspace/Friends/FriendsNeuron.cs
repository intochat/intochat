using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.State;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Codes;
using IntoChat.OS.Modules.Identity.Contracts.Handles;
using IntoChat.OS.Modules.Identity.Contracts.Keys;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Apps;

[ExportableState]
internal sealed class FriendsRecord
{
    public PendingFriendCode[] Pending { get; set; } = [];
    public int Refused { get; set; }
    public Friend[]? Friends { get; set; }
    public int Misses { get; set; }
    public DateTimeOffset MissesSince { get; set; }

    // Preserved for backwards-compatible JSON deserialization of older brains.
    public GroupInvite[] Groups { get; set; } = [];
    public byte[]? SigningKeyPkcs8 { get; set; }
    public byte[]? ExchangeKeyPkcs8 { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FriendRequest[]? IncomingRequests { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FriendRequest[]? OutgoingRequests { get; set; }
}

// Local HMAC hash plus optional SHA-256 cloud rendezvous hash and display code for active owner invites.
internal sealed record PendingFriendCode(
    string Hash,
    DateTimeOffset ExpiresAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CloudCodeHash = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Code = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsShortCode = false);

// Single durable aggregate root for a brain's friend roster, at "{brain}/friends" (stored neuron type "friends.links").
[Neuron(FriendsDefaults.TypeName)]
internal sealed class FriendsNeuron(IServiceProvider services) : Neuron<FriendsRecord>, IFriends
{
    static FriendsNeuron()
    {
        RuntimeProtocol.Register(FriendsJson.Default);
    }

    private IBrainOwners Owners => services.GetRequiredService<IBrainOwners>();
    private ICodeBook Book => services.GetRequiredService<ICodeBook>();
    private IProfile Profile => Get<IProfile>(new NeuronId(Id.Brain, "os.profile", "profile"));
    private IBrainKeys Keys => Context.Get<IBrainKeys>(IBrainKeys.Id(Id.Brain));
    private IThreadDirectory Rooms => Context.Get<IThreadDirectory>(new NeuronId(Id.Brain, Threads.Type, IThreadDirectory.DefaultKey));
    private bool ProfileHosted => Context.ClassOf("os.profile") is not null;
    private bool RoomsHosted => Context.ClassOf(Threads.Type) is not null;

    public async Task<Code> Mint()
    {
        await Owner();
        return await FriendsCommandService.MintAsync(Host(), Code.Validity, isShortCode: false);
    }

    public async Task<Code> MintShortCode()
    {
        await Owner();
        return await FriendsCommandService.MintAsync(Host(), FriendsDomain.ShortCodeValidity, isShortCode: true);
    }

    public async Task Revoke(Code code)
    {
        await Owner();
        await FriendsCommandService.RevokeAsync(Host(), code);
    }

    public async Task<Friend> Redeem(Code code)
    {
        var owner = await Owner();
        return await FriendsCommandService.RedeemAsync(Host(), owner, code);
    }

    public async Task Unfriend(AccountId friend)
    {
        await Owner();
        await FriendsCommandService.UnfriendAsync(Host(), friend);
    }

    public Task<Friend[]> List()
    {
        RequireSameBrain(PersonActs.Refused);
        return Task.FromResult(State.Friends ?? []);
    }

    public Task<bool> IsFriend(AccountId account)
    {
        RequireIsFriendCaller(account);
        return Task.FromResult((State.Friends ?? []).Any(friend => friend.Account == account));
    }

    [ReadOnlyCall]
    public Task<AccountId?> AccountOf(BrainId brain)
    {
        RequireSameBrain(PersonActs.Refused);
        return Task.FromResult((State.Friends ?? []).FirstOrDefault(friend => friend.Brain == brain)?.Account);
    }

    public Task<Friend> Accepted(string codeHash, string name, BrainPublicKeys? publicKeys = null, string? relayHint = null, string? avatarUrl = null)
        => FriendsCommandService.AcceptedAsync(Host(), Context.Caller, codeHash, name, publicKeys, relayHint, avatarUrl);

    public Task Unfriended()
        => FriendsCommandService.UnfriendedAsync(Host(), Context.Caller);

    public async Task<GroupInvite[]> Groups()
    {
        RequireSameBrain(PersonActs.Refused);
        if (!RoomsHosted)
        {
            return State.Groups;
        }

        using var module = FriendsModuleAuthority.AsFriendsModule(services, Id.Brain);
        var kept = await Rooms.Conversations();
        return [.. kept.Select(static invite => new GroupInvite(invite.Brain, invite.Conversation, invite.Title, invite.By))];
    }

    public async Task Invited(GroupInvite group)
    {
        ArgumentNullException.ThrowIfNull(group);
        var (account, brain) = await FriendRelay.Require(
            Context.Caller,
            IConversation.Type,
            Owners,
            ResolveFriendAccountAsync,
            logger: GetLogger());
        if (brain == Id.Brain || group.Brain != brain || !string.Equals(group.By.Value, account, StringComparison.Ordinal))
        {
            throw FriendRelay.Refused();
        }

        var inviter = new AccountId(account);
        if (!(State.Friends ?? []).Any(friend => friend.Account == inviter))
        {
            throw FriendRelay.Refused();
        }

        if (!RoomsHosted)
        {
            var others = State.Groups.Where(existing => existing.Brain != group.Brain || existing.Conversation != group.Conversation);
            await Store(FriendsDomain.With(State, groups: [.. others, group]));
            return;
        }

        using var module = FriendsModuleAuthority.AsFriendsModule(services, Id.Brain);
        await Rooms.InvitedToConversation(new ConversationInvite(group.Brain, group.Conversation, group.Title, group.By));
    }

    [ReadOnlyCall]
    public async Task<BrainPublicKeys> PublicKeys(CancellationToken ct = default)
    {
        _ = ct;
        RequireSameBrain(PersonActs.Refused);
        return await EnsurePublicKeysAsync();
    }

    [ReadOnlyCall, Interleaves]
    public Task<FriendsDirectoryDto> GetDirectory(CancellationToken ct = default)
    {
        RequireSameBrain(PersonActs.Refused);
        return FriendsQueryService.BuildDirectoryAsync(
            Id.Brain,
            State,
            Context.Time.GetUtcNow(),
            ReadOptionalProfileAsync,
            ListDirectThreadsAsync,
            GetLogger(),
            ct);
    }

    [ReadOnlyCall, Interleaves]
    public Task<FriendHandleLookup> LookupHandle(string targetHandle)
    {
        RequireSameBrain(PersonActs.Refused);
        return FriendsQueryService.LookupHandleAsync(
            Id.Brain,
            State,
            targetHandle,
            ResolveHandleBrainAsync,
            ReadOptionalProfileAsync,
            GetLogger());
    }

    public async Task<FriendRequest> SendFriendRequest(string targetHandle, string? note = null)
    {
        var owner = await Owner();
        return await FriendsCommandService.SendFriendRequestAsync(Host(), owner, targetHandle, note);
    }

    public Task ReceiveFriendRequest(FriendRequest request)
        => FriendsCommandService.ReceiveFriendRequestAsync(Host(), Context.Caller, request);

    public async Task<Friend> AcceptFriendRequest(string requestId)
    {
        var owner = await Owner();
        return await FriendsCommandService.AcceptFriendRequestAsync(Host(), owner, requestId);
    }

    public Task FriendRequestAccepted(string requestId, Friend accepter)
        => FriendsCommandService.FriendRequestAcceptedAsync(Host(), Context.Caller, requestId, accepter);

    public async Task DeclineFriendRequest(string requestId)
    {
        await Owner();
        await FriendsCommandService.DeclineFriendRequestAsync(Host(), requestId);
    }

    public Task FriendRequestDeclined(string requestId)
        => FriendsCommandService.FriendRequestDeclinedAsync(Host(), Context.Caller, requestId);

    public async Task CancelFriendRequest(string requestId, CancellationToken ct = default)
    {
        await Owner();
        await FriendsCommandService.CancelFriendRequestAsync(Host(), requestId, ct);
    }

    [ReadOnlyCall, Interleaves]
    public Task<FriendRequest[]> IncomingRequests()
    {
        RequireSameBrain(PersonActs.Refused);
        return Task.FromResult(State.IncomingRequests ?? []);
    }

    [ReadOnlyCall, Interleaves]
    public Task<FriendRequest[]> OutgoingRequests()
    {
        RequireSameBrain(PersonActs.Refused);
        return Task.FromResult(State.OutgoingRequests ?? []);
    }

    private FriendsCommandHost Host() => new(
        OwnBrain: Id.Brain,
        Services: services,
        Owners: Owners,
        Book: Book,
        Offers: Context.Offers,
        GetState: () => State,
        UtcNow: Context.Time.GetUtcNow,
        StoreAsync: Store,
        SaveAsync: Save,
        ReadProfileAsync: ReadProfileOrDefaultAsync,
        EnsurePublicKeysAsync: EnsurePublicKeysAsync,
        OfferedPeerFriends: targetBrain => Context.Get<IFriends>(new BindingTarget.Offered(targetBrain, FriendsDefaults.Id(targetBrain.Value))),
        ResolveHandleBrainAsync: ResolveHandleBrainAsync,
        ResolveFriendAccountAsync: ResolveFriendAccountAsync,
        Logger: GetLogger());

    private async Task<BrainPublicKeys> EnsurePublicKeysAsync()
    {
        using var module = FriendsModuleAuthority.AsFriendsModule(services, Id.Brain);
        return await Keys.Ensure();
    }

    private async Task<ProfileState> ReadProfileOrDefaultAsync()
        => await ReadOptionalProfileAsync() ?? new ProfileState();

    private async Task<ProfileState?> ReadOptionalProfileAsync()
    {
        if (!ProfileHosted)
        {
            return null;
        }

        using var module = FriendsModuleAuthority.AsFriendsModule(services, Id.Brain);
        return await Profile.Read();
    }

    private async Task<ThreadEntry[]> ListDirectThreadsAsync()
    {
        if (!RoomsHosted)
        {
            return [];
        }

        using var module = FriendsModuleAuthority.AsFriendsModule(services, Id.Brain);
        var page = await Rooms.List(archived: false, skip: 0, take: Threads.MaxPage, kind: ThreadKind.DirectPerson);
        return page.Entries;
    }

    private async Task<string?> ResolveHandleBrainAsync(string normalizedHandle)
    {
        if (Context.ClassOf(IHandleDirectory.TypeName) is null)
        {
            return null;
        }

        return await Brain.Get<IHandleDirectory>(IHandleDirectory.IdOf(normalizedHandle)).Resolve();
    }

    private ValueTask<string?> ResolveFriendAccountAsync(BrainId peerBrain, CancellationToken ct)
    {
        _ = ct;
        var match = (State.Friends ?? []).FirstOrDefault(friend => friend.Brain == peerBrain);
        return ValueTask.FromResult(match?.Account.Value);
    }

    private async Task<string> Owner()
    {
        var (account, brain) = await PersonActs.Require(Context.Caller, Owners, GetLogger());
        return brain == Id.Brain ? account : throw PersonActs.Refused();
    }

    private void RequireIsFriendCaller(AccountId account)
    {
        var caller = RequireCaller();
        if (IsSameBrainCaller() || caller.Via?.Brain == Id.Brain)
        {
            return;
        }

        if (caller.Actor is Actor.Person person && string.Equals(person.Account, account.Value, StringComparison.Ordinal))
        {
            return;
        }

        throw PersonActs.Refused();
    }
}

internal sealed class FriendsFriendCheck(INeuronProxies proxies) : IFriendCheck, IFriendPeerDirectory
{
    public Task<bool> IsFriend(BrainId owner, string account, CancellationToken ct = default)
        => proxies.Get<IFriends>(FriendsDefaults.Id(owner.Value)).IsFriend(new AccountId(account));

    public Task<AccountId?> AccountOf(BrainId owner, BrainId peerBrain, CancellationToken ct = default)
        => proxies.Get<IFriends>(FriendsDefaults.Id(owner.Value)).AccountOf(peerBrain);
}
