using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Signals;
using IntoChat.Software.Marketplace.Runtime.Workspace.Apps;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Apps;

internal sealed partial class App
{
    public async Task<SoftwareAppPackage> Export()
    {
        await this.Check("Export", new AppExists(Name(), State.Manifest)).ConfigureAwait(true);
        return new SoftwareAppPackage(Name(), State.Version, State.Manifest!, State.Spec, new(State.Files, StringComparer.Ordinal));
    }

    public async Task<AppSnapshot> Publish()
    {
        var name = Name();
        var brain = BrainId();
        await this.Check("Publish", new AppExists(name, State.Manifest)).ConfigureAwait(true);
        var caller = this.Caller;
        var person = caller?.For;
        await this.Check("Publish", new PublisherIsSignedIn(person?.Principal)).ConfigureAwait(true);
        if (person is null || !string.Equals(caller?.Brain.Value, brain, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("Only the brain that owns an app can publish it.");
        }

        var listed = await ReadListedAsync(person.Principal, name).ConfigureAwait(true);
        var next = await ApplyPublishStateAsync(State, name, brain, person, listed).ConfigureAwait(true);
        var release = PublishedRelease.Create(next.Published!, person.Principal, new AppSource.Brain(person.Account, brain), name);
        await Save(next, new AppChanged(name, next.Version, next.Status), new AppPublished(name, next.Version)).ConfigureAwait(true);
        await UpsertListingAsync(release.ToMarketplaceListing()).ConfigureAwait(true);
        return await Snapshot().ConfigureAwait(true);
    }

    public async Task<SoftwareAppPackage> ExportPublished()
    {
        await this.Check("ExportPublished", new HasPublishedVersion(State.Published)).ConfigureAwait(true);
        var published = State.Published!;
        return new SoftwareAppPackage(Name(), published.Version, published.Manifest, published.Spec, new(published.Files, StringComparer.Ordinal));
    }

    public Task<SoftwareAppPackage> ExportRelease(string version, string digest)
    {
        var name = Name();
        var release = Releases(State, name).FirstOrDefault(item => item.Publication.Reference.Version == version
            && item.Publication.Reference.Digest == digest)
            ?? throw new KeyNotFoundException($"Published release {name} {version} is unavailable.");
        return Task.FromResult(release.Bundle with { Files = new(release.Bundle.Files, StringComparer.Ordinal) });
    }

    private async Task<MarketplaceListing?> ReadListedAsync(string principal, string name)
    {
        using (Edge?.Enter(Edge.Module("apps.catalog", DigitalBrain.BrainId.System("system"))))
        {
            return await Marketplace.Read(principal, name).ConfigureAwait(true);
        }
    }

    private async Task<AppState> ApplyPublishStateAsync(
        AppState current, string name, string brain, Actor.Person person, MarketplaceListing? listed)
    {
        var next = current.Clone();
        next.PublishedVersion = next.Version;
        next.Published = new AppVersionRecord(next.Version, clock.GetUtcNow(), next.Manifest!, next.Spec, next.Files);
        next.Publisher = person.Principal;
        var releases = Releases(current, name);
        var release = PublishedRelease.Create(next.Published, person.Principal, new AppSource.Brain(person.Account, brain), name);
        var existing = releases.FirstOrDefault(item => item.Bundle.Version == next.Version);
        await this.Check("Publish",
            new PublicationIsNotForeign(listed?.Source.Scope(), brain),
            new VersionContentIsUnchanged(existing, release.Reference)).ConfigureAwait(true);
        next.Releases = existing is null ? [.. releases, release.ToRecord()] : releases;
        if (existing is not null) { next.Published = next.Published with { SavedAt = existing.Publication.PublishedAt }; }
        return next;
    }

    private async Task UpsertListingAsync(MarketplaceListing listing)
    {
        using (Edge?.Enter(Edge.Module("apps.catalog", DigitalBrain.BrainId.System("system"))))
        {
            await Marketplace.Upsert(listing).ConfigureAwait(true);
        }
    }

    private static AppReleaseRecord[] Releases(AppState state, string name)
    {
        if (state.Published is not { } held || state.Publisher is not { } publisher
            || state.PublisherSource is not { } source
            || state.Releases.Any(release => release.Bundle.Version == held.Version))
        {
            return state.Releases;
        }
        var release = PublishedRelease.Create(held, publisher, new AppSource.Brain(source.Account, source.Brain), name);
        return [.. state.Releases, release.ToRecord()];
    }
}
