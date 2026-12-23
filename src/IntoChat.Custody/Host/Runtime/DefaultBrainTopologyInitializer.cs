using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.Chat;
using IntoChat.Host.Client;
using IntoChat.Invocation;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Host.Runtime;

public sealed class DefaultBrainTopologyInitializer(
    OsNeuronTypeCatalog catalog,
    IServiceProvider services)
{
    private readonly ConcurrentDictionary<BrainId, byte> _wiredOrleansBrains = new();

    static DefaultBrainTopologyInitializer()
    {
        RuntimeProtocol.Register(ChatJsonContext.Default);
    }

    public async ValueTask<IBrain> OpenAndWireOrleansBrainAsync(
        OrleansBrainFactory factory,
        BrainId brainId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(factory);
        var brain = await factory.OpenBrainAsync(brainId, options: null, ct);
        await EnsureOrleansWiredAsync(brain, ct);
        return new OrleansBrainContractAdapter(brain, services.GetRequiredService<INeuronProxies>());
    }

    public async ValueTask EnsureOrleansWiredAsync(IBrain brain, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(brain);
        if (_wiredOrleansBrains.ContainsKey(brain.Id)) { return; }

        var shelfId = ChatDefaults.ShelfId(brain.Id);
        if (catalog.ResolveClass(ChatDefaults.ShelfNeuronType) is { } shelfClrType)
        {
            var existing = await brain.GetSynapsesAsync(ct);
            var expected = ChatDefaults.SystemSynapses(brain.Id);
            if (!HasAllSystemSynapses(existing, expected))
            {
                var hosted = catalog.CreateHostedNeuron(services, shelfId, shelfClrType);
                await brain.MountAsync(hosted, ct);
                for (var i = 0; i < expected.Length; i++)
                {
                    await brain.ConnectAsync(expected[i], ct);
                }
            }
        }

        _wiredOrleansBrains.TryAdd(brain.Id, 0);
    }

    public void EnsureInMemoryWired(Brain engineBrain, InMemoryNeuronRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(engineBrain);
        ArgumentNullException.ThrowIfNull(runtime);

        var shelfId = ChatDefaults.ShelfId(engineBrain.Id);
        if (catalog.ResolveClass(ChatDefaults.ShelfNeuronType) is not { } shelfClrType)
        {
            return;
        }

        if (!runtime.TryGetMountedNeuron(shelfId, out _))
        {
            var hosted = catalog.CreateHostedNeuron(services, shelfId, shelfClrType);
            engineBrain.MountAsync(hosted, CancellationToken.None).AsTask().GetAwaiter().GetResult();
        }
        else
        {
            engineBrain.RestoreNeuron(shelfId);
        }

        var synapses = ChatDefaults.SystemSynapses(engineBrain.Id);
        for (var i = 0; i < synapses.Length; i++)
        {
            engineBrain.ConnectAsync(synapses[i], CancellationToken.None).AsTask().GetAwaiter().GetResult();
        }
    }

    private static bool HasAllSystemSynapses(IReadOnlyList<ISynapse> existing, ISynapse[] expected)
    {
        if (existing.Count < expected.Length) { return false; }
        var ids = new HashSet<SynapseId>(existing.Select(static s => s.Id));
        for (var i = 0; i < expected.Length; i++)
        {
            if (!ids.Contains(expected[i].Id)) { return false; }
        }
        return true;
    }
}
