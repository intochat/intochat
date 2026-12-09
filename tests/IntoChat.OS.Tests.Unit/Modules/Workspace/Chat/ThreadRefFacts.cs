using DigitalBrain;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Tests.Unit.Modules.Workspace.Chat;

public sealed class ThreadRefFacts
{
    private static readonly BrainId Host = new("ada-brain");

    [Fact]
    public void LocalNamesTheConversationKeyAndTheEntryId()
    {
        var thread = ThreadRef.Local(Host, "dm-1");

        Assert.Equal("conversations/dm-1", thread.Key);
        Assert.Equal("dm-1", thread.ShortKey);
        Assert.Equal("ada-brain/conversation/conversations/dm-1", thread.ToNeuronId().ToString());
        Assert.Equal("ada-brain|conversations/dm-1", thread.ToWire());
        Assert.Equal(new NeuronId(Host, IConversation.Type, "conversations/dm-1"), thread.ToNeuronId());
    }

    [Fact]
    public void TheWireRoundTrips()
    {
        var thread = ThreadRef.Local(Host, "room-1");

        Assert.True(ThreadRef.TryParse(thread.ToWire(), out var parsed));
        Assert.Equal(thread, parsed);
        Assert.Equal("room-1", parsed.ShortKey);
    }

    [Fact]
    public void AFullNeuronIdIsAThreadRef()
    {
        var id = new NeuronId(Host, IConversation.Type, "conversations/c-1");

        Assert.True(ThreadRef.TryParse(id.ToString(), out var parsed));
        Assert.Equal(id.Brain, parsed.Host);
        Assert.Equal(id.Key, parsed.Key);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nobreak")]
    [InlineData("|x")]
    [InlineData("ada-brain|")]
    public void AMalformedWireIsRefused(string wire)
        => Assert.False(ThreadRef.TryParse(wire, out _));
}
