using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Rules;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Apps.Settings;

public sealed record SettingsActionResult(
    string Status,
    Rejected? Rejection = null,
    string? NavigateSection = null,
    string? NavigateSubPage = null,
    string? NavigateSheet = null)
{
    public static SettingsActionResult Refused(Rejected rejection) => new(string.Join(" ", rejection.Messages), rejection);

    public SettingsSubScreenOutcome ToOutcome() => Rejection is { } rejected
        ? new SettingsSubScreenOutcome(Status, Operation: rejected.Operation, Rules: rejected.Rules, Messages: rejected.Messages)
        : new SettingsSubScreenOutcome(Status, NavigateSection, NavigateSubPage, NavigateSheet);
}

public sealed record SettingsModelChoice(
    string Id,
    string Label,
    bool Available = true,
    string? Reason = null);

public sealed record SettingsRoleRow(
    ModelRole Role,
    string? Selected,
    SettingsModelChoice[] Choices);

public sealed record SettingsProviderRow(
    AiProvider Provider,
    string Label,
    string Icon,
    string Status);

public sealed record McpServerRow(
    string Name,
    string Title,
    string Url,
    bool Connected,
    int ToolCount,
    string? Error = null);

public sealed record SettingsEnrolledDeviceRow(
    string MachineId,
    string DeviceName,
    bool Online,
    bool Revoked,
    DateTimeOffset EnrolledAt,
    DateTimeOffset? LastHeartbeatAt,
    string[] AdvertisedCapabilities,
    string[] ConsentedFolders);

public sealed record SettingsConnectionRow(
    string Key,
    string ConnectorId,
    string ConnectionId,
    string DisplayName,
    ConnectionStatus Status,
    string? Account = null,
    int ToolCount = 0,
    string? Endpoint = null,
    DateTimeOffset? LastProbedAt = null,
    string? Detail = null);

public sealed record SettingsConnectorOffer(
    string Id,
    string DisplayName,
    string[] AuthMethods,
    string ExternalSystem);
