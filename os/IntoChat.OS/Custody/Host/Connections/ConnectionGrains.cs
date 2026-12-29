using IntoChat.Capabilities.Connections;
using IntoChat.Host.Orleans;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Orleans;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Host.Connections;

public static class ConnectionGrains
{
    public static DigitalBrain.NeuronId IdFor(string key)
    {
        var (brain, connector, _) = ConnectionKeys.Parse(key);
        return new DigitalBrain.NeuronId(new DigitalBrain.BrainId(brain), connector, key[(brain.Length + 1)..]);
    }

    public static IConnection GetConnection(this IServiceProvider plain, string key) => Get<IConnection>(plain, key);

    public static IConnectionInbound GetConnectionInbound(this IServiceProvider plain, string key) => Get<IConnectionInbound>(plain, key);

    public static T Get<T>(this IServiceProvider plain, string key) where T : class
    {
        ArgumentNullException.ThrowIfNull(plain);
        return SiloNeurons.Get<T>(plain, IdFor(key));
    }

    public static T GetNeuron<T>(this IServiceProvider plain, IServiceProvider services, string key) where T : class
    {
        ArgumentNullException.ThrowIfNull(plain);
        ArgumentNullException.ThrowIfNull(services);
        if (!ConnectionKeys.Is(key)) { return SiloNeurons.Get<T>(plain, key); }
        string connector;
        try { connector = ConnectionKeys.Parse(key).ConnectorId; }
        catch (ArgumentException) { return SiloNeurons.Get<T>(plain, key); }
        if (!IsConnector(services, connector))
        { throw new ArgumentException($"No connection neuron serves connector '{connector}'.", nameof(key)); }
        return SiloNeurons.Get<T>(plain, IdFor(key));
    }

    public static bool IsConnector(IServiceProvider services, string connector)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.GetService<IReadOnlyList<ConnectorDefinition>>()?.Any(definition => definition.Id == connector) != true) { return false; }
        return services.GetService<ConnectionNeuronTypes>() is not { } hosted || hosted.Types.Contains(connector);
    }
}
