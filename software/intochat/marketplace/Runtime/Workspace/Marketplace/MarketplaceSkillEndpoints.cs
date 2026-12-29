using IntoChat.Software.Marketplace.Contracts.Marketplace;
using IntoChat.Sdk.Sandbox.Marketplace;
using System.Net;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

internal static class MarketplaceSkillEndpoints
{
    public const string Route = "/api/marketplace/skills";
    public const int MaxRequestBytes = SoftwareSkillPackage.MaxBundleBytes + (1024 * 1024);

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        _ = endpoints.MapPost(Route, HandleUpsertSkillAsync)
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes))
            .Produces<SoftwareSkillManifest>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status413PayloadTooLarge);
    }

    private static async Task<IResult> HandleUpsertSkillAsync(HttpContext http, CancellationToken ct)
    {
        if (!TryAuthorizeCaller(http, out var denial)) { return denial!; }
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodyLimit)
        {
            bodyLimit.MaxRequestBodySize = MaxRequestBytes;
        }

        if (http.Request.ContentLength > SoftwareSkillPackage.MaxBundleBytes) { return Results.StatusCode(StatusCodes.Status413PayloadTooLarge); }
        var payload = await SkillBundleHttpValidator.ReadBoundedBodyAsync(http.Request.Body, SoftwareSkillPackage.MaxBundleBytes, ct).ConfigureAwait(false);
        if (payload is null) { return Results.StatusCode(StatusCodes.Status413PayloadTooLarge); }
        if (payload.Length == 0) { return Results.BadRequest("SkillBundle JSON payload is required."); }
        return await VerifyAndPersistSkillAsync(http, payload).ConfigureAwait(false);
    }

    private static async Task<IResult> VerifyAndPersistSkillAsync(HttpContext http, byte[] payload)
    {
        var trustStore = http.RequestServices.GetService<ISkillSignerTrustStore>() ?? InMemorySkillSignerTrustStore.Empty;
        var (bundle, expectedDigest, error) = SkillBundleHttpValidator.DeserializeAndVerify(payload, trustStore);
        if (error is not null || bundle is null || expectedDigest is null) { return error!; }
        var marketplace = http.RequestServices.GetRequiredService<IGrainFactory>().GetGrain<IMarketplace>(IMarketplace.Key);
        await marketplace.UpsertSkill(bundle).ConfigureAwait(false);
        return Results.Json(
            bundle.Manifest with { Sha256 = expectedDigest, TotalSizeBytes = payload.LongLength },
            MarketplaceContractsJson.Default.SoftwareSkillManifest);
    }

    private static bool TryAuthorizeCaller(HttpContext http, out IResult? denial)
    {
        if (http.RequestServices.GetService<ICallerAmbient>() is { } callerAmbient)
        {
            return TryAuthorizeAmbientCaller(callerAmbient.Current, out denial);
        }

        if (http.Connection.RemoteIpAddress is { } remote && !IPAddress.IsLoopback(remote))
        {
            denial = Results.StatusCode(StatusCodes.Status403Forbidden);
            return false;
        }

        if (http.RequestServices.GetService<IPresenceProof>() is { } proof)
        {
            var token = http.Request.Headers.Authorization.ToString();
            var bearer = token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? token["Bearer ".Length..].Trim() : string.Empty;
            if (string.IsNullOrEmpty(bearer) || !proof.MatchesHeader(bearer))
            {
                denial = Results.Unauthorized();
                return false;
            }
        }

        denial = null;
        return true;
    }

    private static bool TryAuthorizeAmbientCaller(Caller? caller, out IResult? denial)
    {
        if (caller is null) { denial = Results.Unauthorized(); return false; }
        if (GuestSurface.Is(caller) || (caller.Actor is Actor.Person && !caller.IsPersonInPerson(caller.Brain)))
        {
            denial = Results.StatusCode(StatusCodes.Status403Forbidden);
            return false;
        }

        denial = null;
        return true;
    }
}
