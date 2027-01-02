using IntoChat.Access;
using IntoChat.Software.Marketplace.Contracts.Marketplace;
using IntoChat.Software.Marketplace.Contracts.Skills;
using IntoChat.Software.Marketplace.Runtime.Workspace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Apps;
using IntoChat.Software.Marketplace.Runtime.Workspace.Endpoints;
using IntoChat.Software.Marketplace.Runtime.Workspace.Features;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Sharing;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.AI.Ino;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

internal sealed class MarketplaceWriteGuard(FeatureCatalog catalog, ICallerAmbient? callerAmbient = null) : IIncomingGrainCallFilter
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
            Require(context, listed is null ? "" : MarketplaceCatalog.OwnerKey(listed) ?? "");
        }
        else if (method == nameof(IMarketplace.Remove) && context.Request.GetArgumentCount() > 1
            && context.Request.GetArgument(0) is string { Length: > 0 } pub && context.Request.GetArgument(1) is string { Length: > 0 } name
            && await marketplace.Read(pub, name).ConfigureAwait(true) is { } held)
        {
            Require(context, MarketplaceCatalog.OwnerKey(held) ?? "");
        }
        else if (!IsKernelOrModule())
        {
            await GuardSkillAsync(context, marketplace, method).ConfigureAwait(true);
        }
    }

    private async Task GuardSkillAsync(IIncomingGrainCallContext context, IMarketplace marketplace, string method)
    {
        if (method == nameof(IMarketplace.UpsertSkill) && context.Request.GetArgumentCount() > 0
            && context.Request.GetArgument(0) is SoftwareSkillPackage { Manifest: { } sm })
        {
            if (await IsReservedPublisherAsync(sm.Publisher).ConfigureAwait(true)
                || (sm.SkillId.Trim().IndexOf('/') is > 0 and var s && await IsReservedPublisherAsync(sm.SkillId.Trim()[..s]).ConfigureAwait(true)))
            { throw new UnauthorizedAccessException($"{sm.Publisher} owns shipped platform Skills; only the kernel or module may publish under it."); }
        }
        else if (method == nameof(IMarketplace.RemoveSkill) && context.Request.GetArgumentCount() > 0
            && context.Request.GetArgument(0) is string { Length: > 0 } skillId)
        {
            var norm = skillId.Trim();
            if ((norm.IndexOf('/') is > 0 and var s && await IsReservedPublisherAsync(norm[..s]).ConfigureAwait(true))
                || (await marketplace.ReadSkill(norm).ConfigureAwait(true) is { Manifest.Publisher: var p } && await IsReservedPublisherAsync(p).ConfigureAwait(true)))
            { throw new UnauthorizedAccessException("Only the kernel or module may remove Skills owned by a reserved publisher."); }
        }
    }

    private bool IsKernelOrModule()
        => callerAmbient?.Current?.Actor is Actor.Kernel or Actor.Module;

    private async Task<bool> IsReservedPublisherAsync(string? publisher)
    {
        if (string.IsNullOrWhiteSpace(publisher)) { return false; }
        var normalized = publisher.Trim().TrimStart('@');
        return string.Equals(normalized, "into-chat", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "intochat", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, BuiltInSoftware.Publisher, StringComparison.OrdinalIgnoreCase)
            || await catalog.IsOwner(publisher).ConfigureAwait(true)
            || await catalog.IsOwner(normalized).ConfigureAwait(true);
    }

    private static void Require(IIncomingGrainCallContext context, string? owner)
    {
        if (owner is not null
            && !IsMarketplaceInstalledListing(context, owner)
            && (SourceOf(context.SourceId) is not { } source || source.Type != IntoChat.Sdk.Sandbox.Primitives.AppGrainType.Name || source.Key != owner))
        { throw new UnauthorizedAccessException("Only the app that owns a Marketplace listing may change it."); }
    }

    private static bool IsMarketplaceInstalledListing(IIncomingGrainCallContext context, string? publisher)
        => string.Equals(publisher, MarketplaceCatalog.InstalledPublisher, StringComparison.OrdinalIgnoreCase)
           && SourceOf(context.SourceId) is { Type: "app.marketplace" };

    private static (string Type, string Key)? SourceOf(GrainId? source)
    {
        if (source is not { } id) { return null; }
        var type = id.Type.ToString()!;
        var key = id.Key.ToString()!;
        if (type is "neuronactivation" || type.StartsWith("neuron.host", StringComparison.Ordinal))
        {
            return DigitalBrain.NeuronId.TryParse(key, null, out var neuron) ? (neuron.Type, neuron.FullKey()) : null;
        }
        return (type, key);
    }
}
