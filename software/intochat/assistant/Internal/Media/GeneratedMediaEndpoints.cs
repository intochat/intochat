using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Storage.Cas;
using IntoChat.Sdk.Storage.Mesh;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.Software.Assistant.Internal.Media;

internal static class GeneratedMediaEndpoints
{
    internal static void Map(IEndpointRouteBuilder endpoints)
    {
        var group = BrainRouteGroups.Brain(endpoints, "/ai/media").AddEndpointFilter(ModuleRouteGuard.Guard);
        group.MapGet("/cas/{cid}", HandleGetCasMediaAsync);
    }

    private static async Task<IResult> HandleGetCasMediaAsync(
        string cid,
        IFastCdcInformationStore? casStore,
        CancellationToken ct)
    {
        if (casStore is null || !ShardCid.TryParse(cid, out var parsedCid))
        {
            return Results.NotFound();
        }

        var manifest = await casStore.GetManifestAsync(parsedCid, ct).ConfigureAwait(false);
        if (manifest is null)
        {
            return Results.NotFound();
        }

        var bytes = await casStore.ReadAllAsync(parsedCid, ct).ConfigureAwait(false);
        if (bytes is null || bytes.Length == 0)
        {
            return Results.NotFound();
        }

        return Results.Bytes(
            bytes,
            contentType: string.IsNullOrWhiteSpace(manifest.ContentType) ? "application/octet-stream" : manifest.ContentType);
    }
}
