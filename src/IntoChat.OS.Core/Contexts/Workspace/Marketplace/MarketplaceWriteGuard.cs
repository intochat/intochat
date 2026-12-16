using DigitalBrain.Access;
using IntoChat.OS;
using Orleans;

namespace IntoChat.OS.Modules.Apps;

// Only the app neuron a listing names may write it or take it down: Upsert is checked against the listing in the call,
// Remove against the listing the marketplace holds. A features owner name is never anyone's to publish under.
internal sealed class MarketplaceWriteGuard(FeatureCatalog catalog, IServiceProvider services) : IIncomingGrainCallFilter
{
    public async Task Invoke(IIncomingGrainCallContext context)
    {
        if (context.Grain is IMarketplace marketplace)
        {
            var method = context.InterfaceMethod.Name;
            if (method == nameof(IMarketplace.Upsert))
            {
                var listed = context.Request.GetArgumentCount() > 0 ? context.Request.GetArgument(0) as MarketplaceListing : null;
                if (listed is not null && await catalog.IsOwner(listed.Publisher))
                { throw new UnauthorizedAccessException($"{listed.Publisher} owns the shipped catalog's apps; no one publishes under it."); }
                Require(context, listed is null ? "" : MarketplaceGrain.OwnerKey(listed) ?? "");
            }
            else if (method == nameof(IMarketplace.Remove)
                && context.Request.GetArgumentCount() > 1
                && context.Request.GetArgument(0) is string { Length: > 0 } publisher
                && context.Request.GetArgument(1) is string { Length: > 0 } name
                && await marketplace.Read(publisher, name) is { } held)
            {
                // Nothing held under that name leaves nothing to take down; the grain answers that call itself.
                Require(context, MarketplaceGrain.OwnerKey(held) ?? "");
            }
            else if (method == nameof(IMarketplace.UpsertExperience))
            {
                var bundle = context.Request.GetArgumentCount() > 0 ? context.Request.GetArgument(0) as ExperienceBundle : null;
                if (bundle?.Manifest is { } manifest
                    && !IsKernelOrModule()
                    && (await IsReservedPublisherAsync(manifest.Publisher)
                        || (manifest.ExperienceId.Trim().IndexOf('/') is > 0 and var slash
                            && await IsReservedPublisherAsync(manifest.ExperienceId.Trim()[..slash]))))
                {
                    throw new UnauthorizedAccessException($"{manifest.Publisher} owns shipped platform Experiences; only the kernel or module may publish under it.");
                }
            }
            else if (method == nameof(IMarketplace.RemoveExperience)
                && context.Request.GetArgumentCount() > 0
                && context.Request.GetArgument(0) is string { Length: > 0 } experienceId
                && !IsKernelOrModule())
            {
                var normalizedId = experienceId.Trim();
                var reservedPrefix = normalizedId.IndexOf('/') is > 0 and var slash
                    && await IsReservedPublisherAsync(normalizedId[..slash]);
                if (reservedPrefix
                    || (await marketplace.ReadExperience(normalizedId) is { Manifest.Publisher: var storedPublisher }
                        && await IsReservedPublisherAsync(storedPublisher)))
                {
                    throw new UnauthorizedAccessException($"Only the kernel or module may remove Experiences owned by a reserved publisher.");
                }
            }
            else if (method == nameof(IMarketplace.UpsertSkill))
            {
                var bundle = context.Request.GetArgumentCount() > 0 ? context.Request.GetArgument(0) as SkillBundle : null;
                if (bundle?.Manifest is { } manifest
                    && !IsKernelOrModule()
                    && (await IsReservedPublisherAsync(manifest.Publisher)
                        || string.Equals(manifest.Publisher.Trim().TrimStart('@'), "intochat", StringComparison.OrdinalIgnoreCase)
                        || (manifest.SkillId.Trim().IndexOf('/') is > 0 and var slash
                            && (await IsReservedPublisherAsync(manifest.SkillId.Trim()[..slash])
                                || string.Equals(manifest.SkillId.Trim()[..slash], "intochat", StringComparison.OrdinalIgnoreCase)))))
                {
                    throw new UnauthorizedAccessException($"{manifest.Publisher} owns shipped platform Skills; only the kernel or module may publish under it.");
                }
            }
        }
        await context.Invoke();
    }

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
            || string.Equals(normalized, "intochat", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, ShippedApps.Publisher, StringComparison.OrdinalIgnoreCase)
            || await catalog.IsOwner(publisher)
            || await catalog.IsOwner(normalized);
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
