using IntoChat.Sdk.Tools.Confirmation;

namespace IntoChat.Sdk.Storage;

public static class StorageConfirmation
{
    public static bool IsDestructive(WritePlan plan, bool crossConnection)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan.Kind == WriteKind.Delete
            || plan.Conflict == ConflictPolicy.Overwrite
            || (plan.Kind == WriteKind.Move && crossConnection);
    }

    public static ConfirmationRequest For(string planId, WritePlan plan, bool crossConnection, string name, string storage, string sourceStorage, string folder)
        => For(planId, plan, crossConnection, name, storage, sourceStorage, folder, string.Empty);

    internal static ConfirmationRequest For(string planId, WritePlan plan, bool crossConnection, string name, string storage, string sourceStorage, string folder, string sourceFolder)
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
                ? new(planId, $"Permanently delete {name}?", $"This permanently removes {name} from {source}. You cannot undo this.", name, ApproveLabel: "Delete permanently", DenyLabel: "Keep")
                : new(planId, $"Move {name} to trash?", $"This moves {name} from {source} to trash.", name, ApproveLabel: "Move to trash", DenyLabel: "Keep");
        }
        return BuildWriteConfirmation(planId, plan, crossConnection, name, source, Location(folder, storage));
    }

    private static ConfirmationRequest BuildWriteConfirmation(
        string planId, WritePlan plan, bool crossConnection, string name, string source, string destination)
    {
        var targetName = plan.Kind == WriteKind.Rename ? plan.Name! : name;
        var verb = plan.Kind switch
        {
            WriteKind.Move => "Move",
            WriteKind.Copy => "Copy",
            WriteKind.Rename => "Rename",
            WriteKind.CreateFolder => "Create",
            _ => "Save",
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
        }
        return new(planId, title, body, targetName, ApproveLabel: verb, DenyLabel: "Cancel");
    }

    private static string Location(string folder, string storage)
        => string.IsNullOrWhiteSpace(folder) ? storage : $"{folder} on {storage}";
}
