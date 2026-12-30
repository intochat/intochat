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

    [Fact]
    public async Task ChatScreen_IsolatesAttachmentsAndComposerKeysPerThread_AndCleansUpOnSendAndDelete()
    {
        var state = new InMemoryNeuronState<ChatScreenState>
        {
            State = new ChatScreenState(ActiveThreadId: "   "),
        };
        var screen = new ChatScreen(state);
        await screen.OnActivateAsync(TestContext.Current.CancellationToken);
        _ = await screen.Open();

        // Empty/whitespace ActiveThreadId falls back to "main".
        var initialComposer = FindComposerNode((await screen.Read())!.View);
        Assert.Equal("composer:chat:main", initialComposer.GetProperty("key").GetString());
        Assert.False(initialComposer.TryGetProperty("attachments", out var initAtt) && initAtt.ValueKind == JsonValueKind.Array && initAtt.GetArrayLength() > 0);

        // Attach a file in "main", then switch to a new thread.
        await screen.On(new ChatScreenAttachFile("main-spec.md"));
        var mainComposer = FindComposerNode((await screen.Read())!.View);
        Assert.Equal("composer:chat:main", mainComposer.GetProperty("key").GetString());
        Assert.Equal(["main-spec.md"], ReadAttachments(mainComposer));

        await screen.On(new ChatScreenNewThread());
        var secondThreadId = state.State.ActiveThreadId;
        Assert.NotEqual("main", secondThreadId);
        var secondComposer = FindComposerNode((await screen.Read())!.View);
        Assert.Equal($"composer:chat:{secondThreadId}", secondComposer.GetProperty("key").GetString());
        Assert.Empty(ReadAttachments(secondComposer));

        // Attach a different file in the second thread; verify main still keeps its own attachment.
        await screen.On(new ChatScreenAttachFile("thread2-notes.txt"));
        Assert.Equal(["thread2-notes.txt"], ReadAttachments(FindComposerNode((await screen.Read())!.View)));

        await screen.On(new ChatScreenSelectThread("main"));
        Assert.Equal("composer:chat:main", FindComposerNode((await screen.Read())!.View).GetProperty("key").GetString());
        Assert.Equal(["main-spec.md"], ReadAttachments(FindComposerNode((await screen.Read())!.View)));

        // Sending in main clears only main's attachments, leaving thread 2 untouched.
        screen.PostMessageOverride = (_, cmd) => Task.FromResult(new ChatMessageDto(
            EntryId: "m-1",
            Role: "user",
            AuthorId: "owner",
            AuthorName: "Owner",
            Text: cmd.Text,
            At: new DateTimeOffset(2026, 12, 30, 8, 0, 0, TimeSpan.Zero),
            ClientMessageId: cmd.ClientMessageId));
        await screen.On(new ChatScreenSendPrompt("Ship it"));
        Assert.Empty(ReadAttachments(FindComposerNode((await screen.Read())!.View)));

        await screen.On(new ChatScreenSelectThread(secondThreadId));
        Assert.Equal(["thread2-notes.txt"], ReadAttachments(FindComposerNode((await screen.Read())!.View)));

        // Deleting thread 2 prunes its attachments so re-selecting it has none.
        await screen.On(new ChatScreenDeleteThread(secondThreadId));
        Assert.Equal("main", state.State.ActiveThreadId);
        await screen.On(new ChatScreenSelectThread(secondThreadId));
        Assert.Empty(ReadAttachments(FindComposerNode((await screen.Read())!.View)));
    }

    private static JsonElement FindComposerNode(JsonElement root)
    {
        if (TryFindComposerNode(root, out var found))
        {
            return found;
        }

        throw new InvalidOperationException("No ChatComposer node found in rendered view.");
    }

    private static bool TryFindComposerNode(JsonElement el, out JsonElement found)
    {
        if (el.ValueKind == JsonValueKind.Object)
        {
            if (el.TryGetProperty("kind", out var kindProp)
                && kindProp.ValueKind == JsonValueKind.String
                && string.Equals(kindProp.GetString(), "chatComposer", StringComparison.Ordinal))
            {
                found = el;
                return true;
            }

            foreach (var prop in el.EnumerateObject())
            {
                if (TryFindComposerNode(prop.Value, out found)) { return true; }
            }
        }
        else if (el.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in el.EnumerateArray())
            {
                if (TryFindComposerNode(item, out found)) { return true; }
            }
        }

        found = default;
        return false;
    }

    private static string[] ReadAttachments(JsonElement composer)
    {
        if (!composer.TryGetProperty("attachments", out var attProp) || attProp.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return [.. attProp.EnumerateArray().Select(static item => item.GetString() ?? string.Empty)];
    }
}
