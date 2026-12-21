namespace IntoChat.OS.Host.Execution;

public sealed record DetectedCliTool(string Name, string ExecutablePath);

public sealed record ToolEnvironmentSnapshot(
    string OsDescription,
    string Architecture,
    string PreferredShell,
    string[] ConsentedRoots,
    DetectedCliTool[] DetectedTools,
    DateTimeOffset ProbedAt);

public interface IToolEnvironmentProbe
{
    Task<ToolEnvironmentSnapshot> ProbeAsync(string brainId, CancellationToken cancellationToken = default);

    void InvalidateCache(string? brainId = null);
}
