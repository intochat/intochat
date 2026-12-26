using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;

namespace IntoChat.Software.Calls.Infrastructure.Voice;

internal readonly record struct ChatThreadHandle(INeuronProxies? Proxies, NeuronId Id)
{
    public string ThreadKey => Id.Key;

    public static ChatThreadHandle For(INeuronProxies? proxies, BrainId brain, ConversationId conversation)
        => new(proxies, new NeuronId(brain, ChatDefaults.ThreadNeuronType, conversation.Value));

    public static ChatThreadHandle For(INeuronProxies? proxies, BrainId brain, string threadKey)
        => new(proxies, new NeuronId(brain, ChatDefaults.ThreadNeuronType, threadKey));

    private IAgentTurnSink? TryProxy()
        => Proxies?.Get<IAgentTurnSink>(Id);

    public Task<object?> ReadAsync(long? since = null, CancellationToken ct = default)
    {
        _ = since;
        _ = ct;
        return Task.FromResult<object?>(null);
    }

    public async Task<string?> SayAsync(string text, string? messageId = null, CancellationToken ct = default)
    {
        _ = messageId;
        if (TryProxy() is not { } proxy) { return null; }
        var replyId = await proxy.BeginReplyAsync("user", ct: ct).ConfigureAwait(false);
        await proxy.StreamDeltaAsync(replyId, text, ct).ConfigureAwait(false);
        await proxy.CompleteReplyAsync(replyId, ct: ct).ConfigureAwait(false);
        return replyId;
    }

    public Task StopAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.CompletedTask;
    }

    public async Task VoicedAsync(string heard, string reply, ModelId model, string exchangeId, CancellationToken ct = default)
    {
        _ = heard;
        _ = model;
        _ = exchangeId;
        if (TryProxy() is not { } proxy) { return; }
        if (!string.IsNullOrWhiteSpace(reply))
        {
            var replyId = await proxy.BeginReplyAsync("ino", ct: ct).ConfigureAwait(false);
            await proxy.StreamDeltaAsync(replyId, reply, ct).ConfigureAwait(false);
            await proxy.CompleteReplyAsync(replyId, ct: ct).ConfigureAwait(false);
        }
    }

    public async Task PostCallSummaryAsync(CallSummaryDto summary, string postId, CancellationToken ct = default)
    {
        _ = postId;
        if (TryProxy() is not { } proxy) { return; }
        var replyId = await proxy.BeginReplyAsync("calls", ct: ct).ConfigureAwait(false);
        await proxy.StreamDeltaAsync(replyId, $"Call ended ({summary.DurationSeconds}s).", ct).ConfigureAwait(false);
        await proxy.CompleteReplyAsync(replyId, ct: ct).ConfigureAwait(false);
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
        await proxy.CompleteReplyAsync(replyId, ct: ct).ConfigureAwait(false);
    }

    public async Task PostReplyAsync(string agentHandle, string text, UiCardPayload[]? cards = null, CancellationToken ct = default)
    {
        if (TryProxy() is not { } proxy) { return; }
        var replyId = await proxy.BeginReplyAsync(agentHandle, ct: ct).ConfigureAwait(false);
        await proxy.StreamDeltaAsync(replyId, text, ct).ConfigureAwait(false);
        await proxy.CompleteReplyAsync(replyId, cards, ct: ct).ConfigureAwait(false);
    }
}