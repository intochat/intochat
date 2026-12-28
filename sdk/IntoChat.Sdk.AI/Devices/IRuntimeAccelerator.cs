using System.Text.Json.Serialization;

namespace IntoChat.Sdk.AI.Devices;

/// <summary>
/// Health status returned by a pluggable local inference runtime or hardware accelerator probe.
/// </summary>
public readonly record struct RuntimeHealth(bool IsHealthy, string Summary)
{
    public static RuntimeHealth Ready(string summary) => new(true, summary);
    public static RuntimeHealth Unavailable(string summary) => new(false, summary);
}

/// <summary>
/// Pure, MEAI-free SPI for pluggable platform accelerators (such as Windows Copilot+ NPU
/// <c>FoundryLocal</c> and Apple Silicon <c>AppleMlx</c>) registered via <c>ISoftware</c>.
/// Concrete MEAI <c>IChatClient</c> factories are registered in DI under keyed service key
/// <see cref="RuntimeId.Value"/> so <c>sdk/IntoChat.Sdk.AI</c> remains 100% free of MEAI types.
/// </summary>
public interface IRuntimeAccelerator
{
    RuntimeId RuntimeId { get; }

    string DisplayName { get; }

    string EndpointOrPath { get; }

    int GetEffectivePriority(HardwareCapabilityProfile hardware);

    ValueTask<RuntimeHealth> ProbeAsync(CancellationToken ct = default);

    bool Supports(ModelId modelId, ModelAbilities required);
}

/// <summary>
/// Zone C community plugin isolation descriptor (e.g., GPL-3.0 out-of-process STT/TTS plugins
/// such as <c>TinyASR</c>). Zone C plugins execute strictly as separate OS processes over
/// loopback HTTP or stdio NDJSON IPC and require explicit user license consent prior to install.
/// </summary>
public sealed record ZoneCCommunityPluginDescriptor(
    string PluginId,
    string DisplayName,
    string LicenseSpdx,
    string IpcMode,
    string LicenseNotice)
{
    [JsonIgnore]
    public bool IsOutOfProcessOnly => true;

    public static bool IsValidIpcMode(string? ipcMode)
        => string.Equals(ipcMode, "loopback-http", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ipcMode, "stdio-ndjson", StringComparison.OrdinalIgnoreCase);
}
