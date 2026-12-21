using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Confirmation;
using DigitalBrain.Operations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.StaticFiles;

namespace DigitalBrain.Runtime.Http.Storage;

public sealed class StorageContentGateway(
    Func<BrainId, string, CancellationToken, Task<IStorage>> storageResolver,
    UploadPlanBook book,
    ContentUploadLog uploads,
    Microsoft.AspNetCore.DataProtection.IDataProtectionProvider protection,
    TimeProvider clock,
    IStorageContentAuthorizer? authorizer = null)
{
    public const long MaxBytes = 2L * 1024 * 1024 * 1024;
    public const int CopyBuffer = 81920;

    private static readonly FileExtensionContentTypeProvider Types = new();
    private readonly Microsoft.AspNetCore.DataProtection.IDataProtector _tickets = protection.CreateProtector(UploadTicket.Purpose);

    public static bool SafeName(string name)
        => name.Length is > 0 and <= 255
            && !name.Contains('/', StringComparison.Ordinal)
            && !name.Contains('\\', StringComparison.Ordinal)
            && !name.Contains("..", StringComparison.Ordinal)
            && !name.Any(char.IsControl);

    public async Task<Download> Open(HttpRequest request, string brainId, string storageKey, string itemValue, CancellationToken ct)
    {
        var item = new ItemId(itemValue);
        var brain = new BrainId(brainId);
        try
        {
            if (authorizer is not null) { await authorizer.Authorise(brain, storageKey, item, ct).ConfigureAwait(false); }
            var storage = await storageResolver(brain, storageKey, ct).ConfigureAwait(false);
            var stat = await storage.Stat(item, ct).ConfigureAwait(false);
            if (stat.Kind != ItemKind.File) { return Download.Fail(StorageGatewayHelpers.Missing()); }
            var opened = await storage.OpenRead(item, null, ct).ConfigureAwait(false);
            var type = Media(stat.Name);
            var inline = StorageGatewayHelpers.InlineTypes.Contains(type);
            if (!opened.CanSeek && StorageGatewayHelpers.Range(request) is { } slice)
            {
                await opened.DisposeAsync().ConfigureAwait(false);
                return await ReadRangedDownloadAsync(storage, item, stat, slice, type, inline, ct).ConfigureAwait(false);
            }
            return new Download { Content = opened.Content, ContentType = type, FileName = stat.Name, Inline = inline, Seekable = opened.CanSeek, Modified = opened.Modified ?? stat.Modified, ETag = opened.ETag };
        }
        catch (StorageException error) { return Download.Fail(StorageGatewayHelpers.Map(error)); }
    }

    public async Task<IResult> Put(HttpRequest request, string brainId, string storageKey, string folderValue, string name, CancellationToken ct)
    {
        if (request.ContentLength is > MaxBytes) { return StorageGatewayHelpers.TooLarge(); }
        var ticket = UploadTicket.Open(_tickets, request.Query["ticket"], clock);
        if (ticket is null || ticket.Brain != brainId || ticket.Storage != storageKey || ticket.Folder != folderValue || ticket.Name != name)
        {
            return StorageGatewayHelpers.Refused();
        }
        var folder = new ItemId(folderValue);
        var brain = new BrainId(brainId);
        try
        {
            if (authorizer is not null) { await authorizer.Authorise(brain, storageKey, folder, ct).ConfigureAwait(false); }
            var storage = await storageResolver(brain, storageKey, ct).ConfigureAwait(false);
            if (!TryPrepareUploadBodyLimit(request, await storage.Describe(ct).ConfigureAwait(false), out var limitError)) { return limitError!; }
            if (!TryResolveWritePlan(ticket, brainId, storageKey, folderValue, name, folder, out var plan, out var planError)) { return planError!; }
            return await ExecuteUploadAsync(request, storage, brainId, storageKey, folder, name, plan, ct).ConfigureAwait(false);
        }
        catch (StorageException error) { return StorageGatewayHelpers.Map(error); }
    }

    public async Task<IResult> Ticket(string brainId, string storageKey, string folderValue, string name, string? planId, CancellationToken ct)
    {
        if (!SafeName(name)) { return StorageGatewayHelpers.Location(); }
        if (planId is { Length: > 0 } && CheckParkedPlan(planId, brainId, storageKey, folderValue, name) is { } denial) { return denial; }
        var folder = new ItemId(folderValue);
        try { if (authorizer is not null) { await authorizer.Authorise(new BrainId(brainId), storageKey, folder, ct).ConfigureAwait(false); } }
        catch (StorageException error) { return StorageGatewayHelpers.Map(error); }

        var token = new UploadTicket(brainId, storageKey, folderValue, name, string.IsNullOrEmpty(planId) ? null : planId, clock.GetUtcNow() + UploadTicket.Lifetime).Protect(_tickets);
        var url = "/brains/" + Uri.EscapeDataString(brainId) + "/storage/" + StorageContentEndpoints.Segment(storageKey) + "/items/" + StorageContentEndpoints.Escape(folderValue)
            + "/content/" + Uri.EscapeDataString(name) + "?ticket=" + Uri.EscapeDataString(token);
        return Results.Json(new Dictionary<string, string> { ["ticket"] = token, ["url"] = url }, IntoChat.OS.Modules.Apps.StorageHttpJsonContext.Default.DictionaryStringString);
    }

    private static async Task<Download> ReadRangedDownloadAsync(IStorage storage, ItemId item, Item stat, StorageGatewayHelpers.Slice slice, string type, bool inline, CancellationToken ct)
    {
        var content = await storage.Read(item, new ByteRange(slice.Start, slice.Length), ct).ConfigureAwait(false);
        var bytes = content.Bytes.ToArray();
        var total = content.TotalLength ?? stat.Size ?? bytes.Length;
        var end = bytes.Length == 0 ? slice.Start : slice.Start + bytes.Length - 1;
        return new Download { Ranged = bytes, ContentType = type, FileName = stat.Name, Inline = inline, Start = slice.Start, End = end, Total = total };
    }

    private static bool TryPrepareUploadBodyLimit(HttpRequest request, StorageDescriptor info, out IResult? error)
    {
        var limit = StorageGatewayHelpers.Limit(info.Quota);
        if (request.ContentLength is { } length && length > limit) { error = StorageGatewayHelpers.TooLarge(); return false; }
        var feature = request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false }) { feature.MaxRequestBodySize = limit; }
        error = null;
        return true;
    }

    private bool TryResolveWritePlan(UploadTicket ticket, string brainId, string storageKey, string folderValue, string name, ItemId folder, out WritePlan plan, out IResult? error)
    {
        plan = WritePlan.WriteFile(folder, name);
        if (ticket.PlanId is null) { error = null; return true; }
        var parked = book.Find(ticket.PlanId);
        if (parked is null || parked.Outcome != ConfirmationOutcome.Approved || parked.Brain != brainId || parked.Storage != storageKey || parked.Folder != folderValue || parked.Name != name)
        {
            error = Results.Text("Nothing was changed.", statusCode: StatusCodes.Status403Forbidden);
            return false;
        }
        plan = parked.Plan;
        error = null;
        return true;
    }

    private async Task<IResult> ExecuteUploadAsync(HttpRequest request, IStorage storage, string brainId, string storageKey, ItemId folder, string name, WritePlan plan, CancellationToken ct)
    {
        var operation = new OperationId("op-" + Guid.NewGuid().ToString("N"));
        StorageWriteStream write;
        try { write = await storage.OpenWrite(plan, ct).ConfigureAwait(false); }
        catch (Conflict) { return Results.Json(new Dictionary<string, string> { ["planId"] = book.Park(brainId, storageKey, folder, name).PlanId }, IntoChat.OS.Modules.Apps.StorageHttpJsonContext.Default.DictionaryStringString, statusCode: StatusCodes.Status409Conflict); }

        await using (write.ConfigureAwait(false))
        {
            try
            {
                await request.Body.CopyToAsync(write.Content, CopyBuffer, request.HttpContext.RequestAborted).ConfigureAwait(false);
                _ = await write.Commit(ct).ConfigureAwait(false);
                return Results.Ok();
            }
            catch (Exception error) when (error is OperationCanceledException or IOException)
            {
                await write.Abort(CancellationToken.None).ConfigureAwait(false);
                uploads.Failed(operation);
                return Results.Text("The upload was aborted.", statusCode: StatusCodes.Status400BadRequest);
            }
        }
    }

    private IResult? CheckParkedPlan(string planId, string brainId, string storageKey, string folderValue, string name)
    {
        var parked = book.Find(planId);
        if (parked is null || parked.Brain != brainId || parked.Storage != storageKey || parked.Folder != folderValue || parked.Name != name)
        {
            return Results.Text("Nothing was changed.", statusCode: StatusCodes.Status403Forbidden);
        }
        if (parked.Outcome is null) { return Results.Text("Waiting for approval.", statusCode: StatusCodes.Status409Conflict); }
        return parked.Outcome != ConfirmationOutcome.Approved ? Results.Text("Nothing was changed.", statusCode: StatusCodes.Status403Forbidden) : null;
    }

    private static string Media(string name)
        => Types.TryGetContentType(name, out var type) ? type : "application/octet-stream";
}
