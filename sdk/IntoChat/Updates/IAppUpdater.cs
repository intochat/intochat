using System.Text.Json.Serialization;

namespace IntoChat.Updates;

[JsonConverter(typeof(JsonStringEnumConverter<AppUpdatePhase>))]
public enum AppUpdatePhase
{
    Idle = 0,
    NotInstalled = 1,
    Checking = 2,
    Downloading = 3,
    ReadyToApply = 4,
    Applying = 5,
    UpToDate = 6,
    Error = 7,
}

public sealed record AppUpdateStatus(
    AppUpdatePhase Phase,
    string CurrentVersion,
    string? AvailableVersion = null,
    int DownloadProgress = 0,
    bool AutoUpdatesEnabled = true,
    bool ApplyOnExitArmed = false,
    DateTimeOffset? LastCheckedUtc = null,
    string? Error = null);

public sealed record ApplyUpdateRequest(bool Restart = true);

public sealed record SetAutoUpdatesRequest(bool Enabled);

public interface IAppUpdater
{
    Task<AppUpdateStatus> GetStatusAsync(CancellationToken ct = default);

    Task<AppUpdateStatus> CheckForUpdatesAsync(CancellationToken ct = default);

    Task<AppUpdateStatus> ApplyUpdateAsync(bool restart = true, CancellationToken ct = default);

    Task<AppUpdateStatus> SetAutoUpdatesAsync(bool enabled, CancellationToken ct = default);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AppUpdateStatus))]
[JsonSerializable(typeof(ApplyUpdateRequest))]
[JsonSerializable(typeof(SetAutoUpdatesRequest))]
public sealed partial class AppUpdateJsonContext : JsonSerializerContext;
