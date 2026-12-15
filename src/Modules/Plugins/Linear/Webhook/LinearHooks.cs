using System.Diagnostics;
using DigitalBrain.Runtime.Http.Webhooks;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Hooks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Linear.Webhook;

// POST /hooks/linear/{hook}: the opaque hook names one workspace connection, which checks Linear-Signature against its own
// secret. Linear deliveries always come straight from Linear; nothing forwards them.
internal sealed partial class LinearHookReceiver(IServiceProvider plain, ILogger<LinearHookReceiver>? logger = null) : IWebhookReceiver
{
    internal static readonly ActivitySource Source = new("IntoChat.OS.Modules.Linear");
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<LinearHookReceiver>.Instance;

    public string Connector => LinearModule.ManifestName;

    public async Task<WebhookOutcome> ReceiveAsync(WebhookDelivery delivery, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        if (delivery.Header(WebhookScheme.Linear.DeliveryIdHeader) is not { Length: > 0 } deliveryId) { return WebhookOutcome.BadRequest; }
        if (await LinearHookKeys.Owners.OwnerAsync(plain, delivery.Hook).ConfigureAwait(false) is not { } owner
            || HookOwners.Neuron<ILinearInbound>(plain, owner) is not { } target)
        {
            return WebhookOutcome.Unknown;
        }

        using var asModule = LinearHookKeys.Owners.AsModule(plain, owner.Brain.Value);
        using var activity = Source.StartActivity("linear.webhook.accept", ActivityKind.Consumer);
        activity?.SetTag("linear.delivery", deliveryId);
        try
        {
            var outcome = await target.AcceptHook(new LinearHookDelivery(delivery.Hook, deliveryId, delivery.Body, delivery.Header(WebhookScheme.Linear.SignatureHeader)), cancellationToken).ConfigureAwait(false);
            activity?.SetTag("linear.outcome", outcome.ToString());
            return outcome;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_delivering_a_Linear_webhook_to_its_c(_logger, error);
            activity?.SetStatus(ActivityStatusCode.Error);
            return WebhookOutcome.Unavailable;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "delivering a Linear webhook to its connection")]
    private static partial void Warn_delivering_a_Linear_webhook_to_its_c(ILogger logger, Exception exception);
}

internal static class LinearHooks
{
    // Keeps every Linear workspace's webhook pointed at this kernel's public URL (once after start, and whenever the URL changes),
    // and retries the revocation of every disconnected workspace whose grant Linear has not confirmed revoked yet.
    public static IServiceCollection AddLinearHooks(this IServiceCollection services)
        => services.AddHostedService(static plain => new ConnectorHooks<ILinearInbound>(
            plain,
            plain.GetRequiredService<IPublicIngress>(),
            plain.GetRequiredService<IHostApplicationLifetime>(),
            LinearHookKeys.Owners,
            [
                new(ILinearHookIndex.HooksKey, static target => target.RefreshHook(force: false), "refreshing a Linear connection's hook"),
                new(ILinearHookIndex.RevokesKey, static target => target.RetryRevoke(), "revoking a disconnected Linear workspace's grant"),
            ],
            plain.GetRequiredService<ILoggerFactory>().CreateLogger(LogCategory)));

    // The log category the refresher had before it moved onto the kit, so log filters keep matching.
    internal const string LogCategory = "IntoChat.OS.Modules.Linear.Webhook.LinearHooks";
}
