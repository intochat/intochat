using Orleans.Concurrency;

namespace Hanzhad.Software.DevTools.Contracts;

public sealed class DevToolsOptions
{
    public string CiRunnersEndpoint { get; set; } = "http://localhost:8090/";
    public int InitialWarmSlots { get; set; } = 1;
}

public enum DevContainerBackend
{
    OsNativeWorktree = 0,
    OciContainer = 1,
}

[GenerateSerializer, Immutable, Alias("devtools.devcontainer.lease")]
public sealed record DevContainerLease(
    [property: Id(0)] string SlotId,
    [property: Id(1)] string WorkspaceRoot,
    [property: Id(2)] string? Branch,
    [property: Id(3)] DevContainerBackend Backend);

[GenerateSerializer, Immutable, Alias("devtools.devcontainer.exec-result")]
public sealed record DevContainerExecResult(
    [property: Id(0)] int ExitCode,
    [property: Id(1)] string Stdout,
    [property: Id(2)] string Stderr);

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface IDevContainerPool : INeuron
{
    const string TypeName = "devtools.devcontainer-pool";

    Task<DevContainerLease> AcquireWarmSlotAsync(string workspaceRoot, string? branch = null, CancellationToken ct = default);

    Task<DevContainerExecResult> ExecAsync(string slotId, string[] command, string? workdir = null, CancellationToken ct = default);

    Task ReleaseSlotAsync(string slotId, CancellationToken ct = default);

    [ReadOnly]
    Task<DevContainerLease?> CurrentLeaseAsync(string slotId, CancellationToken ct = default);
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface ICiRunnerPool : INeuron
{
    const string TypeName = "devtools.ci-runner-pool";

    Task<string> TriggerRunAsync(string workflow, string branch, CancellationToken ct = default);
}
