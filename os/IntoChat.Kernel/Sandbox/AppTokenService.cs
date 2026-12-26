using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.Options;

namespace IntoChat.Kernel.Sandbox;

internal sealed record VerifiedAppToken(
    string BrainId,
    string AppKey,
    DateTimeOffset ExpiresUtc,
    string[]? AllowedContracts = null)
{
    public bool IsScoped => AllowedContracts is not null;
}

internal sealed class AppTokenService
{
    private readonly byte[] _secretBytes;
    private readonly TimeProvider _time;
    private readonly TimeSpan _ttl;

    public AppTokenService(IOptions<SandboxOptions> options, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _time = time ?? TimeProvider.System;
        _ttl = TimeSpan.FromMinutes(Math.Clamp(options.Value.TokenTtlMinutes, 1, 1440));
        var configured = options.Value.TokenSigningMaterial;
        _secretBytes = !string.IsNullOrWhiteSpace(configured)
            ? SHA256.HashData(Encoding.UTF8.GetBytes(configured))
            : RandomNumberGenerator.GetBytes(32);
    }

    public string Issue(string brainId, string appKey)
        => IssueCore(ParseBrain(brainId), appKey, allowedContracts: null, ttl: null);

    public string IssueScoped(BrainId brainId, string appKey, IEnumerable<string> allowedContracts, TimeSpan? ttl = null)
    {
        ArgumentNullException.ThrowIfNull(allowedContracts);
        var normalized = ContractCatalog.NormalizeScopeList(allowedContracts);
        var forbidden = normalized.Where(ContractCatalog.IsAuthority).ToArray();
        if (forbidden.Length > 0)
        {
            throw new UnauthorizedAccessException($"Cannot mint a scoped AppToken granting authority contract(s): {string.Join(", ", forbidden)}.");
        }

        return IssueCore(brainId, appKey, normalized, ttl);
    }

    private string IssueCore(BrainId brainId, string appKey, string[]? allowedContracts, TimeSpan? ttl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId.Value);
        ArgumentException.ThrowIfNullOrWhiteSpace(appKey);
        var effectiveTtl = ttl.HasValue ? TimeSpan.FromTicks(Math.Clamp(ttl.Value.Ticks, TimeSpan.FromSeconds(1).Ticks, _ttl.Ticks)) : _ttl;
        var payload = new TokenPayload(brainId.Value, appKey, _time.GetUtcNow().Add(effectiveTtl).ToUnixTimeSeconds(), allowedContracts);
        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payload, SandboxEdgeJsonContext.Default.TokenPayload);
        return $"{Base64UrlEncode(payloadBytes)}.{Base64UrlEncode(ComputeHmac(payloadBytes))}";
    }

    private static BrainId ParseBrain(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return value.StartsWith('@') ? BrainId.System(value[1..]) : new BrainId(value);
    }

    public bool TryVerify(string? token, out VerifiedAppToken? verified)
    {
        verified = null;
        if (!TryExtractSignedSegments(token, out var payloadBytes, out var signature)) { return false; }
        if (!CryptographicOperations.FixedTimeEquals(signature, ComputeHmac(payloadBytes))) { return false; }
        var payload = TryDeserializePayload(payloadBytes);
        if (payload is null || string.IsNullOrWhiteSpace(payload.BrainId) || string.IsNullOrWhiteSpace(payload.AppKey)) { return false; }
        var expires = DateTimeOffset.FromUnixTimeSeconds(payload.ExpiresUnix);
        if (expires <= _time.GetUtcNow()) { return false; }
        var scopes = payload.AllowedContracts is null ? null : ContractCatalog.NormalizeScopeList(payload.AllowedContracts);
        verified = new VerifiedAppToken(payload.BrainId, payload.AppKey, expires, scopes);
        return true;
    }

    private static bool TryExtractSignedSegments(string? token, out byte[] payloadBytes, out byte[] signature)
    {
        payloadBytes = [];
        signature = [];
        if (string.IsNullOrWhiteSpace(token)) { return false; }
        var dot = token.IndexOf('.', StringComparison.Ordinal);
        return dot > 0
            && dot < token.Length - 1
            && TryBase64UrlDecode(token[..dot], out payloadBytes)
            && TryBase64UrlDecode(token[(dot + 1)..], out signature);
    }

    private static TokenPayload? TryDeserializePayload(byte[] payloadBytes)
    {
        try { return JsonSerializer.Deserialize(payloadBytes, SandboxEdgeJsonContext.Default.TokenPayload); }
        catch (JsonException) { return null; }
    }

    private byte[] ComputeHmac(byte[] data)
    {
        using var hmac = new HMACSHA256(_secretBytes);
        return hmac.ComputeHash(data);
    }

    private static string Base64UrlEncode(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool TryBase64UrlDecode(string segment, out byte[] bytes)
    {
        var padded = segment.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2: padded += "=="; break;
            case 3: padded += "="; break;
            case 1:
                bytes = [];
                return false;
        }

        try
        {
            bytes = Convert.FromBase64String(padded);
            return true;
        }
        catch (FormatException)
        {
            bytes = [];
            return false;
        }
    }

    internal sealed record TokenPayload(string BrainId, string AppKey, long ExpiresUnix, string[]? AllowedContracts = null);
}
