using DigitalBrain.Kernel;
using DigitalBrain.Capabilities;

namespace DigitalBrain.Capabilities.Connections.Integrations;

public sealed record IntegrationCapability(string IntegrationId, string Kind, string Id, string Display);

public interface ICapabilities
{
    Task<IntegrationCapability[]> List(string? kind = null, CancellationToken ct = default);
}

public interface ICapabilitySource
{
    Task<IntegrationCapability[]> Derive(CancellationToken ct);
}

public interface IRuntimeCapabilitySource
{
    Task<IReadOnlyList<NeuronType>> Read(string brainId, CancellationToken ct);
}

public sealed record NeuronType(
    string Id,
    string ModuleId,
    string Name,
    string Description,
    IReadOnlyList<string> Methods,
    string Contract = "",
    string? Key = null,
    string? Tool = null)
{
    public static NeuronType From(BrainType entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var name = entry.Name[(entry.Name.LastIndexOf('.') + 1)..];
        return new(entry.Alias, entry.Origin, name.StartsWith('I') ? name[1..] : name, entry.Description, entry.Shape, entry.Name);
    }
}

public sealed record NeuronTypeHit(NeuronType Type, double Score);
