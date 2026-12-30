using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.UI.Internal.Shell.Shared;

internal static partial class CompanionEndpoints
{
    internal static void Map(RouteGroupBuilder brainRoutes)
    {
        brainRoutes.MapPost("/companion/mascot", (HttpContext http, CompanionMascotRequest input, INeuronProxies brain, CancellationToken ct)
            => SelectCompanionMascot(input, brain, OrleansCallerAmbient.CurrentBrainId(), ct, HttpCaller.Current(http)));
        brainRoutes.MapPost("/companion/enabled", (HttpContext http, CompanionEnabledRequest input, INeuronProxies brain, CancellationToken ct)
            => SetCompanionEnabled(input, brain, OrleansCallerAmbient.CurrentBrainId(), ct, HttpCaller.Current(http)));
    }

    internal static async Task<IResult> SelectCompanionMascot(
        CompanionMascotRequest input, INeuronProxies brain, string scope, CancellationToken ct, Caller? caller)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (caller?.For?.Principal is not { Length: > 0 }) { throw new UnauthorizedAccessException("Only a signed-in person updates the companion mascot."); }
        if (!BrainId.IsValid(scope) || caller.Brain != new BrainId(scope)) { throw new UnauthorizedAccessException("The companion belongs to another brain."); }

        var brainId = new BrainId(scope);
        var next = await brain.Get<ICompanion>(new NeuronId(brainId, "os.companion", ICompanion.DefaultKey))
            .SelectMascot(input.MascotId).WaitAsync(ct);
        await brain.Get<IUserSettings>(new NeuronId(brainId, "os.settings", IUserSettings.DefaultKey))
            .SetVariable("companion.persona", next.MascotId).WaitAsync(ct);
        IntoChat.Telemetry.IntoChatTelemetry.UiCompanionStateChanges.Add(1, new KeyValuePair<string, object?>("mascot", next.MascotId));
        return UiEndpointResponses.OkJson(next, UiShellJsonContext.Default.CompanionConfig);
    }

    internal static async Task<IResult> SetCompanionEnabled(
        CompanionEnabledRequest input, INeuronProxies brain, string scope, CancellationToken ct, Caller? caller)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (caller?.For?.Principal is not { Length: > 0 }) { throw new UnauthorizedAccessException("Only a signed-in person toggles the companion."); }
        if (!BrainId.IsValid(scope) || caller.Brain != new BrainId(scope)) { throw new UnauthorizedAccessException("The companion belongs to another brain."); }

        var brainId = new BrainId(scope);
        var next = await brain.Get<ICompanion>(new NeuronId(brainId, "os.companion", ICompanion.DefaultKey))
            .SetEnabled(input.Enabled).WaitAsync(ct);
        await brain.Get<IUserSettings>(new NeuronId(brainId, "os.settings", IUserSettings.DefaultKey))
            .SetVariable("companion.floating-orb", next.Enabled ? "true" : "false").WaitAsync(ct);
        IntoChat.Telemetry.IntoChatTelemetry.UiCompanionStateChanges.Add(1, new KeyValuePair<string, object?>("mascot", next.MascotId));
        return UiEndpointResponses.OkJson(next, UiShellJsonContext.Default.CompanionConfig);
    }

    internal static async Task<(string MascotId, bool OrbEnabled)> ReadOptionalCompanionAsync(
        INeuronProxies brain, BrainId brainId, UserSettingsState? settings, ILogger? logger, CancellationToken ct)
    {
        try
        {
            var config = await brain.Get<ICompanion>(new NeuronId(brainId, "os.companion", ICompanion.DefaultKey)).Read().WaitAsync(ct);
            var mascot = string.IsNullOrWhiteSpace(config.MascotId) ? "ino" : config.MascotId.Trim().ToLowerInvariant();
            return (mascot, config.Enabled);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { LogCompanionUnavailable(logger, ex); }
            var vars = settings?.Variables ?? [];
            var rawMascot = vars.FirstOrDefault(static v => string.Equals(v.Key, "companion.persona", StringComparison.OrdinalIgnoreCase))?.Value?.Trim();
            var mascot = string.IsNullOrWhiteSpace(rawMascot) ? "ino" : rawMascot.ToLowerInvariant();
            var rawOrb = vars.FirstOrDefault(static v => string.Equals(v.Key, "companion.floating-orb", StringComparison.OrdinalIgnoreCase))?.Value;
            var orbEnabled = rawOrb is null || !bool.TryParse(rawOrb, out var parsed) || parsed;
            return (mascot, orbEnabled);
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional ICompanion unavailable when projecting shell.")]
    private static partial void LogCompanionUnavailable(ILogger logger, Exception ex);
}
