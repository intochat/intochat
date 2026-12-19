using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Http.Webhooks;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Hooks;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Microsoft.GitHub.Webhook;

internal sealed partial class GitHubHookReceiver(
    GitHubAppRegistration registration,
    IServiceProvider plain,
    ILogger<GitHubHookReceiver>? logger = null) : IWebhookReceiver
{
    public const string AppHook = "app";
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<GitHubHookReceiver>.Instance;

    public string Connector => GitHubModule.ManifestName;

    public async Task<WebhookOutcome> ReceiveAsync(WebhookDelivery delivery, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        var deliveryId = delivery.Header(WebhookScheme.GitHub.DeliveryIdHeader);
        var eventName = delivery.Header(WebhookScheme.GitHub.EventHeader);
        if (!Guid.TryParse(deliveryId, out _) || string.IsNullOrWhiteSpace(eventName)) { return WebhookOutcome.BadRequest; }
        try
        {
            return delivery.Hook == AppHook
                ? await ReceiveAppAsync(delivery, deliveryId!, eventName, cancellationToken).ConfigureAwait(false)
                : await ReceiveConnectionAsync(delivery, deliveryId!, eventName, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException)
        {
            WarnWebhookPayloadParseFailed(_logger, error);
            return WebhookOutcome.BadRequest;
        }
    }

    private async Task<WebhookOutcome> ReceiveConnectionAsync(WebhookDelivery delivery, string deliveryId, string eventName, CancellationToken ct)
    {
        if (await Owners.OwnerAsync(plain, delivery.Hook).ConfigureAwait(false) is not { } owner) { return WebhookOutcome.Unknown; }
        var brain = owner.Brain.Value;
        var authorization = delivery.Header("Authorization");
        if (authorization is null || !authorization.StartsWith(ServiceAssertion.Scheme + " ", StringComparison.OrdinalIgnoreCase))
        {
            var signed = new GitHubHookDelivery(delivery.Hook, deliveryId, eventName, delivery.Body, delivery.Header(WebhookScheme.GitHub.SignatureHeader), Forwarded: false);
            return await DeliverAsync(brain, [owner], signed, ct).ConfigureAwait(false);
        }

        if (plain.GetService(typeof(IPublicIngress)) is not IPublicIngress { BaseUrl: { } baseUrl }
            || plain.GetService(typeof(IServiceAssertions)) is not IServiceAssertions assertions)
        {
            return WebhookOutcome.Unavailable;
        }

        var audience = WebhookRoutes.AudienceOf(baseUrl);
        if (ClaimedAudience(authorization[(ServiceAssertion.Scheme.Length + 1)..]) is { } claimed && !string.Equals(claimed, audience, StringComparison.Ordinal))
        {
            return WebhookOutcome.Unavailable;
        }

        if (await assertions.VerifyForwardedWebhook(authorization, audience, brain, delivery.PathAndQuery, delivery.Body, ct).ConfigureAwait(false) is null)
        {
            return WebhookOutcome.Refused;
        }

        return await DispatchForwardedConnectionAsync(delivery, deliveryId, eventName, brain, ct).ConfigureAwait(false);
    }

    private async Task<WebhookOutcome> DispatchForwardedConnectionAsync(WebhookDelivery delivery, string deliveryId, string eventName, string brain, CancellationToken ct)
    {
        using var document = JsonDocument.Parse(delivery.Body, new JsonDocumentOptions { MaxDepth = 32 });
        var forwarded = new GitHubHookDelivery(delivery.Hook, deliveryId, eventName, delivery.Body, null, Forwarded: true);
        if (GitHubWebhookHandler.Number(document.RootElement, "repository", "id") is not { } repository || repository <= 0)
        {
            if (eventName != "installation") { return WebhookOutcome.Ignored; }
            var hooked = await ConnectionsOfAsync(IGitHubRepositoryIndex.HooksKey, brain).ConfigureAwait(false);
            return hooked.Length == 0 ? WebhookOutcome.Ignored : await DeliverAsync(brain, hooked, forwarded, ct).ConfigureAwait(false);
        }

        var targets = await ConnectionsOfAsync(IGitHubRepositoryIndex.RepositoryKey(repository), brain).ConfigureAwait(false);
        return targets.Length == 0 ? WebhookOutcome.Ignored : await DeliverAsync(brain, targets, forwarded, ct).ConfigureAwait(false);
    }

    private async Task<NeuronId[]> ConnectionsOfAsync(string key, string brain)
        => [.. (await Owners.ReadAsync(plain, key).ConfigureAwait(false))
            .Where(connection => connection.StartsWith(brain + "/", StringComparison.Ordinal))
            .Select(Owners.ConnectionOf)];

    private async Task<WebhookOutcome> DeliverAsync(string brain, NeuronId[] connections, GitHubHookDelivery delivery, CancellationToken ct)
    {
        var results = new List<WebhookOutcome>();
        foreach (var connection in connections)
        {
            using var asModule = Owners.AsModule(plain, brain);
            using var activity = GitHubTelemetry.Source.StartActivity("github.webhook.accept", ActivityKind.Consumer);
            activity?.SetTag("github.delivery", delivery.DeliveryId).SetTag("github.event", delivery.Event).SetTag("github.forwarded", delivery.Forwarded);
            try
            {
                var outcome = await Inbound(connection).AcceptHook(delivery, ct).ConfigureAwait(false);
                activity?.SetTag("github.outcome", outcome.ToString());
                results.Add(outcome);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                WarnWebhookConnectionDeliveryFailed(_logger, error);
                GitHubTelemetry.Failed(activity, error);
                results.Add(WebhookOutcome.Unavailable);
            }
        }

        return Fold(results);
    }

    private async Task<WebhookOutcome> ReceiveAppAsync(WebhookDelivery delivery, string deliveryId, string eventName, CancellationToken ct)
    {
        var secret = await registration.ReadOptionalSecretAsync("WebhookSecret", ct).ConfigureAwait(false);
        if (secret is not { Length: >= 16 }
            || !WebhookSignature.Holds(WebhookScheme.GitHub, delivery.Header(WebhookScheme.GitHub.SignatureHeader), delivery.Body, WebhookSignature.SecretBytes(secret)))
        {
            return WebhookOutcome.Refused;
        }

        using var document = JsonDocument.Parse(delivery.Body, new JsonDocumentOptions { MaxDepth = 32 });
        var payload = document.RootElement;
        if (payload.ValueKind != JsonValueKind.Object) { return WebhookOutcome.BadRequest; }
        var installation = GitHubWebhookHandler.Number(payload, "installation", "id");
        var repository = GitHubWebhookHandler.Number(payload, "repository", "id");
        var app = GitHubWebhookHandler.Number(payload, "hook", "app_id");
        if (installation is null && repository is not > 0)
        {
            if (eventName != "ping") { return WebhookOutcome.Ignored; }
            return app is null || app == await registration.ReadAppIdAsync(ct).ConfigureAwait(false) ? WebhookOutcome.Accepted : WebhookOutcome.Refused;
        }

        if (RejectCheckPayloadWithInvalidHeadSha(payload, eventName)) { return WebhookOutcome.BadRequest; }
        return await DeliverAppEventAsync(deliveryId, eventName, payload, Convert.ToHexStringLower(SHA256.HashData(delivery.Body)), installation, repository, app, ct).ConfigureAwait(false);
    }

    private async Task<WebhookOutcome> DeliverAppEventAsync(
        string deliveryId, string eventName, JsonElement payload, string hash, long? installation, long? repository, long? app, CancellationToken ct)
    {
        var byInstallation = installation is { } installationId ? await Owners.ReadAsync(plain, IGitHubRepositoryIndex.Key(installationId)).ConfigureAwait(false) : [];
        var byRepository = repository is > 0 ? await Owners.ReadAsync(plain, IGitHubRepositoryIndex.RepositoryKey(repository.Value)).ConfigureAwait(false) : [];
        HashSet<string> installationKeys = [.. byInstallation];
        string[] keys = [.. byInstallation.Concat(byRepository).Distinct(StringComparer.Ordinal)];
        var results = new List<WebhookOutcome>();
        foreach (var key in keys)
        {
            var outcome = await DeliverSingleAppTargetAsync(key, installationKeys, deliveryId, eventName, payload, hash, installation, repository, app, ct).ConfigureAwait(false);
            if (outcome is { } value) { results.Add(value); }
        }

        return Fold(results);
    }

    private async Task<WebhookOutcome?> DeliverSingleAppTargetAsync(
        string key, HashSet<string> installationKeys, string deliveryId, string eventName,
        JsonElement payload, string hash, long? installation, long? repository, long? app, CancellationToken ct)
    {
        var connection = Owners.ConnectionOf(key);
        using var asModule = Owners.AsModule(plain, connection.Brain.Value);
        using var activity = GitHubTelemetry.Source.StartActivity("github.webhook.accept", ActivityKind.Producer);
        try
        {
            var target = Inbound(connection);
            if (await target.Coordinates().ConfigureAwait(false) is not { } coordinates
                || (repository is not null && coordinates.RepositoryId != repository)
                || (!installationKeys.Contains(key) && !coordinates.IsDirectToken))
            {
                return null;
            }

            var classification = GitHubWebhookHandler.Classify(coordinates, payload, eventName);
            if (classification.Failure is { } failure) { return failure; }
            GitHubTelemetry.TagReceipt(activity, coordinates, deliveryId, classification.Number);
            var fact = GitHubWebhookHandler.ToEvent(deliveryId, classification, payload, hash, installation, repository, app);
            return await target.AcceptRepositoryEvent(fact, ct).ConfigureAwait(false) ? WebhookOutcome.Accepted : WebhookOutcome.Duplicate;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnAppWebhookDeliveryFailed(_logger, error);
            GitHubTelemetry.Failed(activity, error);
            return WebhookOutcome.Unavailable;
        }
    }

    private static WebhookOutcome Fold(List<WebhookOutcome> results)
    {
        foreach (var failure in new[] { WebhookOutcome.Unavailable, WebhookOutcome.Refused, WebhookOutcome.BadRequest })
        {
            if (results.Contains(failure)) { return failure; }
        }

        return results.Contains(WebhookOutcome.Accepted) ? WebhookOutcome.Accepted
            : results.Contains(WebhookOutcome.Duplicate) ? WebhookOutcome.Duplicate
            : WebhookOutcome.Ignored;
    }

    internal static string? ClaimedAudience(string token)
    {
        var parts = token.Trim().Split('.');
        if (parts.Length != 3 || parts[1].Length is 0 or > 4096) { return null; }
        try
        {
            using var payload = JsonDocument.Parse(System.Buffers.Text.Base64Url.DecodeFromChars(parts[1]));
            return payload.RootElement.ValueKind == JsonValueKind.Object && payload.RootElement.TryGetProperty("aud", out var aud)
                && aud.ValueKind == JsonValueKind.String ? aud.GetString() : null;
        }
        catch (Exception error) when (error is FormatException or JsonException) { return null; }
    }

    internal static bool RejectCheckPayloadWithInvalidHeadSha(JsonElement payload, string eventName)
    {
        var sha = eventName switch
        {
            "check_run" => GitHubWebhookHandler.String(payload, "check_run", "head_sha"),
            "check_suite" => GitHubWebhookHandler.String(payload, "check_suite", "head_sha"),
            "status" => GitHubWebhookHandler.String(payload, "sha"),
            "workflow_run" => GitHubWebhookHandler.String(payload, "workflow_run", "head_sha"),
            _ => null,
        };
        return sha is not null && !GitHubRepositorySource.IsSha(sha);
    }

    private static HookOwners Owners => GitHubHookKeys.Owners;

    private IGitHubInbound Inbound(NeuronId connection)
        => HookOwners.Neuron<IGitHubInbound>(plain, connection) ?? throw new InvalidOperationException("This host reaches no neurons.");

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed parsing a GitHub webhook payload.")]
    private static partial void WarnWebhookPayloadParseFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed delivering a GitHub webhook to its connection.")]
    private static partial void WarnWebhookConnectionDeliveryFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed delivering a GitHub App webhook event.")]
    private static partial void WarnAppWebhookDeliveryFailed(ILogger logger, Exception exception);
}
