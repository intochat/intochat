using System.Text.Json;
using IntoChat.Capabilities.Identity;
using IntoChat.Chat;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.Apps;
using IntoChat.Software.IntoChat.Chat;
using IntoChat.Testing;
using IntoChat.Tests.Support.Fakes;
using IntoChat.UI;
using Reqnroll;
using Xunit;

namespace IntoChat.Tests.Integration.Features.Chat;

[Binding]
public sealed class FlagshipChatSteps : IAsyncDisposable
{
    private TestHost? _os;
    private readonly Dictionary<string, string> _threadsByTitle = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, NeuronId> _sharedNeuronsByTitle = new(StringComparer.OrdinalIgnoreCase);
    private string? _activeThreadId;
    private EntryId? _lastSentEntryId;
    private ReplyHandle? _activeReplyHandle;

    private TestHost Os => _os ?? throw new InvalidOperationException("TestHost has not been booted.");

    private static BrainId BrainOf(string handle) => new(handle.Trim().ToLowerInvariant());

    [Given(@"""(.*)"" boots flagship ChatSoftware")]
    public Task GivenUserBootsFlagshipChatSoftware(string user)
    {
        var brain = BrainOf(user);
        _os = TestHost.Local(o => o.DefaultBrain = brain)
            .WithSoftware<ChatPackage>();
        return Task.CompletedTask;
    }

    [Given(@"""(.*)"" and ""(.*)"" boot flagship ChatSoftware and pair as friends")]
    public async Task GivenTwoUsersBootChatSoftwareAndPairAsFriends(string userA, string userB)
    {
        var brainA = BrainOf(userA);
        var brainB = BrainOf(userB);
        _os = TestHost.Local(o => o.DefaultBrain = brainA)
            .WithSoftware<ChatPackage>()
            .Register<FriendsNeuron>()
            .WithFakes(f => f.Friends());

        Code code;
        using (Os.Edge.Enter(Os.Edge.RelayedPerson(brainA.Value, brainA.Value, brainA, new NeuronId(brainA, "settings", "default"))))
        {
            code = await Os.ForBrain(brainA).Get<IFriends>(FriendsDefaults.Id(brainA.Value)).Mint();
        }

        using (Os.Edge.Enter(Os.Edge.RelayedPerson(brainB.Value, brainB.Value, brainB, new NeuronId(brainB, "settings", "default"))))
        {
            _ = await Os.ForBrain(brainB).Get<IFriends>(FriendsDefaults.Id(brainB.Value)).Redeem(code);
        }
    }

    [When(@"""(.*)"" creates a chat session titled ""(.*)""")]
    public async Task WhenUserCreatesAChatSessionTitled(string user, string title)
    {
        var brain = BrainOf(user);
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(brain.Value, brain.Value, brain));
        var created = await ChatRuntimeDispatcher.AskNeuronAsync<ChatThreadResult>(
            Os.Services,
            ChatDefaults.ShelfId(brain),
            new CreateChatSession(title));
        _threadsByTitle[title] = created.Thread.Id;
        _activeThreadId = created.Thread.Id;
    }

    [When(@"""(.*)"" sends ""(.*)"" in thread ""(.*)""")]
    public async Task WhenUserSendsMessageInThread(string user, string text, string title)
    {
        var brain = BrainOf(user);
        var threadId = ResolveThreadId(title);
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(brain.Value, brain.Value, brain));
        var sent = await ChatRuntimeDispatcher.AskNeuronAsync<ChatMessageSent>(
            Os.Services,
            ChatDefaults.ShelfId(brain),
            new SendChatMessage(threadId, text));
        _activeThreadId = threadId;
        _lastSentEntryId = sent.EntryId;
    }

    [Then(@"ChatSoftware emits AgentTurnRequested for ""(.*)"" with message ""(.*)""")]
    public void ThenChatSoftwareEmitsAgentTurnRequested(string agent, string expectedText)
    {
        var signals = Os.Journal(Os.Options.DefaultBrain).Signals<AgentTurnRequested>();
        var match = Assert.Single(signals, s => s.UserMessage == expectedText);
        Assert.Equal(agent, match.AgentHandle);
    }

    [When(@"agent ""(.*)"" streams chunks ""(.*)"" and completes the reply")]
    public async Task WhenAgentStreamsChunksAndCompletesReply(string agent, string pipeSeparatedChunks)
    {
        var brain = Os.Options.DefaultBrain;
        var threadId = _activeThreadId ?? throw new InvalidOperationException("No active thread.");
        var convId = ChatDefaults.ThreadId(brain, threadId);
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(brain.Value, brain.Value, brain));

