using Microsoft.Extensions.DependencyInjection;
using IntoChat.Chat;
using IntoChat.Chat.Contracts;
using IntoChat.Invocation;
using IntoChat.AI.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Apps;

[GenerateSerializer, Alias("chat.shelf-state")]
internal sealed record ChatShelfState
{
    [Id(0)] public long Revision { get; init; }
    [Id(1)] public string ActiveThreadId { get; init; } = ChatWorkspaceDomain.MainThreadId;
    [Id(2)] public ThreadEntry[] Entries { get; init; } = [];
    [Id(3)] public Dictionary<string, string[]> RoomMembers { get; init; } = [];
}

[GrainType(IChatShelf.TypeName)]
internal sealed partial class ChatShelfNeuron(
    [PersistentState("chat-shelf", "brain-state")] IPersistentState<ChatShelfState> state,
    ILogger<ChatShelfNeuron>? logger = null)
    : Neuron<ChatShelfState>(state), IChatShelf
{
    private readonly ILogger _logger = logger ?? NullLogger<ChatShelfNeuron>.Instance;

    static ChatShelfNeuron()
    {
        RuntimeProtocol.Register(ChatContractsJsonContext.Default);
    }

    public Task<ChatShelfDto> ReadShelfAsync(bool includeArchived = false, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var entries = EnsureMainInList(State.Entries);
        return ChatWorkspaceQueryService.GetShelfAsync(
            ownBrain: Id.Brain,
            persistedActiveThreadId: State.ActiveThreadId,
            includeArchived: includeArchived,
            now: Clock.GetUtcNow(),
            listThreadsAsync: archived => Task.FromResult(entries.Where(e => e.Archived == archived).ToArray()),
            listFriendsAsync: () => Task.FromResult(Array.Empty<Friend>()),
            countPendingFriendRequestsAsync: () => Task.FromResult(0),
            readSettingsAsync: ReadUserSettingsAsync,
            readCatalogAsync: ReadModelCatalogAsync,
            logger: _logger,
            ct: ct);
    }

    public async Task<ChatThreadPageDto> ReadThreadAsync(string threadId, long sinceRevision = 0, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = NormalizeThreadId(threadId);
        var entry = FindEntry(cleanId) ?? (ChatWorkspaceDomain.IsMain(cleanId) ? CreateMainEntry() : null);
        var convId = ResolveConversationId(cleanId, entry);
        var conversation = Services.GetRequiredService<IGrainBrainResolver>().ResolveBrain(Id.Brain).Get<IConversation>(convId);
        var page = await conversation.ReadPageAsync(sinceRevision, ct).ConfigureAwait(true);

        var summary = entry is not null
            ? ChatWorkspaceDomain.ToSummary(Id.Brain, entry)
            : ChatWorkspaceDomain.SynthesizeMainSummary(Id.Brain, Clock.GetUtcNow());
        var memberCount = State.RoomMembers.TryGetValue(cleanId, out var members) ? members.Length + 1 : 1;

        return page with
        {
            Thread = summary with { MemberCount = memberCount },
            ActiveModelId = entry?.ModelChoice ?? page.ActiveModelId,
        };
    }

    public Task<ChatThreadSummaryDto[]> ListThreadsAsync(bool includeArchived = false, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var results = EnsureMainInList(State.Entries)
            .Where(e => includeArchived || !e.Archived)
            .OrderByDescending(static e => e.IsPinned)
            .ThenByDescending(static e => e.UpdatedAt)
            .Select(e => ChatWorkspaceDomain.ToSummary(Id.Brain, e))
            .ToArray();
        return Task.FromResult(results);
    }

    private string NormalizeThreadId(string? threadId)
        => string.IsNullOrWhiteSpace(threadId) ? ChatWorkspaceDomain.MainThreadId : threadId.Trim();

    private ThreadEntry? FindEntry(string threadId)
        => Array.Find(State.Entries, e => string.Equals(e.Id, threadId, StringComparison.Ordinal));

    private ThreadEntry CreateMainEntry()
        => new(
            Id: ChatWorkspaceDomain.MainThreadId,
            Title: "Ino",
            UpdatedAt: Clock.GetUtcNow(),
            Archived: false,
            ModelChoice: null,
            Thread: new NeuronId(Id.Brain, IConversation.TypeName, ChatWorkspaceDomain.MainThreadId),
            TrustPosture: ThreadTrustPosture.OwnerTrusted,
            Kind: ThreadKind.DirectAssistant,
            IsHost: true,
            IncludeIno: true,
            IsPinned: true);

    private ThreadEntry[] EnsureMainInList(ThreadEntry[] entries)
        => entries.Any(static e => ChatWorkspaceDomain.IsMain(e.Id))
            ? entries
            : [CreateMainEntry(), .. entries];

    private async Task<(ThreadEntry Entry, int Index)> EnsureThreadEntryAsync(string threadId)
    {
        var cleanId = NormalizeThreadId(threadId);
        var index = Array.FindIndex(State.Entries, e => string.Equals(e.Id, cleanId, StringComparison.Ordinal));
        if (index >= 0)
        {
            return (State.Entries[index], index);
        }

        if (ChatWorkspaceDomain.IsMain(cleanId))
        {
            var main = CreateMainEntry();
            var nextEntries = (ThreadEntry[])[main, .. State.Entries];
            await Store(State with { Revision = State.Revision + 1, Entries = nextEntries }).ConfigureAwait(true);
            return (main, 0);
        }

        throw new KeyNotFoundException($"Chat thread '{cleanId}' does not exist.");
    }

    private NeuronId ResolveConversationId(string threadId, ThreadEntry? entry)
        => entry?.Thread ?? new NeuronId(Id.Brain, IConversation.TypeName, threadId);

    private async Task<UserSettingsState?> ReadUserSettingsAsync()
    {
        var settingsId = new NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey);
        if (ContractGrainBridge.TryResolve(Services, typeof(IUserSettings), settingsId, out var resolved)
            && resolved is IUserSettings settings)
        {
            return await settings.Read().ConfigureAwait(true);
        }

        return null;
    }

    private async Task<(ModelCard[] Cards, ModelAvailability[] Availability)> ReadModelCatalogAsync()
    {
        var catalogId = new NeuronId(Id.Brain, "ai.models", IModelCatalog.Key(Id.Brain.Value));
        if (ContractGrainBridge.TryResolve(Services, typeof(IModelCatalog), catalogId, out var resolved)
            && resolved is IModelCatalog catalog)
        {
            var cards = await catalog.List(Abilities.Text).ConfigureAwait(true);
            var availability = await catalog.Availability().ConfigureAwait(true);
            return (cards, availability);
        }

        return ([], []);
    }
}
