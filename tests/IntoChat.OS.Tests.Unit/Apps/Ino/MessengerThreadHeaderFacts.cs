using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Tests.Unit.Apps.Ino;

// The messenger thread header: who the thread is with, and a call button only where an agent answers.
public sealed class MessengerThreadHeaderFacts
{
    private static readonly VoiceAbilities CanTalk = new(Hear: true, Speak: true, Talk: true);

    [Fact]
    public void AThreadWithInoIsCalledInoIsOnlineAndCanBeCalled()
    {
        var state = new InoAppState() with { ConversationId = "main", ActiveThreadHeader = new InoConversationHeader(ThreadKind.DirectAssistant) };
        var props = InoView.ThreadProps(state, CanTalk, "conversations/main");

        Assert.Equal("Ino", props.Title);
        Assert.Equal("online", props.Presence);
        Assert.Equal("agent", props.AvatarKind);
        Assert.Equal("conversations/main", props.TalkConversation);
        Assert.Equal("Message Ino…", props.Placeholder);
    }

    [Theory]
    [InlineData(ThreadKind.DirectPerson, "person", "end-to-end encrypted")]
    [InlineData(ThreadKind.SharedRoom, "room", "encrypted room")]
    public void AThreadWithFriendsHasNoCallButton(ThreadKind kind, string avatar, string presence)
    {
        var state = new InoAppState() with { ConversationId = "dm-1", ActiveThreadHeader = new InoConversationHeader(kind, Title: "Marcus Reid") };
        var props = InoView.ThreadProps(state, CanTalk, "conversations/dm-1");

        Assert.Equal("Marcus Reid", props.Title);
        Assert.Equal(avatar, props.AvatarKind);
        Assert.Equal(presence, props.Presence);
        Assert.Null(props.TalkConversation);
        Assert.Equal("Message Marcus Reid…", props.Placeholder);
    }
}
