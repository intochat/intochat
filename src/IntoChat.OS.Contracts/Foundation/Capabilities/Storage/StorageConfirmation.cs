using DigitalBrain.Confirmation;

namespace DigitalBrain.Capabilities.Storage;

public static class StorageConfirmation
{
    public static bool IsDestructive(WritePlan plan, bool crossConnection)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan.Kind == WriteKind.Delete
            || plan.Conflict == ConflictPolicy.Overwrite
            || (plan.Kind == WriteKind.Move && crossConnection);
    }

    public static ConfirmationPlan For(string planId, WritePlan plan, bool crossConnection, string name, string storage, string sourceStorage, string folder)
        => For(planId, plan, crossConnection, name, storage, sourceStorage, folder, string.Empty);

    internal static ConfirmationPlan For(string planId, WritePlan plan, bool crossConnection, string name, string storage, string sourceStorage, string folder, string sourceFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(planId);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(sourceStorage);
        ArgumentNullException.ThrowIfNull(folder);
        var source = Location(sourceFolder, sourceStorage);
        if (plan.Kind == WriteKind.Delete)
        {
            return plan.Permanent
                ? new(planId, ConfirmationAction.Delete, true, $"Permanently delete {name}?", $"This permanently removes {name} from {source}. You cannot undo this.", "Delete permanently", "Keep", name)
                : new(planId, ConfirmationAction.Delete, true, $"Move {name} to trash?", $"This moves {name} from {source} to trash.", "Move to trash", "Keep", name);
        }
        return BuildWriteConfirmation(planId, plan, crossConnection, name, source, Location(folder, storage));
    }

    private static ConfirmationPlan BuildWriteConfirmation(
        string planId, WritePlan plan, bool crossConnection, string name, string source, string destination)
    {
        var targetName = plan.Kind == WriteKind.Rename ? plan.Name! : name;
        var (action, verb) = plan.Kind switch
        {
            WriteKind.Move => (ConfirmationAction.Move, "Move"),
            WriteKind.Copy => (ConfirmationAction.Copy, "Copy"),
            WriteKind.Rename => (ConfirmationAction.Rename, "Rename"),
            WriteKind.CreateFolder => (ConfirmationAction.Other, "Create"),
            _ => (ConfirmationAction.Other, "Save"),
        };
        var title = plan.Kind == WriteKind.Rename ? $"Rename {name} to {targetName}?" : $"{verb} {name} in {destination}?";
        var body = plan.Kind switch
        {
            WriteKind.Move when crossConnection => $"{name} in {source} is copied to {targetName} in {destination} and verified, then the source is moved to trash.",
            WriteKind.Move or WriteKind.Copy or WriteKind.Rename => $"{verb} {name} in {source} to {targetName} in {destination}.",
            _ => $"{verb} {targetName} in {destination}.",
        };
        if (plan.Conflict == ConflictPolicy.Overwrite)
        {
            body += $" If {targetName} already exists in {destination}, it will be replaced. Replacing an existing item cannot be undone.";
            if (plan.Kind is WriteKind.CreateFolder or WriteKind.WriteFile) { action = ConfirmationAction.Overwrite; }
        }
        return new(planId, action, IsDestructive(plan, crossConnection), title, body, verb, "Cancel", targetName);
    }

    private static string Location(string folder, string storage)
        => string.IsNullOrWhiteSpace(folder) ? storage : $"{folder} on {storage}";
}
