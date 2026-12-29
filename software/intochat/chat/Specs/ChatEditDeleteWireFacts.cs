using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Chat.Internal;
using Xunit;

namespace IntoChat.Software.Chat.Specs;

public sealed class ChatEditDeleteWireFacts
{
    [Fact]
    public void EditAndDeleteSignals_BindValueWithoutReflection()
    {
        var startCmd = ScreenCommands.Sends(new ChatScreenStartEditMessage("m-1"));
        var startSignal = Assert.IsType<ChatScreenStartEditMessage>(
            RuntimeProtocol.Deserialize(startCmd.Args!.Value, typeof(ChatScreenStartEditMessage)));
        Assert.Equal("m-1", startSignal.Value);

        var saveCmd = ScreenCommands.Sends(new ChatScreenSaveEditMessage());
        Assert.Equal("chat.screen.save-edit-message", saveCmd.Signal);
        using var saveDoc = JsonDocument.Parse("""{"value":"Revised prompt"}""");
        var saveSignal = Assert.IsType<ChatScreenSaveEditMessage>(
            RuntimeProtocol.Deserialize(saveDoc.RootElement, typeof(ChatScreenSaveEditMessage)));
        Assert.Equal("Revised prompt", saveSignal.Value);

        var deleteCmd = ScreenCommands.Sends(new ChatScreenDeleteMessage("m-1"));
        var deleteSignal = Assert.IsType<ChatScreenDeleteMessage>(
            RuntimeProtocol.Deserialize(deleteCmd.Args!.Value, typeof(ChatScreenDeleteMessage)));
        Assert.Equal("m-1", deleteSignal.Value);
    }

    [Fact]
    public void ChatBubble_And_ChatComposer_SerializeEditDeleteWireProperties()
    {
        var view = new View(
            "Chat",
            new Column(
            [
                new ChatBubble(
                    Key: "msg:user:m-1",
                    Role: "user",
                    Text: "Hello",
                    CopyText: "Hello",
                    Edited: true,
                    IsEditing: true,
                    EditSaveLabel: "Save & rerun",
                    OnEdit: ScreenCommands.Sends(new ChatScreenStartEditMessage("m-1")),
                    OnSaveEdit: ScreenCommands.Sends(new ChatScreenSaveEditMessage()),
                    OnCancelEdit: ScreenCommands.Sends(new ChatScreenCancelEditMessage()),
                    OnDelete: ScreenCommands.Sends(new ChatScreenDeleteMessage("m-1"))),
                new ChatComposer(
                    Key: "composer:chat",
                    Mode: "idle",
                    OnEditLast: ScreenCommands.Sends(new ChatScreenStartEditMessage())),
            ]));

        var json = RuntimeProtocol.SerializeToElement(view, typeof(View)).GetRawText();
        using var doc = JsonDocument.Parse(json);
        var children = doc.RootElement.GetProperty("root").GetProperty("children");

        var bubble = children[0];
        Assert.True(bubble.GetProperty("edited").GetBoolean());
        Assert.True(bubble.GetProperty("isEditing").GetBoolean());
        Assert.Equal("Save & rerun", bubble.GetProperty("editSaveLabel").GetString());
        Assert.Equal("chat.screen.start-edit-message", bubble.GetProperty("onEdit").GetProperty("signal").GetString());
        Assert.Equal("chat.screen.save-edit-message", bubble.GetProperty("onSaveEdit").GetProperty("signal").GetString());
        Assert.Equal("chat.screen.cancel-edit-message", bubble.GetProperty("onCancelEdit").GetProperty("signal").GetString());
        Assert.Equal("chat.screen.delete-message", bubble.GetProperty("onDelete").GetProperty("signal").GetString());

        var composer = children[1];
        Assert.Equal("chat.screen.start-edit-message", composer.GetProperty("onEditLast").GetProperty("signal").GetString());
    }
}
