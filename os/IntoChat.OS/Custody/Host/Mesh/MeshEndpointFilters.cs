using System.Buffers.Text;
using System.Text.Json;
using IntoChat.Capabilities.Mesh;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Storage.Mesh;
using Microsoft.AspNetCore.Http;

namespace IntoChat.Host.Mesh;

internal static class MeshEndpointFilters
{
    public const string GrantHeaderName = "X-Mesh-Grant";

    public static string EncodeGrantHeader(PeerCapabilityGrant grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        var json = JsonSerializer.SerializeToUtf8Bytes(grant, MeshGrantJsonContext.Default.PeerCapabilityGrant);
        return Base64Url.EncodeToString(json);
    }

    public static PeerCapabilityGrant? DecodeGrantHeader(string? encoded)
    {
        if (string.IsNullOrWhiteSpace(encoded)) { return null; }
        try
        {
            var json = Base64Url.DecodeFromChars(encoded.Trim());
            return JsonSerializer.Deserialize(json, MeshGrantJsonContext.Default.PeerCapabilityGrant);
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    public static async ValueTask<(PeerCapabilityGrant? Grant, IResult? Denial)> TryAuthorizeAsync(
        HttpContext http, CapabilityGrantVerifier verifier, string requiredScope, long projectedBytes, TimeProvider clock, CancellationToken ct)
    {
        var peerSpki = PinnedPeerCertificateTools.ExtractVerifiedP256Spki(http.Connection.ClientCertificate, clock.GetUtcNow());
        if (peerSpki.Length == 0) { return (null, Results.StatusCode(StatusCodes.Status401Unauthorized)); }

        var grant = DecodeGrantHeader(http.Request.Headers[GrantHeaderName].FirstOrDefault());
        var decision = await verifier.VerifyAsync(grant, peerSpki, requiredScope, projectedBytes, ct: ct).ConfigureAwait(false);
        if (decision.Allowed) { return (grant, null); }

        var denial = decision.Failure switch
        {
            CapabilityGrantFailure.RateLimited => Results.StatusCode(StatusCodes.Status429TooManyRequests),
            CapabilityGrantFailure.StorageQuotaExceeded => Results.StatusCode(StatusCodes.Status413PayloadTooLarge),
            CapabilityGrantFailure.MalformedGrant => Results.StatusCode(StatusCodes.Status401Unauthorized),
            _ => Results.StatusCode(StatusCodes.Status403Forbidden),
        };
        return (null, denial);
    }

    public static async ValueTask<(T? Value, IResult? Error)> ReadJsonAsync<T>(HttpRequest request, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo, string errorMessage, CancellationToken ct)
    {
        try
        {
            var value = await JsonSerializer.DeserializeAsync(request.Body, typeInfo, ct).ConfigureAwait(false);
            return value is null ? (default, Results.BadRequest(errorMessage)) : (value, null);
        }
        catch (JsonException)
        {
            return (default, Results.BadRequest(errorMessage));
        }
    }
}
