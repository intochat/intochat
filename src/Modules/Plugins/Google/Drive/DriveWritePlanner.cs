using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Capabilities.Storage.Gating;

namespace IntoChat.OS.Modules.Google.Drive;

internal sealed class DriveWritePlanner(DriveStorageOperations storage)
{
    public async Task<PreparedWrite> PrepareAsync(WritePlan plan, CancellationToken ct)
    {
        if (!Enum.IsDefined(plan.Kind) || !Enum.IsDefined(plan.Conflict)) { throw new Unsupported(null); }
        var source = plan.Source is { } id ? storage.ToItem(await storage.MetadataAsync(id, ct).ConfigureAwait(true)) : null;
        await ValidateSourceAsync(plan, source, ct).ConfigureAwait(true);
        var folder = await ResolveTargetFolderAsync(plan, source, ct).ConfigureAwait(true);
        if (folder is { } into) { await ValidateTargetFolderAsync(plan, source, into, ct).ConfigureAwait(true); }
        var name = plan.Kind is WriteKind.CreateFolder or WriteKind.WriteFile or WriteKind.Rename ? plan.Name : source?.Name;
        if (string.IsNullOrWhiteSpace(name)) { throw new Unsupported(plan.Source ?? plan.TargetFolder); }
        return folder is null ? new(source, null, name, null) : await ResolveConflictAsync(plan, source, folder.Value, name, ct).ConfigureAwait(true);
    }

    private async Task ValidateSourceAsync(WritePlan plan, Item? source, CancellationToken ct)
    {
        if (plan.Kind is WriteKind.Move or WriteKind.Copy or WriteKind.Rename or WriteKind.Delete && source is null) { throw new NotFound(plan.Source); }
        if (source is null) { return; }
        if (plan.Source!.Value.Value == DriveStorageOperations.Root
            || source.Id.Value == (await storage.MetadataAsync(new(DriveStorageOperations.Root), ct).ConfigureAwait(true)).GetProperty("id").GetString())
        { throw new Denied(source.Id); }

        var flag = plan.Kind switch
        {
            WriteKind.Rename => ItemFlags.Rename,
            WriteKind.Copy => ItemFlags.Copy,
            WriteKind.Move => ItemFlags.Move,
            WriteKind.Delete => plan.Permanent ? ItemFlags.Delete : ItemFlags.Trash,
            _ => ItemFlags.None,
        };
        if (!source.Flags.HasFlag(flag)) { throw new Denied(source.Id); }
    }

    private async Task<ItemId?> ResolveTargetFolderAsync(WritePlan plan, Item? source, CancellationToken ct)
    {
        if (plan.Kind == WriteKind.Rename)
        {
            var chain = await storage.AncestorsAsync(source!.Id, ct).ConfigureAwait(true);
            return chain.Count > 0 ? chain[^1].Id : throw new Denied(source.Id);
        }

        return plan.Kind == WriteKind.Delete ? null : new ItemId(await storage.ListableFolderAsync(plan.TargetFolder ?? throw new NotFound(null), ct).ConfigureAwait(true));
    }

    private async Task ValidateTargetFolderAsync(WritePlan plan, Item? source, ItemId into, CancellationToken ct)
    {
        var parent = await storage.StatAsync(into, ct).ConfigureAwait(true);
        if (!parent.Flags.HasFlag(plan.Kind == WriteKind.CreateFolder ? ItemFlags.CreateFolder : ItemFlags.Write)) { throw new Denied(into); }
        if (source is { Kind: ItemKind.Folder } && (source.Id == into || (await storage.AncestorsAsync(into, ct).ConfigureAwait(true)).Any(item => item.Id == source.Id)))
        { throw new Denied(into); }
    }

    private async Task<PreparedWrite> ResolveConflictAsync(WritePlan plan, Item? source, ItemId folder, string name, CancellationToken ct)
    {
        var items = await ChildrenAsync(folder, ct).ConfigureAwait(true);
        var collisions = items.Where(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && !(plan.Kind is WriteKind.Rename or WriteKind.Move && item.Id == source?.Id)).ToArray();
        if (collisions.Length == 0) { return new(source, folder, name, null); }
        if (plan.Conflict == ConflictPolicy.Fail) { throw new Conflict(collisions[0].Id); }
        if (plan.Conflict == ConflictPolicy.Rename) { return new(source, folder, StorageWriteRunner.FreeName(name, items.Select(static item => item.Name)), null); }
        if (collisions.Length != 1 || collisions[0].Kind != ItemKind.File || collisions[0].Id == source?.Id || plan.Kind == WriteKind.CreateFolder) { throw new Conflict(collisions[0].Id); }
        if (!collisions[0].Flags.HasFlag(plan.Kind == WriteKind.WriteFile ? ItemFlags.Write : ItemFlags.Trash)) { throw new Denied(collisions[0].Id); }
        return new(source, folder, name, collisions[0]);
    }

    public async Task<List<Item>> ChildrenAsync(ItemId folder, CancellationToken ct)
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

    public async Task<CopyNode> PlanCopyAsync(Item item, HashSet<ItemId> seen, int depth, CancellationToken ct)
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

    internal sealed record PreparedWrite(Item? Source, ItemId? Folder, string Name, Item? Existing);
    internal sealed record CopyNode(Item Item, IReadOnlyList<CopyNode> Children);
    internal sealed record DriveMetadata(string? Name = null, string? MimeType = null, string[]? Parents = null, bool? Trashed = null);
}
