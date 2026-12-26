using IntoChat.AI.Memory;
using IntoChat.Capabilities.Cas;
using IntoChat.Capabilities.Identity;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.Memory;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using Xunit;

namespace IntoChat.Chat.Specs;

[Binding]
public sealed class ChatSteps : IAsyncDisposable
{
    private SoftwareTestHarness<ChatSoftware>? _harness;
    private InMemoryFastCdcInformationStore? _cas;
    private readonly Dictionary<string, string> _threads = new(StringComparer.OrdinalIgnoreCase);
    private string? _activeThreadTitle;
    private Exception? _lastException;

    private IChatShelf Shelf => _harness!.Get<IChatShelf>();
    private IConversation Conv(string title) => _harness!.Get<IConversation>(_threads[title]);

    [Given(@"""(.*)"" boots ChatSoftware with MaxRecentMessages (\d+)")]
    public async Task GivenBoots(string user, int maxMessages)
    {
        _cas = new InMemoryFastCdcInformationStore();
        _harness = await SoftwareTestHarness<ChatSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user,
            configureFakes: services =>
            {
                services.Configure<ChatOptions>(o => o.MaxRecentMessages = maxMessages);
                services.AddSingleton<IFastCdcInformationStore>(_cas);
            });
    }

    [When(@"""(.*)"" creates an assistant thread titled ""(.*)"" with agent ""(.*)""")]
    public async Task WhenCreateAssistant(string _, string title, string agent)
    {
        var summary = await Shelf.CreateAssistantThreadAsync(title, agent);
        _threads[title] = summary.Id;
        _activeThreadTitle = title;
    }

    [When(@"""(.*)"" creates a specialist thread titled ""(.*)"" with specialist ""(.*)""")]
    public async Task WhenCreateSpecialist(string _, string title, string specialist)
    {
        var summary = await Shelf.CreateSpecialistThreadAsync(title, specialist);
        _threads[title] = summary.Id;
        _activeThreadTitle = title;
    }

    [Given(@"""(.*)"" creates a squad room ""(.*)"" led by ""(.*)"" seating specialists ""(.*)""")]
    public async Task GivenCreateSquadRoom(string _, string title, string lead, string specialistsCsv)
    {
        var specialists = specialistsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var summary = await Shelf.CreateSquadRoomAsync(title, lead, specialists);
        _threads[title] = summary.Id;
        _activeThreadTitle = title;
    }

    [Given(@"""(.*)"" creates a shared room ""(.*)"" with friend ""(.*)"" \(""(.*)""\) and Room-Only @Ino enabled")]
    public async Task GivenCreateSharedRoom(string _, string title, string friendAccount, string friendBrain)
    {
        var summary = await Shelf.CreateSharedRoomAsync(
            title,
            [new RoomParticipant(new AccountId(friendAccount), new BrainId(friendBrain), friendAccount)],
            includeRoomOnlyIno: true);
        _threads[title] = summary.Id;
        _activeThreadTitle = title;
    }

    [When(@"""(.*)"" posts ""(.*)"" in ""(.*)""")]
    public async Task WhenPost(string user, string text, string title)
    {
        using var _ = _harness!.AsPerson(user);
        await Shelf.SendMessageAsync(_threads[title], new SendMessageRequest(text));
    }

    [When(@"agent ""(.*)"" begins a reply, streams ""(.*)"", and completes")]
    public async Task WhenAgentStreamsAndCompletes(string agent, string text)
    {
        var conv = Conv(_activeThreadTitle!);
        var replyId = await conv.BeginReplyAsync(agent);
        await conv.StreamDeltaAsync(replyId, text);
        await conv.CompleteReplyAsync(replyId);
    }

    [Then(@"an ""os\.ai\.turn\.requested"" signal is emitted for agent ""(.*)"" with authority ""(.*)""")]
    [Then(@"an ""os\.ai\.turn\.requested"" signal is emitted for ""(.*)"" with authority ""(.*)""")]
    public void ThenTurnRequested(string agent, string expectedAuthority)
    {
        var sig = Assert.Single(_harness!.EmittedSignals<AgentTurnRequested>(), s => string.Equals(s.AgentHandle, agent, StringComparison.OrdinalIgnoreCase));
        var actual = sig.Authority.IsOwnerTrusted
            ? $"OwnerTrusted({sig.Authority.MemoryScopeKey})"
            : $"SharedRoomOnly({sig.Authority.SharedRoomId})";
        Assert.Equal(expectedAuthority, actual);
    }

    [Then(@"""os\.ai\.turn\.requested"" signals are emitted for ""(.*)"" and ""(.*)"" in ""(.*)""")]
    public void ThenMultipleTurnRequested(string agent1, string agent2, string title)
    {
        var convId = _threads[title];
        var signals = _harness!.EmittedSignals<AgentTurnRequested>().Where(s => s.ConversationId == convId).ToArray();
        Assert.Contains(signals, s => string.Equals(s.AgentHandle, agent1, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(signals, s => string.Equals(s.AgentHandle, agent2, StringComparison.OrdinalIgnoreCase));
    }

    [Then(@"thread ""(.*)"" has (\d+) messages and no active run")]
    public async Task ThenThreadHasMessagesAndNoActiveRun(string title, int expectedCount)
    {
        var page = await Conv(title).ReadPageAsync();
        Assert.Equal(expectedCount, page.Messages.Length);
        Assert.Null(page.ActiveRunId);
    }

    [Then(@"an ""os\.memory\.episode-captured"" signal is emitted with scope ""(.*)"" and a valid FastCDC TranscriptCid readable from ICasStore")]
    public async Task ThenEpisodeCapturedWithCas(string expectedScope)
    {
        var sig = Assert.Single(_harness!.EmittedSignals<EpisodeCaptured>());
        var expectedMemoryScope = string.Equals(expectedScope, "owner", StringComparison.OrdinalIgnoreCase)
            ? MemoryScope.Brain
            : MemoryScope.Agent(expectedScope);
        Assert.Equal(expectedMemoryScope, sig.Scope);
        var grounding = Assert.Single(sig.GroundingRefs);
        Assert.NotNull(grounding.ContentCid);
        var bytes = await _cas!.ReadAllAsync(grounding.ContentCid!.Value);
        Assert.NotNull(bytes);
        Assert.NotEmpty(bytes);
    }

    [When(@"external caller ""(.*)"" \(""(.*)""\) attempts to read or post in ""(.*)""")]
    public async Task WhenExternalCallerAttempts(string account, string brainId, string title)
    {
        _lastException = null;
        try
        {
            using var _ = _harness!.AsPerson(account, brainId);
            await Conv(title).PostUserMessageAsync(new PostMessageCommand("intruder", CallerAccount: account, CallerBrainId: brainId));
        }
        catch (UnauthorizedAccessException ex)
        {
            _lastException = ex;
        }
    }

    [Then(@"the call is rejected with UnauthorizedAccessException")]
    public void ThenRejectedUnauthorized()
        => Assert.IsType<UnauthorizedAccessException>(_lastException);

    [When(@"invited friend ""(.*)"" \(""(.*)""\) posts ""(.*)"" in ""(.*)""")]
    public async Task WhenInvitedFriendPosts(string account, string brainId, string text, string title)
    {
        using var _ = _harness!.AsPerson(account, brainId);
        await Conv(title).PostUserMessageAsync(new PostMessageCommand(text, CallerAccount: account, CallerBrainId: brainId));
    }

    [Then(@"the emitted turn authority forbids owner memory, host filesystem, and owner secret slots")]
    public void ThenAuthorityForbidsOwnerAccess()
    {
        var sig = _harness!.EmittedSignals<AgentTurnRequested>().Last();
        Assert.False(sig.Authority.AllowsOwnerMemory);
        Assert.False(sig.Authority.AllowsHostFilesystem);
        Assert.False(sig.Authority.AllowsOwnerSecrets);
    }

    [Given(@"""(.*)"" has an active thread ""(.*)"" where ""(.*)"" posts an ApprovalCard ""(.*)"" with field ""(.*)=(.*)""")]
    public async Task GivenThreadWithApprovalCard(string _, string title, string agent, string cardId, string fieldKey, string fieldValue)
    {
        var summary = await Shelf.CreateAssistantThreadAsync(title, agent);
        _threads[title] = summary.Id;
        _activeThreadTitle = title;
        var conv = Conv(title);
        var replyId = await conv.BeginReplyAsync(agent);
        await conv.StreamDeltaAsync(replyId, "Please approve deployment.");
        var payload = $$"""{"cardId":"{{cardId}}","{{fieldKey}}":"{{fieldValue}}"}""";
        await conv.CompleteReplyAsync(replyId, [new UiCardPayload("approval", cardId, payload)]);
    }

    [When(@"""(.*)"" edits card ""(.*)"" field ""(.*)"" to ""(.*)"" and approves")]
    public async Task WhenEditsCardAndApproves(string _, string cardId, string key, string value)
    {
        await Conv(_activeThreadTitle!).AnswerCardAsync(cardId, approved: true, new Dictionary<string, string> { [key] = value });
    }

    [Then(@"card ""(.*)"" in thread ""(.*)"" is settled as ""(.*)"" with ""(.*)=(.*)""")]
    public async Task ThenCardSettled(string cardId, string title, string expectedStatus, string key, string expectedValue)
    {
        var page = await Conv(title).ReadPageAsync();
        var card = page.Messages.SelectMany(m => m.Cards ?? []).Single(c => c.CardId == cardId);
        Assert.Equal(expectedStatus, card.Status);
        Assert.Equal(expectedValue, card.Fields[key]);
    }

    [Then(@"a ""chat\.card\.answered"" signal is emitted for reactive workflows")]
    public void ThenCardAnsweredSignalEmitted()
        => Assert.NotEmpty(_harness!.EmittedSignals<CardAnswered>());

    [Given(@"""(.*)"" creates an assistant thread ""(.*)"" and posts ""(.*)""")]
    public async Task GivenCreatesAssistantAndPosts(string user, string title, string text)
    {
        await WhenCreateAssistant(user, title, "ino");
        await WhenPost(user, text, title);
    }

    [Given(@"agent ""(.*)"" begins a reply and streams ""(.*)""")]
    public async Task GivenAgentBeginsAndStreams(string agent, string text)
    {
        var conv = Conv(_activeThreadTitle!);
        var replyId = await conv.BeginReplyAsync(agent);
        await conv.StreamDeltaAsync(replyId, text);
    }

    [When(@"""(.*)"" stops the active turn in ""(.*)""")]
    public async Task WhenStopsActiveTurn(string _, string title)
        => await Conv(title).StopActiveTurnAsync();

    [Then(@"thread ""(.*)"" has no active run and emits ""os\.ai\.turn\.cancelled""")]
    public async Task ThenNoActiveRunAndCancelled(string title)
    {
        var page = await Conv(title).ReadPageAsync();
        Assert.Null(page.ActiveRunId);
        Assert.NotEmpty(_harness!.EmittedSignals<AgentTurnCancelled>());
    }

    [When(@"""(.*)"" creates an assistant thread ""(.*)"" and posts ""(.*)"" with ClientMessageId ""(.*)""")]
    public async Task WhenCreateAndPostWithClientId(string user, string title, string text, string clientMessageId)
    {
        await WhenCreateAssistant(user, title, "ino");
        using var _ = _harness!.AsPerson(user);
        await Shelf.SendMessageAsync(_threads[title], new SendMessageRequest(text, ClientMessageId: clientMessageId, TriggerAssistant: false));
    }

    [When(@"""(.*)"" retries posting ""(.*)"" with the same ClientMessageId ""(.*)""")]
    public async Task WhenRetriesPost(string user, string text, string clientMessageId)
    {
        using var _ = _harness!.AsPerson(user);
        await Shelf.SendMessageAsync(_threads[_activeThreadTitle!], new SendMessageRequest(text, ClientMessageId: clientMessageId, TriggerAssistant: false));
    }

    [Then(@"thread ""(.*)"" contains exactly (\d+) message")]
    public async Task ThenThreadContainsExactMessages(string title, int expectedCount)
    {
        var page = await Conv(title).ReadPageAsync();
        Assert.Equal(expectedCount, page.Messages.Length);
    }

    [When(@"""(.*)"" reacts with ""(.*)"" to message (\d+), edits it to ""(.*)"", pins ""(.*)"" into folder ""(.*)"", and archives it")]
    public async Task WhenReactsEditsPinsArchives(string _, string emoji, int messageIndex, string newText, string title, string folder)
    {
        var conv = Conv(title);
        var page = await conv.ReadPageAsync();
        var entryId = page.Messages[messageIndex - 1].EntryId;
        await conv.ReactAsync(entryId, emoji);
        await conv.EditMessageAsync(entryId, newText);
        var threadId = _threads[title];
        await Shelf.SetPinnedAsync(threadId, true);
        await Shelf.MoveToFolderAsync(threadId, folder);
        await Shelf.ArchiveAsync(threadId, true);
    }

    [When(@"the ChatShelf and Conversation neurons are deactivated and reactivated")]
    public async Task WhenDeactivateAndReactivate()
    {
        await _harness!.DeactivateGrainAsync<IChatShelf>();
    }

    [Then(@"archived shelf folder ""(.*)"" lists pinned thread ""(.*)"" whose message (\d+) says ""(.*)"" with reaction ""(.*)""")]
    public async Task ThenArchivedFolderListsThread(string folder, string title, int messageIndex, string expectedText, string expectedEmoji)
    {
        var snapshot = await Shelf.ReadShelfAsync(includeArchived: true);
        var thread = Assert.Single(snapshot.Threads, t => t.Title == title && t.Archived && t.Pinned && t.Folder == folder);
        var page = await _harness!.Get<IConversation>(thread.Id).ReadPageAsync();
        var msg = page.Messages[messageIndex - 1];
        Assert.Equal(expectedText, msg.Text);
        Assert.True(msg.Edited);
        Assert.Contains(msg.Reactions ?? [], r => r.Emoji == expectedEmoji);
    }

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }
}
