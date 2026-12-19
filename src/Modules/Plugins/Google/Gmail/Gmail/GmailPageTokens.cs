using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;
using IntoChat.OS.Modules.Plugins;

namespace IntoChat.OS.Modules.Google.Gmail;

internal static class GmailPageTokens
{
    internal static string Write(string providerToken, string connection, string mailbox, long generation, ReadOnlySpan<byte> key)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new GmailPageContinuationWire(providerToken, connection, mailbox, generation), PluginsPascalJsonContext.Default.GmailPageContinuationWire);
        var token = Base64Url.EncodeToString(bytes) + "." + Base64Url.EncodeToString(HMACSHA256.HashData(key, bytes));
        if (token.Length > GmailValidation.MaximumPageTokenLength) { throw new InvalidDataException("The provider continuation exceeded the supported size."); }
        return token;
    }

    internal static bool TryRead(string token, string connection, string mailbox, long generation, ReadOnlySpan<byte> key, out string? providerToken)
    {
        providerToken = null;
        if (string.IsNullOrWhiteSpace(token) || token.Length > GmailValidation.MaximumPageTokenLength || key.Length != 32) { return false; }
        var separator = token.IndexOf('.', StringComparison.Ordinal);
        if (separator <= 0 || separator != token.LastIndexOf('.')) { return false; }
        try
        {
            var bytes = Base64Url.DecodeFromChars(token.AsSpan(0, separator));
            var signature = Base64Url.DecodeFromChars(token.AsSpan(separator + 1));
            if (signature.Length != 32 || !CryptographicOperations.FixedTimeEquals(signature, HMACSHA256.HashData(key, bytes))) { return false; }
            var value = JsonSerializer.Deserialize(bytes, PluginsPascalJsonContext.Default.GmailPageContinuationWire);
            if (value is null || value.Connection != connection || value.Generation != generation
                || !string.Equals(value.Mailbox, mailbox, StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(value.ProviderToken)) { return false; }
            providerToken = value.ProviderToken;
            return true;
        }
        catch (FormatException) { return false; }
        catch (JsonException) { return false; }
    }
}
