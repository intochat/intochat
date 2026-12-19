using System.Collections.Concurrent;
using DigitalBrain.Brains;
using DigitalBrain.Runtime.Http;
using IntoChat.OS.Host.Brains;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Host.Client;

internal sealed partial class OsBrainRouteInitializer(
    IIntoChatOSBrains brains,
    IBrainResidencyRegistry residencyRegistry,
    ILogger<OsBrainRouteInitializer> logger) : IBrainRouteInitializer
{
    private readonly ConcurrentDictionary<string, Lazy<Task>> _created = new(StringComparer.Ordinal);

    public async ValueTask InitializeAsync(string accountId, string brainId, CancellationToken cancellationToken = default)
    {
        var scope = BrainScope.Create(accountId, brainId).Id;
        var creating = _created.GetOrAdd(scope, _ => new Lazy<Task>(() =>
        {
            var brain = brains.Get<DigitalBrain.Brains.IBrain>(DigitalBrain.Brains.IBrain.Key(scope));
            return residencyRegistry is not null && residencyRegistry.TryGetEphemeral(scope, out var ephemeral)
                ? brain.CreateEphemeral(new Owner(accountId), ephemeral)
                : brain.Create(new Owner(accountId));
        }));
        try { await creating.Value.WaitAsync(cancellationToken).ConfigureAwait(false); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_best_effort_brain_EnsureCreated(logger, error);
            _ = _created.TryRemove(new KeyValuePair<string, Lazy<Task>>(scope, creating));
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "best-effort brain EnsureCreated")]
    private static partial void Warn_best_effort_brain_EnsureCreated(ILogger logger, Exception exception);
}
