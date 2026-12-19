using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Capabilities.Storage.Gating;
using DigitalBrain.Confirmation;
using DigitalBrain.Operations;
using DigitalBrain.Runtime.Orleans.Capabilities;
using IntoChat.OS.Modules.Plugins;

namespace IntoChat.OS.Modules.Google.Drive;

internal sealed class DriveWriteOperations(
    DriveStorageOperations storage,
    IDriveNeuronContext context,
    IOperations operations,
    IConfirmations? confirmations,
    IStorageWriteAuthorizer? authorizer) : IAsyncDisposable
{
    private readonly DriveWritePlanner _planner = new(storage);
    private StorageUploadSessions? _uploads;
    private StorageUploadSessions Uploads => _uploads ??= new(OpenWriteCoreAsync, UploadCaller, context.Time);

    public async ValueTask DisposeAsync()
    {
        if (_uploads is { } uploads) { await uploads.DisposeAsync().ConfigureAwait(true); }
    }

    public async Task<string> BeginUploadAsync(WritePlan plan, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        RequireWrite();
        await StorageWriteGate.AuthorizeAsync(context.NeuronId, context.StorageView, plan, context.CurrentCaller, authorizer, confirmations, StorageWritePolicy.AlwaysConfirm, ct).ConfigureAwait(true);
        return await Uploads.BeginUpload(plan, ct).ConfigureAwait(true);
    }

    public Task AppendUploadAsync(string upload, long offset, byte[] bytes, CancellationToken ct = default) => Uploads.AppendUpload(upload, offset, bytes, ct);
    public Task<ItemId> CommitUploadAsync(string upload, long length, CancellationToken ct = default) => Uploads.CommitUpload(upload, length, ct);
    public Task AbortUploadAsync(string upload, CancellationToken ct = default) => Uploads.AbortUpload(upload, ct);

    private string UploadCaller() { using var trace = context.EnterTrace(); return UploadScope.Of(context.CurrentCaller); }

    public async Task<OperationId> WriteAsync(WritePlan plan, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        RequireWrite();
        await StorageWriteGate.AuthorizeAsync(context.NeuronId, context.StorageView, plan, context.CurrentCaller, authorizer, confirmations, StorageWritePolicy.AlwaysConfirm, ct).ConfigureAwait(true);
        var operation = await operations.Start(new DriveWriteOperation(plan.Kind, plan.DryRun), ct).ConfigureAwait(true);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, operation.Cancellation);
        await ExecuteWriteOperationAsync(plan, operation, linked).ConfigureAwait(true);
        return operation.Id;
    }

    private async Task ExecuteWriteOperationAsync(WritePlan plan, IOperation operation, CancellationTokenSource linked)
    {
        try
        {
            var prepared = await _planner.PrepareAsync(plan, linked.Token).ConfigureAwait(true);
            var copy = plan.Kind == WriteKind.Copy ? await _planner.PlanCopyAsync(prepared.Source!, new HashSet<ItemId>(), 0, linked.Token).ConfigureAwait(true) : null;
            if (plan.DryRun) { await operation.Complete(new OperationResult.Planned([$"{plan.Kind}: {prepared.Name}"])).ConfigureAwait(true); return; }
            await operation.Report(0).ConfigureAwait(true);
            await ApplyAsync(plan, prepared, copy, linked.Token).ConfigureAwait(true);
            await operation.Report(1).ConfigureAwait(true);
            await operation.Complete(new OperationResult.Succeeded()).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested) { await operation.Complete(new OperationResult.Cancelled()).ConfigureAwait(true); }
        catch (StorageException error) { await operation.Complete(new OperationResult.Failed(error.Code, error.Message)).ConfigureAwait(true); }
        catch (Exception error) when (error is HttpRequestException or IOException or JsonException)
        {
            var msg = error is JsonException ? "Google Drive returned an unreadable response." : "Google Drive could not complete the operation.";
            await operation.Complete(new OperationResult.Failed("unavailable", msg)).ConfigureAwait(true);
        }
    }

    public async Task<StorageWriteStream> OpenWriteAsync(WritePlan plan, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        RequireWrite();
        await StorageWriteGate.AuthorizeAsync(context.NeuronId, context.StorageView, plan, context.CurrentCaller, authorizer, confirmations, StorageWritePolicy.AlwaysConfirm, ct).ConfigureAwait(true);
        return await OpenWriteCoreAsync(plan, ct).ConfigureAwait(true);
    }

    private async Task<StorageWriteStream> OpenWriteCoreAsync(WritePlan plan, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        RequireWrite();
        if (plan.Kind != WriteKind.WriteFile || plan.DryRun || plan.Inline is not null) { throw new Unsupported(plan.TargetFolder); }
        _ = await _planner.PrepareAsync(plan, ct).ConfigureAwait(true);
        var path = Path.Combine(Path.GetTempPath(), "intochat-drive-" + Guid.NewGuid().ToString("N"));
        var content = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        return new BufferedWrite(content, async token =>
        {
            RequireWrite();
            var prepared = await _planner.PrepareAsync(plan, token).ConfigureAwait(true);
            content.Position = 0;
            return await UploadAsync(prepared, content, token).ConfigureAwait(true);
        });
    }

    private void RequireWrite() { using var trace = context.EnterTrace(); if (!context.CanWrite) { throw new Unsupported(null); } }

    private async Task ApplyAsync(WritePlan plan, DriveWritePlanner.PreparedWrite prepared, DriveWritePlanner.CopyNode? copy, CancellationToken ct)
    {
        var sourcePath = prepared.Source is { } source ? "files/" + Uri.EscapeDataString(source.Id.Value) : "files";
        switch (plan.Kind)
        {
            case WriteKind.WriteFile:
                if (plan.Inline is not { } bytes) { throw new Unsupported(plan.TargetFolder); }
                using (var content = new MemoryStream(bytes.ToArray(), writable: false)) { _ = await UploadAsync(prepared, content, ct).ConfigureAwait(true); }
                return;
            case WriteKind.CreateFolder:
                _ = await MutateAsync(HttpMethod.Post, "files", GoogleDriveOperations.Create, new(prepared.Name, DriveStorageOperations.FolderType, [prepared.Folder!.Value.Value]), null, ct).ConfigureAwait(true);
                return;
            case WriteKind.Delete:
                _ = await MutateAsync(plan.Permanent ? HttpMethod.Delete : HttpMethod.Patch, sourcePath, GoogleDriveOperations.Delete, plan.Permanent ? null : new(Trashed: true), plan.Source, ct).ConfigureAwait(true);
                return;
            case WriteKind.Copy:
                await CopyAsync(copy!, prepared.Folder!.Value, prepared.Name, ct).ConfigureAwait(true);
                break;
            case WriteKind.Move:
                var old = (await storage.MetadataAsync(prepared.Source!.Id, ct).ConfigureAwait(true)).GetProperty("parents").EnumerateArray().Select(static item => item.GetString()!);
                _ = await MutateAsync(HttpMethod.Patch, sourcePath + "?addParents=" + Uri.EscapeDataString(prepared.Folder!.Value.Value) + "&removeParents=" + Uri.EscapeDataString(string.Join(',', old)),
                    GoogleDriveOperations.Update, new(prepared.Name), plan.Source, ct).ConfigureAwait(true);
                break;
            case WriteKind.Rename:
                _ = await MutateAsync(HttpMethod.Patch, sourcePath, GoogleDriveOperations.Update, new(prepared.Name), plan.Source, ct).ConfigureAwait(true);
                break;
        }
        if (prepared.Existing is { } replaced)
        { _ = await MutateAsync(HttpMethod.Patch, "files/" + Uri.EscapeDataString(replaced.Id.Value), GoogleDriveOperations.Delete, new(Trashed: true), replaced.Id, ct).ConfigureAwait(true); }
    }

    private async Task CopyAsync(DriveWritePlanner.CopyNode node, ItemId folder, string name, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (node.Item.Kind != ItemKind.Folder)
        {
            _ = await MutateAsync(HttpMethod.Post, "files/" + Uri.EscapeDataString(node.Item.Id.Value) + "/copy", GoogleDriveOperations.Copy, new(name, Parents: [folder.Value]), node.Item.Id, ct).ConfigureAwait(true);
            return;
        }
        var created = await MutateAsync(HttpMethod.Post, "files", GoogleDriveOperations.Create, new(name, DriveStorageOperations.FolderType, [folder.Value]), folder, ct).ConfigureAwait(true);
        var target = ResponseId(created!.Value, folder);
        foreach (var child in node.Children) { await CopyAsync(child, target, child.Item.Name, ct).ConfigureAwait(true); }
    }

    private async Task<ItemId> UploadAsync(DriveWritePlanner.PreparedWrite prepared, Stream content, CancellationToken ct)
    {
        try { return await UploadCoreAsync(prepared, content, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is HttpRequestException or IOException or JsonException) { throw new Unavailable(prepared.Folder, error); }
    }

    private async Task<ItemId> UploadCoreAsync(DriveWritePlanner.PreparedWrite prepared, Stream content, CancellationToken ct)
    {
        var update = prepared.Existing;
        var endpoint = context.Options.Endpoint;
        var uploadBase = new UriBuilder(endpoint) { Path = "/upload" + endpoint.AbsolutePath }.Uri;
        var uri = new Uri(uploadBase, update is null ? "files?uploadType=resumable&fields=id" : "files/" + Uri.EscapeDataString(update.Id.Value) + "?uploadType=resumable&fields=id");
        using var trace = context.EnterTrace();
        return await context.UseCredentialAsync(async (credential, token) =>
        {
            var op = update is null ? GoogleDriveOperations.Create : GoogleDriveOperations.Update;
            var meta = JsonContent.Create(new GoogleDriveMetadataWire(prepared.Name, Parents: update is null ? [prepared.Folder!.Value.Value] : null), PluginsPascalJsonContext.Default.GoogleDriveMetadataWire);
            using var initial = await context.RequestAsync(uri, op, credential.Value, token, null, update is null ? HttpMethod.Post : HttpMethod.Patch, meta).ConfigureAwait(true);
            await CheckResponseAsync(initial, update?.Id, token).ConfigureAwait(true);
            var session = initial.Headers.Location;
            if (session is null || !session.IsAbsoluteUri || session.Scheme != uri.Scheme || session.Authority != uri.Authority || session.UserInfo.Length != 0) { throw new Unavailable(prepared.Folder); }
            using var body = new StreamContent(content);
            body.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            body.Headers.ContentLength = content.Length;
            using var response = await context.RequestAsync(session, op, credential.Value, token, null, HttpMethod.Put, body).ConfigureAwait(true);
            await CheckResponseAsync(response, update?.Id, token).ConfigureAwait(true);
            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(token).ConfigureAwait(true), cancellationToken: token).ConfigureAwait(true);
            return ResponseId(json.RootElement, prepared.Folder);
        }, ct).ConfigureAwait(true);
    }

    private async Task<JsonElement?> MutateAsync(HttpMethod method, string path, string operation, DriveWritePlanner.DriveMetadata? data, ItemId? item, CancellationToken ct)
    {
        using var trace = context.EnterTrace();
        try
        {
            return await context.UseCredentialAsync<JsonElement?>(async (credential, token) =>
            {
                var content = data is null ? null : JsonContent.Create(new GoogleDriveMetadataWire(data.Name, data.MimeType, data.Parents, data.Trashed), PluginsPascalJsonContext.Default.GoogleDriveMetadataWire);
                using var response = await context.RequestAsync(new Uri(context.Options.Endpoint, path), operation, credential.Value, token, null, method, content).ConfigureAwait(true);
                await CheckResponseAsync(response, item, token).ConfigureAwait(true);
                if (response.StatusCode == HttpStatusCode.NoContent) { return null; }
                using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(token).ConfigureAwait(true), cancellationToken: token).ConfigureAwait(true);
                return json.RootElement.Clone();
            }, ct).ConfigureAwait(true);
        }
        catch (Exception error) when (error is HttpRequestException or JsonException) { throw new Unavailable(item, error); }
    }

    private static ItemId ResponseId(JsonElement response, ItemId? item)
        => response.ValueKind == JsonValueKind.Object && response.TryGetProperty("id", out var id)
            && id.ValueKind == JsonValueKind.String && id.GetString() is { Length: > 0 } value ? new(value) : throw new Unavailable(item);

    private async Task CheckResponseAsync(HttpResponseMessage response, ItemId? item, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) { return; }
        if (response.StatusCode == HttpStatusCode.Unauthorized) { await context.MarkExpiredAsync("The Google Drive access token was refused. Reconnect Google Drive.").ConfigureAwait(true); }
        throw DriveErrors.Map(response.StatusCode, DriveErrors.ReasonOf(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(true)), item);
    }

    private sealed record DriveWriteOperation(WriteKind Kind, bool DryRun) : OperationPlan(DryRun);
    private sealed class BufferedWrite(Stream content, Func<CancellationToken, Task<ItemId>> commit) : StorageWriteStream(content)
    {
        protected override Task<ItemId> CommitCore(CancellationToken ct) => commit(ct);
        protected override Task AbortCore(CancellationToken ct) => Task.CompletedTask;
    }
}
