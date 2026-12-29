using System.Security.Cryptography;
using System.Text;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Apps;

internal static class CanonicalSha256
{
    public static string Hex(ReadOnlySpan<byte> bytes)
        => Convert.ToHexStringLower(SHA256.HashData(bytes));

    public static string Hex(string text)
        => Hex(Encoding.UTF8.GetBytes(text));

    public static bool Matches(ReadOnlySpan<byte> bytes, string? expectedHex)
        => !string.IsNullOrWhiteSpace(expectedHex)
           && string.Equals(Hex(bytes), expectedHex.Trim(), StringComparison.OrdinalIgnoreCase);

    public static bool Matches(string text, string? expectedHex)
        => !string.IsNullOrWhiteSpace(expectedHex)
           && string.Equals(Hex(text), expectedHex.Trim(), StringComparison.OrdinalIgnoreCase);
}
