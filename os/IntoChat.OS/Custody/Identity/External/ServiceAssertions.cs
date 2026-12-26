using IntoChat.Capabilities.Identity;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using Microsoft.Extensions.Logging;

namespace IntoChat.Identity.External;

internal sealed class ServiceAssertions(
    TrustedIssuerKeys issuers,
    JtiReplayGuard replay,
    TimeProvider clock,
    ILogger<ServiceAssertions> log) : IServiceAssertions
{
    private const string LedgerPrefix = "service:";

    public Task<string?> Verify(
        string? authorization,
        string operation,
        string method,
        string pathAndQuery,
        ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        ArgumentNullException.ThrowIfNull(pathAndQuery);

        var prefix = ServiceAssertion.Scheme + " ";
        if (authorization is null || !authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult<string?>(null);
        }

        var claims = ServiceAssertion.Verify(authorization[prefix.Length..].Trim(), issuers.ServicesOf, clock);
        if (claims is null)
        {
            log.LogInformation("Service assertion refused for {Operation}: it did not verify", operation);
            return Task.FromResult<string?>(null);
        }

        if (!string.Equals(claims.Operation, operation, StringComparison.Ordinal)
            || !string.Equals(claims.Request, ServiceAssertion.Request(method, pathAndQuery, body.Span), StringComparison.Ordinal))
        {
            log.LogWarning("Service assertion from {Issuer} refused: it names {Asserted}, not this {Operation} request", claims.Issuer, claims.Operation, operation);
            return Task.FromResult<string?>(null);
        }

        if (!replay.TryConsume(LedgerPrefix + claims.Issuer, claims.Jti, claims.ExpiresAt))
        {
            log.LogWarning("Service assertion from {Issuer} refused for {Operation}: it was already used", claims.Issuer, operation);
            return Task.FromResult<string?>(null);
        }

        return Task.FromResult<string?>(claims.Issuer);
    }
}
