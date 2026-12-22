using DigitalBrain;
using IntoChat.Testing;
using IntoChat.Host.Kernel;
using IntoChat.Kernel.Platform;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Flutter.Conversations;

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
            typeof(ProfileChanged).Assembly,
        ]);

        var resolved = SignalTypes.Find(requestedName, catalog.Entries);

        Assert.Equal(expectedType, resolved);
    }

    [Fact]
    public async Task ConversationNeuron_BeginReply_PublishesConversationChangedWithActiveRun()
    {
        var brain = new BrainId("local");
        using var person = IntoChat.Tests.TestEdge.Authority.Enter(
            IntoChat.Tests.TestEdge.Authority.Person("local", "local", brain));
        await using var os = TestHost.Local()
            .Register<ConversationNeuron>();

        var conv = os.Get<IConversation>(new NeuronId(brain, "conversation", "conversations/main"));
        await conv.Configure(ThreadTrustPosture.OwnerTrusted, ThreadKind.DirectAssistant, "Ino", "ino");
        var before = await conv.Read();

        var handle = await conv.BeginReply("ino", inReplyToId: null, TestContext.Current.CancellationToken);
        var during = await conv.Read();

        Assert.True(during.Revision > before.Revision);
        Assert.NotNull(during.Active);
        Assert.Equal(handle.ReplyId, during.Active!.RunId);
    }
}
