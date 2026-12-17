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

/// <summary>
/// Supervises strictly ONE shared open-source Moby <c>dockerd</c> + <c>containerd</c> (<c>kata</c>/<c>sysbox</c>)
/// engine on-demand across <c>agent-devcontainers-orchestrator</c>, <c>self-hosted-ci-runners</c>, and <c>Sculta</c>.
/// Guarantees 0 containers and 0 VMs on normal daily OS boot.
/// </summary>
public interface IOciEngineSupervisor
{
    OciEnginePosture Posture { get; }

    ValueTask<OciEngineStatus> ProbeStatusAsync(CancellationToken ct = default);

    ValueTask<OciEngineStatus> EnsureStartedAsync(CancellationToken ct = default);

    ValueTask StopIfIdleAsync(CancellationToken ct = default);
}
