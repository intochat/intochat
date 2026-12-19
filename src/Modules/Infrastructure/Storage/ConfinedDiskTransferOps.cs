using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Primitives;

namespace IntoChat.OS.Modules.LocalDisk;

internal sealed partial class ConfinedDiskStorage
{
    private (string? Source, string? Destination) Prepare(IReadOnlyList<LocalRoot> roots, WritePlan plan)
    {
        if (!Enum.IsDefined(plan.Kind) || !Enum.IsDefined(plan.Conflict)) { throw new Unsupported(plan.Source); }
        var source = ResolveValidatedSource(roots, plan.Source);
        var destination = ComputeDestinationPath(roots, plan, source);
        if (destination is not null)
        {
            Recheck(roots, destination, plan.TargetFolder ?? plan.Source);
            if (source is not null && plan.Kind is WriteKind.Move or WriteKind.Copy && Under(source, destination))
            {
                throw new Denied(plan.Source);
            }
        }
        return (source, destination);
    }

    private string? ResolveValidatedSource(IReadOnlyList<LocalRoot> roots, ItemId? sourceItem)
    {
        if (sourceItem is not { } item) { return null; }
        var source = Full(roots, item).FullPath;
        if (!Exists(source)) { throw new NotFound(item); }
        if (IsRoot(roots, source)) { throw new Denied(item); }
        PathConfinement.RequireNoLinks(source);
        return source;
    }

    private string? ComputeDestinationPath(IReadOnlyList<LocalRoot> roots, WritePlan plan, string? source) => plan.Kind switch
    {
        WriteKind.CreateFolder or WriteKind.WriteFile => Path.Combine(Folder(roots, plan.TargetFolder), Safe(plan.Name)),
        WriteKind.Copy or WriteKind.Move => source is null ? throw new Unsupported(null) : Path.Combine(Folder(roots, plan.TargetFolder), Path.GetFileName(source)),
        WriteKind.Rename => source is null ? throw new Unsupported(null) : Path.Combine(Path.GetDirectoryName(source)!, Safe(plan.Name)),
        WriteKind.Delete => source is null ? throw new Unsupported(null) : null,
        _ => throw new Unsupported(plan.Source),
    };

    private void ApplyMutatingPlan(IReadOnlyList<LocalRoot> roots, WritePlan plan, string? source, string? destination)
    {
        if (plan.Kind == WriteKind.Delete)
        {
            if (plan.Permanent) { DeletePath(source!); }
            else { Trash(roots, source!); }
            return;
        }
        if (source is not null && plan.Kind is WriteKind.Move or WriteKind.Rename && string.Equals(source, destination, PathComparison))
        {
            TryCaseOnlyRename(source, destination!);
            return;
        }
        destination = Place(destination!, plan.Conflict, plan.Kind is WriteKind.Move or WriteKind.Rename ? source : null, plan.Source ?? plan.TargetFolder);
        ExecutePlacementAction(roots, plan, source, destination);
    }

    private static void TryCaseOnlyRename(string source, string destination)
    {
        if (string.Equals(source, destination, StringComparison.Ordinal)) { return; }
        var intermediate = Partial(source);
        MovePath(source, intermediate, overwrite: false);
        try { MovePath(intermediate, destination, overwrite: false); }
        catch { MovePath(intermediate, source, overwrite: false); throw; }
    }

    private void ExecutePlacementAction(IReadOnlyList<LocalRoot> roots, WritePlan plan, string? source, string destination)
    {
        if (plan.Kind == WriteKind.CreateFolder) { _ = Directory.CreateDirectory(destination); return; }
        if (plan.Kind == WriteKind.Copy)
        {
            RequireRoom(roots, SizeOf(source!), replaced: 0, plan.TargetFolder);
            CopyPath(source!, destination, plan.Conflict == ConflictPolicy.Overwrite);
            return;
        }
        MovePath(source!, destination, plan.Conflict == ConflictPolicy.Overwrite);
    }
}
