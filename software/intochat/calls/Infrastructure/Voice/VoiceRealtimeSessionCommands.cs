using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Calls.Infrastructure.Voice;

internal static class VoiceRealtimeSessionCommands
{
    internal static async Task SendCancelAndTruncateSafeAsync(
        IRealtimeClientSession session, string? interruptedItemId, int playedAudioMs, ILogger logger, CancellationToken ct)
    {
        try
        {
            if (session.GetService<IInterruptibleRealtimeSession>() is { } interruptible)
            {
                await interruptible.InterruptAndTruncateAsync(interruptedItemId, playedAudioMs, ct).ConfigureAwait(false);
                return;
            }

            if (session.GetService<OpenAI.Realtime.RealtimeSessionClient>() is { } rawOpenAi)
            {
                await rawOpenAi.CancelResponseAsync(ct).ConfigureAwait(false);
                await rawOpenAi.SendCommandAsync(new OpenAI.Realtime.RealtimeClientCommandOutputAudioBufferClear(), ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(interruptedItemId))
                {
                    await rawOpenAi.TruncateItemAsync(interruptedItemId, 0, TimeSpan.FromMilliseconds(Math.Max(0, playedAudioMs)), ct).ConfigureAwait(false);
                }

                return;
            }

            await session.SendAsync(new RealtimeClientMessage { RawRepresentation = new OpenAI.Realtime.RealtimeClientCommandResponseCancel() }, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogDebug(ex, "Realtime interrupt/cancel signal failed."); }
    }

    internal static async Task SendCreateResponseSafeAsync(IRealtimeClientSession session, ILogger logger, CancellationToken ct)
    {
        try { await session.SendAsync(new CreateResponseRealtimeClientMessage(), ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogDebug(ex, "Realtime response trigger failed."); }
    }

    internal static async Task SendUserPromptAndCreateResponseSafeAsync(
        IRealtimeClientSession session, string prompt, ILogger logger, CancellationToken ct)
    {
        try
        {
            await session.SendAsync(new CreateConversationItemRealtimeClientMessage(new RealtimeConversationItem([new TextContent(prompt)], ChatRole.User.Value)), ct).ConfigureAwait(false);
            await session.SendAsync(new CreateResponseRealtimeClientMessage(), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "Realtime text-prompt response trigger failed."); }
    }

    internal static bool IsBargeInSignal(RealtimeServerMessage message)
        => message.Type == VoiceRealtimeMessageTypes.Interrupted
            || message.RawRepresentation is OpenAI.Realtime.RealtimeServerUpdateInputAudioBufferSpeechStarted;
}
