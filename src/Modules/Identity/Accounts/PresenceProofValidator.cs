using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Boot.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using static IntoChat.OS.Boot.Contracts.PresenceProof;

namespace IntoChat.OS.Modules.Identity.Accounts;

public interface IPresenceProof
{
    string Token { get; }
    bool MatchesHeader(string? candidate);
    string IssueCookieValue();
    bool MatchesCookie(string? cookieValue);
}

internal sealed class DisabledPresenceProof : IPresenceProof
{
    public static readonly DisabledPresenceProof Instance = new();
    public string Token => string.Empty;
    public bool MatchesHeader(string? presented) => false;
    public string IssueCookieValue() => string.Empty;
    public bool MatchesCookie(string? presented) => false;
}

public sealed class PresenceProofValidator : IPresenceProof
{
    public static readonly RuntimeOptions DefaultRuntimeOptions = new() { HomeKey = "IntoChatOS:Home", DefaultHomeDirectoryName = ".intochat" };
    private static readonly byte[] CookieContext = "intochat-local-presence-cookie-v1"u8.ToArray();

    private readonly byte[] _secretHash;
    private readonly string? _canonicalToken;
    private readonly byte[] _cookieHmacUtf8;

    public PresenceProofValidator(IConfiguration? configuration = null)
        : this(LoadMaterial(configuration))
    {
    }

    public PresenceProofValidator(ReadOnlySpan<byte> rawSecretBytes)
    {
        if (rawSecretBytes.Length < SecretByteCount)
        {
            throw new ArgumentException($"Presence secret must be at least {SecretByteCount} bytes.", nameof(rawSecretBytes));
        }

        _secretHash = SHA256.HashData(rawSecretBytes);
        _canonicalToken = Base64Url.EncodeToString(rawSecretBytes);
        _cookieHmacUtf8 = Encoding.UTF8.GetBytes(ComputeCookieMac(_secretHash));
    }

    private PresenceProofValidator((byte[] SecretHash, string? CanonicalToken) material)
    {
        _secretHash = material.SecretHash;
        _canonicalToken = material.CanonicalToken;
        _cookieHmacUtf8 = Encoding.UTF8.GetBytes(ComputeCookieMac(_secretHash));
    }

    public string Token => _canonicalToken
        ?? throw new InvalidOperationException("Plaintext presence token is unavailable when configured by hash.");

    public string IssueCookieValue() => Encoding.UTF8.GetString(_cookieHmacUtf8);

    public bool MatchesHeader(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate)) { return false; }
        var trimmed = candidate.AsSpan().Trim();
        if (trimmed.Length is 0 or > MaxCandidateChars) { return false; }

        Span<byte> extracted = stackalloc byte[Encoding.UTF8.GetMaxByteCount(trimmed.Length)];
        if (!TryExtractSecretBytes(trimmed, extracted, out var extractedLen)) { return false; }

        Span<byte> candidateHash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(extracted[..extractedLen], candidateHash);
        return CryptographicOperations.FixedTimeEquals(candidateHash, _secretHash);
    }

    public bool MatchesCookie(string? cookieValue)
    {
        if (string.IsNullOrWhiteSpace(cookieValue)) { return false; }
        var trimmed = cookieValue.AsSpan().Trim();
        if (trimmed.Length is 0 or > MaxCandidateChars) { return false; }

        Span<byte> utf8 = stackalloc byte[Encoding.UTF8.GetMaxByteCount(trimmed.Length)];
        var utf8Len = Encoding.UTF8.GetBytes(trimmed, utf8);
        return CryptographicOperations.FixedTimeEquals(utf8[..utf8Len], _cookieHmacUtf8) | MatchesHeader(cookieValue);
    }

    public static bool IsSameOriginRequest(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Headers.TryGetValue("Sec-Fetch-Site", out var fetchSite)
            && fetchSite.Count > 0 && string.Equals(fetchSite[0], "cross-site", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (request.Headers.TryGetValue("Origin", out var origins) && origins.Count > 0 && !string.IsNullOrWhiteSpace(origins[0]))
        {
            return Uri.TryCreate(origins[0]!, UriKind.Absolute, out var originUri) && IsSameHostAndPort(originUri, request);
        }

        return true;
    }

    private static bool IsSameHostAndPort(Uri candidate, HttpRequest request)
    {
        if (!request.Host.HasValue) { return IsLoopbackHost(candidate.Host); }
        if (!string.Equals(candidate.Host, request.Host.Host, StringComparison.OrdinalIgnoreCase)) { return false; }
        return request.Host.Port is not { } reqPort || candidate.IsDefaultPort || candidate.Port == reqPort;
    }

    private static bool IsLoopbackHost(string host)
        => string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "::1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "[::1]", StringComparison.OrdinalIgnoreCase);

    private static string ComputeCookieMac(byte[] key)
    {
        Span<byte> mac = stackalloc byte[HMACSHA256.HashSizeInBytes];
        HMACSHA256.HashData(key, CookieContext, mac);
        return Base64Url.EncodeToString(mac);
    }

    private static (byte[] SecretHash, string? CanonicalToken) LoadMaterial(IConfiguration? configuration)
    {
        var configuredHash = configuration?[TokenHashConfigurationKey];
        if (!string.IsNullOrWhiteSpace(configuredHash))
        {
            var trimmedHash = configuredHash.AsSpan().Trim();
            if (trimmedHash.Length != SHA256.HashSizeInBytes * 2 || !IsHex(trimmedHash))
            {
                throw new InvalidOperationException("Presence token hash must be a 64-character SHA-256 hexadecimal digest.");
            }

            return (Convert.FromHexString(trimmedHash), null);
        }

        if (configuration?[ConfigurationKey] is { Length: > 0 } configured && !string.IsNullOrWhiteSpace(configured))
        {
            return ParseTextMaterial(configured);
        }

        var (filePath, configuredLocation) = PresenceFile.Locate(key => configuration?[key]);
        if (PresenceFile.ReadToken(filePath) is { } fileToken) { return ParseTextMaterial(fileToken); }

        var generated = RandomNumberGenerator.GetBytes(SecretByteCount);
        if (configuredLocation && !string.IsNullOrWhiteSpace(filePath))
        {
            return ParseTextMaterial(PresenceFile.TokenOf(PresenceFileWriter.WriteOrLoadOwnerOnly(filePath, generated)));
        }

        return (SHA256.HashData(generated), Base64Url.EncodeToString(generated));
    }

    private static (byte[] SecretHash, string? CanonicalToken) ParseTextMaterial(string rawText)
    {
        var trimmed = rawText.Trim();
        Span<byte> decoded = stackalloc byte[Encoding.UTF8.GetMaxByteCount(Math.Min(trimmed.Length, MaxCandidateChars))];
        if (TryExtractSecretBytes(trimmed.AsSpan(), decoded, out var decodedLen))
        {
            return (SHA256.HashData(decoded[..decodedLen]), trimmed);
        }

        return (SHA256.HashData(Encoding.UTF8.GetBytes(trimmed)), trimmed);
    }
}
