using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Assistant.Internal.Sessions;

/// <summary>
/// Stateless, reusable MAF <see cref="ChatHistoryProvider"/> backed by <see cref="InMemoryChatHistoryProvider"/>
/// with MEAI <see cref="MessageCountingChatReducer"/> and per-service-call durable persistence to
/// <c>IAgentThreadSession</c>. Per-session routing metadata is stored in <see cref="AgentSession.StateBag"/>
/// rather than provider instance fields, and persistence uses a bounded non-cancelled token so
/// <c>PersistPartialMessagesOnCancellation</c> succeeds even when the caller cancels a turn.
/// </summary>
internal sealed class OrleansChatHistoryProvider(
    int maxMessages,
    Func<BrainId, string, string, CancellationToken, Task>? persistSessionJson,
    ILogger? logger = null) : ChatHistoryProvider
{
    public const string SessionBrainKey = "intochat.session.brain";
    public const string SessionKeyKey = "intochat.session.key";
    public const string HistoryFingerprintKey = "intochat.session.history-hash";

    private static readonly TimeSpan PersistTimeout = TimeSpan.FromSeconds(5);

    private readonly InMemoryChatHistoryProvider _inner = new(new InMemoryChatHistoryProviderOptions
    {
        ChatReducer = new MessageCountingChatReducer(maxMessages),
    });

    private string[]? _stateKeys;

    public override IReadOnlyList<string> StateKeys => _stateKeys ??= [.. _inner.StateKeys, SessionBrainKey, SessionKeyKey, HistoryFingerprintKey];

    public static void BindSessionTarget(
        AgentSession session,
        BrainId brain,
        string sessionKey,
        string? historyFingerprint)
    {
        ArgumentNullException.ThrowIfNull(session);
        session.StateBag.SetValue(SessionBrainKey, brain.Value, AgentAbstractionsJsonUtilities.DefaultOptions);
        session.StateBag.SetValue(SessionKeyKey, sessionKey, AgentAbstractionsJsonUtilities.DefaultOptions);
        if (historyFingerprint is not null)
        {
            session.StateBag.SetValue(HistoryFingerprintKey, historyFingerprint, AgentAbstractionsJsonUtilities.DefaultOptions);
        }
    }

    public static bool TryGetHistoryFingerprint(AgentSession session, out string? fingerprint)
    {
        ArgumentNullException.ThrowIfNull(session);
        return session.StateBag.TryGetValue(HistoryFingerprintKey, out fingerprint, AgentAbstractionsJsonUtilities.DefaultOptions);
    }

    protected override ValueTask<IEnumerable<ChatMessage>> ProvideChatHistoryAsync(
        InvokingContext context,
        CancellationToken cancellationToken = default)
        => _inner.InvokingAsync(context, cancellationToken);

    protected override async ValueTask StoreChatHistoryAsync(
        InvokedContext context,
        CancellationToken cancellationToken = default)
    {
        await _inner.InvokedAsync(context, cancellationToken);

        if (persistSessionJson is null || context.Session is null)
        {
            return;
        }

        if (!context.Session.StateBag.TryGetValue<string>(SessionBrainKey, out var brainValue, AgentAbstractionsJsonUtilities.DefaultOptions)
            || string.IsNullOrWhiteSpace(brainValue)
            || !context.Session.StateBag.TryGetValue<string>(SessionKeyKey, out var sessionKey, AgentAbstractionsJsonUtilities.DefaultOptions)
            || string.IsNullOrWhiteSpace(sessionKey))
        {
            return;
        }

        try
        {
            using var persistCts = new CancellationTokenSource(PersistTimeout);
            var serialized = await context.Agent.SerializeSessionAsync(context.Session, cancellationToken: persistCts.Token);
            await persistSessionJson(new BrainId(brainValue), sessionKey, serialized.GetRawText(), persistCts.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Failed to persist AgentThreadSession '{SessionKey}' after service call.", sessionKey);
        }
    }
}
