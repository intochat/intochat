using IntoChat.OS.Modules.Apps.Installations;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// The <see cref="ICapabilityCatalog"/> over the Marketplace metadata index (grain <c>apps.marketplace</c>) and the shipped
/// <see cref="FeatureCatalog"/>. It resolves metadata only and publishes metadata after the payload is in the content store;
/// the grain state holds listings and experience manifests, never experience script/rule/feature arrays.
/// </summary>
internal sealed class MarketplaceCatalog(MarketplaceView view, FeatureCatalog catalog) : ICapabilityCatalog
{
    public async Task<CapabilityArtifact?> Resolve(string publisher, string slug, string? version, string? digest, CancellationToken ct = default)
    {
        var id = new CapabilityRef(publisher, slug);
        if (await catalog.Find(id.Publisher, id.Slug).ConfigureAwait(true) is { } shipped
            && (version is null || string.Equals(shipped.Version, version, StringComparison.Ordinal)))
        {
            var shippedDigest = AppPublicationDigest.Of(shipped);
            if (digest is null || string.Equals(shippedDigest, digest, StringComparison.OrdinalIgnoreCase))
            {
                return CapabilityArtifact.OfApp(id, shipped, MarketplaceBlobStore.HashOf(System.Text.Json.JsonSerializer.Serialize(shipped, WorkspaceAppsJsonContext.Default.AppBundle)), shippedDigest, new AppSource.Shipped());
            }
        }

        var listing = await view.Read(id.Publisher, id.Slug, ct).ConfigureAwait(true);
        if (listing is not null
            && (version is null || string.Equals(listing.Version, version, StringComparison.Ordinal)))
        {
            if (listing.Package is { } package
                && (digest is null || string.Equals(package.Digest, digest, StringComparison.OrdinalIgnoreCase)))
            {
                return new CapabilityArtifact(
                    id,
                    CapabilityKind.Package,
                    listing.Version,
                    package.Digest,
                    MarketplaceBlobStore.HashOf(System.Text.Encoding.UTF8.GetString(DigitalBrain.Invocation.RuntimeProtocol.SerializeToUtf8Bytes(package, typeof(AppPackage)))),
                    listing.Title,
                    listing.Description,
                    listing.Icon,
                    string.Empty,
                    CapabilityRequirements.Of(listing.Requires),
                    listing.Source,
                    Package: package);
            }

            var bundle = await view.ReadBundle(listing, ct).ConfigureAwait(true);
            if (bundle is not null)
            {
                return CapabilityArtifact.OfApp(id, bundle, MarketplaceBlobStore.HashOf(System.Text.Json.JsonSerializer.Serialize(bundle, WorkspaceAppsJsonContext.Default.AppBundle)), AppPublicationDigest.Of(bundle), listing.Source);
            }
        }

        var skill = await view.ReadSkill(id.Key, ct).ConfigureAwait(true);
        if (skill is not null
            && (version is null || string.Equals(skill.Manifest.Version, version, StringComparison.Ordinal))
            && (digest is null || string.Equals(skill.Sha256, digest, StringComparison.OrdinalIgnoreCase)))
        {
            var casHash = MarketplaceBlobStore.HashOf(System.Text.Json.JsonSerializer.Serialize(skill, MarketplaceContractsJson.Default.SkillBundle));
            return CapabilityArtifact.OfSkill(skill, casHash, skill.Sha256);
        }

        var experience = await view.ReadExperience(id.Key, ct).ConfigureAwait(true);
        if (experience is not null
            && (version is null || string.Equals(experience.Manifest.Version, version, StringComparison.Ordinal))
            && (digest is null || string.Equals(experience.Sha256, digest, StringComparison.OrdinalIgnoreCase)))
        {
            var casHash = MarketplaceBlobStore.HashOf(System.Text.Json.JsonSerializer.Serialize(experience, MarketplaceContractsJson.Default.ExperienceBundle));
            return CapabilityArtifact.OfExperience(experience, casHash, experience.Sha256);
        }

        return null;
    }

    public Task<bool> IsPublished(string publisher, string slug, CancellationToken ct = default)
        => view.IsPublished(publisher, slug, ct);

    public async Task<CapabilityArtifact> Publish(CapabilityArtifact artifact, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        if (artifact.Kind == CapabilityKind.Experience && artifact.ExperienceManifest is not null)
        {
            var manifest = artifact.ExperienceManifest;
            var bundle = new ExperienceBundle(manifest, [], [], []);
            var stored = await view.UpsertExperienceMetadata(bundle.Manifest, artifact.CasHash, artifact.Digest, ct).ConfigureAwait(true);
            return artifact with { CasHash = stored };
        }

        if (artifact.Kind == CapabilityKind.Skill && artifact.SkillManifest is not null)
        {
            var stored = await view.UpsertSkillMetadata(artifact.SkillManifest, artifact.CasHash, artifact.Digest, ct).ConfigureAwait(true);
            return artifact with { CasHash = stored };
        }

        var listing = new MarketplaceListing(
            artifact.Id.Publisher,
            artifact.Source ?? new AppSource.Shipped(),
            artifact.Id.Slug,
            artifact.Title,
            artifact.Description,
            artifact.Version,
            artifact.Icon,
            artifact.Requirements.ToAppRequirements(),
            artifact.Package);
        await view.UpsertListing(listing, ct).ConfigureAwait(true);
        return artifact;
    }
}
