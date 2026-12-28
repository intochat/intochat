using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.AI;
using IntoChat.Software.Chat.Contracts;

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
}
