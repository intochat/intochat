using System.Text;
using System.Text.Json;
using DigitalBrain.Invocation;
using IntoChat.OS.Modules.Apps.Installations;

namespace IntoChat.OS.Modules.Apps;

internal sealed class MarketplaceCatalog(MarketplaceView view, FeatureCatalog catalog) : ICapabilityCatalog
{
    public async Task<CapabilityArtifact?> Resolve(string publisher, string slug, string? version, string? digest, CancellationToken ct = default)
    {
        var id = new CapabilityRef(publisher, slug);
        if (await TryResolveShippedAsync(id, version, digest).ConfigureAwait(true) is { } shipped) { return shipped; }
        if (await TryResolveListedAsync(id, version, digest, ct).ConfigureAwait(true) is { } listed) { return listed; }
        if (await view.ReadSkill(id.Key, ct).ConfigureAwait(true) is { } skill
            && (version is null || string.Equals(skill.Manifest.Version, version, StringComparison.Ordinal))
            && (digest is null || string.Equals(skill.Sha256, digest, StringComparison.OrdinalIgnoreCase)))
        {
            return CapabilityArtifact.OfSkill(skill, MarketplaceBlobStore.HashOf(JsonSerializer.Serialize(skill, MarketplaceContractsJson.Default.SkillBundle)), skill.Sha256);
        }
        if (await view.ReadExperience(id.Key, ct).ConfigureAwait(true) is { } exp
            && (version is null || string.Equals(exp.Manifest.Version, version, StringComparison.Ordinal))
            && (digest is null || string.Equals(exp.Sha256, digest, StringComparison.OrdinalIgnoreCase)))
        {
            return CapabilityArtifact.OfExperience(exp, MarketplaceBlobStore.HashOf(JsonSerializer.Serialize(exp, MarketplaceContractsJson.Default.ExperienceBundle)), exp.Sha256);
        }
        return null;
    }

    public Task<bool> IsPublished(string publisher, string slug, CancellationToken ct = default) => view.IsPublished(publisher, slug, ct);

    public async Task<CapabilityArtifact> Publish(CapabilityArtifact artifact, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        if (artifact.Kind == CapabilityKind.Experience && artifact.ExperienceManifest is not null)
        {
            var stored = await view.UpsertExperienceMetadata(artifact.ExperienceManifest, artifact.CasHash, artifact.Digest, ct).ConfigureAwait(true);
            return artifact with { CasHash = stored };
        }
        if (artifact.Kind == CapabilityKind.Skill && artifact.SkillManifest is not null)
        {
            var stored = await view.UpsertSkillMetadata(artifact.SkillManifest, artifact.CasHash, artifact.Digest, ct).ConfigureAwait(true);
            return artifact with { CasHash = stored };
        }
        await view.UpsertListing(new MarketplaceListing(artifact.Id.Publisher, artifact.Source ?? new AppSource.Shipped(),
            artifact.Id.Slug, artifact.Title, artifact.Description, artifact.Version, artifact.Icon,
            artifact.Requirements.ToAppRequirements(), artifact.Package), ct).ConfigureAwait(true);
        return artifact;
    }

    private async Task<CapabilityArtifact?> TryResolveShippedAsync(CapabilityRef id, string? version, string? digest)
    {
        if (await catalog.Find(id.Publisher, id.Slug).ConfigureAwait(true) is not { } shipped
            || (version is not null && !string.Equals(shipped.Version, version, StringComparison.Ordinal)))
        { return null; }
        var shippedDigest = AppPublicationDigest.Of(shipped);
        if (digest is not null && !string.Equals(shippedDigest, digest, StringComparison.OrdinalIgnoreCase)) { return null; }
        var hash = MarketplaceBlobStore.HashOf(JsonSerializer.Serialize(shipped, WorkspaceJsonContext.Default.AppBundle));
        return CapabilityArtifact.OfApp(id, shipped, hash, shippedDigest, new AppSource.Shipped());
    }

    private async Task<CapabilityArtifact?> TryResolveListedAsync(CapabilityRef id, string? version, string? digest, CancellationToken ct)
    {
        var listing = await view.Read(id.Publisher, id.Slug, ct).ConfigureAwait(true);
        if (listing is null || (version is not null && !string.Equals(listing.Version, version, StringComparison.Ordinal))) { return null; }
        if (listing.Package is { } pkg && (digest is null || string.Equals(pkg.Digest, digest, StringComparison.OrdinalIgnoreCase)))
        {
            var hash = MarketplaceBlobStore.HashOf(Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(pkg, typeof(AppPackage))));
            return new CapabilityArtifact(id, CapabilityKind.Package, listing.Version, pkg.Digest, hash, listing.Title,
                listing.Description, listing.Icon, string.Empty, CapabilityRequirements.Of(listing.Requires), listing.Source, Package: pkg);
        }
        if (await view.ReadBundle(listing, ct).ConfigureAwait(true) is not { } bundle) { return null; }
        return CapabilityArtifact.OfApp(id, bundle, MarketplaceBlobStore.HashOf(JsonSerializer.Serialize(bundle, WorkspaceJsonContext.Default.AppBundle)),
            AppPublicationDigest.Of(bundle), listing.Source);
    }
}
