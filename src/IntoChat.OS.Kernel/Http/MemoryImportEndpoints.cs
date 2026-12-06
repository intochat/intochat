using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace IntoChat.OS.Kernel.Http;

/// <summary>
/// Cloud-ready HTTP endpoints for uploading SQLite personal exports and monitoring async ingestion jobs.
/// </summary>
public static class MemoryImportEndpoints
{
    public static void MapMemoryImportEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup("/api/memory/imports")
            .ExcludeFromDescription()
            .RequireBrainOwner();

        group.MapPost("/upload", async (
            HttpRequest request,
            IImportArtifactStore artifactStore,
            ICallerAmbient callerAmbient,
            INeuronProxies proxies,
            CancellationToken ct) =>
        {
            if (callerAmbient.Current is not { } caller)
            {
                return Results.Unauthorized();
            }

            if (!request.HasFormContentType)
            {
                return Results.BadRequest(new { error = "Expected multipart/form-data with 'file' and 'kind' fields." });
            }

            var form = await request.ReadFormAsync(ct).ConfigureAwait(false);
            var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
            if (file is null || file.Length == 0)
            {
                return Results.BadRequest(new { error = "Missing or empty 'file' upload." });
            }

            var kindRaw = form["kind"].FirstOrDefault();
            if (!Enum.TryParse<ExportKind>(kindRaw, ignoreCase: true, out var kind))
            {
                kind = file.FileName.Contains("calendar", StringComparison.OrdinalIgnoreCase)
                    ? ExportKind.CalendarSqlite
                    : ExportKind.PlaudSqlite;
            }

            var brainId = caller.Brain.Value;
            await using var stream = file.OpenReadStream();
            var artifactId = await artifactStore.SaveAsync(brainId, file.FileName, stream, ct).ConfigureAwait(false);

            var ingestor = proxies.Get<IMemoryIngestor>(new NeuronId(caller.Brain, "ai.memory-ingestor", IMemoryIngestor.DefaultKey));
            var job = await ingestor.StartImport([new ImportSource(kind, artifactId)]).ConfigureAwait(false);

            return Results.Accepted($"/api/memory/imports/{job.JobId}", job);
        }).DisableAntiforgery();

        group.MapGet("/{jobId}", async (
            string jobId,
            ICallerAmbient callerAmbient,
            INeuronProxies proxies) =>
        {
            if (callerAmbient.Current is not { } caller)
            {
                return Results.Unauthorized();
            }

            var ingestor = proxies.Get<IMemoryIngestor>(new NeuronId(caller.Brain, "ai.memory-ingestor", IMemoryIngestor.DefaultKey));
            var status = await ingestor.GetImportStatus(jobId).ConfigureAwait(false);
            return status is null ? Results.NotFound() : Results.Ok(status);
        });
    }
}
