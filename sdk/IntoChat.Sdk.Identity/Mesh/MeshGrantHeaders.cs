using System.Text.Json;
using IntoChat.Capabilities.Mesh;

namespace IntoChat.Capabilities.Mesh;

public static class MeshGrantHeaders
{
    public const string DefaultPrefix = "/mesh/v1";
    public const string GrantHeaderName = "X-IntoChat-Mesh-Grant";

    public static string EncodeGrantHeader(PeerCapabilityGrant grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        var json = JsonSerializer.SerializeToUtf8Bytes(grant, MeshGrantJsonContext.Default.PeerCapabilityGrant);
        return Convert.ToBase64String(json);
    }

    public static PeerCapabilityGrant? DecodeGrantHeader(string? encoded)
    {
        if (string.IsNullOrWhiteSpace(encoded))
        {
            return null;
        }

        try
        {
            var bytes = Convert.FromBase64String(encoded.Trim());
            return JsonSerializer.Deserialize(bytes, MeshGrantJsonContext.Default.PeerCapabilityGrant);
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return null;
        }
    }
}
