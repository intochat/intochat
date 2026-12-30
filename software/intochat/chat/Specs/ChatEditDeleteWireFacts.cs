using IntoChat.Sdk.UI.Controls;
using Xunit;

namespace IntoChat.Software.Chat.Specs;

public sealed class ChatEditDeleteWireFacts
{
    [Fact]
    public void ChatBubble_AndChatComposer_PreserveUnifiedWirePropertiesAndEquality()
    {
        var b1 = new ChatBubble("k1", "user", "hi", Failed: true, Sending: false, ErrorText: "err", Edited: true, Deleted: false, IsEditing: true, EditSaveLabel: "Save & rerun");
        var b2 = new ChatBubble("k1", "user", "hi", Failed: true, Sending: false, ErrorText: "err", Edited: true, Deleted: false, IsEditing: true, EditSaveLabel: "Save & rerun");
        var b3 = b1 with { EditSaveLabel = "Save" };

        Assert.Equal(b1, b2);
        Assert.Equal(b1.GetHashCode(), b2.GetHashCode());
        Assert.NotEqual(b1, b3);

        var c1 = new ChatComposer("c1", Mode: "idle", DraftRevision: 2, VoiceActive: true, VoiceError: "Mic unavailable");
        var c2 = new ChatComposer("c1", Mode: "idle", DraftRevision: 2, VoiceActive: true, VoiceError: "Mic unavailable");
        var c3 = new ChatComposer("c1", Mode: "idle", DraftRevision: 3, VoiceActive: true, VoiceError: "Mic unavailable");
        var c4 = c1 with { VoiceActive = false };
        Assert.Equal(c1, c2);
        Assert.Equal(c1.GetHashCode(), c2.GetHashCode());
        Assert.NotEqual(c1, c3);
        Assert.NotEqual(c1, c4);
    }
}
