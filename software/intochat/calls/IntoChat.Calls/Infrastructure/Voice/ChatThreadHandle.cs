using IntoChat.Chat.Contracts;
using IntoChat.Modules.AI.Models;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.AI.Conversations;

public readonly record struct ChatThreadHandle(IServiceProvider? Services, NeuronId Id)
{
    public string ThreadKey => Id.Key;

    public static ChatThreadHandle For(IServiceProvider? services, BrainId brain, ConversationId conversation)
        => new(services, new NeuronId(brain, IConversation.TypeName, conversation.Value));

    public static ChatThreadHandle For(IServiceProvider? services, BrainId brain, string threadKey)
        => new(services, new NeuronId(brain, IConversation.TypeName, threadKey));

    private IConversation? TryProxy()
        => Services?.GetService<INeuronProxies>()?.Get<IConversation>(Id);

    public async Task<ChatThreadPageDto?> ReadAsync(long? since = null, CancellationToken ct = default)
        => TryProxy() is { } proxy
            ? await proxy.ReadPageAsync(since ?? 0, ct).ConfigureAwait(false)
            : null;

    public async Task<string?> SayAsync(string text, string? messageId = null, CancellationToken ct = default)
    {
        _ = messageId;
        if (TryProxy() is not { } proxy) { return null; }
        var msg = await proxy.AppendUserMessageAsync(Id.Brain.Value, text, ct).ConfigureAwait(false);
        return msg.EntryId;
    }

    public Task StopAsync(CancellationToken ct = default)
        => TryProxy()?.StopActiveTurnAsync(ct) ?? Task.CompletedTask;

    public async Task VoicedAsync(string heard, string reply, ModelId model, string exchangeId, CancellationToken ct = default)
    {
        _ = model;
        _ = exchangeId;
        if (TryProxy() is not { } proxy) { return; }
        if (!string.IsNullOrWhiteSpace(heard))
        {
            await proxy.AppendUserMessageAsync(Id.Brain.Value, heard, ct).ConfigureAwait(false);
        }
        if (!string.IsNullOrWhiteSpace(reply))
        {
            var replyId = await proxy.BeginReplyAsync("ino", ct: ct).ConfigureAwait(false);
            await proxy.StreamDeltaAsync(replyId, reply, ct).ConfigureAwait(false);
            await proxy.CompleteReplyAsync(replyId, ct).ConfigureAwait(false);
        }
    }

    public async Task PostCallSummaryAsync(CallSummaryDto summary, string postId, CancellationToken ct = default)
    {
        _ = postId;
        if (TryProxy() is not { } proxy) { return; }
        var replyId = await proxy.BeginReplyAsync("calls", ct: ct).ConfigureAwait(false);
        await proxy.StreamDeltaAsync(replyId, $"Call ended ({summary.DurationSeconds}s).", ct).ConfigureAwait(false);
        await proxy.CompleteReplyAsync(replyId, ct).ConfigureAwait(false);
    }

    public Task NotifyCallActivityAsync(string roomId, bool active, bool videoEnabled, string? hostBrain = null, CancellationToken ct = default)
    {
        _ = roomId;
        _ = active;
        _ = videoEnabled;
        _ = hostBrain;
        _ = ct;
        return Task.CompletedTask;
    }

    public Task ConfigureAsync(ThreadTrustPosture posture, ThreadKind kind, string? title = null, string? leadAgentId = null, CancellationToken ct = default)
    {
        _ = posture;
        _ = kind;
        _ = title;
        _ = leadAgentId;
        _ = ct;
        return Task.CompletedTask;
    }

    public async Task PostNoteAsync(string text, string postId, CancellationToken ct = default)
    {
        _ = postId;
        if (TryProxy() is not { } proxy) { return; }
        var replyId = await proxy.BeginReplyAsync("calls", ct: ct).ConfigureAwait(false);
        await proxy.StreamDeltaAsync(replyId, text, ct).ConfigureAwait(false);
        await proxy.CompleteReplyAsync(replyId, ct).ConfigureAwait(false);
    }

    public async Task PostReplyAsync(string agentHandle, string text, UiCardPayload[]? cards = null, CancellationToken ct = default)
    {
        _ = cards;
        if (TryProxy() is not { } proxy) { return; }
        var replyId = await proxy.BeginReplyAsync(agentHandle, ct: ct).ConfigureAwait(false);
        await proxy.StreamDeltaAsync(replyId, text, ct).ConfigureAwait(false);
        await proxy.CompleteReplyAsync(replyId, ct).ConfigureAwait(false);
    }
}
