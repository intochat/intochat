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

        var c1 = new ChatComposer("c1", Mode: "idle", DraftRevision: 2);
        var c2 = new ChatComposer("c1", Mode: "idle", DraftRevision: 2);
        var c3 = new ChatComposer("c1", Mode: "idle", DraftRevision: 3);
        Assert.Equal(c1, c2);
        Assert.NotEqual(c1, c3);
    }
}
