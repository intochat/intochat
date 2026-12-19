using DigitalBrain.Capabilities.Connections.Integrations;

namespace DigitalBrain.Runtime.Http.Surface;

public interface INeuronContractSearch
{
    Task<IReadOnlyList<NeuronType>> Capabilities(CancellationToken ct);
    Task<IReadOnlyList<NeuronTypeHit>> Search(string query, IReadOnlyList<NeuronType> entries, int take = 10, CancellationToken ct = default);
}
