using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Http.Webhooks;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Identity.External;

internal sealed class ServiceAssertions(TrustedIssuerKeys issuers, AuthorityNeurons neurons, TimeProvider clock, ILogger<ServiceAssertions> log) : IServiceAssertions
{
    private const string LedgerPrefix = "service:";

    public async Task<string?> Verify(string? authorization, string operation, string method, string pathAndQuery, ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        ArgumentNullException.ThrowIfNull(pathAndQuery);

        var prefix = ServiceAssertion.Scheme + " ";
        if (authorization is null || !authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { return null; }

        var claims = ServiceAssertion.Verify(authorization[prefix.Length..].Trim(), issuers.ServicesOf, clock);
        if (claims is null) { log.LogInformation("Service assertion refused for {Operation}: it did not verify", operation); return null; }

        if (!string.Equals(claims.Operation, operation, StringComparison.Ordinal)
            || !string.Equals(claims.Request, ServiceAssertion.Request(method, pathAndQuery, body.Span), StringComparison.Ordinal))
        {
            log.LogWarning("Service assertion from {Issuer} refused: it names {Asserted}, not this {Operation} request", claims.Issuer, claims.Operation, operation);
            return null;
        }

        return await ConsumeJtiAsync(claims.Issuer, claims.Jti, claims.ExpiresAt, operation, cancellationToken).ConfigureAwait(false)
            ? claims.Issuer
            : null;
    }

    public async Task<string?> VerifyForwardedWebhook(string? authorization, string audience, string brain, string pathAndQuery, ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(audience);
        ArgumentException.ThrowIfNullOrWhiteSpace(brain);
        ArgumentException.ThrowIfNullOrWhiteSpace(pathAndQuery);
        if (authorization is null || !authorization.StartsWith(ServiceAssertion.Scheme + " ", StringComparison.OrdinalIgnoreCase)) { return null; }

        var decision = WebhookGate.Admit(WebhookScheme.GitHub, name => string.Equals(name, "Authorization", StringComparison.OrdinalIgnoreCase) ? authorization : null,
            body.Span, pathAndQuery, [], brain, name => issuers.ServicesOf(name) is { } trusted ? (trusted.Key, audience) : null, clock);
        if (decision is not { Admission: WebhookAdmission.Forwarded, AssertionId: { } jti, Issuer: { } issuer, ExpiresAt: { } expiresAt })
        {
            log.LogInformation("Forwarded webhook refused for {Path}: the assertion did not verify for this hook", pathAndQuery);
            return null;
        }

        return await ConsumeJtiAsync(issuer, jti, expiresAt, "webhook", cancellationToken).ConfigureAwait(false) ? issuer : null;
    }

    private async Task<bool> ConsumeJtiAsync(string issuer, string jti, DateTimeOffset expiresAt, string operation, CancellationToken ct)
    {
        bool fresh;
        using (neurons.Own())
        {
            fresh = await neurons.ExternalTicketReplay(LedgerPrefix + issuer, jti).Consume(jti, expiresAt).WaitAsync(ct).ConfigureAwait(false);
        }

        if (!fresh) { log.LogWarning("Service assertion from {Issuer} refused for {Operation}: it was already used", issuer, operation); }
        return fresh;
    }
}
