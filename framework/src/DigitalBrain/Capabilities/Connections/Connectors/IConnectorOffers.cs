namespace DigitalBrain.Capabilities.Connections.Connectors;

using DigitalBrain.Brains;
using DigitalBrain.Contracts;
using DigitalBrain.Rules;

public interface IConnectorOffers
{
    IReadOnlyList<ConnectorDefinition> Declared { get; }

    IReadOnlyList<ConnectorDefinition> Offered { get; }

    IReadOnlyList<CapabilityId> ProvidesOf(string connectorId);
}

public sealed class DefaultConnectorOffers : IConnectorOffers
{
    private readonly IReadOnlyList<ConnectorDefinition> _connectors;
    private readonly ConnectionNeuronTypes? _neuronTypes;

    public DefaultConnectorOffers(
        IReadOnlyList<ConnectorDefinition>? connectors = null,
        ConnectionNeuronTypes? neuronTypes = null)
    {
        _connectors = connectors ?? [];
        _neuronTypes = neuronTypes;
    }

    public IReadOnlyList<ConnectorDefinition> Declared => _connectors;

    public IReadOnlyList<ConnectorDefinition> Offered
        => _neuronTypes is null
            ? _connectors
            : [.. _connectors.Where(c => _neuronTypes.Types.Contains(c.Id))];

    public IReadOnlyList<CapabilityId> ProvidesOf(string connectorId)
        => _neuronTypes?.ProvidesOf(connectorId) ?? [];
}

public sealed record IntegrationIsAvailable(string Kind, bool Available) : Rule("identity.integration-available")
{
    public override bool Broken => !Available;

    public override string Message => $"Connector '{Kind}' is not available on this host.";
}
