using ModelRole = IntoChat.Sdk.AI.Models.ModelRole;
using IntoChat.Sdk.Settings;
using IntoChat.Software.Calls.Infrastructure.Voice;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.AI.Voice;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Calls.Presentation;

internal static class CallActivityNotifier
{
    public static async Task TryNotifyConversationCallActivityAsync(
        INeuronProxies brains,
        BrainId hostBrain,
        string canonicalConversationId,
        string roomId,
        bool active,
        bool videoEnabled,
        IServiceProvider services,
        ILogger logger,
        string? callHost = null)
    {
        _ = brains;
        try
        {
            var convKey = CallTargetResolver.NormalizeConversationKey(canonicalConversationId, hostBrain.Value);
            using var hostScope = await EnterHostScopeAsync(hostBrain, services).ConfigureAwait(false);
            await ChatThreadHandle.For(brains, hostBrain, convKey)
                .NotifyCallActivityAsync(roomId, active, videoEnabled, hostBrain: callHost)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Optional shared call activity fanout skipped for room '{RoomId}'.", roomId);
        }
    }

    private static async Task<IDisposable?> EnterHostScopeAsync(BrainId hostBrain, IServiceProvider services)
    {
        var edge = services.GetService<CallerAuthority>();
        if (edge is null) { return null; }

        var callers = services.GetService<ICallerAmbient>();
        if (callers?.Current is { } current && current.Brain != hostBrain)
        {
            return edge.Enter(edge.Module("ino", hostBrain));
        }

        if (callers?.Current is null)
        {
            return edge.Enter(edge.Person(hostBrain.Value, hostBrain.Value, hostBrain));
        }

        return null;
    }

    public static async Task<(string? ModelId, string? Voice)> TryReadBrainVoicePreferencesAsync(
        INeuronProxies brains,
        BrainId brainId,
        ILogger logger,
        CancellationToken ct)
    {
        _ = ct;
        try
        {
            var settings = await brains.Get<IUserSettings>(new NeuronId(brainId, "os.settings", "settings")).Read().ConfigureAwait(false);
            var model = settings.RoleOf(ModelRole.Chat)?.Value;
            var rawVoice = settings.Variables?.FirstOrDefault(static v => string.Equals(v.Key, "ai.voice.persona", StringComparison.Ordinal))?.Value;
            var voice = VoiceSettings.NormalizeVoicePersona(rawVoice);
            return (string.IsNullOrWhiteSpace(model) ? null : model.Trim(), voice);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Could not read voice preferences for brain {BrainId}.", brainId.Value);
            return (null, null);
        }
    }
}
