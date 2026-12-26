using System.Globalization;
using IntoChat.Capabilities.Storage;
using IntoChat.Sdk.Storage;
using IntoChat.Operations;
using IntoChat.Sdk.Storage.Operations;

namespace IntoChat.Testing.Conformance.Storage;

public partial class InMemoryStorage
{
    private OperationResult.Succeeded Apply(WritePlan plan)
    {
        switch (plan.Kind)
        {
            case WriteKind.CreateFolder: Place(Folder(plan.TargetFolder!.Value), plan.Name!, plan.Conflict, name => NewNode(name, ItemKind.Folder, null, null)); break;
            case WriteKind.WriteFile: PutFile(plan.TargetFolder!.Value, plan.Name!, plan.Conflict, (plan.Inline ?? ReadOnlyMemory<byte>.Empty).ToArray()); break;
            case WriteKind.Rename: ApplyRename(plan); break;
            case WriteKind.Move: ApplyMove(plan); break;
            case WriteKind.Copy: ApplyCopy(plan); break;
            case WriteKind.Delete: ApplyDelete(plan); break;
            default: throw new Unsupported(plan.Source);
        }
        return new OperationResult.Succeeded();
    }

    private void ApplyRename(WritePlan plan)
    {
        var node = Movable(plan.Source!.Value);
        var name = Free(node.Parent!, plan.Name!, plan.Conflict, node);
        RemoveReplaced(node.Parent!, name, plan.Conflict, node);
        node.Name = name;
        node.Touch(_time);
    }

    private void ApplyMove(WritePlan plan)
    {
        var node = Movable(plan.Source!.Value);
        var target = Folder(plan.TargetFolder!.Value);
        for (var up = target; up is not null; up = up.Parent)
        {
            if (up == node) { throw new Denied(target.Id); }
        }
        var name = Free(target, node.Name, plan.Conflict, node);
        RemoveReplaced(target, name, plan.Conflict, node);
        Detach(node);
        node.Name = name;
        Attach(target, node);
    }

    private void ApplyCopy(WritePlan plan)
    {
        var node = Find(plan.Source!.Value);
        var target = Folder(plan.TargetFolder!.Value);
        var name = Free(target, node.Name, plan.Conflict, null);
        if (plan.Conflict == ConflictPolicy.Overwrite && Child(target, name) == node) { return; }
        RemoveReplaced(target, name, plan.Conflict, null);
        CopyInto(node, target, name);
    }

    private void ApplyDelete(WritePlan plan)
    {
        var node = Movable(plan.Source!.Value);
        Detach(node);
        if (plan.Permanent)
        {
            foreach (var gone in Descendants(node).Prepend(node)) { _nodes.Remove(gone.Id); }
        }
        else
        {
            Attach(_trash, node);
        }
    }

    private ItemId PutFile(ItemId folder, string name, ConflictPolicy conflict, byte[] bytes)
    {
        var target = Folder(folder);
        if (conflict == ConflictPolicy.Overwrite && Child(target, name) is { Kind: ItemKind.File } existing)
        {
            existing.Bytes = bytes;
            existing.Touch(_time);
            return existing.Id;
        }
        return Place(target, name, conflict, free => NewNode(free, ItemKind.File, null, bytes)).Id;
    }

    private Node Place(Node folder, string name, ConflictPolicy conflict, Func<string, Node> create)
    {
        var free = Free(folder, name, conflict, null);
        RemoveReplaced(folder, free, conflict, null);
        var node = create(free);
        Attach(folder, node);
        return node;
    }

    private void RemoveReplaced(Node folder, string name, ConflictPolicy conflict, Node? self)
    {
        if (conflict == ConflictPolicy.Overwrite && Child(folder, name) is { } existing && existing != self)
        {
            Detach(existing);
            foreach (var gone in Descendants(existing).Prepend(existing)) { _nodes.Remove(gone.Id); }
        }
    }

    private static string Free(Node folder, string name, ConflictPolicy conflict, Node? self)
    {
        var existing = Child(folder, name);
        if (existing is null || existing == self) { return name; }
        switch (conflict)
        {
            case ConflictPolicy.Overwrite:
                return name;
            case ConflictPolicy.Rename:
                var stem = Path.GetFileNameWithoutExtension(name);
                var extension = Path.GetExtension(name);
                for (var n = 2; ; n++)
                {
                    var candidate = $"{stem} ({n.ToString(CultureInfo.InvariantCulture)}){extension}";
                    if (Child(folder, candidate) is null) { return candidate; }
                }
            default:
                throw new Conflict(existing.Id);
        }
    }

    private void CopyInto(Node source, Node folder, string name)
    {
        var copy = NewNode(name, source.Kind, null, source.Bytes?.ToArray());
        Attach(folder, copy);
        foreach (var child in source.Children.ToList()) { CopyInto(child, copy, child.Name); }
    }

    private static List<string> Plan(WritePlan plan) =>
        [$"{plan.Kind.ToString().ToLowerInvariant()} {plan.Source?.Value ?? plan.TargetFolder?.Value} {plan.Name}".TrimEnd()];

    private static ItemFlags Required(WritePlan plan) => plan.Kind switch
    {
        WriteKind.CreateFolder => ItemFlags.CreateFolder,
        WriteKind.WriteFile => ItemFlags.Write,
        WriteKind.Move => ItemFlags.Move,
        WriteKind.Copy => ItemFlags.Copy,
        WriteKind.Rename => ItemFlags.Rename,
        WriteKind.Delete => plan.Permanent ? ItemFlags.Delete : ItemFlags.Trash,
        _ => ItemFlags.Write,
    };

    private ItemId CommitWrite(WritePlan plan, byte[] bytes)
    {
        lock (_gate) { return PutFile(plan.TargetFolder!.Value, plan.Name!, plan.Conflict, bytes); }
    }
}
