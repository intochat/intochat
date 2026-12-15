using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Capabilities.Storage.Gating;
using DigitalBrain.Confirmation;
using DigitalBrain.Operations;
using DigitalBrain.Runtime.Orleans.Capabilities;

namespace IntoChat.OS.Modules.Google.Drive;

internal sealed class DriveWriteOperations(
    DriveStorageOperations storage,
    IStorage storageView,
    IOperations operations,
    IConfirmations? confirmations,
    IStorageWriteAuthorizer? authorizer,
    Func<NeuronId> neuronId,
    Func<DigitalBrain.Access.Caller?> currentCaller,
    Func<TimeProvider> clock,
    Func<DriveModuleOptions> options,
    Func<IDisposable?> enterTrace,
    Func<Func<Credential, CancellationToken, Task<ItemId>>, CancellationToken, Task<ItemId>> useCredentialItem,
    Func<Func<Credential, CancellationToken, Task<JsonElement?>>, CancellationToken, Task<JsonElement?>> useCredentialJson,
    Func<Uri, string, string, CancellationToken, RangeHeaderValue?, HttpMethod?, HttpContent?, Task<HttpResponseMessage>> sendRequest,
    Func<string, Task> markExpired,
    Func<bool> canWrite) : IAsyncDisposable
{
    private StorageUploadSessions? _uploads;
    private StorageUploadSessions Uploads => _uploads ??= new(OpenWriteCoreAsync, UploadCaller, clock());

    public async ValueTask DisposeAsync()
    {
        if (_uploads is { } uploads)
        {
            await uploads.DisposeAsync().ConfigureAwait(true);
        }
    }

    public async Task<string> BeginUploadAsync(WritePlan plan, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        RequireWrite();
        await StorageWriteGate.AuthorizeAsync(neuronId(), storageView, plan, currentCaller(), authorizer, confirmations, StorageWritePolicy.AlwaysConfirm, ct).ConfigureAwait(true);
        return await Uploads.BeginUpload(plan, ct).ConfigureAwait(true);
    }

    public Task AppendUploadAsync(string upload, long offset, byte[] bytes, CancellationToken ct = default) => Uploads.AppendUpload(upload, offset, bytes, ct);
    public Task<ItemId> CommitUploadAsync(string upload, long length, CancellationToken ct = default) => Uploads.CommitUpload(upload, length, ct);
    public Task AbortUploadAsync(string upload, CancellationToken ct = default) => Uploads.AbortUpload(upload, ct);

    private string UploadCaller()
    {
        using var trace = enterTrace();
        return DigitalBrain.Access.UploadScope.Of(currentCaller());
    }

    public async Task<OperationId> WriteAsync(WritePlan plan, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        RequireWrite();
        await StorageWriteGate.AuthorizeAsync(neuronId(), storageView, plan, currentCaller(), authorizer, confirmations, StorageWritePolicy.AlwaysConfirm, ct).ConfigureAwait(true);
        var operation = await operations.Start(new DriveWriteOperation(plan.Kind, plan.DryRun), ct).ConfigureAwait(true);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, operation.Cancellation);
        try
        {
            var prepared = await PrepareAsync(plan, linked.Token).ConfigureAwait(true);
            var copy = plan.Kind == WriteKind.Copy ? await PlanCopyAsync(prepared.Source!, new HashSet<ItemId>(), 0, linked.Token).ConfigureAwait(true) : null;
            if (plan.DryRun)
            {
                await operation.Complete(new OperationResult.Planned([$"{plan.Kind}: {prepared.Name}"])).ConfigureAwait(true);
                return operation.Id;
            }
            await operation.Report(0).ConfigureAwait(true);
            await ApplyAsync(plan, prepared, copy, linked.Token).ConfigureAwait(true);
            await operation.Report(1).ConfigureAwait(true);
            await operation.Complete(new OperationResult.Succeeded()).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        { await operation.Complete(new OperationResult.Cancelled()).ConfigureAwait(true); }
        catch (StorageException error)
        { await operation.Complete(new OperationResult.Failed(error.Code, error.Message)).ConfigureAwait(true); }
        catch (HttpRequestException)
        { await operation.Complete(new OperationResult.Failed("unavailable", "Google Drive could not complete the operation.")).ConfigureAwait(true); }
        catch (IOException)
        { await operation.Complete(new OperationResult.Failed("unavailable", "Google Drive could not complete the operation.")).ConfigureAwait(true); }
        catch (JsonException)
        { await operation.Complete(new OperationResult.Failed("unavailable", "Google Drive returned an unreadable response.")).ConfigureAwait(true); }
        return operation.Id;
    }

    public async Task<StorageWriteStream> OpenWriteAsync(WritePlan plan, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        RequireWrite();
        await StorageWriteGate.AuthorizeAsync(neuronId(), storageView, plan, currentCaller(), authorizer, confirmations, StorageWritePolicy.AlwaysConfirm, ct).ConfigureAwait(true);
        return await OpenWriteCoreAsync(plan, ct).ConfigureAwait(true);
    }

    private async Task<StorageWriteStream> OpenWriteCoreAsync(WritePlan plan, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        RequireWrite();
        if (plan.Kind != WriteKind.WriteFile || plan.DryRun || plan.Inline is not null) { throw new Unsupported(plan.TargetFolder); }
        _ = await PrepareAsync(plan, ct).ConfigureAwait(true); // Conflict is refused before any bytes are accepted.
        var path = Path.Combine(Path.GetTempPath(), "intochat-drive-" + Guid.NewGuid().ToString("N"));
        var content = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
            FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        return new BufferedWrite(content, async token =>
        {
            RequireWrite(); // A reconnected read-only grant cannot finish an earlier upload.
            var prepared = await PrepareAsync(plan, token).ConfigureAwait(true);
            content.Position = 0;
            return await UploadAsync(prepared, content, token).ConfigureAwait(true);
        });
    }

    private void RequireWrite()
    {
        using var trace = enterTrace();
        if (!canWrite()) { throw new Unsupported(null); }
    }

    private async Task<PreparedWrite> PrepareAsync(WritePlan plan, CancellationToken ct)
    {
        if (!Enum.IsDefined(plan.Kind) || !Enum.IsDefined(plan.Conflict)) { throw new Unsupported(null); }
        var source = plan.Source is { } id ? storage.ToItem(await storage.MetadataAsync(id, ct).ConfigureAwait(true)) : null;
        if (plan.Kind is WriteKind.Move or WriteKind.Copy or WriteKind.Rename or WriteKind.Delete && source is null)
        { throw new NotFound(plan.Source); }
        if (source is not null && (plan.Source!.Value.Value == DriveStorageOperations.Root || source.Id.Value == (await storage.MetadataAsync(new(DriveStorageOperations.Root), ct).ConfigureAwait(true)).GetProperty("id").GetString()))
        { throw new Denied(source.Id); }
        var flag = plan.Kind switch
        {
            WriteKind.Rename => ItemFlags.Rename,
            WriteKind.Copy => ItemFlags.Copy,
            WriteKind.Move => ItemFlags.Move,
            WriteKind.Delete => plan.Permanent ? ItemFlags.Delete : ItemFlags.Trash,
            _ => ItemFlags.None,
        };
        if (source is not null && !source.Flags.HasFlag(flag)) { throw new Denied(source.Id); }
        ItemId? folder = null;
        if (plan.Kind == WriteKind.Rename)
        {
            var chain = await storage.AncestorsAsync(source!.Id, ct).ConfigureAwait(true);
            folder = chain.Count > 0 ? chain[^1].Id : throw new Denied(source.Id);
        }
        else if (plan.Kind != WriteKind.Delete)
        { folder = new ItemId(await storage.ListableFolderAsync(plan.TargetFolder ?? throw new NotFound(null), ct).ConfigureAwait(true)); }
        if (folder is { } into)
        {
            var parent = await storage.StatAsync(into, ct).ConfigureAwait(true);
            if (!parent.Flags.HasFlag(plan.Kind == WriteKind.CreateFolder ? ItemFlags.CreateFolder : ItemFlags.Write)) { throw new Denied(into); }
            if (source is { Kind: ItemKind.Folder } && (source.Id == into || (await storage.AncestorsAsync(into, ct).ConfigureAwait(true)).Any(item => item.Id == source.Id)))
            { throw new Denied(into); }
        }
        var name = plan.Kind is WriteKind.CreateFolder or WriteKind.WriteFile or WriteKind.Rename ? plan.Name : source?.Name;
        if (string.IsNullOrWhiteSpace(name)) { throw new Unsupported(plan.Source ?? plan.TargetFolder); }
        if (folder is null) { return new(source, null, name, null); }
        var items = await ChildrenAsync(folder.Value, ct).ConfigureAwait(true);
        var collisions = items.Where(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
            && !(plan.Kind is WriteKind.Rename or WriteKind.Move && item.Id == source?.Id)).ToArray();
        if (collisions.Length == 0) { return new(source, folder, name, null); }
        if (plan.Conflict == ConflictPolicy.Fail) { throw new Conflict(collisions[0].Id); }
        if (plan.Conflict == ConflictPolicy.Rename) { return new(source, folder, StorageWriteRunner.FreeName(name, items.Select(item => item.Name)), null); }
        if (collisions.Length != 1 || collisions[0].Kind != ItemKind.File || collisions[0].Id == source?.Id || plan.Kind == WriteKind.CreateFolder)
        { throw new Conflict(collisions[0].Id); }
        if (!collisions[0].Flags.HasFlag(plan.Kind == WriteKind.WriteFile ? ItemFlags.Write : ItemFlags.Trash))
        { throw new Denied(collisions[0].Id); }
        return new(source, folder, name, collisions[0]);
    }

    private async Task<List<Item>> ChildrenAsync(ItemId folder, CancellationToken ct)
    {
        var items = new List<Item>();
        string? cursor = null;
        do
        {
            var page = await storage.ListAsync(folder, new(Cursor: cursor, PageSize: ListQuery.MaxPageSize), ct).ConfigureAwait(true);
            items.AddRange(page.Items);
            cursor = page.NextCursor;
        } while (cursor is not null);
        return items;
    }

    private async Task ApplyAsync(WritePlan plan, PreparedWrite prepared, CopyNode? copy, CancellationToken ct)
    {
        var sourcePath = prepared.Source is { } source ? "files/" + Uri.EscapeDataString(source.Id.Value) : "files";
        switch (plan.Kind)
        {
            case WriteKind.WriteFile:
                if (plan.Inline is not { } bytes) { throw new Unsupported(plan.TargetFolder); }
                using (var content = new MemoryStream(bytes.ToArray(), writable: false)) { _ = await UploadAsync(prepared, content, ct).ConfigureAwait(true); }
                return;
            case WriteKind.CreateFolder:
                _ = await MutateAsync(HttpMethod.Post, "files", GoogleDriveOperations.Create,
                    new DriveMetadata(prepared.Name, DriveStorageOperations.FolderType, [prepared.Folder!.Value.Value]), null, ct).ConfigureAwait(true);
                return;
            case WriteKind.Delete:
                _ = await MutateAsync(plan.Permanent ? HttpMethod.Delete : HttpMethod.Patch, sourcePath, GoogleDriveOperations.Delete,
                    plan.Permanent ? null : new DriveMetadata(Trashed: true), plan.Source, ct).ConfigureAwait(true);
                return;
            case WriteKind.Copy:
                await CopyAsync(copy!, prepared.Folder!.Value, prepared.Name, ct).ConfigureAwait(true);
                break;
            case WriteKind.Move:
                var old = (await storage.MetadataAsync(prepared.Source!.Id, ct).ConfigureAwait(true)).GetProperty("parents").EnumerateArray().Select(item => item.GetString()!);
                _ = await MutateAsync(HttpMethod.Patch, sourcePath + "?addParents=" + Uri.EscapeDataString(prepared.Folder!.Value.Value)
                    + "&removeParents=" + Uri.EscapeDataString(string.Join(',', old)), GoogleDriveOperations.Update,
                    new DriveMetadata(prepared.Name), plan.Source, ct).ConfigureAwait(true);
                break;
            case WriteKind.Rename:
                _ = await MutateAsync(HttpMethod.Patch, sourcePath, GoogleDriveOperations.Update, new DriveMetadata(prepared.Name), plan.Source, ct).ConfigureAwait(true);
                break;
        }
        // Replacement was explicitly requested. Preserve the old target until the new operation succeeds.
        if (prepared.Existing is { } replaced)
        { _ = await MutateAsync(HttpMethod.Patch, "files/" + Uri.EscapeDataString(replaced.Id.Value), GoogleDriveOperations.Delete, new DriveMetadata(Trashed: true), replaced.Id, ct).ConfigureAwait(true); }
    }

    private async Task<CopyNode> PlanCopyAsync(Item item, HashSet<ItemId> seen, int depth, CancellationToken ct)
    {
        if (!item.Flags.HasFlag(ItemFlags.Copy)) { throw new Denied(item.Id); }
        if (!seen.Add(item.Id) || depth >= DriveStorageOperations.MaxDepth) { throw new Unsupported(item.Id); }
        var children = new List<CopyNode>();
        if (item.Kind == ItemKind.Folder)
        {
            foreach (var child in await ChildrenAsync(item.Id, ct).ConfigureAwait(true)) { children.Add(await PlanCopyAsync(child, seen, depth + 1, ct).ConfigureAwait(true)); }
        }
        return new(item, children);
    }

    private async Task CopyAsync(CopyNode node, ItemId folder, string name, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (node.Item.Kind != ItemKind.Folder)
        {
            _ = await MutateAsync(HttpMethod.Post, "files/" + Uri.EscapeDataString(node.Item.Id.Value) + "/copy", GoogleDriveOperations.Copy,
                new DriveMetadata(name, Parents: [folder.Value]), node.Item.Id, ct).ConfigureAwait(true);
            return;
        }
        var created = await MutateAsync(HttpMethod.Post, "files", GoogleDriveOperations.Create, new DriveMetadata(name, DriveStorageOperations.FolderType, [folder.Value]), folder, ct).ConfigureAwait(true);
        var target = ResponseId(created!.Value, folder);
        foreach (var child in node.Children) { await CopyAsync(child, target, child.Item.Name, ct).ConfigureAwait(true); }
    }

    private async Task<ItemId> UploadAsync(PreparedWrite prepared, Stream content, CancellationToken ct)
    {
        try { return await UploadCoreAsync(prepared, content, ct).ConfigureAwait(true); }
        catch (HttpRequestException error) { throw new Unavailable(prepared.Folder, error); }
        catch (IOException error) { throw new Unavailable(prepared.Folder, error); }
        catch (JsonException error) { throw new Unavailable(prepared.Folder, error); }
    }

    private async Task<ItemId> UploadCoreAsync(PreparedWrite prepared, Stream content, CancellationToken ct)
    {
        var update = prepared.Existing;
        var endpoint = options().Endpoint;
        var uploadBase = new UriBuilder(endpoint) { Path = "/upload" + endpoint.AbsolutePath }.Uri;
        var uri = new Uri(uploadBase, update is null ? "files?uploadType=resumable&fields=id" : "files/" + Uri.EscapeDataString(update.Id.Value) + "?uploadType=resumable&fields=id");
        using var trace = enterTrace();
        return await useCredentialItem(async (credential, token) =>
        {
            using var initial = await sendRequest(uri, update is null ? GoogleDriveOperations.Create : GoogleDriveOperations.Update, credential.Value, token, null,
                update is null ? HttpMethod.Post : HttpMethod.Patch,
                JsonContent.Create(
                    new IntoChat.OS.Modules.Plugins.GoogleDriveMetadataWire(prepared.Name, Parents: update is null ? [prepared.Folder!.Value.Value] : null),
                    IntoChat.OS.Modules.Plugins.PluginsPascalJsonContext.Default.GoogleDriveMetadataWire)).ConfigureAwait(true);
            await CheckResponseAsync(initial, update?.Id, token).ConfigureAwait(true);
            var session = initial.Headers.Location;
            if (session is null || !session.IsAbsoluteUri || session.Scheme != uri.Scheme || session.Authority != uri.Authority || session.UserInfo.Length != 0)
            { throw new Unavailable(prepared.Folder); }
            using var body = new StreamContent(content);
            body.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            body.Headers.ContentLength = content.Length;
            using var response = await sendRequest(session, update is null ? GoogleDriveOperations.Create : GoogleDriveOperations.Update, credential.Value, token, null,
                HttpMethod.Put, body).ConfigureAwait(true);
            await CheckResponseAsync(response, update?.Id, token).ConfigureAwait(true);
            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(token).ConfigureAwait(true), cancellationToken: token).ConfigureAwait(true);
            return ResponseId(json.RootElement, prepared.Folder);
        }, ct).ConfigureAwait(true);
    }

    private async Task<JsonElement?> MutateAsync(HttpMethod method, string path, string operation, DriveMetadata? data, ItemId? item, CancellationToken ct)
    {
        using var trace = enterTrace();
        try
        {
            return await useCredentialJson(async (credential, token) =>
            {
                using var response = await sendRequest(new Uri(options().Endpoint, path), operation, credential.Value, token, null,
                    method, data is null ? null : JsonContent.Create(
                        new IntoChat.OS.Modules.Plugins.GoogleDriveMetadataWire(data.Name, data.MimeType, data.Parents, data.Trashed),
                        IntoChat.OS.Modules.Plugins.PluginsPascalJsonContext.Default.GoogleDriveMetadataWire)).ConfigureAwait(true);
                await CheckResponseAsync(response, item, token).ConfigureAwait(true);
                if (response.StatusCode == HttpStatusCode.NoContent) { return null; }
                using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(token).ConfigureAwait(true), cancellationToken: token).ConfigureAwait(true);
                return json.RootElement.Clone();
            }, ct).ConfigureAwait(true);
        }
        catch (HttpRequestException error) { throw new Unavailable(item, error); }
        catch (JsonException error) { throw new Unavailable(item, error); }
    }

    private static ItemId ResponseId(JsonElement response, ItemId? item)
        => response.ValueKind == JsonValueKind.Object && response.TryGetProperty("id", out var id)
            && id.ValueKind == JsonValueKind.String && id.GetString() is { Length: > 0 } value ? new(value) : throw new Unavailable(item);

    private async Task CheckResponseAsync(HttpResponseMessage response, ItemId? item, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) { return; }
        if (response.StatusCode == HttpStatusCode.Unauthorized) { await markExpired("The Google Drive access token was refused. Reconnect Google Drive.").ConfigureAwait(true); }
        throw DriveErrors.Map(response.StatusCode, DriveErrors.ReasonOf(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(true)), item);
    }

    private sealed record DriveWriteOperation(WriteKind Kind, bool DryRun) : OperationPlan(DryRun);
    private sealed record PreparedWrite(Item? Source, ItemId? Folder, string Name, Item? Existing);
    private sealed record CopyNode(Item Item, IReadOnlyList<CopyNode> Children);
    private sealed record DriveMetadata(string? Name = null, string? MimeType = null, string[]? Parents = null, bool? Trashed = null);
    private sealed class BufferedWrite(Stream content, Func<CancellationToken, Task<ItemId>> commit) : StorageWriteStream(content)
    {
        protected override Task<ItemId> CommitCore(CancellationToken ct) => commit(ct);
        protected override Task AbortCore(CancellationToken ct) => Task.CompletedTask;
    }
}
