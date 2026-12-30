using System.Text.Json;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools;

namespace Google.Software.Calendar.Internal;

internal sealed class GoogleCalendarConnectorDescriptor : IConnectorDescriptor
{
    public ValueTask<ConnectorDescriptor> DescribeConnectorAsync(CancellationToken ct = default)
        => ValueTask.FromResult(new ConnectorDescriptor(
            Id: "google-calendar",
            DisplayName: "Google Calendar",
            BrandAsset: "assets/icons/brands/google.png",
            Category: "Calendar & Meetings",
            Summary: "Read-only Google Calendar sync (calendar.readonly) that backfills meetings into Brain Memory.",
            IsConfigured: false,
            DocsUrl: "https://developers.google.com/calendar/api/v3/reference"));
}

internal sealed class GoogleCalendarSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: GoogleCalendarSoftware.PackageId,
        SectionTitle: "Google Calendar",
        Icon: "calendar",
        Fields:
        [
            new SettingField(
                "connector.google.calendar_token",
                "Google Calendar OAuth Token",
                "string",
                "Read-only OAuth 2.1 token (calendar.readonly) stored in Ring-0 PIN-Vault.",
                Secret: true),
        ],
        Section: SettingsSectionId.Connections);
}

internal sealed class GoogleCalendarToolContributor : ISoftwareToolContributor
{
    public IReadOnlyList<SoftwareToolDescriptor> DescribeTools() =>
    [
        new SoftwareToolDescriptor("gcal_list_calendars", "List connected Google Calendar calendars (read-only).", RequiresApproval: false),
        new SoftwareToolDescriptor("gcal_list_events", "List synced Google Calendar meetings and attendees.", RequiresApproval: false),
        new SoftwareToolDescriptor("gcal_sync_memory", "Sync Google Calendar events into Brain Memory using incremental syncToken.", RequiresApproval: false),
    ];

    public Task<string> InvokeAsync(BrainId brain, string toolName, JsonElement arguments, CancellationToken ct = default)
    {
        _ = brain;
        _ = arguments;
        _ = ct;
        return Task.FromResult(
            $"{{\"status\":\"auth_required\",\"connector\":\"google-calendar\",\"tool\":\"{toolName}\",\"actionUrl\":\"settings/connections\",\"message\":\"Connect Google Calendar in Settings -> Connections & MCP to sync meetings.\"}}");
    }
}
