namespace IntoChat.OS.Host.OciEngine;

public enum OciEnginePosture
{
    MacOsLimaMobyKata = 0,
    WindowsWsl2MobyKata = 1,
    SovereignBareMetalKvmMobyKata = 2,
}

public sealed record OciEngineStatus(
    OciEnginePosture Posture,
    bool Running,
    string DockerSocketUri,
    string IsolationRuntime,
    int ActiveContainers,
    string? Details = null);

public interface IOciEngineSupervisor
{
    OciEnginePosture Posture { get; }

    ValueTask<OciEngineStatus> ProbeStatusAsync(CancellationToken ct = default);

    ValueTask<OciEngineStatus> EnsureStartedAsync(CancellationToken ct = default);

    ValueTask StopIfIdleAsync(CancellationToken ct = default);
}
