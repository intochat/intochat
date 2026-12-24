using DigitalBrain;
using IntoChat.Chat;
using IntoChat.Chat.Contracts;
using IntoChat.Testing;
using Reqnroll;
using Xunit;

namespace IntoChat.Chat.Tests.Integration.Steps;

[Binding]
public sealed class ChatSteps : IAsyncDisposable
{
    private SoftwareTestHarness<ChatSoftware>? _harness;
    private IBrain? _brain;
    private readonly Dictionary<string, string> _threadsByTitle = new(StringComparer.OrdinalIgnoreCase);
    private string? _activeThreadId;
    private string? _lastEntryId;

    private IBrain Brain =>
        _brain ?? throw new InvalidOperationException("ChatSoftware harness has not been started.");

    private IChatShelf Shelf => Brain.Get<IChatShelf>(new NeuronId(Brain.Id, IChatShelf.TypeName, IChatShelf.DefaultKey));

    private IConversation Conversation(string threadId) => Brain.Get<IConversation>(new NeuronId(Brain.Id, IConversation.TypeName, threadId));

    [Given(@"""(.*)"" boots ChatSoftware")]
    public async Task GivenUserBootsChatSoftware(string user)
    {
        _harness = await SoftwareTestHarness<ChatSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user.Trim().ToLowerInvariant());
        _brain = _harness.Brain;
    }

    [When(@"""(.*)"" creates a chat session titled ""(.*)""")]
    public async Task WhenUserCreatesSession(string _, string title)
    {
        var summary = await Shelf.CreateSessionAsync(title);
        _threadsByTitle[title] = summary.Id;
        _activeThreadId = summary.Id;
    }

    [When(@"""(.*)"" sends ""(.*)"" in thread ""(.*)""")]
    public async Task WhenUserSendsMessage(string _, string text, string title)
    {
        var threadId = ResolveThread(title);
        var message = await Shelf.SendMessageAsync(threadId, text);
        _activeThreadId = threadId;
        _lastEntryId = message.EntryId;
    }

    [When(@"agent ""(.*)"" streams chunks ""(.*)"" and completes the reply")]
    public async Task WhenAgentStreamsAndCompletes(string agent, string pipeChunks)
    {
        var conv = Conversation(_activeThreadId!);
        var replyId = await conv.BeginReplyAsync(agent, _lastEntryId);
        foreach (var raw in pipeChunks.Split('|'))
        {
            var chunk = raw.Trim();
            await conv.StreamDeltaAsync(replyId, chunk.EndsWith(' ') ? chunk : chunk + " ");
        }

        await conv.CompleteReplyAsync(replyId);
    }

    [When(@"agent ""(.*)"" begins a reply and streams ""(.*)""")]
    public async Task WhenAgentBeginsAndStreams(string agent, string chunk)
    {
        var conv = Conversation(_activeThreadId!);
        var replyId = await conv.BeginReplyAsync(agent, _lastEntryId);
        await conv.StreamDeltaAsync(replyId, chunk);
    }

    [When(@"""(.*)"" stops the active turn in thread ""(.*)""")]
    public async Task WhenUserStopsTurn(string _, string title)
        => await Conversation(ResolveThread(title)).StopActiveTurnAsync();

    [When(@"""(.*)"" reacts with ""(.*)"" to message (\d+) in thread ""(.*)""")]
    public async Task WhenUserReacts(string _, string emoji, int messageIndex, string title)
    {
        var conv = Conversation(ResolveThread(title));
        var page = await conv.ReadPageAsync();
        await conv.ReactAsync(page.Messages[messageIndex - 1].EntryId, emoji);
    }

    [When(@"""(.*)"" pins and archives thread ""(.*)""")]
    public async Task WhenUserPinsAndArchives(string _, string title)
    {
        var threadId = ResolveThread(title);
        await Shelf.SetPinnedAsync(threadId, true);
        await Shelf.ArchiveAsync(threadId);
    }

    [When(@"""(.*)"" edits message (\d+) in thread ""(.*)"" to ""(.*)""")]
    public async Task WhenUserEditsMessage(string _, int messageIndex, string title, string newText)
    {
        var conv = Conversation(ResolveThread(title));
        var page = await conv.ReadPageAsync();
        await conv.EditMessageAsync(page.Messages[messageIndex - 1].EntryId, newText);
    }

    [When(@"""(.*)"" deletes message (\d+) in thread ""(.*)""")]
    public async Task WhenUserDeletesMessage(string _, int messageIndex, string title)
    {
        var conv = Conversation(ResolveThread(title));
        var page = await conv.ReadPageAsync();
        await conv.DeleteMessageAsync(page.Messages[messageIndex - 1].EntryId);
    }

    [Then(@"thread ""(.*)"" contains (\d+) messages")]
    public async Task ThenThreadContainsMessages(string title, int expectedCount)
    {
        var page = await Conversation(ResolveThread(title)).ReadPageAsync();
        Assert.Equal(expectedCount, page.Messages.Length);
    }

    [Then(@"message (\d+) in thread ""(.*)"" says ""(.*)""")]
    public async Task ThenMessageSays(int messageIndex, string title, string expectedText)
    {
        var page = await Conversation(ResolveThread(title)).ReadPageAsync();
        Assert.Equal(expectedText, page.Messages[messageIndex - 1].Text);
    }

    [Then(@"thread ""(.*)"" has no active run")]
    public async Task ThenThreadHasNoActiveRun(string title)
    {
        var page = await Conversation(ResolveThread(title)).ReadPageAsync();
        Assert.False(page.HasActiveRun);
    }

    [Then(@"active shelf does not list ""(.*)""")]
    public async Task ThenActiveShelfDoesNotList(string title)
    {
        var threads = await Shelf.ListThreadsAsync(includeArchived: false);
        Assert.DoesNotContain(threads, t => string.Equals(t.Title, title, StringComparison.OrdinalIgnoreCase));
    }

    [Then(@"archived shelf lists pinned thread ""(.*)""")]
    public async Task ThenArchivedShelfListsPinned(string title)
    {
        var threads = await Shelf.ListThreadsAsync(includeArchived: true);
        var match = Assert.Single(threads, t => string.Equals(t.Title, title, StringComparison.OrdinalIgnoreCase));
        Assert.True(match.Archived);
        Assert.True(match.IsPinned);
    }

    [Then(@"message (\d+) in thread ""(.*)"" is marked deleted")]
    public async Task ThenMessageMarkedDeleted(int messageIndex, string title)
    {
        var page = await Conversation(ResolveThread(title)).ReadPageAsync();
        Assert.True(page.Messages[messageIndex - 1].Deleted);
    }

    private string ResolveThread(string title) =>
        _threadsByTitle.TryGetValue(title, out var id)
            ? id
            : throw new KeyNotFoundException($"Thread '{title}' not found.");

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }
}
