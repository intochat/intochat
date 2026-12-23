using IntoChat.Modules.Apps;
using IntoChat.Testing;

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

        await UnitChatTestHelpers.TouchShelfAsync(os, Brain, convId.Value, "Plan a trip to Bergen", TestContext.Current.CancellationToken);

        var entry = await UnitChatTestHelpers.GetShelfEntryAsync(os, Brain, convId.Value, TestContext.Current.CancellationToken);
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

        await UnitChatTestHelpers.TouchShelfAsync(os, Brain, convId.Value, firstMessage: null, TestContext.Current.CancellationToken);

        Assert.Null(await UnitChatTestHelpers.GetShelfEntryAsync(os, Brain, convId.Value, TestContext.Current.CancellationToken));
        Assert.Empty((await UnitChatTestHelpers.ListShelfAsync(os, Brain, archived: false, TestContext.Current.CancellationToken)).Entries);
    }
}