        var started = await ChatRuntimeDispatcher.AskNeuronAsync<ChatReplyStarted>(
            Os.Services,
            convId,
            new BeginChatReply(convId.Key, agent, _lastSentEntryId?.Value));
        foreach (var raw in pipeSeparatedChunks.Split('|'))
        {
            var chunk = raw.Trim();
            var piece = chunk.EndsWith(' ') ? chunk : chunk + " ";
            _ = await ChatRuntimeDispatcher.DispatchAsync(
                Os.Services,
                convId,
                new StreamChatDelta(convId.Key, started.Handle.ReplyId, piece));
        }

        _ = await ChatRuntimeDispatcher.DispatchAsync(
            Os.Services,
            convId,
            new CompleteChatReply(convId.Key, started.Handle.ReplyId));
    }

    [When(@"agent ""(.*)"" begins a reply and streams ""(.*)""")]
    public async Task WhenAgentBeginsReplyAndStreams(string agent, string partialChunk)
    {
        var brain = Os.Options.DefaultBrain;
        var threadId = _activeThreadId ?? throw new InvalidOperationException("No active thread.");
        var convId = ChatDefaults.ThreadId(brain, threadId);
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(brain.Value, brain.Value, brain));

        var started = await ChatRuntimeDispatcher.AskNeuronAsync<ChatReplyStarted>(
            Os.Services,
            convId,
            new BeginChatReply(convId.Key, agent, _lastSentEntryId?.Value));
        _activeReplyHandle = started.Handle;
        _ = await ChatRuntimeDispatcher.DispatchAsync(
            Os.Services,
            convId,
            new StreamChatDelta(convId.Key, started.Handle.ReplyId, partialChunk));
    }

    [When(@"""(.*)"" stops the active turn in thread ""(.*)""")]
    public async Task WhenUserStopsActiveTurn(string user, string title)
    {
        var brain = BrainOf(user);
        var threadId = ResolveThreadId(title);
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(brain.Value, brain.Value, brain));
        _ = await ChatRuntimeDispatcher.DispatchAsync(
            Os.Services,
            ChatDefaults.ShelfId(brain),
            new StopChatTurn(threadId));
    }

    [Then(@"thread ""(.*)"" has no active run")]
    public async Task ThenThreadHasNoActiveRun(string title)
    {
        var brain = Os.Options.DefaultBrain;
        var convId = ChatDefaults.ThreadId(brain, ResolveThreadId(title));
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(brain.Value, brain.Value, brain));
        var snap = await ChatRuntimeDispatcher.AskNeuronAsync<ChatConversationSnapshot>(
            Os.Services,
            convId,
            new ReadChatConversation(convId.Key));
        Assert.Null(snap.View.Active);
        if (_activeReplyHandle is { } handle)
        {
            Assert.Contains(Os.Journal(brain).Signals<AgentTurnCancelled>(), c => c.RunId == handle.ReplyId);
        }
    }

    [Then(@"thread ""(.*)"" contains (\d+) messages")]
    public async Task ThenThreadContainsMessageCount(string title, int expectedCount)
    {
        var brain = Os.Options.DefaultBrain;
        var threadId = ResolveThreadId(title);
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(brain.Value, brain.Value, brain));
        var snap = await ChatRuntimeDispatcher.AskNeuronAsync<ChatThreadSnapshot>(
            Os.Services,
            ChatDefaults.ShelfId(brain),
            new ReadChatThread(threadId));
        Assert.Equal(expectedCount, snap.Page.Messages.Length);
    }

    [Then(@"message (\d+) in thread ""(.*)"" says ""(.*)""")]
    public async Task ThenMessageInThreadSays(int oneBasedIndex, string title, string expectedText)
    {
        var brain = Os.Options.DefaultBrain;
        var threadId = ResolveThreadId(title);
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(brain.Value, brain.Value, brain));
        var snap = await ChatRuntimeDispatcher.AskNeuronAsync<ChatThreadSnapshot>(
            Os.Services,
            ChatDefaults.ShelfId(brain),
            new ReadChatThread(threadId));
        Assert.Equal(expectedText.Trim(), snap.Page.Messages[oneBasedIndex - 1].Text.Trim());
    }

    [Then(@"""(.*)"" opens declarative ChatScreen and sees ""(.*)""")]
    public async Task ThenUserOpensDeclarativeChatScreenAndSees(string user, string expectedSnippet)
    {
        var brain = BrainOf(user);
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(brain.Value, brain.Value, brain));
        var screen = Os.ForBrain(brain).Get<IScreen>(new NeuronId(brain, "app.chat", "default"));
        _ = await screen.Open();
        if (_activeThreadId is not null)
        {
            await screen.Request(
                "chat.screen.open",
                JsonSerializer.SerializeToElement(new ChatScreenOpen(_activeThreadId), ChatJsonContext.Default.ChatScreenOpen));
        }

        var view = await screen.Read();
        Assert.NotNull(view);
        Assert.Contains(expectedSnippet, view!.View.GetRawText(), StringComparison.Ordinal);
    }

    [When(@"""(.*)"" reacts with ""(.*)"" to message (\d+) in thread ""(.*)""")]
    public async Task WhenUserReactsToMessage(string user, string emoji, int oneBasedIndex, string title)
    {
        var brain = BrainOf(user);
        var threadId = ResolveThreadId(title);
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(brain.Value, brain.Value, brain));
        var page = (await ChatRuntimeDispatcher.AskNeuronAsync<ChatThreadSnapshot>(
            Os.Services,
            ChatDefaults.ShelfId(brain),
            new ReadChatThread(threadId))).Page;
        var entryId = page.Messages[oneBasedIndex - 1].EntryId;
        _ = await ChatRuntimeDispatcher.DispatchAsync(
            Os.Services,
            ChatDefaults.ShelfId(brain),
            new ReactChatMessage(threadId, entryId, emoji));
    }

    [When(@"""(.*)"" renames thread ""(.*)"" to ""(.*)"" and pins it")]
    public async Task WhenUserRenamesThreadAndPinsIt(string user, string oldTitle, string newTitle)
    {
        var brain = BrainOf(user);
        var threadId = ResolveThreadId(oldTitle);
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(brain.Value, brain.Value, brain));
        _ = await ChatRuntimeDispatcher.DispatchAsync(
            Os.Services,
            ChatDefaults.ShelfId(brain),
            new ManageChatThread(threadId, ChatThreadAction.Rename, Value: newTitle));
        _ = await ChatRuntimeDispatcher.DispatchAsync(
            Os.Services,
            ChatDefaults.ShelfId(brain),
            new ManageChatThread(threadId, ChatThreadAction.SetPinned, Flag: true));
        _threadsByTitle[newTitle] = threadId;
    }

    [When(@"""(.*)"" archives thread ""(.*)""")]
    public async Task WhenUserArchivesThread(string user, string title)
    {
        var brain = BrainOf(user);
        var threadId = ResolveThreadId(title);
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(brain.Value, brain.Value, brain));
        _ = await ChatRuntimeDispatcher.DispatchAsync(
            Os.Services,
            ChatDefaults.ShelfId(brain),
            new ManageChatThread(threadId, ChatThreadAction.Archive));
    }

    [Then(@"active shelf for ""(.*)"" does not list ""(.*)""")]
    public async Task ThenActiveShelfDoesNotList(string user, string title)
    {
        var brain = BrainOf(user);
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(brain.Value, brain.Value, brain));
        var shelf = (await ChatRuntimeDispatcher.AskNeuronAsync<ChatShelfSnapshot>(
            Os.Services,
            ChatDefaults.ShelfId(brain),
            new ReadChatShelf(IncludeArchived: false))).Shelf;
        Assert.DoesNotContain(shelf.Today.Concat(shelf.Pinned), s => s.Title == title);
    }

    [Then(@"archived shelf for ""(.*)"" lists pinned thread ""(.*)""")]
    public async Task ThenArchivedShelfListsPinnedThread(string user, string title)
    {
        var brain = BrainOf(user);
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(brain.Value, brain.Value, brain));
        var shelf = (await ChatRuntimeDispatcher.AskNeuronAsync<ChatShelfSnapshot>(
            Os.Services,
            ChatDefaults.ShelfId(brain),
            new ReadChatShelf(IncludeArchived: true))).Shelf;
        var archived = Assert.Single(shelf.Archived, s => s.Title == title);
        Assert.True(archived.IsPinned);
    }

    [When(@"""(.*)"" opens a direct message with ""(.*)"" and sends ""(.*)""")]
    public async Task WhenUserOpensDmAndSends(string sender, string recipient, string text)
    {
        var senderBrain = BrainOf(sender);
        var recipientAccount = new AccountId(BrainOf(recipient).Value);
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(senderBrain.Value, senderBrain.Value, senderBrain));
        var dm = (await ChatRuntimeDispatcher.AskNeuronAsync<ChatThreadResult>(
            Os.Services,
            ChatDefaults.ShelfId(senderBrain),
            new CreateChatDm(recipientAccount))).Thread;
        _sharedNeuronsByTitle["__dm__"] = ChatDefaults.ThreadId(senderBrain, dm.Id);
        _ = await ChatRuntimeDispatcher.AskNeuronAsync<ChatMessageSent>(
            Os.Services,
            ChatDefaults.ShelfId(senderBrain),
            new SendChatMessage(dm.Id, text, AutoSeatAssistant: false, StartTurn: false));
    }

    [Then(@"""(.*)"" can read ""(.*)"" from the shared DM")]
    public async Task ThenPeerCanReadFromSharedDm(string peer, string expectedMessage)
    {
        var peerBrain = BrainOf(peer);
        var dmNeuron = _sharedNeuronsByTitle["__dm__"];
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(peerBrain.Value, peerBrain.Value, peerBrain));
        var view = (await ChatRuntimeDispatcher.AskNeuronAsync<ChatConversationSnapshot>(
            Os.Services,
            dmNeuron,
            new ReadChatConversation(dmNeuron.Key))).View;
        Assert.Contains(view.Entries.OfType<Said>(), s => s.Text == expectedMessage);
    }

    [When(@"""(.*)"" creates a shared room ""(.*)"" with ""(.*)""")]
    public async Task WhenUserCreatesSharedRoomWithFriend(string host, string roomTitle, string friend)
    {
        var hostBrain = BrainOf(host);
        var friendAccount = new AccountId(BrainOf(friend).Value);
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(hostBrain.Value, hostBrain.Value, hostBrain));
        var room = (await ChatRuntimeDispatcher.AskNeuronAsync<ChatThreadResult>(
            Os.Services,
            ChatDefaults.ShelfId(hostBrain),
            new CreateChatRoom(roomTitle, [friendAccount], IncludeAssistant: false))).Thread;
        _threadsByTitle[roomTitle] = room.Id;
        _sharedNeuronsByTitle[roomTitle] = ChatDefaults.ThreadId(hostBrain, room.Id);
    }

    [When(@"""(.*)"" posts ""(.*)"" into ""(.*)""'s room ""(.*)""")]
    public async Task WhenPeerPostsIntoRoom(string peer, string text, string host, string roomTitle)
    {
        _ = host;
        var peerBrain = BrainOf(peer);
        var roomNeuron = _sharedNeuronsByTitle[roomTitle];
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(peerBrain.Value, peerBrain.Value, peerBrain));
        _ = await ChatRuntimeDispatcher.AskNeuronAsync<ChatMessageSent>(
            Os.Services,
            roomNeuron,
            new SendChatMessage(roomNeuron.Key, text, AutoSeatAssistant: false, StartTurn: false));
    }

    [Then(@"thread ""(.*)"" for ""(.*)"" contains (\d+) message saying ""(.*)""")]
    public async Task ThenThreadForHostContainsMessageSaying(string roomTitle, string host, int count, string expectedText)
    {
        var hostBrain = BrainOf(host);
        var threadId = ResolveThreadId(roomTitle);
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(hostBrain.Value, hostBrain.Value, hostBrain));
        var page = (await ChatRuntimeDispatcher.AskNeuronAsync<ChatThreadSnapshot>(
            Os.Services,
            ChatDefaults.ShelfId(hostBrain),
            new ReadChatThread(threadId))).Page;
        Assert.Equal(count, page.Messages.Length);
        Assert.Contains(page.Messages, m => m.Text == expectedText);
    }

    [Then(@"uninvited ""(.*)"" is denied access to ""(.*)""'s room ""(.*)""")]
    public async Task ThenUninvitedUserIsDeniedAccess(string intruder, string host, string roomTitle)
    {
        _ = host;
        var intruderBrain = BrainOf(intruder);
        var roomNeuron = _sharedNeuronsByTitle[roomTitle];
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(intruderBrain.Value, intruderBrain.Value, intruderBrain));
        await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() =>
            ChatRuntimeDispatcher.AskNeuronAsync<ChatConversationSnapshot>(
                Os.Services,
                roomNeuron,
                new ReadChatConversation(roomNeuron.Key)));
    }

    [When(@"""(.*)"" unfriends ""(.*)""")]
    public async Task WhenUserUnfriendsPeer(string host, string peer)
    {
        var hostBrain = BrainOf(host);
        var peerAccount = new AccountId(BrainOf(peer).Value);
        using (Os.Edge.Enter(Os.Edge.RelayedPerson(hostBrain.Value, hostBrain.Value, hostBrain, new NeuronId(hostBrain, "settings", "default"))))
        {
            await Os.ForBrain(hostBrain).Get<IFriends>(FriendsDefaults.Id(hostBrain.Value)).Unfriend(peerAccount);
        }

        // Deliver FriendRemoved to active room neuron so room membership revokes immediately.
        foreach (var roomNeuron in _sharedNeuronsByTitle.Values.Distinct())
        {
            if (roomNeuron.Brain == hostBrain)
            {
                using var callerScope = Os.Edge.Enter(Os.Edge.Kernel(hostBrain));
                _ = await ChatRuntimeDispatcher.DispatchAsync(Os.Services, roomNeuron, new FriendRemoved(peerAccount));
            }
        }
    }

    [Then(@"""(.*)"" is denied access to ""(.*)""'s room ""(.*)""")]
    public Task ThenFormerFriendIsDeniedAccess(string formerFriend, string host, string roomTitle)
        => ThenUninvitedUserIsDeniedAccess(formerFriend, host, roomTitle);

    [When(@"""(.*)"" edits message (\d+) in thread ""(.*)"" to ""(.*)""")]
    public async Task WhenUserEditsMessageInThread(string user, int oneBasedIndex, string title, string newText)
    {
        var brain = BrainOf(user);
        var threadId = ResolveThreadId(title);
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(brain.Value, brain.Value, brain));
        var page = (await ChatRuntimeDispatcher.AskNeuronAsync<ChatThreadSnapshot>(
            Os.Services,
            ChatDefaults.ShelfId(brain),
            new ReadChatThread(threadId))).Page;
        var entryId = page.Messages[oneBasedIndex - 1].EntryId;
        _ = await ChatRuntimeDispatcher.DispatchAsync(
            Os.Services,
            ChatDefaults.ShelfId(brain),
            new EditChatMessage(threadId, entryId, newText));
    }

    [When(@"""(.*)"" deletes message (\d+) in thread ""(.*)""")]
    public async Task WhenUserDeletesMessageInThread(string user, int oneBasedIndex, string title)
    {
        var brain = BrainOf(user);
        var threadId = ResolveThreadId(title);
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(brain.Value, brain.Value, brain));
        var page = (await ChatRuntimeDispatcher.AskNeuronAsync<ChatThreadSnapshot>(
            Os.Services,
            ChatDefaults.ShelfId(brain),
            new ReadChatThread(threadId))).Page;
        var entryId = page.Messages[oneBasedIndex - 1].EntryId;
        _ = await ChatRuntimeDispatcher.DispatchAsync(
            Os.Services,
            ChatDefaults.ShelfId(brain),
            new DeleteChatMessage(threadId, entryId));
    }

    [Then(@"message (\d+) in thread ""(.*)"" is marked deleted")]
    public async Task ThenMessageInThreadIsMarkedDeleted(int oneBasedIndex, string title)
    {
        var brain = Os.Options.DefaultBrain;
        var threadId = ResolveThreadId(title);
        using var callerScope = Os.Edge.Enter(Os.Edge.Person(brain.Value, brain.Value, brain));
        var snap = await ChatRuntimeDispatcher.AskNeuronAsync<ChatThreadSnapshot>(
            Os.Services,
            ChatDefaults.ShelfId(brain),
            new ReadChatThread(threadId));
        Assert.True(snap.Page.Messages[oneBasedIndex - 1].Deleted);
    }

    public async ValueTask DisposeAsync()
    {
        if (_os is not null)
        {
            await _os.DisposeAsync();
        }
    }

    private string ResolveThreadId(string title)
        => _threadsByTitle.TryGetValue(title, out var id)
            ? id
            : throw new KeyNotFoundException($"No thread registered under title '{title}'.");
}
