using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Chat.Contracts;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Chat.Internal;

[GenerateSerializer, Alias("chat.screen-state")]
internal sealed record ChatScreenState(
    [property: Id(0)] string? ActiveThreadId = null,
    [property: Id(1)] string Status = "Ready")
{
    public ChatScreenState() : this(null, "Ready") { }
}

[Signal("chat.screen.send")]
public sealed record ChatScreenSendPrompt(string Value = "") : Signal;

[GrainType("app.ino")]
[Screen("app.ino", Title = "Chat", Icon = "messages-square", Category = "System", Dock = 0)]
internal sealed class ChatScreen(
    [PersistentState("chat-screen", "brain-state")] IPersistentState<ChatScreenState> state)
    : Screen<ChatScreenState>(state)
{
    protected override View Render(ChatScreenState s) => new("Chat",
        Ui.VStack(
            Space.Md,
            Ui.Heading("Chat", 2, s.ActiveThreadId is { Length: > 0 } id ? $"Thread {id}" : "What do you need?"),
            Ui.TextBox("textbox:prompt", "Message Ino", new ChatScreenSendPrompt(), placeholder: "Ask anything..."),
            Ui.StatusPill(StatusKind.Done, s.Status)));

    [On]
    public async Task On(ChatScreenSendPrompt msg)
    {
        var prompt = msg.Value.Trim();
        if (prompt.Length == 0) { return; }
        var threadId = State.ActiveThreadId ?? "main";
        if (IsAttached)
        {
            var conv = ResolveContract<IConversation>(new NeuronId(Id.Brain, IConversation.TypeName, threadId));
            _ = await conv.PostUserMessageAsync(new PostMessageCommand(prompt));
        }
        await Show(State with { ActiveThreadId = threadId, Status = "Sent" });
    }
}
