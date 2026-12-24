using System.Runtime.CompilerServices;
using System.Text;
using DigitalBrain.Engine;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Software.IntoChat.Marketplace;

[Signal("marketplace.install")]
public sealed record MarketplaceInstallRequested(SoftwareId PackageId, string Version) : Signal;

[Signal("marketplace.installed")]
public sealed record MarketplacePackageInstalled(SoftwareId PackageId, string Version, int TotalInstalled) : Signal;

[SoftwarePackage("intochat", "marketplace", "1.0.0")]
public sealed class MarketplacePackage : ISoftware
{
    public static readonly SoftwareId PackageId = new("intochat", "marketplace");

    public static SoftwareDescriptor Descriptor => new(PackageId, "1.0.0")
    {
        Title = "IntoChat Marketplace",
        Description = "Unified catalog for Apps, Knowledge Packs, and Skills backed by GitHub and local software sources.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        Hosting = new SoftwareHosting(
            ResourceName: "marketplace",
            OptionsSection: "IntoChatOS:Modules:marketplace:Options"),
    };

    public static void Mount(ISoftwareContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var target = new NeuronId(context.BrainId, "marketplace.catalog", "main");
        _ = context
            .Neuron((brainId, sp) => new MarketplaceCatalogNeuron(new NeuronId(brainId, "marketplace.catalog", "main"), sp.GetService<ISoftwareStateProvider>()))
            .Synapse(WeightedSynapse.Pin<MarketplaceInstallRequested>(new SynapseId("marketplace.install"), NeuronTarget.All, target));
    }

    private sealed class MarketplaceCatalogNeuron(NeuronId id, ISoftwareStateProvider? store) : INeuron
    {
        private readonly Dictionary<string, string> _installed = new(StringComparer.OrdinalIgnoreCase);

        public NeuronId Id { get; } = id;

        public async IAsyncEnumerable<Signal> ProcessAsync(
            ReadOnlyMemory<Signal> signals,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            for (var i = 0; i < signals.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                if (signals.Span[i] is not MarketplaceInstallRequested req) { continue; }
                _installed[req.PackageId.FullName] = req.Version;
                if (store is not null)
                {
                    await store.WriteAsync(PackageId, $"installed/{req.PackageId.FullName}", Encoding.UTF8.GetBytes(req.Version), ct);
                }

                yield return new MarketplacePackageInstalled(req.PackageId, req.Version, _installed.Count);
            }
        }
    }
}
