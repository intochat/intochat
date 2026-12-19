using DigitalBrain.Access;
using Orleans;

namespace IntoChat.OS.Modules.Apps;

internal sealed class MarketplaceWriteGuard(FeatureCatalog catalog, IServiceProvider services) : IIncomingGrainCallFilter
{
    public async Task Invoke(IIncomingGrainCallContext context)
    {
        if (context.Grain is IMarketplace marketplace)
        {
            await GuardMarketplaceCallAsync(context, marketplace).ConfigureAwait(true);
        }
        await context.Invoke().ConfigureAwait(true);
    }

    private async Task GuardMarketplaceCallAsync(IIncomingGrainCallContext context, IMarketplace marketplace)
    {
        var method = context.InterfaceMethod.Name;
        if (method == nameof(IMarketplace.Upsert))
        {
            var listed = context.Request.GetArgumentCount() > 0 ? context.Request.GetArgument(0) as MarketplaceListing : null;
            if (listed is not null && await catalog.IsOwner(listed.Publisher).ConfigureAwait(true))
            { throw new UnauthorizedAccessException($"{listed.Publisher} owns the shipped catalog's apps; no one publishes under it."); }
            Require(context, listed is null ? "" : MarketplaceGrain.OwnerKey(listed) ?? "");
        }
        else if (method == nameof(IMarketplace.Remove) && context.Request.GetArgumentCount() > 1
            && context.Request.GetArgument(0) is string { Length: > 0 } pub && context.Request.GetArgument(1) is string { Length: > 0 } name
            && await marketplace.Read(pub, name).ConfigureAwait(true) is { } held)
        {
            Require(context, MarketplaceGrain.OwnerKey(held) ?? "");
        }
        else if (!IsKernelOrModule())
        {
            await GuardExperienceOrSkillAsync(context, marketplace, method).ConfigureAwait(true);
        }
    }

    private async Task GuardExperienceOrSkillAsync(IIncomingGrainCallContext context, IMarketplace marketplace, string method)
    {
        if (method == nameof(IMarketplace.UpsertExperience) && context.Request.GetArgumentCount() > 0
            && context.Request.GetArgument(0) is ExperienceBundle { Manifest: { } expManifest })
        {
            if (await IsReservedPublisherAsync(expManifest.Publisher).ConfigureAwait(true)
                || (expManifest.ExperienceId.Trim().IndexOf('/') is > 0 and var s && await IsReservedPublisherAsync(expManifest.ExperienceId.Trim()[..s]).ConfigureAwait(true)))
            { throw new UnauthorizedAccessException($"{expManifest.Publisher} owns shipped platform Experiences; only the kernel or module may publish under it."); }
        }
        else if (method == nameof(IMarketplace.RemoveExperience) && context.Request.GetArgumentCount() > 0
            && context.Request.GetArgument(0) is string { Length: > 0 } expId)
        {
            var norm = expId.Trim();
            if ((norm.IndexOf('/') is > 0 and var s && await IsReservedPublisherAsync(norm[..s]).ConfigureAwait(true))
                || (await marketplace.ReadExperience(norm).ConfigureAwait(true) is { Manifest.Publisher: var p } && await IsReservedPublisherAsync(p).ConfigureAwait(true)))
            { throw new UnauthorizedAccessException("Only the kernel or module may remove Experiences owned by a reserved publisher."); }
        }
        else if (method == nameof(IMarketplace.UpsertSkill) && context.Request.GetArgumentCount() > 0
            && context.Request.GetArgument(0) is SkillBundle { Manifest: { } sm })
        {
            if (await IsReservedSkillPublisherAsync(sm.Publisher).ConfigureAwait(true)
                || (sm.SkillId.Trim().IndexOf('/') is > 0 and var s && await IsReservedSkillPublisherAsync(sm.SkillId.Trim()[..s]).ConfigureAwait(true)))
            { throw new UnauthorizedAccessException($"{sm.Publisher} owns shipped platform Skills; only the kernel or module may publish under it."); }
        }
    }

    private bool IsKernelOrModule()
        => (services.GetService(typeof(ICallerAmbient)) as ICallerAmbient)?.Current?.Actor is Actor.Kernel or Actor.Module;

    private async Task<bool> IsReservedSkillPublisherAsync(string? publisher)
        => !string.IsNullOrWhiteSpace(publisher)
           && (string.Equals(publisher.Trim().TrimStart('@'), "intochat", StringComparison.OrdinalIgnoreCase)
               || await IsReservedPublisherAsync(publisher).ConfigureAwait(true));

    private async Task<bool> IsReservedPublisherAsync(string? publisher)
    {
        if (string.IsNullOrWhiteSpace(publisher)) { return false; }
        var normalized = publisher.Trim().TrimStart('@');
        return string.Equals(normalized, "into-chat", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "intochat", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, ShippedApps.Publisher, StringComparison.OrdinalIgnoreCase)
            || await catalog.IsOwner(publisher).ConfigureAwait(true)
            || await catalog.IsOwner(normalized).ConfigureAwait(true);
    }

    private static void Require(IIncomingGrainCallContext context, string? owner)
    {
        if (owner is not null
            && (!DigitalBrain.Runtime.Orleans.Access.SiloOrigin.IsCurrent
                || SourceOf(context.SourceId) is not { } source || source.Type != IntoChat.OS.Host.Primitives.AppGrainType.Name || source.Key != owner))
        { throw new UnauthorizedAccessException("Only the app that owns a Marketplace listing may change it."); }
    }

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
