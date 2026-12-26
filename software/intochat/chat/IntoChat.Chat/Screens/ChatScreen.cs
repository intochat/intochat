using IntoChat.Invocation;
using System.Globalization;
using IntoChat.Chat.Contracts;
using IntoChat.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Orleans;
using Orleans.Runtime;
using static IntoChat.UI.Kit;

namespace IntoChat.Chat;

[Signal("chat.screen.open")]
public sealed record ChatScreenOpen(string? ThreadId = null) : Signal;

[Signal("chat.screen.refresh")]
public sealed record ChatScreenRefresh : Signal;

[Signal("chat.screen.select-thread")]
public sealed record ChatScreenSelectThread(string ThreadId) : Signal;

[Signal("chat.screen.send")]
public sealed record ChatScreenSendMessage(string Text, string? ThreadId = null) : Signal;

[GenerateSerializer, Alias("chat.screen.state")]
public sealed record ChatScreenState(
    [property: Id(0)] string ActiveThreadId,
    [property: Id(1)] string ActiveTitle,
    [property: Id(2)] int SessionCount,
    [property: Id(3)] int RoomCount,
    [property: Id(4)] ChatThreadSummaryDto[] Threads,
    [property: Id(5)] ChatMessageDto[] Messages,
    [property: Id(6)] string Status)
{
    public ChatScreenState()
        : this(ChatDefaults.MainThreadId, "Ino", 0, 0, [], [], "Ready.")
    {
    }
}

[GrainType("app.chat"), Screen("app.chat", Title = "Chat", Icon = "message-square", Category = "Social", Dock = 1)]
public sealed class ChatScreen : Screen<ChatScreenState>
{
    private readonly ILogger _logger;

    internal ChatScreen()
        : base()
    {
        _logger = NullLogger<ChatScreen>.Instance;
    }

    [ActivatorUtilitiesConstructor]
    public ChatScreen(
        [PersistentState("chat-screen", "brain-state")] IPersistentState<ChatScreenState> state,
        ILogger<ChatScreen>? logger = null)
        : base(state)
    {
        _logger = (ILogger?)logger ?? NullLogger<ChatScreen>.Instance;
    }

    public new ChatScreenState State => base.State;

    public View Render() => Preview(State);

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
        => string.Equals(changed?.Id.Value, State.ActiveThreadId, StringComparison.OrdinalIgnoreCase)
            ? SyncFromShelfAsync(State.ActiveThreadId, "Conversation updated.", CancellationToken.None)
            : Task.CompletedTask;

    [On]
    public Task HandleConversationDelta(ConversationDelta delta)
    {
        if (delta is null || !string.Equals(delta.ThreadId, State.ActiveThreadId, StringComparison.OrdinalIgnoreCase))
        {
            return Task.CompletedTask;
        }

        var messages = State.Messages ?? [];
        var existingIdx = Array.FindIndex(messages, m => string.Equals(m.EntryId, delta.ReplyId, StringComparison.Ordinal));
        ChatMessageDto[] updated;
        if (existingIdx >= 0)
        {
            updated = (ChatMessageDto[])messages.Clone();
            updated[existingIdx] = updated[existingIdx] with { Text = updated[existingIdx].Text + delta.Chunk };
        }
        else
        {
            var streamingMsg = new ChatMessageDto(
                EntryId: delta.ReplyId,
                Role: "assistant",
                AuthorId: "assistant",
                AuthorName: "Assistant",
                Text: delta.Chunk,
                At: Clock.GetUtcNow(),
                ModelId: null,
                ReplyToEntryId: null,
                Attachments: [],
                Reactions: [],
                EditedAt: null,
                Deleted: false,
                IsSelf: false);
            updated = [.. messages, streamingMsg];
        }

        return Show(State with { Messages = updated, Status = "Streaming..." });
    }

    [On]
    public Task Open(ChatScreenOpen req, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(req);
        var target = string.IsNullOrWhiteSpace(req.ThreadId) ? State.ActiveThreadId : req.ThreadId.Trim();
        return SyncFromShelfAsync(target, $"Opened thread '{target}'.", ct);
    }

    [On]
    public Task Refresh(ChatScreenRefresh req, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(req);
        return SyncFromShelfAsync(State.ActiveThreadId, "Refreshed chat workspace.", ct);
    }

    [On]
    public Task SelectThread(ChatScreenSelectThread req, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(req);
        ArgumentException.ThrowIfNullOrWhiteSpace(req.ThreadId);
        return SyncFromShelfAsync(req.ThreadId.Trim(), $"Selected thread '{req.ThreadId.Trim()}'.", ct);
    }

