using IntoChat.Sdk.AI;
using IntoChat.UI;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Runtime;
using static IntoChat.UI.Kit;

namespace IntoChat.Chat.Internal;

[Signal("chat.screen.select-thread")]
internal sealed record ChatScreenSelectThread(string ThreadId) : Signal;

[Signal("chat.screen.send")]
internal sealed record ChatScreenSendMessage(string Text, string? ThreadId = null) : Signal;

[GenerateSerializer, Alias("chat.screen.state")]
internal sealed record ChatScreenState(
    [property: Id(0)] string ActiveThreadId,
    [property: Id(1)] string ActiveTitle,
    [property: Id(2)] ChatThreadSummaryDto[] Threads,
    [property: Id(3)] ChatMessageDto[] Messages,
    [property: Id(4)] string Status)
{
    public ChatScreenState()
        : this(ChatDefaults.MainThreadId, "Ino", [], [], "Ready.")
    {
    }
}

[GrainType("app.chat"), Screen("app.chat", Title = "Chat", Icon = "message-square", Category = "Social", Dock = 1)]
internal sealed class ChatScreen : Screen<ChatScreenState>
{
    [ActivatorUtilitiesConstructor]
    public ChatScreen(
        [PersistentState("chat-screen", "brain-state")] IPersistentState<ChatScreenState> state)
        : base(state)
    {
    }

    public new ChatScreenState State => base.State;

    protected override View Render(ChatScreenState state)
        => new("Chat", VStack(
            new Text(state.ActiveTitle),
            new Text(state.Status)));

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await SyncFromShelfAsync(State.ActiveThreadId, "Chat workspace synced.", cancellationToken);
    }

    [On]
    public Task HandleShelfChanged(ChatShelfChanged _)
        => SyncFromShelfAsync(State.ActiveThreadId, "Shelf updated.", CancellationToken.None);

    [On]
    public Task HandleConversationChanged(ConversationChanged changed)
        => string.Equals(changed?.ConversationId, State.ActiveThreadId, StringComparison.OrdinalIgnoreCase)
            ? SyncFromShelfAsync(State.ActiveThreadId, "Conversation updated.", CancellationToken.None)
            : Task.CompletedTask;

    [On]
    public Task HandleSelectThread(ChatScreenSelectThread signal)
        => string.IsNullOrWhiteSpace(signal?.ThreadId)
            ? Task.CompletedTask
            : SyncFromShelfAsync(signal.ThreadId, "Thread selected.", CancellationToken.None);

    [On]
    public async Task HandleSendMessage(ChatScreenSendMessage signal)
    {
        if (signal is null || string.IsNullOrWhiteSpace(signal.Text))
        {
            return;
        }

        var target = string.IsNullOrWhiteSpace(signal.ThreadId) ? State.ActiveThreadId : signal.ThreadId;
        var shelf = Get<IChatShelf>(new NeuronId(Id.Brain, IChatShelf.TypeName, IChatShelf.DefaultKey));
        await shelf.SendMessageAsync(target, new SendMessageRequest(signal.Text));
        await SyncFromShelfAsync(target, "Message sent.", CancellationToken.None);
    }

    private async Task SyncFromShelfAsync(string threadId, string status, CancellationToken ct)
    {
        var shelf = Get<IChatShelf>(new NeuronId(Id.Brain, IChatShelf.TypeName, IChatShelf.DefaultKey));
        var snapshot = await shelf.ReadShelfAsync(includeArchived: false, ct);
        var active = snapshot.Threads.FirstOrDefault(t => string.Equals(t.Id, threadId, StringComparison.OrdinalIgnoreCase))
            ?? snapshot.Threads.FirstOrDefault();

        ChatMessageDto[] messages = [];
        if (active is not null)
        {
            var page = await Get<IConversation>(new NeuronId(Id.Brain, IConversation.TypeName, active.Id)).ReadPageAsync(0, ct);
            messages = page.Messages;
        }

        await Save(new ChatScreenState(
            ActiveThreadId: active?.Id ?? threadId,
            ActiveTitle: active?.Title ?? "Ino",
            Threads: snapshot.Threads,
            Messages: messages,
            Status: status), []);
    }
}
