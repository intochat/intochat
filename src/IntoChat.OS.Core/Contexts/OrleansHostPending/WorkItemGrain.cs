using Orleans;
using Orleans.Journaling;

namespace IntoChat.OS.Modules.AI.Memory;

[GrainType("ai.work.item")]
internal sealed class WorkItemGrain(IDurableStateManager stateManager) : DurableGrain, IWorkItemGrain
{
    private readonly IDurableValue<byte[]?> _snapshot = stateManager.GetOrAddValue<byte[]?>("snapshot");

    public Task<byte[]?> InspectAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(_snapshot.Value);
    }
}
