using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Rules;
using IntoChat.OS.Modules.Apps.Rules;
using IntoChat.OS.Modules.Apps.Signals;

namespace IntoChat.OS.Modules.Apps;

internal sealed class AppPublicationCollaborator(
    TimeProvider clock,
    EdgeAuthority? edge,
    Func<IMarketplace> marketplace,
    Func<AppState> readState,
    Func<string> appName,
    Func<string> brainId,
    Func<Caller?> currentCaller,
    Func<string, Rule[], Task> checkRules,
    Func<AppState, Signal, Signal, Task> saveSignals,
    Func<Task<AppSnapshot>> snapshot)
{
    public async Task<AppBundle> ExportAsync()
    {
        var current = readState();
        await checkRules("Export", [new AppExists(appName(), current.Manifest)]).ConfigureAwait(true);
        var manifest = current.Manifest!;
        return new AppBundle(appName(), current.Version, manifest, current.Spec, new(current.Files, StringComparer.Ordinal));
    }

    public async Task<AppSnapshot> PublishAsync()
    {
        var current = readState();
        var name = appName();
        var brain = brainId();
        await checkRules("Publish", [new AppExists(name, current.Manifest)]).ConfigureAwait(true);
        var caller = currentCaller();
        var person = caller?.For;
        await checkRules("Publish", [new PublisherIsSignedIn(person?.Principal)]).ConfigureAwait(true);
        if (person is null || !string.Equals(caller?.Brain.Value, brain, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("Only the brain that owns an app can publish it.");
        }

        var listed = await ReadListedAsync(person.Principal, name).ConfigureAwait(true);
        var next = await ApplyPublishStateAsync(current, name, brain, person, listed).ConfigureAwait(true);
        var release = PublishedRelease.Create(next.Published!, person.Principal, new AppSource.Brain(person.Account, brain), name);
        await saveSignals(next, new AppChanged(name, next.Version, next.Status), new AppPublished(name, next.Version)).ConfigureAwait(true);
        await UpsertListingAsync(release.ToMarketplaceListing()).ConfigureAwait(true);
        return await snapshot().ConfigureAwait(true);
    }

    private async Task<MarketplaceListing?> ReadListedAsync(string principal, string name)
    {
        using (edge?.Enter(edge.Module("apps.catalog", DigitalBrain.BrainId.System("system"))))
        {
            return await marketplace().Read(principal, name).ConfigureAwait(true);
        }
    }

    private async Task<AppState> ApplyPublishStateAsync(
        AppState current, string name, string brain, Account person, MarketplaceListing? listed)
    {
        var next = current.Clone();
        next.PublishedVersion = next.Version;
        next.Published = new AppVersionRecord(next.Version, clock.GetUtcNow(), next.Manifest!, next.Spec, next.Files);
        next.Publisher = person.Principal;
        var releases = Releases(current, name);
        var release = PublishedRelease.Create(next.Published, person.Principal, new AppSource.Brain(person.Account, brain), name);
        var existing = releases.FirstOrDefault(item => item.Bundle.Version == next.Version);
        await checkRules("Publish",
        [
            new PublicationIsNotForeign(listed?.Source.Scope(), brain),
            new VersionContentIsUnchanged(existing, release.Reference),
        ]).ConfigureAwait(true);
        next.Releases = existing is null ? [.. releases, release.ToRecord()] : releases;
        if (existing is not null) { next.Published = next.Published with { SavedAt = existing.Publication.PublishedAt }; }
        return next;
    }

    private async Task UpsertListingAsync(MarketplaceListing listing)
    {
        using (edge?.Enter(edge.Module("apps.catalog", DigitalBrain.BrainId.System("system"))))
        {
            await marketplace().Upsert(listing).ConfigureAwait(true);
        }
    }

    public async Task<AppBundle> ExportPublishedAsync()
    {
        var current = readState();
        await checkRules("ExportPublished", [new HasPublishedVersion(current.Published)]).ConfigureAwait(true);
        var published = current.Published!;
        return new AppBundle(appName(), published.Version, published.Manifest, published.Spec, new(published.Files, StringComparer.Ordinal));
    }

    public Task<AppBundle> ExportReleaseAsync(string version, string digest)
    {
        var name = appName();
        var release = Releases(readState(), name).FirstOrDefault(item => item.Publication.Reference.Version == version
            && item.Publication.Reference.Digest == digest)
            ?? throw new KeyNotFoundException($"Published release {name} {version} is unavailable.");
        return Task.FromResult(release.Bundle with { Files = new(release.Bundle.Files, StringComparer.Ordinal) });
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
