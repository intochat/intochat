using System.Text.Json;
using DigitalBrain.Access;
using IntoChat.OS;
using Orleans.Runtime;

namespace IntoChat.OS.Modules.Apps;

// Only the app neuron a listing names may write it or take it down: Upsert is checked against the listing in the call,
// Remove against the listing the marketplace holds. A features owner name is never anyone's to publish under.
internal sealed class MarketplaceWriteGuard(FeatureCatalog catalog, IServiceProvider services) : IIncomingGrainCallFilter
{
    public async Task Invoke(IIncomingGrainCallContext context)
    {
        // The marketplace is a plain neuron (06-08): its calls arrive on the runtime's host grain as one RuntimeInvocation.
        if (context.Grain is DigitalBrain.Runtime.Orleans.Hosting.INeuronHost
            && context.Request.GetArgumentCount() > 0 && context.Request.GetArgument(0) is DigitalBrain.Invocation.RuntimeInvocation call
            && DigitalBrain.NeuronId.TryParse(call.Key, out var target) && target.Type == MarketplaceType)
        {
            var json = DigitalBrain.Invocation.RuntimeProtocol.Json;
            if (call.Method == nameof(IMarketplace.Upsert))
            {
                var listed = call.Arguments.Length > 0 ? call.Arguments[0].Deserialize<MarketplaceListing>(json) : null;
                if (listed is not null && await catalog.IsOwner(listed.Publisher))
                { throw new UnauthorizedAccessException($"{listed.Publisher} owns the shipped catalog's apps; no one publishes under it."); }
                Require(context, listed is null ? "" : MarketplaceNeuron.OwnerKey(listed) ?? "");
            }
            else if (call.Method == nameof(IMarketplace.Remove)
                && call.Arguments.Length > 1
                && call.Arguments[0].Deserialize<string>(json) is { Length: > 0 } publisher
                && call.Arguments[1].Deserialize<string>(json) is { Length: > 0 } name
                && await Stored(target, publisher, name) is { } held)
            {
                // Nothing held under that name leaves nothing to take down; the neuron answers that call itself.
                Require(context, MarketplaceNeuron.OwnerKey(held) ?? "");
            }
            else if (call.Method == nameof(IMarketplace.UpsertExperience))
            {
                var bundle = call.Arguments.Length > 0 ? call.Arguments[0].Deserialize<ExperienceBundle>(json) : null;
                if (bundle?.Manifest is { } manifest
                    && !IsKernelOrModule()
                    && (await IsReservedPublisherAsync(manifest.Publisher)
                        || (manifest.ExperienceId.Trim().IndexOf('/') is > 0 and var slash
                            && await IsReservedPublisherAsync(manifest.ExperienceId.Trim()[..slash]))))
                {
                    throw new UnauthorizedAccessException($"{manifest.Publisher} owns shipped platform Experiences; only the kernel or module may publish under it.");
                }
            }
            else if (call.Method == nameof(IMarketplace.RemoveExperience)
                && call.Arguments.Length > 0
                && call.Arguments[0].Deserialize<string>(json) is { Length: > 0 } experienceId
                && !IsKernelOrModule())
            {
                var normalizedId = experienceId.Trim();
                var reservedPrefix = normalizedId.IndexOf('/') is > 0 and var slash
                    && await IsReservedPublisherAsync(normalizedId[..slash]);
                if (reservedPrefix
                    || (await StoredExperience(target, normalizedId) is { Manifest.Publisher: var storedPublisher }
                        && await IsReservedPublisherAsync(storedPublisher)))
                {
                    throw new UnauthorizedAccessException($"Only the kernel or module may remove Experiences owned by a reserved publisher.");
                }
            }
        }
        await context.Invoke();
    }

    private const string MarketplaceType = "apps.marketplace";

    private bool IsKernelOrModule()
        => (services.GetService(typeof(ICallerAmbient)) as ICallerAmbient)?.Current?.Actor is Actor.Kernel or Actor.Module;

    private async Task<bool> IsReservedPublisherAsync(string? publisher)
    {
        if (string.IsNullOrWhiteSpace(publisher))
        {
            return false;
        }

        var normalized = publisher.Trim().TrimStart('@');
        return string.Equals(normalized, "into-chat", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, ShippedApps.Publisher, StringComparison.OrdinalIgnoreCase)
            || await catalog.IsOwner(publisher)
            || await catalog.IsOwner(normalized);
    }

    // The listing as the marketplace holds it, read as the marketplace's own module: Read interleaves, so the turn this
    // filter guards does not wait on itself.
    private async Task<MarketplaceListing?> Stored(DigitalBrain.NeuronId marketplace, string publisher, string name)
    {
        var edge = services.GetService(typeof(EdgeAuthority)) as EdgeAuthority;
        using (edge?.Enter(edge.Module(MarketplaceType, marketplace.Brain)))
        {
            return await DigitalBrain.Runtime.Orleans.Hosting.SiloNeurons.Get<IMarketplace>(services, marketplace).Read(publisher, name);
        }
    }

    private async Task<ExperienceBundle?> StoredExperience(DigitalBrain.NeuronId marketplace, string experienceId)
    {
        var edge = services.GetService(typeof(EdgeAuthority)) as EdgeAuthority;
        using (edge?.Enter(edge.Module(MarketplaceType, marketplace.Brain)))
        {
            if (services.GetService(typeof(DigitalBrain.Neurons.INeuronProxies)) is DigitalBrain.Neurons.INeuronProxies proxies)
            {
                return await proxies.Get<IMarketplace>(marketplace).ReadExperience(experienceId);
            }

            if (services.GetService(typeof(Orleans.IGrainFactory)) is not null)
            {
                return await DigitalBrain.Runtime.Orleans.Hosting.SiloNeurons.Get<IMarketplace>(services, marketplace).ReadExperience(experienceId);
            }

            return null;
        }
    }

    // The calling grain is read from the message, and a cluster client writes its own sender id there: only a call this
    // silo process sent (SiloOrigin) names a grain that really made it.
    private static void Require(IIncomingGrainCallContext context, string? owner)
    {
        if (owner is not null
            && (!DigitalBrain.Runtime.Orleans.Access.SiloOrigin.IsCurrent
                || SourceOf(context.SourceId) is not { } source || source.Type != IntoChat.OS.Host.Primitives.AppGrainType.Name || source.Key != owner))
        { throw new UnauthorizedAccessException("Only the app that owns a Marketplace listing may change it."); }
    }

    // The calling grain's type and os key, read from the ids Orleans sets on the message (never from the call's body). The app is a
    // plain neuron (06-08): its call leaves from its runtime host grain, keyed by its neuron id "brain/type/key".
    private static (string Type, string Key)? SourceOf(GrainId? source)
    {
        if (source is not { } id) { return null; }
        var type = id.Type.ToString()!;
        var key = id.Key.ToString()!;
        if (type.StartsWith("neuron.host", StringComparison.Ordinal))
        {
            return DigitalBrain.NeuronId.TryParse(key, out var neuron) ? (neuron.Type, neuron.FullKey()) : null;
        }
        return (type, key);
    }
}