    [On]
    public async Task Send(ChatScreenSendMessage req, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(req);
        ArgumentException.ThrowIfNullOrWhiteSpace(req.Text);
        var target = string.IsNullOrWhiteSpace(req.ThreadId) ? State.ActiveThreadId : req.ThreadId.Trim();
        if (IsAttached)
        {
            var shelf = ResolveContract<IChatShelf>(new NeuronId(Id.Brain, IChatShelf.TypeName, IChatShelf.DefaultKey));
            _ = await shelf.SendMessageAsync(target, req.Text.Trim(), ct);
        }

        await SyncFromShelfAsync(target, "Message sent.", ct);
    }

    private async Task SyncFromShelfAsync(string preferredThreadId, string status, CancellationToken ct)
    {
        if (!IsAttached)
        {
            await Show(State with { ActiveThreadId = preferredThreadId, Status = status });
            return;
        }

        try
        {
            var shelf = Services.GetRequiredService<IGrainBrainResolver>().ResolveBrain(Id.Brain).Get<IChatShelf>(new NeuronId(Id.Brain, IChatShelf.TypeName, IChatShelf.DefaultKey));
            var allThreads = await shelf.ListThreadsAsync(includeArchived: false, ct);
            var activeId = !string.IsNullOrWhiteSpace(preferredThreadId)
                ? preferredThreadId
                : (allThreads.FirstOrDefault()?.Id ?? ChatDefaults.MainThreadId);
            var conv = Services.GetRequiredService<IGrainBrainResolver>().ResolveBrain(Id.Brain).Get<IConversation>(new NeuronId(Id.Brain, IConversation.TypeName, activeId));
            var page = await conv.ReadPageAsync(ct: ct);
            await Show(new ChatScreenState(
                ActiveThreadId: page.Thread.Id,
                ActiveTitle: page.Thread.Title,
                SessionCount: allThreads.Count(static t => t.Kind == ThreadKind.DirectAssistant),
                RoomCount: allThreads.Count(static t => t.Kind != ThreadKind.DirectAssistant),
                Threads: allThreads,
                Messages: page.Messages,
                Status: status));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "ChatScreen sync skipped for {ThreadId}.", preferredThreadId);
            await Show(State with { ActiveThreadId = preferredThreadId, Status = status });
        }
    }

    protected override View Render(ChatScreenState state) => new(state.ActiveTitle, RenderNode(state));

    private static Node RenderNode(ChatScreenState state)
    {
        var threads = state.Threads ?? [];
        var messages = state.Messages ?? [];
        return VStack(
            Space.Md,
            HStack(
                Space.Sm,
                new Heading(state.ActiveTitle, 2, $"Thread: {state.ActiveThreadId} · {state.Status}"),
                new Spacer(0),
                new ActionRowNode(
                [
                    Kit.Button("Refresh", new ChatScreenRefresh(), ButtonVariant.Primary, Icons.RefreshCw, "chat-refresh", small: true),
                ], MaxVisible: 2, AutomationName: "Chat actions")),
            Grid(
                3,
                Space.Sm,
                new MetricTileNode("kpi-chat-sessions", "chat", "Sessions", state.SessionCount.ToString(CultureInfo.InvariantCulture), StatusLabel: "Direct / @Ino", StatusTone: "done"),
                new MetricTileNode("kpi-chat-rooms", "chat", "DMs & Rooms", state.RoomCount.ToString(CultureInfo.InvariantCulture), StatusLabel: "E2EE Shared", StatusTone: "accent"),
                new MetricTileNode("kpi-chat-messages", "chat", "Messages", messages.Length.ToString(CultureInfo.InvariantCulture), StatusLabel: state.ActiveTitle, StatusTone: "done")),
            threads.Length > 0
                ? new DataTable(
                    "Threads",
                    ["Thread", "Title", "Kind", "Unread", "Preview"],
                    [.. threads.Select(t => (IReadOnlyList<string>)
                    [
                        t.Id,
                        t.Title,
                        t.Kind.ToString(),
                        t.UnreadCount.ToString(CultureInfo.InvariantCulture),
                        t.Preview ?? string.Empty,
                    ])])
                : new EmptyStateNode("No threads yet", "Start a conversation with @Ino or a friend."),
            messages.Length > 0
                ? new DataTable(
                    "Conversation Transcript",
                    ["Sender", "Role", "Message"],
                    [.. messages.Select(m => (IReadOnlyList<string>)
                    [
                        m.AuthorName,
                        m.Role,
                        m.Text,
                    ])])
                : new EmptyStateNode("No messages in this thread", "Send a message to begin."));
    }
}
