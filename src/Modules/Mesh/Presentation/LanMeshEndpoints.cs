using System.Text.Json.Serialization;
using IntoChat.Mesh.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.Mesh.Presentation;

public static class LanMeshEndpoints
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        static IResult GetLanPeers(LanMeshBeacon beacon)
        {
            var peers = beacon.GetActivePeers();
            return Results.Json(
                new LanPeersResponse(peers),
                LanPeersJsonContext.Default.LanPeersResponse);
        }

        _ = endpoints.MapGet("/api/mesh/lan-peers", GetLanPeers);
        _ = endpoints.MapGet("/api/mesh/lan/peers", GetLanPeers).ExcludeFromDescription();
    }
}

public sealed record LanPeersResponse(IReadOnlyList<LanPeerInfo> Peers);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LanPeersResponse))]
[JsonSerializable(typeof(LanPeerInfo))]
[JsonSerializable(typeof(IReadOnlyList<LanPeerInfo>))]
internal sealed partial class LanPeersJsonContext : JsonSerializerContext;
