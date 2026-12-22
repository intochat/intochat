using IntoChat.OS.Capabilities.Connections.Integrations;

namespace IntoChat.OS.Host.Http.Surface;

public interface INeuronContractSearch
{
    Task<IReadOnlyList<NeuronType>> Capabilities(CancellationToken ct);
    Task<IReadOnlyList<NeuronTypeHit>> Search(string query, IReadOnlyList<NeuronType> entries, int take = 10, CancellationToken ct = default);
}
