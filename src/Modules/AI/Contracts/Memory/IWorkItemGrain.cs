using Orleans;

namespace IntoChat.OS.Modules.AI.Memory;

[Alias("ai.work.item-grain")]
public interface IWorkItemGrain : IGrainWithStringKey
{
    Task<byte[]?> InspectAsync(CancellationToken ct = default);
}
