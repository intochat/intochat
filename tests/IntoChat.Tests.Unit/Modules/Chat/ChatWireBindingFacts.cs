using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Chat.Contracts;
using IntoChat.Software.Chat.Internal;
using IntoChat.Software.Settings.Internal;
using IntoChat.Software.UI.Internal;

namespace IntoChat.Tests.Unit.Modules.Chat;

public sealed class ChatWireBindingFacts
{
    [Fact]
    public void CreateAssistantThreadAsync_BindsNullExplicitModel_WithoutReflection()
    {
        using var doc = JsonDocument.Parse("""["New chat","assistant",null]""");
        var arranged = NeuronBinder.Arrange(typeof(IChatHistory), nameof(IChatHistory.CreateAssistantThreadAsync), doc.RootElement);
        var values = NeuronBinder.DeserializeArguments(arranged, CancellationToken.None);

        Assert.Equal("New chat", values[0]);
        Assert.Equal("assistant", values[1]);
        Assert.Null(values[2]);
    }

    [Fact]
    public void SetExplicitModelAsync_BindsStringAndNullModelId_WithoutReflection()
    {
        using var docStr = JsonDocument.Parse("""["ollama/huihui_ai/qwen3-abliterated:14b"]""");
        var arrangedStr = NeuronBinder.Arrange(typeof(IConversation), nameof(IConversation.SetExplicitModelAsync), docStr.RootElement);
        var valuesStr = NeuronBinder.DeserializeArguments(arrangedStr, CancellationToken.None);

        var model = Assert.IsType<ModelId>(valuesStr[0]);
        Assert.Equal("ollama/huihui_ai/qwen3-abliterated:14b", model.Value);

        using var docNull = JsonDocument.Parse("[null]");
        var arrangedNull = NeuronBinder.Arrange(typeof(IConversation), nameof(IConversation.SetExplicitModelAsync), docNull.RootElement);
        var valuesNull = NeuronBinder.DeserializeArguments(arrangedNull, CancellationToken.None);

        Assert.Null(valuesNull[0]);
    }

    [Fact]
    public void ViewArgs_WithValue_ReplacesDefaultValueOnChatScreenSendPrompt()
    {
        var command = ScreenCommands.Sends(new ChatScreenSendPrompt());
        ViewArgs.RequireUnreserved(command.Args);
        var merged = ViewArgs.WithValue(command.Args, "Hello Ino");

        var deserialized = Assert.IsType<ChatScreenSendPrompt>(
            RuntimeProtocol.Deserialize(merged, typeof(ChatScreenSendPrompt)));
        Assert.Equal("Hello Ino", deserialized.Value);
    }

    [Fact]
    public void ViewArgs_WithValue_ReplacesNumericDefaultOnSetVoiceVadSensitivitySignal()
    {
        var command = ScreenCommands.Sends(new SetVoiceVadSensitivitySignal());
        var merged = ViewArgs.WithValue(command.Args, "72.5");

        var deserialized = Assert.IsType<SetVoiceVadSensitivitySignal>(
            RuntimeProtocol.Deserialize(merged, typeof(SetVoiceVadSensitivitySignal)));
        Assert.Equal(72.5, deserialized.Value);
    }

    [Fact]
    public void ViewArgs_RequireUnreserved_RejectsReservedByProperty()
    {
        using var doc = JsonDocument.Parse("""{"by":"spoofed","value":"hi"}""");
        var ex = Assert.Throws<ArgumentException>(() => ViewArgs.RequireUnreserved(doc.RootElement));
        Assert.Contains("\"by\"", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ScreenCommands_SendsParameterless_EmitsNullArgs()
    {
        var command = ScreenCommands.Sends<ChatScreenSendPrompt>();
        Assert.Equal("chat.screen.send", command.Signal);
        Assert.Null(command.Args);
    }
}
