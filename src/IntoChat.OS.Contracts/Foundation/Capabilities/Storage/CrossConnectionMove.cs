using DigitalBrain.Operations;

namespace DigitalBrain.Capabilities.Storage;

internal sealed class CrossConnectionMove(
    CapabilityConnection<IStorage> source, CapabilityConnection<IStorage> target, WritePlan plan, IOperation operation, StorageWriteRunner runner)
{
    private ItemId? _created;
    private bool _publishingReplacement;

    public async Task<OperationResult> Run()
    {
        var ct = operation.Cancellation;
        var root = await source.Capability.Stat(plan.Source!.Value, ct).ConfigureAwait(false);
        var tree = new List<Node>();
        await Collect(source.Capability, root, -1, tree, ct).ConfigureAwait(false);
        var (name, policy, folder, conflictResult) = await ResolveConflictAsync(root.Name, ct).ConfigureAwait(false);
        if (conflictResult is not null) { return conflictResult; }
        var move = plan.Kind == WriteKind.Move;
        if (plan.DryRun) { return new OperationResult.Planned(Steps(tree, name, move)); }
        var stageResult = await ExecuteTransferAsync(tree, folder, name, policy, move, root, ct).ConfigureAwait(false);
        if (stageResult is not null) { return stageResult; }
        if (move && await TryDeleteSourceAsync(root, name).ConfigureAwait(false) is { } deleteFailure) { return deleteFailure; }
        await operation.Report(1).ConfigureAwait(false);
        return new OperationResult.Succeeded();
    }

    private async Task<(string Name, ConflictPolicy Policy, ItemId Folder, OperationResult? Conflict)> ResolveConflictAsync(string rootName, CancellationToken ct)
    {
        var folder = plan.TargetFolder!.Value;
        var taken = (await StorageWriteRunner.Children(target.Capability, folder, ct).ConfigureAwait(false)).Select(i => i.Name).ToList();
        string name = rootName;
        var policy = plan.Conflict;
        if (taken.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            if (policy == ConflictPolicy.Fail) { return (name, policy, folder, new OperationResult.Failed("conflict", $"storage conflict: {target.ConnectionKey}:{name}")); }
            if (policy == ConflictPolicy.Rename) { name = StorageWriteRunner.FreeName(name, taken); policy = ConflictPolicy.Fail; }
        }
        return (name, policy, folder, null);
    }

    private async Task<OperationResult?> ExecuteTransferAsync(
        List<Node> tree, ItemId folder, string name, ConflictPolicy policy, bool move, Item root, CancellationToken ct)
    {
        bool replacing = policy == ConflictPolicy.Overwrite;
        var stagedName = replacing ? ".digitalbrain-transfer-" + Guid.NewGuid().ToString("N") : name;
        try
        {
            var (ids, failure) = await CopyAndVerifyTreeAsync(tree, folder, stagedName, policy, replacing, tree.Count + (move ? 1 : 0), ct).ConfigureAwait(false);
            if (failure is not null) { return failure; }
            ct.ThrowIfCancellationRequested();
            if (move && await VerifySourceUnchangedAsync(tree, ids, root, stagedName, ct).ConfigureAwait(false) is { } changed) { return changed; }
            ct.ThrowIfCancellationRequested();
            return replacing ? await PublishReplacementAsync(ids[0], name, ct).ConfigureAwait(false) : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return await Undo(new OperationResult.Cancelled()).ConfigureAwait(false); }
        catch (StorageException error) { return await Undo(new OperationResult.Failed(error.Code, error.Message)).ConfigureAwait(false); }
    }

    private async Task<(ItemId[] Ids, OperationResult? Failure)> CopyAndVerifyTreeAsync(
        List<Node> tree, ItemId folder, string stagedName, ConflictPolicy policy, bool replacing, int total, CancellationToken ct)
    {
        var ids = new ItemId[tree.Count];
        for (var i = 0; i < tree.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var node = tree[i];
            var parent = i == 0 ? folder : ids[node.Parent];
            var itemName = i == 0 ? stagedName : node.Item.Name;
            var itemPolicy = i == 0 && !replacing ? policy : ConflictPolicy.Fail;
            var (id, err) = await TransferNodeAsync(node, parent, itemName, itemPolicy, i == 0, ct).ConfigureAwait(false);
            if (err is not null) { return (ids, err); }
            ids[i] = id;
            await operation.Report((i + 1) / (double)total).ConfigureAwait(false);
        }
        return (ids, null);
    }

    private async Task<(ItemId Id, OperationResult? Failure)> TransferNodeAsync(
        Node node, ItemId parent, string itemName, ConflictPolicy itemPolicy, bool isRoot, CancellationToken ct)
    {
        IStorage a = source.Capability, b = target.Capability;
        if (node.Item.Kind == ItemKind.Folder)
        {
            var made = await runner.Write(b, WritePlan.CreateFolder(parent, itemName, itemPolicy), ct).ConfigureAwait(false);
            if (made is not OperationResult.Succeeded) { return (default, await Undo(made).ConfigureAwait(false)); }
            var id = (await StorageWriteRunner.Children(b, parent, ct).ConfigureAwait(false))
                .First(i => i.Kind == ItemKind.Folder && string.Equals(i.Name, itemName, StringComparison.OrdinalIgnoreCase)).Id;
            if (isRoot) { _created = id; }
            return (id, null);
        }
        var copyId = await CopyFile(a, b, node.Item.Id, parent, itemName, itemPolicy, ct).ConfigureAwait(false);
        if (isRoot) { _created = copyId; }
        if (!await Verified(a, b, node.Item, copyId, ct).ConfigureAwait(false))
        {
            return (copyId, await Undo(new OperationResult.Failed("verify-failed", $"storage verify-failed: {target.ConnectionKey}:{copyId.Value}")).ConfigureAwait(false));
        }
        return (copyId, null);
    }

    private async Task<OperationResult?> VerifySourceUnchangedAsync(List<Node> tree, ItemId[] ids, Item root, string stagedName, CancellationToken ct)
    {
        bool unchanged;
        try { unchanged = await SourceStillMatches(source.Capability, target.Capability, tree, ids, ct).ConfigureAwait(false); }
        catch (StorageException error)
        {
            return new OperationResult.Failed("source-check-failed", $"copied to {target.ConnectionKey}:{stagedName}; checking {source.ConnectionKey}:{root.Id.Value} failed: {error.Code}; both copies were kept");
        }
        return unchanged ? null : new OperationResult.Failed("source-changed", $"copied to {target.ConnectionKey}:{stagedName}; {source.ConnectionKey}:{root.Id.Value} changed during the transfer and was kept");
    }

    private async Task<OperationResult?> PublishReplacementAsync(ItemId stagedRoot, string name, CancellationToken ct)
    {
        _publishingReplacement = true;
        var published = await runner.Write(target.Capability, WritePlan.Rename(stagedRoot, name, ConflictPolicy.Overwrite), ct).ConfigureAwait(false);
        if (published is not OperationResult.Succeeded) { return published; }
        _created = null;
        return null;
    }

    private async Task<OperationResult?> TryDeleteSourceAsync(Item root, string name)
    {
        OperationResult deleted;
        try { deleted = await runner.Write(source.Capability, WritePlan.Delete(root.Id), CancellationToken.None).ConfigureAwait(false); }
        catch (StorageException error) { deleted = new OperationResult.Failed(error.Code, error.Message); }
        if (deleted is OperationResult.Succeeded) { return null; }
        var code = deleted is OperationResult.Failed failed ? failed.Code : deleted is OperationResult.Cancelled ? "cancelled" : "not-applied";
        return new OperationResult.Failed("source-delete-failed", $"copied to {target.ConnectionKey}:{name} and verified; deleting {source.ConnectionKey}:{root.Id.Value} failed: {code}");
    }

    private static async Task Collect(IStorage storage, Item item, int parent, List<Node> into, CancellationToken ct)
    {
        into.Add(new Node(item, parent));
        if (item.Kind != ItemKind.Folder) { return; }
        var self = into.Count - 1;
        foreach (var child in await StorageWriteRunner.Children(storage, item.Id, ct).ConfigureAwait(false)) { await Collect(storage, child, self, into, ct).ConfigureAwait(false); }
    }

    private static async Task<ItemId> CopyFile(IStorage a, IStorage b, ItemId from, ItemId folder, string name, ConflictPolicy policy, CancellationToken ct)
    {
        await using var read = await a.OpenRead(from, null, ct).ConfigureAwait(false);
        await using var write = await b.OpenWrite(WritePlan.WriteFile(folder, name, null, policy), ct).ConfigureAwait(false);
        await read.Content.CopyToAsync(write.Content, ct).ConfigureAwait(false);
        return await write.Commit(ct).ConfigureAwait(false);
    }

    private static async Task<bool> Verified(IStorage a, IStorage b, Item original, ItemId copy, CancellationToken ct)
    {
        var copied = await b.Stat(copy, ct).ConfigureAwait(false);
        if (original.Size is { } expected && copied.Size is { } actual && expected != actual) { return false; }
        if (Algorithm(original.Hash) is { } left && left == Algorithm(copied.Hash)) { return string.Equals(original.Hash, copied.Hash, StringComparison.OrdinalIgnoreCase); }
        await using var x = await a.OpenRead(original.Id, null, ct).ConfigureAwait(false);
        await using var y = await b.OpenRead(copy, null, ct).ConfigureAwait(false);
        byte[] leftBytes = new byte[64 * 1024], rightBytes = new byte[64 * 1024];
        while (true)
        {
            int l = await x.Content.ReadAtLeastAsync(leftBytes, leftBytes.Length, false, ct).ConfigureAwait(false);
            int r = await y.Content.ReadAtLeastAsync(rightBytes, rightBytes.Length, false, ct).ConfigureAwait(false);
            if (l != r || !leftBytes.AsSpan(0, l).SequenceEqual(rightBytes.AsSpan(0, r))) { return false; }
            if (l == 0) { return true; }
        }
    }

    private static async Task<bool> SourceStillMatches(IStorage source, IStorage target, List<Node> original, ItemId[] copies, CancellationToken ct)
    {
        var current = new List<Node>();
        try { await Collect(source, await source.Stat(original[0].Item.Id, ct).ConfigureAwait(false), -1, current, ct).ConfigureAwait(false); }
        catch (NotFound) { return false; }
        if (current.Count != original.Count) { return false; }
        var positions = original.Select((node, index) => (node.Item.Id, index)).ToDictionary(pair => pair.Id, pair => pair.index);
        foreach (var node in current)
        {
            if (!positions.TryGetValue(node.Item.Id, out var index) || !NodeMatches(node, original[index], current, original)) { return false; }
            if (node.Item.Kind != ItemKind.Folder && !await VerifyFreshFileAsync(source, target, node.Item.Id, copies[index], ct).ConfigureAwait(false)) { return false; }
        }
        return true;
    }

    private static bool NodeMatches(Node node, Node before, List<Node> current, List<Node> original)
        => node.Item.Name == before.Item.Name && node.Item.Kind == before.Item.Kind && node.Item.Target == before.Item.Target
            && (node.Parent < 0 ? (ItemId?)null : current[node.Parent].Item.Id) == (before.Parent < 0 ? null : original[before.Parent].Item.Id);

    private static async Task<bool> VerifyFreshFileAsync(IStorage source, IStorage target, ItemId id, ItemId copy, CancellationToken ct)
    {
        Item fresh;
        try { fresh = await source.Stat(id, ct).ConfigureAwait(false); }
        catch (NotFound) { return false; }
        return await Verified(source, target, fresh, copy, ct).ConfigureAwait(false);
    }

    private static string? Algorithm(string? hash)
        => string.IsNullOrEmpty(hash) || hash.IndexOf(':', StringComparison.Ordinal) is not (> 0 and var colon) ? null : hash[..colon].ToUpperInvariant();

    private async Task<OperationResult> Undo(OperationResult result)
    {
        if (_publishingReplacement || _created is not { } created) { return result; }
        foreach (var permanent in new[] { true, false })
        {
            try { if (await runner.Write(target.Capability, WritePlan.Delete(created, permanent), CancellationToken.None).ConfigureAwait(false) is OperationResult.Succeeded) { break; } }
            catch (StorageException error) { _ = error; }
        }
        return result;
    }

    private List<string> Steps(List<Node> tree, string name, bool move)
    {
        var steps = new List<string>();
        foreach (var (node, index) in tree.Select((node, index) => (node, index)))
        {
            var itemName = index == 0 ? name : node.Item.Name;
            if (node.Item.Kind == ItemKind.Folder) { steps.Add($"create-folder {target.ConnectionKey}:{itemName}"); }
            else { steps.Add($"copy {source.ConnectionKey}:{node.Item.Id.Value} -> {target.ConnectionKey}:{itemName}"); steps.Add($"verify {target.ConnectionKey}:{itemName}"); }
        }
        if (move) { steps.Add($"delete {source.ConnectionKey}:{tree[0].Item.Id.Value} to-trash"); }
        return steps;
    }

    private sealed record Node(Item Item, int Parent);
}
