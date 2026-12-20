using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Runtime;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI;

internal static class AiGiEndpoints
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        MapModelEndpoints(endpoints);
        MapGiEndpoints(endpoints);
        MapAttachmentEndpoints(endpoints);
    }

    internal static Caller? StampedCaller(HttpContext http) => http.RequestServices.GetService<ICallerAmbient>()?.Current;

    internal static string CatalogKey(Caller? caller)
        => caller is { For.Account.Length: > 0 } && BrainScope.IsValidId(caller.Brain.Value)
            ? IModelCatalog.Key(caller.Brain.Value)
            : IModelCatalog.DeploymentKey;

    private static void MapModelEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/ai/models", async (HttpContext http, INeuronProxies brain) =>
            Results.Ok(await brain.Get<IModelCatalog>(CatalogKey(StampedCaller(http))).List().ConfigureAwait(false)));

        endpoints.MapGet("/ai/models/readiness", async (HttpContext http, LocalModelReadinessProbe readiness, CancellationToken ct) =>
        {
            if (!TryAuthorizeOwner(http, out var caller, out var denied))
            {
                return denied!;
            }

            var snapshot = await readiness.ProbeAsync(caller!.Brain, ct).ConfigureAwait(false);
            return Results.Json(snapshot, AiModuleWebJsonContext.Default.LocalModelReadinessSnapshot);
        });
    }

    private static void MapGiEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/ai/gi/scorecard", async (HttpContext http, BrainResonanceCoordinator coordinator, CancellationToken ct) =>
        {
            if (!TryAuthorizeOwner(http, out var caller, out var denied))
            {
                return denied!;
            }

            var mind = coordinator.HostFor(caller!.Brain);
            await mind.EnsureHydratedAsync(caller.Brain, ct).ConfigureAwait(false);
            return Results.Json(await mind.GetReadinessScorecard(caller.Brain).ConfigureAwait(false), AiModuleWebJsonContext.Default.JarvisReadinessScorecard);
        });

        endpoints.MapPost("/ai/gi/sleep", async (HttpContext http, BrainResonanceCoordinator coordinator, CancellationToken ct) =>
        {
            if (!TryAuthorizeOwner(http, out var caller, out var denied))
            {
                return denied!;
            }

            var report = await coordinator.HostFor(caller!.Brain).RunSleepConsolidationAsync(caller.Brain, ct: ct).ConfigureAwait(false);
            return Results.Json(report, AiModuleWebJsonContext.Default.SleepConsolidationReport);
        });

        endpoints.MapGet("/ai/gi/skills/export", async (HttpContext http, BrainResonanceCoordinator coordinator, CancellationToken ct) =>
        {
            if (!TryAuthorizeOwner(http, out var caller, out var denied))
            {
                return denied!;
            }

            var mind = coordinator.HostFor(caller!.Brain);
            await mind.EnsureHydratedAsync(caller.Brain, ct).ConfigureAwait(false);
            return Results.Json(await mind.ExportPromotedSkillBundle(caller.Brain).ConfigureAwait(false), AiModuleWebJsonContext.Default.PromotedSkillMeshBundle);
        });

        endpoints.MapPost("/ai/gi/skills/import", async (HttpContext http, BrainResonanceCoordinator coordinator, CancellationToken ct) =>
        {
            if (!TryAuthorizeOwner(http, out var caller, out var denied)) { return denied!; }
            var bundle = await JsonSerializer.DeserializeAsync(http.Request.Body, AiModuleWebJsonContext.Default.PromotedSkillMeshBundle, ct).ConfigureAwait(false);
            return bundle is null ? Results.BadRequest() : Results.Ok(await coordinator.HostFor(caller!.Brain).ImportPromotedSkillBundleAsync(caller.Brain, bundle, ct).ConfigureAwait(false));
        });

        endpoints.MapGet("/ai/gi/knowledge-graph/export", async (HttpContext http, INeuronProxies brain, string? packId, string? domain, CancellationToken ct) =>
        {
            if (!TryAuthorizeOwner(http, out var caller, out var denied)) { return denied!; }
            var field = brain.Get<IResonanceField>(new DigitalBrain.NeuronId(caller!.Brain, "ai.resonance", IResonanceField.DefaultKey));
            var pkg = await field.ExportKnowledgeGraph(string.IsNullOrWhiteSpace(packId) ? "into.swe.intochat-core" : packId, domain, 0.85f, ct).ConfigureAwait(false);
            return Results.Json(pkg, AiModuleWebJsonContext.Default.PortableKnowledgeGraph);
        });

        endpoints.MapPost("/ai/gi/knowledge-graph/import", async (HttpContext http, INeuronProxies brain, CancellationToken ct) =>
        {
            if (!TryAuthorizeOwner(http, out var caller, out var denied)) { return denied!; }
            var pkg = await JsonSerializer.DeserializeAsync(http.Request.Body, AiModuleWebJsonContext.Default.PortableKnowledgeGraph, ct).ConfigureAwait(false);
            if (pkg is null) { return Results.BadRequest(); }
            var field = brain.Get<IResonanceField>(new DigitalBrain.NeuronId(caller!.Brain, "ai.resonance", IResonanceField.DefaultKey));
            return Results.Ok(await field.ImportKnowledgeGraph(pkg, mountScripts: true, ct).ConfigureAwait(false));
        });
    }

    private static void MapAttachmentEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/ai/attachments", async (
            HttpContext http,
            FileAttachmentStore store,
            IAttachmentVoiceTranscriber? voiceTranscriber,
            ISecretRedactor? redactor,
            ILogger<FileAttachmentStore> logger,
            CancellationToken ct) =>
        {
            var result = await AttachmentEndpoints.UploadAsync(http, store, voiceTranscriber, redactor, ct, logger).ConfigureAwait(false);
            await result.ExecuteAsync(http).ConfigureAwait(false);
        }).WithMetadata(new RequestSizeLimitAttribute(AttachmentEndpoints.MaxUploadRequestBytes));

        AttachmentEndpoints.MapChunkedUpload(endpoints);

        endpoints.MapGet("/ai/attachments/{id}", async (HttpContext http, string id) =>
        {
            var result = await AttachmentEndpoints.DownloadAsync(http, id, http.RequestServices.GetRequiredService<FileAttachmentStore>(), http.RequestAborted).ConfigureAwait(false);
            await result.ExecuteAsync(http).ConfigureAwait(false);
        });

        endpoints.MapGet("/ai/attachments/blob/{blobId}", async (HttpContext http, string blobId) =>
        {
            var result = await AttachmentEndpoints.DownloadSharedBlobAsync(http, blobId, http.RequestServices.GetRequiredService<SharedAttachmentRelay>(), http.RequestAborted).ConfigureAwait(false);
            await result.ExecuteAsync(http).ConfigureAwait(false);
        });
    }

    private static bool TryAuthorizeOwner(HttpContext http, out Caller? caller, out IResult? denied)
    {
        caller = StampedCaller(http);
        if (caller is null)
        {
            denied = Results.Unauthorized();
            return false;
        }

        if (!caller.IsPersonInPerson(caller.Brain) || GuestSurface.Is(caller) || !BrainScope.IsValidId(caller.Brain.Value))
        {
            denied = Results.StatusCode(StatusCodes.Status403Forbidden);
            return false;
        }

        denied = null;
        return true;
    }
}
