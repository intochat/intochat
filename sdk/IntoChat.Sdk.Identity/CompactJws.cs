using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using IntoChat.Sdk.Identity.Access;

namespace IntoChat.Sdk.Identity;

internal static class CompactJws
{
    public static string Sign<THeader, TPayload>(
        THeader header, JsonTypeInfo<THeader> headerType,
        TPayload payload, JsonTypeInfo<TPayload> payloadType,
        ECDsa key)
    {
        var body = $"{Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(header, headerType))}.{Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(payload, payloadType))}";
        var sig = key.SignData(Encoding.ASCII.GetBytes(body), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"{body}.{Base64Url.EncodeToString(sig)}";
    }

    public static (THeader Header, TPayload Payload)? Verify<THeader, TPayload>(
        string? token, int maxLength,
        JsonTypeInfo<THeader> headerType, JsonTypeInfo<TPayload> payloadType,
        Func<THeader, ECDsa?> resolveKey)
    {
        if (string.IsNullOrEmpty(token) || token.Length > maxLength) { return null; }
        var parts = token.Split('.');
        if (parts.Length != 3 || parts.Any(static p => p.Length == 0)) { return null; }
        try
        {
            var header = JsonSerializer.Deserialize(Base64Url.DecodeFromChars(parts[0]), headerType);
            if (header is null || resolveKey(header) is not { } key) { return null; }
            var sig = Base64Url.DecodeFromChars(parts[2]);
            if (sig.Length != 64 || !key.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), sig, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
            { return null; }
            var payload = JsonSerializer.Deserialize(Base64Url.DecodeFromChars(parts[1]), payloadType);
            return payload is null ? null : (header, payload);
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentException or CryptographicException)
        {
            return null;
        }
    }
}
