using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;

namespace IntoChat.Mesh.Domain;

public sealed class UcanCapabilityChainVerifier(
    Func<BrainId, long>? minimumRevocationEpochLookup = null,
    Func<DelegatedCapabilityToken, bool>? signatureValidator = null,
    int maxChainDepth = 8) : ICapabilityChainVerifier
{
    public ValueTask<CapabilityChainVerificationResult> VerifyChainAsync(
        IReadOnlyList<DelegatedCapabilityToken> chain,
        string requiredScope,
        BrainId verifierBrainId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var headerError = ValidateChainHeader(chain, requiredScope);
        if (headerError is not null)
        {
            return Fail(headerError);
        }

        for (var i = 0; i < chain.Count; i++)
        {
            var error = ValidateHop(chain[i], i > 0 ? chain[i - 1] : null, verifierBrainId, nowUtc);
            if (error is not null)
            {
                return Fail(error, i);
            }
        }

        return chain[^1].AllowedScopes.Contains(requiredScope, StringComparer.Ordinal)
            ? ValueTask.FromResult(new CapabilityChainVerificationResult(true, null, chain.Count))
            : Fail($"Leaf token does not grant required scope '{requiredScope}'.", chain.Count);
    }

    private string? ValidateChainHeader(IReadOnlyList<DelegatedCapabilityToken> chain, string requiredScope)
    {
        if (chain is null || chain.Count == 0)
        {
            return "Capability chain must not be empty.";
        }

        if (chain.Count > maxChainDepth)
        {
            return $"Capability chain depth {chain.Count} exceeds maximum {maxChainDepth}.";
        }

        return string.IsNullOrWhiteSpace(requiredScope) ? "Required scope must not be empty." : null;
    }

    private string? ValidateHop(
        DelegatedCapabilityToken token,
        DelegatedCapabilityToken? parent,
        BrainId verifierBrainId,
        DateTimeOffset nowUtc)
    {
        if (token.VerifierBrainId != verifierBrainId)
        {
            return "Token verifier brain ID does not match expected verifier.";
        }

        if (token.IssuerSignature is null || token.IssuerSignature.Length == 0)
        {
            return "Token issuer signature is missing.";
        }

        if (signatureValidator is not null && !signatureValidator(token))
        {
            return "Token issuer signature verification failed.";
        }

        return ValidateTimingAndRevocation(token, parent, nowUtc)
            ?? ValidateLinkageAndScopes(token, parent);
    }

    private string? ValidateTimingAndRevocation(
        DelegatedCapabilityToken token,
        DelegatedCapabilityToken? parent,
        DateTimeOffset nowUtc)
    {
        if (token.MaxTokenTtl <= TimeSpan.Zero || token.ExpiresAtUtc <= token.IssuedAtUtc)
        {
            return "Token lifetime bounds are invalid.";
        }

        if (token.ExpiresAtUtc - token.IssuedAtUtc > token.MaxTokenTtl)
        {
            return "Token lifetime exceeds MaxTokenTtl.";
        }

        if (nowUtc < token.IssuedAtUtc || nowUtc >= token.ExpiresAtUtc)
        {
            return "Token is not active at the current time.";
        }

        if (parent is not null && (token.MaxTokenTtl > parent.MaxTokenTtl || token.ExpiresAtUtc > parent.ExpiresAtUtc))
        {
            return "Delegated token cannot exceed parent TTL or expiration.";
        }

        var minEpoch = minimumRevocationEpochLookup?.Invoke(token.IssuerBrainId) ?? 0L;
        return token.RevocationEpoch < minEpoch ? "Token revocation epoch is revoked." : null;
    }

    private static string? ValidateLinkageAndScopes(DelegatedCapabilityToken token, DelegatedCapabilityToken? parent)
    {
        if (token.AllowedScopes is null || token.AllowedScopes.Length == 0)
        {
            return "Token must declare at least one allowed scope.";
        }

        if (parent is null)
        {
            return token.ParentTokenCid is not null ? "Root token must not specify a ParentTokenCid." : null;
        }

        if (token.ParentTokenCid != parent.TokenCid)
        {
            return "Delegated token ParentTokenCid does not match parent TokenCid.";
        }

        if (token.IssuerBrainId != parent.AudienceBrainId)
        {
            return "Delegated token issuer does not match parent audience.";
        }

        var parentScopes = new HashSet<string>(parent.AllowedScopes, StringComparer.Ordinal);
        return token.AllowedScopes.All(parentScopes.Contains)
            ? null
            : "Delegated token scopes must be a subset of parent scopes.";
    }

    private static ValueTask<CapabilityChainVerificationResult> Fail(string reason, int depth = 0)
        => ValueTask.FromResult(new CapabilityChainVerificationResult(false, reason, depth));
}
