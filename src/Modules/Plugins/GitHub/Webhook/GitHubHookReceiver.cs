using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Http.Webhooks;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Hooks;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Microsoft.GitHub.Webhook;

// POST /hooks/github/{hook}. A connection's hook is opaque and random; the delivery is either signed with that connection's own
// secret (a repository webhook it created) or forwarded by IntoChat Cloud for the shared GitHub App, with a service assertion for
// this brain, the hook URL's origin and this exact body; a forward reaches every connection of the brain on the payload's
// repository. The reserved hook "app" is a registered App's own webhook, signed with the App's secret and routed by
// installation and repository, as before.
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
            Warn_parsing_a_GitHub_webhook_payload(_logger, error);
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

        // A forward is decided on its assertion alone; it never falls back to a signature header. Without a public URL, or for an
        // assertion made for an older origin (a quick tunnel that restarted), this kernel cannot judge it yet: 503, so the cloud
        // retries and catch-up recovers it. Nothing is spent before the gate admits it.
        if (plain.GetService<IPublicIngress>()?.BaseUrl is not { } baseUrl || plain.GetService<IServiceAssertions>() is not { } assertions)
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

        // The body is the one the cloud sent and signed, which for an installation lifecycle event is narrowed to this brain's
        // repositories: it is never compared with GitHub's original or an X-Hub-Signature.
        using var document = JsonDocument.Parse(delivery.Body, new JsonDocumentOptions { MaxDepth = 32 });
        var forwarded = new GitHubHookDelivery(delivery.Hook, deliveryId, eventName, delivery.Body, null, Forwarded: true);
        if (GitHubWebhookHandler.Number(document.RootElement, "repository", "id") is not { } repository || repository <= 0)
        {
            if (eventName != "installation") { return WebhookOutcome.Ignored; }
            // deleted / suspend / unsuspend: every hooked connection of this brain decides whether it runs under that installation.
            var hooked = await ConnectionsOfAsync(IGitHubRepositoryIndex.HooksKey, brain).ConfigureAwait(false);
            return hooked.Length == 0 ? WebhookOutcome.Ignored : await DeliverAsync(brain, hooked, forwarded, ct).ConfigureAwait(false);
        }

        var targets = await ConnectionsOfAsync(IGitHubRepositoryIndex.RepositoryKey(repository), brain).ConfigureAwait(false);
        return targets.Length == 0 ? WebhookOutcome.Ignored : await DeliverAsync(brain, targets, forwarded, ct).ConfigureAwait(false);
    }

    // The connections of one brain on an index list.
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
            activity?.SetTag("github.delivery", delivery.DeliveryId);
            activity?.SetTag("github.event", delivery.Event);
            activity?.SetTag("github.forwarded", delivery.Forwarded);
            try
            {
                var outcome = await Inbound(connection).AcceptHook(delivery, ct).ConfigureAwait(false);
                activity?.SetTag("github.outcome", outcome.ToString());
                results.Add(outcome);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Warn_delivering_a_GitHub_webhook_to_its_c(_logger, error);
                GitHubTelemetry.Failed(activity, error);
                results.Add(WebhookOutcome.Unavailable);
            }
        }

        return Fold(results);
    }

    // A registered App's own webhook: the App's secret proves the delivery, then the installation and repository indexes route it.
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
            // An App-level ping proves the signed delivery path; no connection is addressed.
            if (eventName != "ping") { return WebhookOutcome.Ignored; }
            return app is null || app == await registration.ReadAppIdAsync(ct).ConfigureAwait(false) ? WebhookOutcome.Accepted : WebhookOutcome.Refused;
        }

        if (RejectCheckPayloadWithInvalidHeadSha(payload, eventName)) { return WebhookOutcome.BadRequest; }
        var hash = Convert.ToHexStringLower(SHA256.HashData(delivery.Body));
        var byInstallation = installation is { } installationId ? await Owners.ReadAsync(plain, IGitHubRepositoryIndex.Key(installationId)).ConfigureAwait(false) : [];
        var byRepository = repository is > 0 ? await Owners.ReadAsync(plain, IGitHubRepositoryIndex.RepositoryKey(repository.Value)).ConfigureAwait(false) : [];
        HashSet<string> installationKeys = [.. byInstallation];
        string[] keys = [.. byInstallation.Concat(byRepository).Distinct(StringComparer.Ordinal)];

        var results = new List<WebhookOutcome>();
        foreach (var key in keys)
        {
            var connection = Owners.ConnectionOf(key);
            using var asModule = Owners.AsModule(plain, connection.Brain.Value);
            using var activity = GitHubTelemetry.Source.StartActivity("github.webhook.accept", ActivityKind.Producer);
            try
            {
                var target = Inbound(connection);
                if (await target.Coordinates().ConfigureAwait(false) is not { } coordinates
                    || repository is not null && coordinates.RepositoryId != repository
                    || !installationKeys.Contains(key) && !coordinates.IsDirectToken)
                {
                    continue;
                }

                var classification = GitHubWebhookHandler.Classify(coordinates, payload, eventName);
                if (classification.Failure is { } failure)
                {
                    results.Add(failure);
                    continue;
                }

                GitHubTelemetry.TagReceipt(activity, coordinates, deliveryId, classification.Number);
                var fact = GitHubWebhookHandler.ToEvent(deliveryId, classification, payload, hash, installation, repository, app);
                results.Add(await target.AcceptRepositoryEvent(fact, ct).ConfigureAwait(false) ? WebhookOutcome.Accepted : WebhookOutcome.Duplicate);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Warn_delivering_a_GitHub_App_webhook_even(_logger, error);
                GitHubTelemetry.Failed(activity, error);
                results.Add(WebhookOutcome.Unavailable);
            }
        }

        return Fold(results);
    }

    // Acknowledge only when every intended target durably accepted; a redelivery reaches the ones that did as a duplicate.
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

    // The audience an assertion claims, read without verifying it; only to tell a stale origin from a forgery. Null when unreadable.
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "parsing a GitHub webhook payload")]
    private static partial void Warn_parsing_a_GitHub_webhook_payload(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "delivering a GitHub webhook to its connection")]
    private static partial void Warn_delivering_a_GitHub_webhook_to_its_c(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "delivering a GitHub App webhook event")]
    private static partial void Warn_delivering_a_GitHub_App_webhook_even(ILogger logger, Exception exception);
}
