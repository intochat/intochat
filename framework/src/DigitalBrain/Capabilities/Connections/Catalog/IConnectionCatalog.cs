namespace DigitalBrain.Capabilities.Connections.Catalog;

using DigitalBrain.Brains;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;

[NeuronAlias("integrations.catalog"), DefaultNeuronType(TypeName), DefaultNeuronKey("main")]
public interface IConnectionCatalog
{
    public const string TypeName = "integrations.accounts";

    public static NeuronId Id(string brainId) => new(new BrainId(brainId), TypeName, "main");

    public static string Key(string brainId) => $"{brainId}/main";

    Task Subscribed();

    Task<ConnectionCatalog> Read();

    Task<ConnectionsView> Project();
}
