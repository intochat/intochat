using DigitalBrain;
using IntoChat.Chat;
using IntoChat.Modules.AI.Prompts;
using IntoChat.Modules.Apps;
using IntoChat.Testing;
using IntoChat.Tests.Support.Chat;

namespace IntoChat.Tests.Support.Fakes.AI;

public static class PersonInoExtensions
{
    public static InoConversation Ino(this Person person, string conversationId = "main")
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        return new InoConversation(person, conversationId);
    }
}

public sealed class InoConversation
{
    private readonly Person _person;
    private readonly TestChatThread _conversation;

    internal InoConversation(Person person, string conversationId)
    {
        _person = person;
        var id = ChatDefaults.ThreadId(person.Brain, ConversationId.Parse(conversationId));
        _conversation = TestChatThread.For(person, id);
    }

    public string? LastReply { get; private set; }

    public async Task<string?> Say(string text, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        var before = await _conversation.Read(ct: ct).ConfigureAwait(false);
        if (!before.Participants.OfType<Participant.Assistant>().Any())
        {
            var definition = InoAssistantDefinition.For(new UserSettingsState { DisplayName = _person.Name });
            await _conversation.Seat("ino", definition, ct).ConfigureAwait(false);
        }

        var expectedRuns = before.Runs.Length + 1;
        _ = await _conversation.Say(text, ct: ct).ConfigureAwait(false);

        var view = await WaitForRunAsync(_person, _conversation, expectedRuns, ct).ConfigureAwait(false);
        var lastRun = view.Runs.LastOrDefault();
        LastReply = lastRun?.Reply
            ?? view.Entries.OfType<Said>().LastOrDefault(static e => e.By is Participant.Assistant)?.Text;
        return LastReply;
    }

    private static Task<ConversationView> WaitForRunAsync(Person person, TestChatThread conversation, int expectedRuns, CancellationToken ct)
        => AsyncWait.ForValueAsync(
            () => conversation.Read(ct: ct),
            view => view.Active is null && view.Runs.Length >= expectedRuns,
            timeout: TimeSpan.FromSeconds(15),
            beforeCheck: () => person.Elapse(TimeSpan.FromMilliseconds(250), ct),
            ct: ct);
}
