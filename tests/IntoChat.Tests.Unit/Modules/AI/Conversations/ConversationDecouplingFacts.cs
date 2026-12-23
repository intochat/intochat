using IntoChat.Chat;
using IntoChat.Modules.Apps;
using IntoChat.Testing;
using IntoChat.Tests.Support.Chat;

namespace IntoChat.Tests.Unit.Modules.AI.Conversations;

public sealed class ConversationDecouplingFacts
{
    private static readonly BrainId Brain = new("owner");

    [Fact]
    public async Task ChatShelfReactsToConversationChangedWithActivityText()
    {
        await using var os = TestHost.Local(o => o.DefaultBrain = Brain)
            .Register(typeof(WorkspaceModule).Assembly);

        using var person = os.Edge.Enter(os.Edge.Person("person", "person", Brain));
        var convId = ConversationId.New();
        var shelf = TestChatShelf.For(os, Brain);

        await shelf.Touch(convId.Value, "Plan a trip to Bergen");

        var entry = await shelf.Get(convId.Value);
        Assert.NotNull(entry);
        Assert.Equal("Plan a trip to Bergen", entry!.Title);
    }

    [Fact]
    public async Task ChatShelfIgnoresChangesWithoutActivityTextWhenEntryDoesNotExist()
    {
        await using var os = TestHost.Local(o => o.DefaultBrain = Brain)
            .Register(typeof(WorkspaceModule).Assembly);

        using var person = os.Edge.Enter(os.Edge.Person("person", "person", Brain));
        var convId = ConversationId.New();
        var shelf = TestChatShelf.For(os, Brain);

        await shelf.Touch(convId.Value, firstMessage: null);

        Assert.Null(await shelf.Get(convId.Value));
        Assert.Empty((await shelf.List(archived: false)).Entries);
    }
}
