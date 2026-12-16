using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Orleans;

namespace IntoChat.OS.Kernel.AspireServer;

/// <summary>
/// Maps the Kernel HTTP publishing endpoint <c>POST /api/marketplace/skills</c> (&lt;= 20 MiB)
/// enforcing caller authorization, Ed25519 signature &amp; privacy/safety scanning, and delegating to <see cref="IMarketplace.UpsertSkill"/>.
/// </summary>
internal static class MarketplaceSkillEndpoints
{
    public const string Route = "/api/marketplace/skills";
    public const int MaxRequestBytes = SkillBundle.MaxBundleBytes + (1024 * 1024);

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapPost(Route, async (HttpContext http, CancellationToken ct) =>
        {
            if (!TryAuthorizeCaller(http, out var denial))
            {
                return denial!;
            }

            if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodyLimit)
            {
                bodyLimit.MaxRequestBodySize = MaxRequestBytes;
            }

            if (http.Request.ContentLength is { } contentLen && contentLen > SkillBundle.MaxBundleBytes)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            using var buffer = new MemoryStream();
            var scratch = new byte[64 * 1024];
            long totalRead = 0;
            int read;
            while ((read = await http.Request.Body.ReadAsync(scratch, ct).ConfigureAwait(false)) > 0)
            {
                totalRead += read;
                if (totalRead > SkillBundle.MaxBundleBytes)
                {
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                }

                buffer.Write(scratch, 0, read);
            }

            var payload = buffer.ToArray();
            if (payload.Length == 0)
            {
                return Results.BadRequest("SkillBundle JSON payload is required.");
            }

            SkillBundle? bundle;
            try
            {
                bundle = JsonSerializer.Deserialize(payload, MarketplaceContractsJson.Default.SkillBundle);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Malformed SkillBundle JSON.");
            }

            if (bundle is null || bundle.Manifest is null)
            {
                return Results.BadRequest("SkillBundle or Manifest is missing.");
            }

            var expectedDigest = SkillBundle.ComputeDigest(
                bundle.Manifest,
                bundle.CompiledHeads,
                bundle.WeightBlobs,
                bundle.Expertise,
                bundle.Scripts,
                bundle.FeatureFiles,
                bundle.OwnerRules);
            if (string.IsNullOrWhiteSpace(bundle.Sha256)
                || !string.Equals(bundle.Sha256, expectedDigest, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(bundle.Manifest.Sha256, expectedDigest, StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest("SkillBundle content digest verification failed.");
            }

            if (!SkillBundleSigning.VerifyBundleSignature(bundle, out var sigError))
            {
                return Results.BadRequest(sigError ?? "SkillBundle Ed25519 signature verification failed.");
            }

            var scan = BundlePrivacyAndSafetyScanner.Scan(
                bundle,
                compiledPeBlobs: null,
                requireSigned: true,
                requireFeatureFiles: false);
            if (!scan.Passed)
            {
                return Results.BadRequest($"SkillBundle failed safety scan: {string.Join("; ", scan.Findings)}");
            }

            var grains = http.RequestServices.GetRequiredService<IGrainFactory>();
            var marketplace = grains.GetGrain<IMarketplace>(IMarketplace.Key);
            await marketplace.UpsertSkill(bundle).ConfigureAwait(false);

            var responseManifest = bundle.Manifest with
            {
                Sha256 = expectedDigest,
                TotalSizeBytes = payload.LongLength,
            };
            return Results.Json(responseManifest, MarketplaceContractsJson.Default.SkillManifest);
        })
        .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes))
        .Produces<SkillManifest>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status413PayloadTooLarge);
    }

    private static bool TryAuthorizeCaller(HttpContext http, out IResult? denial)
    {
        var callerAmbient = http.RequestServices.GetService<ICallerAmbient>();
        if (callerAmbient is not null)
        {
            if (callerAmbient.Current is not { } caller)
            {
                denial = Results.Unauthorized();
                return false;
            }

            if (GuestSurface.Is(caller)
                || (caller.Actor is Actor.Person && !caller.IsPersonInPerson(caller.Brain)))
            {
                denial = Results.StatusCode(StatusCodes.Status403Forbidden);
                return false;
            }

            denial = null;
            return true;
        }

        if (!RuntimeShutdownEndpoints.IsLoopbackRequest(http))
        {
            denial = Results.StatusCode(StatusCodes.Status403Forbidden);
            return false;
        }

        if (http.RequestServices.GetService<IPresenceProof>() is { } proof
            && !RuntimeShutdownEndpoints.HasValidPresenceProof(http.Request, proof))
        {
            denial = Results.Unauthorized();
            return false;
        }

        denial = null;
        return true;
    }
}
