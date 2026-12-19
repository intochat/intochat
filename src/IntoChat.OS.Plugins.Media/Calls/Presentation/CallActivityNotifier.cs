using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Presentation;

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
        try
        {
            var convKey = CallTargetResolver.NormalizeConversationKey(canonicalConversationId, hostBrain.Value);
            var convNeuronId = new NeuronId(hostBrain, IConversation.Type, convKey);
            using var hostScope = await EnterHostScopeAsync(hostBrain, services).ConfigureAwait(false);
            await brains.Get<IConversation>(convNeuronId)
                .NotifyCallActivity(roomId, active, videoEnabled, hostBrain: callHost)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Optional shared call activity fanout skipped for room '{RoomId}'.", roomId);
        }
    }

    private static async Task<IDisposable?> EnterHostScopeAsync(BrainId hostBrain, IServiceProvider services)
    {
        var edge = services.GetService<EdgeAuthority>();
        if (edge is null) { return null; }

        var callers = services.GetService<ICallerAmbient>();
        if (callers?.Current is { } current && current.Brain != hostBrain)
        {
            return edge.Enter(edge.Module(AIModule.ModuleName, hostBrain));
        }

        if (callers?.Current is null)
        {
            var identity = services.GetService<IIdentityClient>();
            var stamp = await BrainOwners.ResolveOwnerStampAsync(identity, hostBrain).ConfigureAwait(false);
            return edge.Enter(stamp is not null ? stamp.ToPersonCaller(edge) : edge.Module(AIModule.ModuleName, hostBrain));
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
