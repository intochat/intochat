using IntoChat.Chat;
using IntoChat.Host.Kernel;
using IntoChat.Kernel.Platform;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.Apps;
using IntoChat.Testing;

namespace IntoChat.Tests.Unit.Platform;

public sealed class SignalTypesAliasWatchFacts
{
    [Theory]
    [InlineData("conversation.changed", typeof(ConversationChanged))]
    [InlineData("conversation.text-delta", typeof(TextDelta))]
    [InlineData("conversation.typing", typeof(ConversationTyping))]
    [InlineData("chat.shelf.changed", typeof(ChatShelfChanged))]
    [InlineData("friends.changed", typeof(FriendsChanged))]
    [InlineData("os.profile.changed", typeof(ProfileChanged))]
    [InlineData("ConversationChanged", typeof(ConversationChanged))]
    [InlineData("TextDelta", typeof(TextDelta))]
    public void SignalTypes_Find_ResolvesFrozenSignalAliasesAndTypeNames(string requestedName, Type expectedType)
    {
        var catalog = new CompiledTypes(
        [
            typeof(ConversationChanged).Assembly,
            typeof(ChatShelfChanged).Assembly,
            typeof(FriendsChanged).Assembly,
            typeof(ProfileChanged).Assembly,
        ]);

        var resolved = SignalTypes.Find(requestedName, catalog.Entries);

        Assert.Equal(expectedType, resolved);
    }

    [Fact]
    public async Task ConversationNeuron_BeginReply_PublishesConversationChangedWithActiveRun()
    {
        var brain = new BrainId("local");
        await using var os = TestHost.Local(o => o.DefaultBrain = brain)
            .Register<ConversationNeuron>();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", brain));

        var convId = new NeuronId(brain, "conversation", "conversations/main");
        await UnitChatTestHelpers.ConfigureThreadAsync(os, convId, ThreadTrustPosture.OwnerTrusted, ThreadKind.DirectAssistant, "Ino", "ino", TestContext.Current.CancellationToken);
        var before = await UnitChatTestHelpers.ReadThreadAsync(os, convId, ct: TestContext.Current.CancellationToken);

        var handle = await UnitChatTestHelpers.BeginReplyAsync(os, convId, "ino", inReplyToId: null, TestContext.Current.CancellationToken);
        var during = await UnitChatTestHelpers.ReadThreadAsync(os, convId, ct: TestContext.Current.CancellationToken);

        Assert.True(during.Revision > before.Revision);
        Assert.NotNull(during.Active);
        Assert.Equal(handle.ReplyId, during.Active!.RunId);
    }
}
