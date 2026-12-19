using Aspire.Hosting.ApplicationModel;
using IntoChat.OS.Aspire.Hosting;

namespace IntoChat.Aspire.Hosting;

internal static class AspireBridgeMapping
{
    public static BridgeSnapshot From(ResourceEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var snapshot = e.Snapshot;
        var parent = snapshot.Relationships
            .FirstOrDefault(static r => string.Equals(r.Type, "Parent", StringComparison.OrdinalIgnoreCase))
            ?.ResourceName;
        var urls = snapshot.Urls
            .Where(static u => !u.IsInternal && !string.IsNullOrWhiteSpace(u.Url))
            .Select(static u => u.Url)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return AspireRedaction.Snapshot(new BridgeSnapshot(
            e.Resource.Name,
            e.ResourceId,
            snapshot.ResourceType ?? "",
            parent,
            snapshot.State?.Text ?? "",
            snapshot.HealthStatus?.ToString(),
            urls,
            snapshot.StartTimeStamp.HasValue ? new DateTimeOffset(snapshot.StartTimeStamp.Value, TimeSpan.Zero) : null,
            snapshot.StopTimeStamp.HasValue ? new DateTimeOffset(snapshot.StopTimeStamp.Value, TimeSpan.Zero) : null,
            MapCommands(e, snapshot)));
    }

    private static AspireCommand[] MapCommands(ResourceEvent e, CustomResourceSnapshot snapshot)
    {
        var personOnly = e.Resource.Annotations
            .OfType<CommandGovernanceAnnotation>()
            .Where(static a => a.Audience == CommandAudience.PersonOnly)
            .Select(static a => a.CommandName)
            .ToHashSet(StringComparer.Ordinal);

        return snapshot.Commands
            .Where(static c =>
                c.State != ResourceCommandState.Hidden
                && c.Visibility.HasFlag(ResourceCommandVisibility.Api)
                && (c.Arguments is null || c.Arguments.Count == 0))
            .Select(c => new AspireCommand(
                c.Name,
                string.IsNullOrWhiteSpace(c.DisplayName) ? c.Name : c.DisplayName,
                string.IsNullOrWhiteSpace(c.DisplayDescription) ? null : c.DisplayDescription,
                c.State == ResourceCommandState.Enabled,
                string.IsNullOrWhiteSpace(c.ConfirmationMessage) ? null : c.ConfirmationMessage,
                PersonOnly: personOnly.Contains(c.Name)))
            .ToArray();
    }
}
