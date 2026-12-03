using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.Units;
using IntoChat.OS.Apps.Friends;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;

namespace IntoChat.OS.Apps.Tests.Unit.Friends;

public sealed class FriendsDmLookupFacts
{
    private static readonly BrainId OwnerBrain = new("local");
    private static readonly DateTimeOffset FixedTime = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task OpenDm_TwoFriendsWithSameDisplayName_DoNotCollide_AndMatchByParticipantIdentity()
    {
        var alex1 = new Friend(new AccountId("acct-alex-1"), new BrainId("brain-alex-1"), "Alex", FixedTime);
        var alex2 = new Friend(new AccountId("acct-alex-2"), new BrainId("brain-alex-2"), "Alex", FixedTime);
        FakeRosterNeuron.Roster = [alex1, alex2];
        FakeThreadDirectoryNeuron.Reset();
        FakeConversationNeuron.Reset();

        await using var os = TestOS.Local(o => o.DefaultBrain = OwnerBrain)
            .Register<FakeRosterNeuron>()
            .Register<FakeThreadDirectoryNeuron>()
            .Register<FakeConversationNeuron>()
            .Register(typeof(FriendsApp).Assembly)
            .Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);

        using var owner = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));
        var friends = await os.Install<FriendsApp>();
        await friends.Request("open", new FriendsOpen());
        await os.Idle();

        // Opening DM with the first "Alex" creates DM thread 1.
        await friends.Request("open-dm", new FriendsOpenDm("acct-alex-1"));
        await os.Idle();
        var dm1 = friends.App.State.FriendDmIds?["acct-alex-1"];
        Assert.False(string.IsNullOrWhiteSpace(dm1));

        // Opening DM with the second "Alex" must create a distinct DM thread 2 (never colliding on Title == "Alex").
        await friends.Request("open-dm", new FriendsOpenDm("acct-alex-2"));
        await os.Idle();
        var dm2 = friends.App.State.FriendDmIds?["acct-alex-2"];
        Assert.False(string.IsNullOrWhiteSpace(dm2));
        Assert.NotEqual(dm1, dm2);

        // Even when a fresh FriendsApp instance refreshes from IThreadDirectory (empty FriendDmIds cache),
        // participant identity resolves each "Alex" to their own distinct DM conversation.
        await using var secondOs = TestOS.Local(o => o.DefaultBrain = OwnerBrain)
            .Register<FakeRosterNeuron>()
            .Register<FakeThreadDirectoryNeuron>()
            .Register<FakeConversationNeuron>()
            .Register(typeof(FriendsApp).Assembly)
            .Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);

        using var secondOwner = secondOs.Edge.Enter(secondOs.Edge.Person("owner", "owner", OwnerBrain));
        var secondFriends = await secondOs.Install<FriendsApp>();
        await secondFriends.Request("refresh", new FriendsRefresh());
        await secondOs.Idle();

        Assert.Equal(dm1, secondFriends.App.State.FriendDmIds?["acct-alex-1"]);
        Assert.Equal(dm2, secondFriends.App.State.FriendDmIds?["acct-alex-2"]);

        await secondFriends.Request("open-dm", new FriendsOpenDm("acct-alex-1"));
        await secondOs.Idle();
        Assert.Contains(dm1!, secondFriends.App.State.ActiveDmUri!, StringComparison.Ordinal);

        await secondFriends.Request("open-dm", new FriendsOpenDm("acct-alex-2"));
        await secondOs.Idle();
        Assert.Contains(dm2!, secondFriends.App.State.ActiveDmUri!, StringComparison.Ordinal);
        Assert.Equal(2, FakeThreadDirectoryNeuron.Entries.Count);
    }

    [Neuron(FriendsDefaults.TypeName)]
    private sealed class FakeRosterNeuron : Neuron, IFriends
    {
        public static Friend[] Roster { get; set; } = [];

        public Task<Friend[]> List() => Task.FromResult(Roster);
        public Task<Code> Mint() => throw new NotSupportedException();
        public Task<Code> MintShortCode() => throw new NotSupportedException();
        public Task<Friend> Redeem(Code code) => throw new NotSupportedException();
        public Task Revoke(Code code) => throw new NotSupportedException();
        public Task Unfriend(AccountId friend) => throw new NotSupportedException();
        public Task<bool> IsFriend(AccountId account) => Task.FromResult(Roster.Any(f => f.Account == account));
        public Task<AccountId?> AccountOf(BrainId brain) => Task.FromResult<AccountId?>(Roster.FirstOrDefault(f => f.Brain == brain)?.Account);
        public Task<Friend> Accepted(string codeHash, string name, BrainPublicKeys? publicKeys = null, string? relayHint = null) => throw new NotSupportedException();
        public Task Unfriended() => Task.CompletedTask;
        public Task<GroupInvite[]> Groups() => Task.FromResult<GroupInvite[]>([]);
        public Task Invited(GroupInvite group) => Task.CompletedTask;
        public Task<BrainPublicKeys> PublicKeys(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<FriendHandleLookup> LookupHandle(string targetHandle) => throw new NotSupportedException();
        public Task<FriendRequest> SendFriendRequest(string targetHandle, string? note = null) => throw new NotSupportedException();
        public Task<FriendRequest[]> IncomingRequests() => Task.FromResult<FriendRequest[]>([]);
        public Task<FriendRequest[]> OutgoingRequests() => Task.FromResult<FriendRequest[]>([]);
        public Task<Friend> AcceptFriendRequest(string requestId) => throw new NotSupportedException();
        public Task DeclineFriendRequest(string requestId) => Task.CompletedTask;
        public Task ReceiveFriendRequest(FriendRequest request) => Task.CompletedTask;
        public Task FriendRequestAccepted(string requestId, Friend accepter) => Task.CompletedTask;
        public Task FriendRequestDeclined(string requestId) => Task.CompletedTask;
    }

    [Neuron(Threads.Type)]
    private sealed class FakeThreadDirectoryNeuron : Neuron, IThreadDirectory
    {
        public static ConcurrentDictionary<string, ThreadEntry> Entries { get; } = new(StringComparer.Ordinal);
        private static int _counter;

        public static void Reset()
        {
            Entries.Clear();
            _counter = 0;
        }

        public Task<ThreadPage> List(bool archived = false, int skip = 0, int take = Threads.MaxPage, ThreadKind? kind = null)
            => Task.FromResult(new ThreadPage([.. Entries.Values], Entries.Count));

        public Task<ThreadShelf> Shelf()
        {
            var list = Entries.Values.OrderBy(static e => e.Id, StringComparer.Ordinal).ToArray();
            return Task.FromResult(new ThreadShelf([], [], [], list, 0));
        }

        public Task<ThreadEntry?> Get(string id) => Task.FromResult(Entries.GetValueOrDefault(id));

        public Task<ThreadEntry> Create(string id, string title, ThreadTrustPosture posture = ThreadTrustPosture.OwnerTrusted, ThreadKind kind = ThreadKind.DirectAssistant)
            => throw new NotSupportedException();

        public Task<NeuronId> CreateShared(string title, ThreadKind kind = ThreadKind.SharedRoom, string? threadKey = null)
        {
            var seq = Interlocked.Increment(ref _counter);
            var id = $"dm-{seq}";
            var thread = new NeuronId(Id.Brain, IConversation.Type, $"conversations/{id}");
            Entries[id] = new ThreadEntry(id, title, FixedTime, false, Thread: thread, TrustPosture: ThreadTrustPosture.CrossBrainShared, Kind: kind, IsHost: true);
            return Task.FromResult(thread);
        }

        public Task<ThreadEntry> Open(string id) => Task.FromResult(Entries[id]);
        public Task<string?> Current() => Task.FromResult<string?>(null);
        public Task Rename(string id, string title) => Task.CompletedTask;
        public Task Archive(string id) => Task.CompletedTask;
        public Task Unarchive(string id) => Task.CompletedTask;
        public Task Touch(string id, string? firstMessage, string? latestLine = null) => Task.CompletedTask;
        public Task SetModel(string id, string? modelChoice) => Task.CompletedTask;
        public Task SetFavourite(string id, bool favourite) => Task.CompletedTask;
        public Task SetPinned(string id, bool pinned) => Task.CompletedTask;
        public Task SetFolder(string id, string? folder) => Task.CompletedTask;
        public Task MarkRead(string id, long revision) => Task.CompletedTask;
        public Task Leave(NeuronId thread) => Task.CompletedTask;
        public Task Invited(NeuronId thread, string? title = null, ThreadKind? kind = null) => Task.CompletedTask;
        public Task Changed(NeuronId thread, long revision, string? preview = null) => Task.CompletedTask;
        public Task<long> LastRevision(NeuronId thread) => Task.FromResult(0L);
        public Task InvitedToConversation(ConversationInvite invite) => Task.CompletedTask;
        public Task AdoptConversations(ConversationInvite[] invites) => Task.CompletedTask;
        public Task<ConversationInvite[]> Conversations() => Task.FromResult<ConversationInvite[]>([]);
    }

    [Neuron(IConversation.Type)]
    private sealed class FakeConversationNeuron : Neuron, IConversation
    {
        private static readonly ConcurrentDictionary<string, List<Participant>> ParticipantsByKey = new(StringComparer.Ordinal);

        public static void Reset() => ParticipantsByKey.Clear();

        private ConversationId ConvId
        {
            get
            {
                const string prefix = "conversations/";
                var raw = Id.Key.StartsWith(prefix, StringComparison.Ordinal) ? Id.Key[prefix.Length..] : Id.Key;
                return ConversationId.Parse(raw);
            }
        }

        public Task Configure(ThreadTrustPosture posture, ThreadKind kind, string? title = null, string? leadAgentId = null)
            => Task.CompletedTask;

        public Task Invite(AccountId friend, BrainId? friendBrain = null, Role role = Role.Editor)
        {
            var list = ParticipantsByKey.GetOrAdd(Id.Key, static _ => []);
            lock (list)
            {
                list.Add(new Participant.Human(friend));
            }
            return Task.CompletedTask;
        }

        public Task<ConversationView> Read(long? sinceRevision = null)
        {
            var list = ParticipantsByKey.TryGetValue(Id.Key, out var existing) ? existing.ToArray() : [];
            return Task.FromResult(new ConversationView(ConvId, 1, list, [], null, [], false, []));
        }

        public Task<ConversationState> State(CancellationToken ct = default)
        {
            var list = ParticipantsByKey.TryGetValue(Id.Key, out var existing) ? existing.ToArray() : [];
            return Task.FromResult(new ConversationState(ConvId, 1, list, [], null, [], false, []));
        }

        public Task<string?> Say(string text, IntoChat.OS.Modules.AI.Models.ModelId? model = null, AttachmentRef[]? attachments = null, string? messageId = null, EntryId? replyTo = null)
            => Task.FromResult<string?>(null);
        public Task Stop() => Task.CompletedTask;
        public Task<string> Regenerate(EntryId reply) => Task.FromResult(string.Empty);
        public Task<ConversationEntry> PostUserMessage(string text, AttachmentRef[]? attachments = null, string? clientMessageId = null, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<ReplyHandle> BeginReply(string agentHandle, string? inReplyToId = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task StreamDelta(string replyId, string textDelta, CancellationToken ct = default) => Task.CompletedTask;
        public Task CompleteReply(string replyId, UiCardPayload[]? cards = null, string? singleTool = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task<ConversationEntry> PostReply(string agentHandle, string text, UiCardPayload[]? cards = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task Rename(string title, CancellationToken ct = default) => Task.CompletedTask;
        public Task Archive(bool archived = true, CancellationToken ct = default) => Task.CompletedTask;
        public Task Seat(string agentId, IntoChat.OS.Modules.AI.Agents.AgentDefinition definition) => Task.CompletedTask;
        public Task Pin(string screenType, string screenKey = "default") => Task.CompletedTask;
        public Task<PublishedView> Act(string screenType, string screenKey, DigitalBrain.UI.Command command) => throw new NotSupportedException();
        public Task Here() => Task.CompletedTask;
        public Task Leave() => Task.CompletedTask;
        public Task React(EntryId target, string emoji, bool remove = false) => Task.CompletedTask;
        public Task Edit(EntryId target, string text) => Task.CompletedTask;
        public Task Delete(EntryId target) => Task.CompletedTask;
        public Task Post(string text, string id, Visibility visibility = Visibility.Everyone, string? runId = null) => Task.CompletedTask;
        public Task Voiced(string heard, string reply, IntoChat.OS.Modules.AI.Models.ModelId model, string id) => Task.CompletedTask;
    }
}
