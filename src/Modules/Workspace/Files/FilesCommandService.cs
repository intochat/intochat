using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Operations;

namespace IntoChat.OS.Modules.Apps;

internal sealed record FilesStartedCommand(
    OperationId OperationId,
    string Label,
    string Connection,
    string? FolderId,
    string? ItemId,
    string Action);

// Domain command service: validates invariants (ValidFileName, InlineTextContent, ItemFlags), builds WritePlan, and submits to IOperations.
internal sealed class FilesCommandService(ICapabilityBroker broker, IOperations operations)
{
    public async Task<FilesStartedCommand> CreateFolderAsync(
        BrainId brain,
        string connection,
        string parentFolderId,
        string name,
        CancellationToken ct = default)
    {
        var parentRef = StorageItemRef.Parse(connection, parentFolderId);
        var validName = ValidFileName.Parse(name);
        var storage = await ResolveStorageAsync(brain, parentRef.Connection, ct).ConfigureAwait(false);
        var folder = await storage.Stat(parentRef.ItemId, ct).ConfigureAwait(false);
        if (folder.Kind != ItemKind.Folder)
        {
            throw new InvalidOperationException("Target parent must be a folder.");
        }

        Require(folder.Flags, ItemFlags.CreateFolder, folder.Id);
        var plan = WritePlan.CreateFolder(folder.Id, validName.Value, ConflictPolicy.Fail);
        var started = await operations.Start(plan, ct).ConfigureAwait(false);
        return new FilesStartedCommand(started.Id, $"Create folder {validName.Value}", parentRef.Connection.Value, folder.Id.Value, null, "create-folder");
    }

    public async Task<FilesStartedCommand> WriteTextFileAsync(
        BrainId brain,
        string connection,
        string parentFolderId,
        string name,
        string content,
        ConflictPolicy conflict = ConflictPolicy.Fail,
        CancellationToken ct = default)
    {
        var parentRef = StorageItemRef.Parse(connection, parentFolderId);
        var validName = ValidFileName.Parse(name);
        var inline = InlineTextContent.Parse(content);
        var storage = await ResolveStorageAsync(brain, parentRef.Connection, ct).ConfigureAwait(false);
        var folder = await storage.Stat(parentRef.ItemId, ct).ConfigureAwait(false);
        if (folder.Kind != ItemKind.Folder)
        {
            throw new InvalidOperationException("Target parent must be a folder.");
        }

        Require(folder.Flags, ItemFlags.Write, folder.Id);
        var plan = WritePlan.WriteFile(folder.Id, validName.Value, inline.Utf8Bytes, conflict);
        var started = await operations.Start(plan, ct).ConfigureAwait(false);
        return new FilesStartedCommand(started.Id, $"Write {validName.Value}", parentRef.Connection.Value, folder.Id.Value, null, "write-text");
    }

    public async Task<FilesStartedCommand> RenameAsync(
        BrainId brain,
        string connection,
        string itemId,
        string newName,
        CancellationToken ct = default)
    {
        var itemRef = StorageItemRef.Parse(connection, itemId);
        var validName = ValidFileName.Parse(newName);
        var storage = await ResolveStorageAsync(brain, itemRef.Connection, ct).ConfigureAwait(false);
        var item = await storage.Stat(itemRef.ItemId, ct).ConfigureAwait(false);
        Require(item.Flags, ItemFlags.Rename, item.Id);
        var ancestors = await storage.Ancestors(item.Id, ct).ConfigureAwait(false);
        var parentFolderId = ancestors.LastOrDefault()?.Id.Value;

        var plan = WritePlan.Rename(item.Id, validName.Value, ConflictPolicy.Fail);
        var started = await operations.Start(plan, ct).ConfigureAwait(false);
        return new FilesStartedCommand(started.Id, $"Rename {item.Name}", itemRef.Connection.Value, parentFolderId, item.Id.Value, "rename");
    }

    public async Task<FilesStartedCommand> TransferAsync(
        BrainId brain,
        string sourceConnection,
        string sourceItemId,
        string destConnection,
        string destFolderId,
        bool isMove,
        ConflictPolicy conflict = ConflictPolicy.Fail,
        CancellationToken ct = default)
    {
        var sourceRef = StorageItemRef.Parse(sourceConnection, sourceItemId);
        var destRef = StorageItemRef.Parse(destConnection, destFolderId);

        var sourceStorage = await ResolveStorageAsync(brain, sourceRef.Connection, ct).ConfigureAwait(false);
        var sourceItem = await sourceStorage.Stat(sourceRef.ItemId, ct).ConfigureAwait(false);
        Require(sourceItem.Flags, isMove ? ItemFlags.Move : ItemFlags.Copy, sourceItem.Id);

        var destStorage = string.Equals(sourceRef.Connection.Value, destRef.Connection.Value, StringComparison.Ordinal)
            ? sourceStorage
            : await ResolveStorageAsync(brain, destRef.Connection, ct).ConfigureAwait(false);
        var destFolder = await destStorage.Stat(destRef.ItemId, ct).ConfigureAwait(false);
        if (destFolder.Kind != ItemKind.Folder)
        {
            throw new InvalidOperationException("Destination must be a folder.");
        }

        Require(destFolder.Flags, ItemFlags.Write, destFolder.Id);

        var plan = isMove
            ? WritePlan.Move(sourceItem.Id, destFolder.Id, conflict)
            : WritePlan.Copy(sourceItem.Id, destFolder.Id, conflict);
        var started = await operations.Start(plan, ct).ConfigureAwait(false);
        var action = isMove ? "move" : "copy";
        var label = isMove ? $"Move {sourceItem.Name}" : $"Copy {sourceItem.Name}";
        return new FilesStartedCommand(started.Id, label, destRef.Connection.Value, destFolder.Id.Value, sourceItem.Id.Value, action);
    }

    public async Task<FilesStartedCommand> TrashAsync(
        BrainId brain,
        string connection,
        string itemId,
        CancellationToken ct = default)
    {
        var itemRef = StorageItemRef.Parse(connection, itemId);
        var storage = await ResolveStorageAsync(brain, itemRef.Connection, ct).ConfigureAwait(false);
        var item = await storage.Stat(itemRef.ItemId, ct).ConfigureAwait(false);
        Require(item.Flags, ItemFlags.Trash, item.Id);
        var ancestors = await storage.Ancestors(item.Id, ct).ConfigureAwait(false);
        var parentFolderId = ancestors.LastOrDefault()?.Id.Value;

        var plan = WritePlan.Delete(item.Id, permanent: false);
        var started = await operations.Start(plan, ct).ConfigureAwait(false);
        return new FilesStartedCommand(started.Id, $"Move {item.Name} to trash", itemRef.Connection.Value, parentFolderId, item.Id.Value, "trash");
    }

    public async Task CancelOperationAsync(string operationId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
        await operations.Cancel(new OperationId(operationId.Trim()), ct).ConfigureAwait(false);
    }

    private async Task<IStorage> ResolveStorageAsync(BrainId brain, StorageConnectionKey connection, CancellationToken ct)
        => (await broker.ResolveAll<IStorage>(brain, ct).ConfigureAwait(false))
            .FirstOrDefault(item => string.Equals(item.ConnectionKey, connection.Value, StringComparison.Ordinal))?.Capability
            ?? throw new Unavailable(null);

    private static void Require(ItemFlags actual, ItemFlags required, ItemId item)
    {
        if (!actual.HasFlag(required))
        {
            throw new Unsupported(item);
        }
    }
}
