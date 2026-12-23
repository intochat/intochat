using IntoChat.Access;
using IntoChat.Capabilities.Secrets;
using IntoChat.Modules.AI.Attachments;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Neurons;
using IntoChat.Runtime;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI;

internal sealed class OwnerBrainEndpointFilter : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var caller = AiEndpoints.StampedCaller(context.HttpContext);
        if (caller is null)
        {
            return ValueTask.FromResult<object?>(Results.Unauthorized());
        }

        if (!caller.IsPersonInPerson(caller.Brain) || GuestSurface.Is(caller) || !BrainId.IsValid(caller.Brain.Value))
        {
            return ValueTask.FromResult<object?>(Results.StatusCode(StatusCodes.Status403Forbidden));
        }

        context.HttpContext.Items[typeof(Caller)] = caller;
        return next(context);
    }
}

internal static class AiEndpoints
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        MapModelEndpoints(endpoints);
        MapScorecardEndpoint(endpoints);
        MapAttachmentEndpoints(endpoints);
    }

    internal static Caller? StampedCaller(HttpContext http) => http.RequestServices.GetService<ICallerAmbient>()?.Current;

    internal static string CatalogKey(Caller? caller)
        => caller is { For.Account.Length: > 0 } && BrainId.IsValid(caller.Brain.Value)
            ? IModelCatalog.Key(caller.Brain.Value)
            : IModelCatalog.DeploymentKey;

    private static void MapModelEndpoints(IEndpointRouteBuilder endpoints)
    {
        var models = endpoints.MapGroup("/ai/models");

        models.MapGet("/", async (HttpContext http, INeuronProxies brain) =>
            Results.Ok(await brain.Get<IModelCatalog>(CatalogKey(StampedCaller(http))).List().ConfigureAwait(false)));

        models.MapGet("/readiness", async (HttpContext http, LocalModelReadinessProbe readiness, CancellationToken ct) =>
        {
            var caller = (Caller)http.Items[typeof(Caller)]!;
            var snapshot = await readiness.ProbeAsync(caller.Brain, ct).ConfigureAwait(false);
            return TypedResults.Json(snapshot, AiModuleWebJsonContext.Default.LocalModelReadinessSnapshot);
        }).AddEndpointFilter<OwnerBrainEndpointFilter>();
    }

    private static void MapScorecardEndpoint(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/ai/gi/scorecard", async (HttpContext http, BrainResonanceCoordinator coordinator, CancellationToken ct) =>
        {
            var caller = (Caller)http.Items[typeof(Caller)]!;
            var mind = coordinator.HostFor(caller.Brain);
            await mind.EnsureHydratedAsync(caller.Brain, ct).ConfigureAwait(false);
            return TypedResults.Json(await mind.GetReadinessScorecard(caller.Brain).ConfigureAwait(false), AiModuleWebJsonContext.Default.JarvisReadinessScorecard);
        }).AddEndpointFilter<OwnerBrainEndpointFilter>();
    }

    private static void MapAttachmentEndpoints(IEndpointRouteBuilder endpoints)
    {
        var attachments = endpoints.MapGroup("/ai/attachments");

        attachments.MapPost("/", (
            HttpContext http,
            FileAttachmentStore store,
            IAttachmentVoiceTranscriber? voiceTranscriber,
            ISecretRedactor? redactor,
            ILogger<FileAttachmentStore> logger,
            CancellationToken ct) =>
            AttachmentEndpoints.UploadAsync(http, store, voiceTranscriber, redactor, ct, logger))
            .WithMetadata(new RequestSizeLimitAttribute(AttachmentEndpoints.MaxUploadRequestBytes));

        AttachmentEndpoints.MapChunkedUpload(endpoints);

        attachments.MapGet("/{id}", (HttpContext http, string id, FileAttachmentStore store, CancellationToken ct) =>
            AttachmentEndpoints.DownloadAsync(http, id, store, ct));

        attachments.MapGet("/blob/{blobId}", (HttpContext http, string blobId, SharedAttachmentRelay relay, CancellationToken ct) =>
            AttachmentEndpoints.DownloadSharedBlobAsync(http, blobId, relay, ct));
    }
}
