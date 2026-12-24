using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.Modules.AI.Attachments;

internal static partial class AttachmentEndpoints
{
    public static void MapChunkedUpload(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/ai/attachments/chunked/init", InitChunkedAsync);
        endpoints.MapPut("/ai/attachments/chunked/{uploadId}", PutChunkAsync);
        endpoints.MapPost("/ai/attachments/chunked/{uploadId}/complete", CompleteChunkedAsync);
    }

    private static async Task<IResult> InitChunkedAsync(HttpContext http, ChunkedInitRequest request, FileAttachmentStore store)
    {
        if (OwnerCaller(http) is not { } brain) { return Results.Unauthorized(); }
        try
        {
            var fileName = AttachmentValidator.SanitizeFileName(request.FileName);
            var mediaType = AttachmentValidator.NormalizeMediaType(request.MediaType);
            if (mediaType is "" or "application/octet-stream" && Path.GetExtension(fileName) is ".sqlite" or ".sqlite3" or ".db")
            {
                mediaType = AttachmentValidator.SqliteMediaType;
            }

            if (request.TotalBytes <= 0 || request.TotalBytes > AttachmentValidator.MaxBytesForKind(AttachmentValidator.KindFile, mediaType))
            {
                return Results.Problem("Attachment size is outside the allowed range for its type.", statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            var session = new FileAttachmentStore.ChunkedUploadSession(fileName, mediaType, request.TotalBytes, request.Conversation, brain.Value);
            var uploadId = await store.BeginChunkedAsync(brain, session, http.RequestAborted).ConfigureAwait(false);
            return Results.Ok(new ChunkedInitResponse(uploadId, ChunkSizeBytes));
        }
        catch (AttachmentValidationException error)
        {
            return Results.Problem(error.Message, statusCode: error.StatusCode);
        }
    }

    private static async Task<IResult> PutChunkAsync(HttpContext http, string uploadId, long offset, FileAttachmentStore store)
    {
        if (OwnerCaller(http) is not { } brain) { return Results.Unauthorized(); }
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodyLimit)
        {
            bodyLimit.MaxRequestBodySize = MaxChunkBytes + 64 * 1024;
        }
        var session = await store.TryReadChunkedAsync(brain, uploadId, http.RequestAborted).ConfigureAwait(false);
        if (session is null) { return Results.NotFound(); }
        try
        {
            var uploaded = await store.AppendChunkAsync(brain, uploadId, offset, http.Request.Body, MaxChunkBytes, session.TotalBytes, http.RequestAborted).ConfigureAwait(false);
            return Results.Ok(new ChunkedProgressResponse(uploaded));
        }
        catch (AttachmentValidationException error)
        {
            return Results.Problem(error.Message, statusCode: error.StatusCode);
        }
    }

    private static async Task<IResult> CompleteChunkedAsync(HttpContext http, string uploadId, FileAttachmentStore store)
    {
        if (OwnerCaller(http) is not { } brain) { return Results.Unauthorized(); }
        var session = await store.TryReadChunkedAsync(brain, uploadId, http.RequestAborted).ConfigureAwait(false);
        if (session is null) { return Results.NotFound(); }
        try
        {
            var saved = await store.CompleteChunkedAsync(brain, uploadId, session, http.RequestAborted).ConfigureAwait(false);
            return Results.Json(saved, AttachmentJsonContext.Default.AttachmentRef);
        }
        catch (AttachmentValidationException error)
        {
            return Results.Problem(error.Message, statusCode: error.StatusCode);
        }
    }
}
