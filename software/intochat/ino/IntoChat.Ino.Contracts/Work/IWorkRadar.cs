using IntoChat.Contracts;
using IntoChat.Signals;

namespace IntoChat.Modules.AI;

[NeuronAlias("ino.work-radar"), DefaultNeuronType("ino.work-radar"), DefaultNeuronKey(DefaultKey)]
public interface IWorkRadar
{
    const string DefaultKey = "default";

    Task<WorkUpdated?> ProvideInput(string workId, string action, string? input = null, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly]
    Task<WorkUpdated?> Get(string workId, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly]
    Task<WorkUpdated[]> List(bool includeRecentTerminal = false, string? owner = null, CancellationToken ct = default);
}
