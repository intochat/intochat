using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;

namespace Hanzhad.DevTools;

[GenerateSerializer, Immutable]
public sealed record DevContainerLease(
    [property: Id(0)] string SlotId,
    [property: Id(1)] string Workspace,
    [property: Id(2)] string? Branch,
    [property: Id(3)] DateTimeOffset AcquiredAt);

[GenerateSerializer, Immutable]
public sealed record DevContainerExecResult(
    [property: Id(0)] int ExitCode,
    [property: Id(1)] string Stdout,
    [property: Id(2)] string Stderr);

[GenerateSerializer, Immutable]
public sealed record DevContainerSlotAcquired(
    [property: Id(0)] string SlotId,
    [property: Id(1)] string Workspace) : Signal;

[GenerateSerializer, Immutable]
public sealed record DevContainerSlotReleased(
    [property: Id(0)] string SlotId) : Signal;

[GenerateSerializer]
public sealed class DevContainerState
{
    [Id(0)]
    public DevContainerLease? ActiveLease { get; set; }
}

public interface IDevContainer : INeuron
{
    Task<DevContainerLease> AcquireSlot(string workspace, string? branch = null, CancellationToken ct = default);
    Task<DevContainerExecResult> Exec(IReadOnlyList<string> command, string? workdir = null, CancellationToken ct = default);
    Task ReleaseSlot(CancellationToken ct = default);

    [ReadOnly]
    Task<DevContainerLease?> CurrentLease();
}

public interface IDevContainerOrchestratorClient
{
    Task<string> AcquireWarmSlotAsync(string workspace, string? branch, CancellationToken ct);
    Task<DevContainerExecResult> ExecAsync(string slotId, IReadOnlyList<string> command, string? workdir, CancellationToken ct);
    Task ReleaseSlotAsync(string slotId, CancellationToken ct);
}

[GrainType("devcontainer")]
public sealed class DevContainer(
    [PersistentState("state", BrainStorage.Store)] IPersistentState<DevContainerState> state,
    [PersistentState("synapses", BrainStorage.Store)] IPersistentState<SynapseTable> synapses,
    IDevContainerOrchestratorClient? orchestrator = null) : Neuron<DevContainerState>(state, synapses), IDevContainer
{
    public async Task<DevContainerLease> AcquireSlot(string workspace, string? branch = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspace);
        if (State.ActiveLease is { } existing && string.Equals(existing.Workspace, workspace, StringComparison.Ordinal))
        {
            return existing;
        }

        var slotId = orchestrator is not null
            ? await orchestrator.AcquireWarmSlotAsync(workspace, branch, ct)
            : $"slot-{Id.Key}";

        var lease = new DevContainerLease(slotId, workspace, branch, Clock.GetUtcNow());
        await Save(new DevContainerState { ActiveLease = lease }, new DevContainerSlotAcquired(slotId, workspace));
        return lease;
    }

    public async Task<DevContainerExecResult> Exec(IReadOnlyList<string> command, string? workdir = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (State.ActiveLease is not { } lease)
        {
            throw new InvalidOperationException($"DevContainer '{Id}' has no active slot lease.");
        }

        if (orchestrator is null)
        {
            throw new InvalidOperationException("No IDevContainerOrchestratorClient is configured.");
        }

        return await orchestrator.ExecAsync(lease.SlotId, command, workdir, ct);
    }

    public async Task ReleaseSlot(CancellationToken ct = default)
    {
        if (State.ActiveLease is not { } lease) { return; }
        if (orchestrator is not null)
        {
            await orchestrator.ReleaseSlotAsync(lease.SlotId, ct);
        }

        await Save(new DevContainerState { ActiveLease = null }, new DevContainerSlotReleased(lease.SlotId));
    }

    public Task<DevContainerLease?> CurrentLease() => Task.FromResult(State.ActiveLease);
}
