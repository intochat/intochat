namespace IntoChat.OS.Kernel.Mcp.Tools;

public sealed record DevContainerSlotResult(
    string SlotId,
    string ProjectKey,
    string Holder,
    string State,
    string WorkspacePath,
    int? MappedLoopbackPort,
    string[]? AllowedEgressHosts,
    DateTimeOffset? AcquiredAt);

public sealed record DevContainerStatusResult(
    bool Connected,
    bool Paused,
    long PoolRamLimitBytes,
    long LiveRamUsedBytes,
    double? PoolCpuLimitCores,
    int ActiveSlots,
    int ParkedSlots,
    int QueuedExecCount,
    DevContainerSlotResult[] Slots);

public sealed record DevContainerExecResult(
    string SlotId,
    bool Ok,
    int ExitCode,
    string Stdout,
    string Stderr);

public sealed record DevContainerFsResult(
    string Target,
    string? Path,
    string? Content,
    string? Sha256,
    string[]? Matches,
    string? Diff,
    long SizeBytes,
    bool Truncated);

public sealed record DevContainerReleaseResult(
    string SlotId,
    string Holder,
    bool Released);
