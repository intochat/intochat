using System.Globalization;
using IntoChat.Apps;
using IntoChat.Chat;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.Apps;
using IntoChat.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using static IntoChat.UI.Kit;

namespace IntoChat.Software.IntoChat.Chat;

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

[Neuron("app.chat"), Screen("app.chat", Title = "Chat", Icon = "message-square", Category = "Social", Dock = 1)]
public sealed class ChatScreen : WorkbenchScreenBase<ChatScreenState>
{
    private readonly IServiceProvider? _services;
    private readonly ILogger _logger;

    [ActivatorUtilitiesConstructor]
    public ChatScreen(IServiceProvider? services = null, ILogger<ChatScreen>? logger = null)
    {
        _services = services;
        _logger = (ILogger?)logger ?? NullLogger<ChatScreen>.Instance;
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<ChatScreen>(
        ChatDefaults.AppName,
        "5.0.0",
        description: "Chat with @Ino, friends, DMs, encrypted rooms, and voice/video calls.",
        operations:
        [
            new("open", "Open the chat workspace and sync the active thread."),
            new("refresh", "Refresh threads and active conversation messages."),
            new("select-thread", "Switch the active thread in the chat screen."),
            new("send", "Send a message to the active thread."),
        ],
        toolbar:
        [
            new("refresh", Icon: "refresh-cw", Label: "Refresh"),
        ]);

    public new ChatScreenState State => base.State;

    public View Render() => PreviewView(State);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await Context.Wires.EnsureBrainWide(typeof(ChatShelfChanged), typeof(ConversationChanged));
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
    public async Task SelectThread(ChatScreenSelectThread req, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(req);
        ArgumentException.ThrowIfNullOrWhiteSpace(req.ThreadId);
        var target = req.ThreadId.Trim();
        if (_services is not null && Context.ClassOf(ChatDefaults.ShelfNeuronType) is not null)
        {
            _ = await ChatRuntimeDispatcher.DispatchAsync(
                _services,
                ChatDefaults.ShelfId(Id.Brain),
                new ManageChatThread(target, ChatThreadAction.Open),
                ct);
        }

        await SyncFromShelfAsync(target, $"Selected thread '{target}'.", ct);
    }

    [On]
    public async Task Send(ChatScreenSendMessage req, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(req);
        ArgumentException.ThrowIfNullOrWhiteSpace(req.Text);
        var target = string.IsNullOrWhiteSpace(req.ThreadId) ? State.ActiveThreadId : req.ThreadId.Trim();
        if (_services is not null && Context.ClassOf(ChatDefaults.ShelfNeuronType) is not null)
        {
            _ = await ChatRuntimeDispatcher.AskNeuronAsync<ChatMessageSent>(
                _services,
                ChatDefaults.ShelfId(Id.Brain),
                new SendChatMessage(target, req.Text.Trim(), StartTurn: false),
                ct);
        }

        await SyncFromShelfAsync(target, "Message sent.", ct);
    }

    private async Task SyncFromShelfAsync(string preferredThreadId, string status, CancellationToken ct)
    {
        if (_services is null || Context.ClassOf(ChatDefaults.ShelfNeuronType) is null)
        {
            await Show(State with { ActiveThreadId = preferredThreadId, Status = status });
            return;
        }

        try
        {
            var shelfId = ChatDefaults.ShelfId(Id.Brain);
            var shelfSnap = await ChatRuntimeDispatcher.AskNeuronAsync<ChatShelfSnapshot>(
                _services,
                shelfId,
                new ReadChatShelf(IncludeArchived: false),
                ct);
            var shelf = shelfSnap.Shelf;
            var sessions = shelf.Pinned.Concat(shelf.Today).DistinctBy(static t => t.Id).ToArray();
            var allThreads = sessions.Concat(shelf.FriendsAndRooms).DistinctBy(static t => t.Id).ToArray();
            var activeId = !string.IsNullOrWhiteSpace(preferredThreadId)
                ? preferredThreadId
                : (!string.IsNullOrWhiteSpace(shelf.ActiveThreadId) ? shelf.ActiveThreadId : ChatDefaults.MainThreadId);
            var threadSnap = await ChatRuntimeDispatcher.AskNeuronAsync<ChatThreadSnapshot>(
                _services,
                shelfId,
                new ReadChatThread(activeId),
                ct);
            var page = threadSnap.Page;
            await Show(new ChatScreenState(
                ActiveThreadId: page.Thread.Id,
                ActiveTitle: page.Thread.Title,
                SessionCount: sessions.Length,
                RoomCount: shelf.FriendsAndRooms.Length,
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

    protected override Node RenderNode(ChatScreenState state)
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
