using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Units;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Idn = DigitalBrain.Capabilities.Identity;

namespace IntoChat.OS.Modules.Apps;

// The one way an app crosses brains: a listed bundle goes into the caller's brain. This class is now the thin use-case
// facade over the installation pipeline: consent is the digest of what the bundle asks for, capabilities are checked, the
// copy lands through FeatureLoader in the brain (where the app neuron executes), and the installation itself is recorded
// in the one per-brain ledger (InstallationLedgerNeuron) and projected to installed-apps tiles. Its public signatures stay
// the same (AppsEndpoints, OsWorkspaceRoot, IAppStore and the integration facts call them).
public sealed partial class AppInstaller(IServiceProvider plain, MarketplaceView marketplace, FeatureCatalog catalog, FeatureLoader loader,
    ICapabilitySatisfaction capabilities, ICapabilityBroker? directory = null, ILogger<AppInstaller>? logger = null)
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<AppInstaller>.Instance;

    // The caller the edge stamped for this install.
    internal DigitalBrain.Access.Caller? Caller => (plain.GetService(typeof(DigitalBrain.Access.ICallerAmbient)) as DigitalBrain.Access.ICallerAmbient)?.Current;

    public const string OwnerOnly = "Only the brain owner can install apps that read your data.";
    public const string ReviewInApps = "Open Apps to review what this app needs.";

    // The one install path: the store, an exact release (Circle fork and bring), and the OS's own required apps.
    // Nothing changes unless the consent is the digest of the requirements the bundle declares now, every binding
    // names a connection of its slot's kind, and an app that reads data is installed by the brain's owner. Then the
    // copy lands with its consent recorded in its origin, every required type is granted and the bindings are
    // configured. A source pins an exact release to the publication the caller selected.
    public async Task<AppInstallOutcome> Install(AppInstallRequest request, CancellationToken ct, AppSource.Brain? source = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Ref);
        var reference = request.Ref;
        var exact = reference.IsExact();
        var scope = BrainScope.CurrentId();
        var name = request.Name ?? reference.App;
        if (string.IsNullOrWhiteSpace(name) || name.Any(c => !char.IsAsciiLetterLower(c) && !char.IsAsciiDigit(c) && c != '-'))
        { throw new ArgumentException("Choose an app name using lowercase letters, digits and dashes."); }
        if (!exact && name != reference.App) { throw new ArgumentException("The latest release installs under its own name."); }
        if (exact && request.OperationId == Guid.Empty) { throw new ArgumentException("An exact release installs with a nonempty operation ID."); }
        var caller = Caller;

        AppBundle bundle;
        AppOrigin origin;
        AppInstallReceipt? receipt = null;
        if (exact)
        {
            if (caller?.For?.Account is not { } account) { throw new UnauthorizedAccessException("Sign in to fork an app."); }
            var listing = await marketplace.Read(reference.Publisher, reference.App, ct);
            if (listing?.Source is not AppSource.Brain published || (source is not null && published != source))
            { throw new KeyNotFoundException("This publication's source is unavailable."); }
            bundle = await AppIn(published.Scope()!, reference.App).ExportRelease(reference.Version!, reference.Digest!).WaitAsync(ct);
            var release = PublishedRelease.FromBundle(bundle, reference.Publisher, published, DateTimeOffset.UtcNow);
            release.EnsureMatches(reference.Version!, reference.Digest!);
            await CheckCapabilities(scope, bundle.Manifest, ct);
            receipt = release.CreateInstallReceipt(request.OperationId, name, account);
            origin = release.CreateOrigin(account);
        }
        else
        {
            await catalog.Reload(reference.Publisher, reference.App).WaitAsync(ct);
            var listing = await marketplace.Read(reference.Publisher, reference.App, ct)
                ?? throw new KeyNotFoundException($"{reference.Publisher}/{reference.App} is not in the Marketplace.");
            if (listing.Source.Scope() == scope) { throw new InvalidOperationException($"{name} is already yours: you published it."); }
            if ((await AppIn(scope, name).Read().WaitAsync(ct)).Manifest.Title.Length > 0)
            { throw new InvalidOperationException($"You already have an app named {name}."); }
            bundle = await Bundle(listing.Source, listing.Publisher, reference.App, ct);
            origin = new(listing.Publisher, listing.Source, reference.App, bundle.Version);
            await CheckCapabilities(scope, bundle.Manifest, ct);
        }

        var requires = bundle.Manifest.Requires ?? new AppRequirements();
        if (request.Consent != AppConsent.Of(requires)) { return AppInstallOutcome.NeedsConsent(requires); }
        var (resolvedBindings, refusal) = await ResolveBindings(scope, bundle.Manifest, request.Bindings, ct);
        if (refusal is not null) { return AppInstallOutcome.Refused(refusal); }
        if ((requires.SemanticTypes is { Length: > 0 } || resolvedBindings is { Count: > 0 }) && !await IsOwner(scope, caller))
        { return AppInstallOutcome.Refused(OwnerOnly); }

        // A retried exact install resumes a copy that exists already; only a copy this call created is rolled back.
        var key = IntoChat.OS.Host.Primitives.AppRef.Of(new DigitalBrain.BrainId(scope), name).Key;
        IApp app = AppIn(scope, name);
        var existed = exact && (await app.Read().WaitAsync(ct)).Manifest.Title.Length > 0;
        var consented = origin with { Consented = Recorded(requires) };
        _ = exact
            ? await loader.Create(scope, name, bundle, consented, receipt!, ct)
            : await loader.Load(scope, name, bundle, consented, ct);
        try
        {
            await Grant(key, requires.SemanticTypes, caller, ct);
            if (resolvedBindings is { Count: > 0 })
            {
                _ = await app.Configure([], resolvedBindings).WaitAsync(ct);
            }
        }
        catch
        {
            // No half-granted state: the copy and whatever was granted to it go, and the person sees the failure.
            if (!existed) { await RollBack(scope, name, key, requires.SemanticTypes, caller); }
            throw;
        }

        await RecordInstallationAsync(scope, name, bundle, origin, requires, resolvedBindings, ct);
        return AppInstallOutcome.Installed(name);
    }

    // A bundle a person hands over directly (POST /apps/import), under the checks an install has: the stamped caller is a
    // person, a root app is never replaced, and what the bundle asks for is consented to by its digest. No consent sent is
    // consent to nothing, so a bundle that asks for nothing imports as it always did. A bundle that reads data imports only
    // for the owner of the brain. Nothing is granted here: a grant stays an act of the install or of the person.
    public async Task<AppInstallOutcome> Import(AppBundle bundle, string? consent, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle.Name);
        if (bundle.Manifest is null) { throw new InvalidDataException("App manifest is required."); }
        var scope = RequirePerson("Only you can import apps.");
        if (ShippedApps.Roots.Contains(bundle.Name)) { throw new UnauthorizedAccessException($"{bundle.Name} is part of IntoChat and is not replaced."); }
        var requires = bundle.Manifest.Requires ?? new AppRequirements();
        if ((consent ?? AppConsent.Of(null)) != AppConsent.Of(requires)) { return AppInstallOutcome.NeedsConsent(requires); }
        if (requires.SemanticTypes is { Length: > 0 } && !await IsOwner(scope, Caller)) { return AppInstallOutcome.Refused(OwnerOnly); }
        await Precompile(bundle, ct);
        await AppIn(scope, bundle.Name).Import(bundle).WaitAsync(ct);
        await RecordInstallationAsync(scope, bundle.Name, bundle, new AppOrigin(Caller?.For?.Account ?? scope, new AppSource.Brain(Caller?.For?.Account ?? scope, scope), bundle.Name, bundle.Version), requires, [], ct);
        return AppInstallOutcome.Installed(bundle.Name);
    }

    private async Task RecordInstallationAsync(
        string scope,
        string name,
        AppBundle bundle,
        AppOrigin origin,
        AppRequirements requires,
        Dictionary<string, string>? bindings,
        CancellationToken ct)
    {
        var ledger = plain.GetService(typeof(IInstallationStore)) as IInstallationStore;
        if (ledger is null)
        {
            return;
        }

        var cas = plain.GetService(typeof(ICapabilityCas)) as ICapabilityCas
            ?? new BrainCasStoreAdapter(plain.GetService(typeof(DigitalBrain.State.IBrainCasStore)) as DigitalBrain.State.IBrainCasStore);
        var payload = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(bundle, WorkspaceAppsJsonContext.Default.AppBundle);
        var casHash = await cas.PutAsync(scope, payload, ct).ConfigureAwait(true);
        var requirements = CapabilityRequirements.Of(bundle.Manifest);
        var anyRequirement = requirements.SemanticTypes.Length + requirements.Connectors.Length
            + requirements.Secrets.Length + requirements.Capabilities.Length > 0;
        var installation = new Installation(
            new CapabilityRef(origin.Publisher, origin.Name),
            CapabilityKind.App,
            bundle.Version,
            AppPublicationDigest.Of(bundle),
            casHash,
            requirements,
            bindings is { Count: > 0 } ? new Dictionary<string, string>(bindings, StringComparer.Ordinal) : new Dictionary<string, string>(StringComparer.Ordinal),
            Enabled: true,
            DateTimeOffset.UtcNow,
            Name: name,
            Title: bundle.Manifest.Title,
            Consent: anyRequirement ? AppConsent.Of(requirements.ToAppRequirements()) : null,
            Source: origin.Source);
        _ = await ledger.Write(installation, ct).ConfigureAwait(true);
    }

    // A sandbox package is compiled here, at the edge, before the app's turn (#805). Roslyn with the shipped analyzers is
    // CPU-bound for seconds on a cold host (25s on a CI runner), which inside the app's call ran into the 30-second grain
    // response timeout; the compiler caches builds by source hash, so the app's own compile is then a cache hit. A package
    // that does not compile is left for the app to refuse with its errors.
    private async Task Precompile(AppBundle bundle, CancellationToken ct)
    {
        if (plain.GetService(typeof(IBehaviorScriptCompiler)) is not IBehaviorScriptCompiler compiler
            || AppPackageExtensions.TryFromFiles(bundle.Name, bundle.Version, bundle.Files, bundle.Manifest.Title, bundle.Manifest.Description, logger: _logger) is not { } package)
        {
            return;
        }

        _ = await compiler.CompilePackageAsync(package, ct).ConfigureAwait(true);
    }

    // The one uninstall path, for DELETE /apps/{name} and IAppStore.Remove alike: the stamped caller is a person and a root
    // app stays. False when no app of that name exists in the brain: nothing was removed.
    public async Task<bool> Remove(string name, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var scope = RequirePerson("Only you can remove apps.");
        if (ShippedApps.Roots.Contains(name)) { throw new UnauthorizedAccessException($"{name} is part of IntoChat and stays installed."); }
        var app = AppIn(scope, name);
        var snapshot = await app.Read().WaitAsync(ct);
        if (snapshot.Manifest.Title.Length == 0) { return false; }
        await app.Delete().WaitAsync(ct);
        if (plain.GetService(typeof(IInstallationStore)) is IInstallationStore ledger && snapshot.Origin is { } origin)
        {
            _ = await ledger.Remove(new CapabilityRef(origin.Publisher, origin.Name), ct).ConfigureAwait(true);
        }

        return true;
    }

    // The app of that name in a brain: the one place this installer reaches an app by brain and name.
    private IApp AppIn(string scope, string name)
    {
        var app = IntoChat.OS.Host.Primitives.AppRef.Of(new DigitalBrain.BrainId(scope), name);
        return plain.GetService(typeof(INeuronProxies)) is INeuronProxies proxies
            ? proxies.Get<IApp>(app.Neuron)
            : SiloNeurons.Get<IApp>(plain, app.Neuron);
    }

    // The brain of the stamped caller when that caller is a person; an app, an agent, a guest or no caller is refused.
    private string RequirePerson(string refusal, DigitalBrain.Access.Caller? caller = null)
        => (caller ?? Caller) is { Actor: DigitalBrain.Access.Actor.Person } person ? person.Brain.Value : throw new UnauthorizedAccessException(refusal);

    // Every capability the app requires must be provided by a connected connection in this brain, before any state is
    // created. A requirement is a need, never a grant: this only reads connections and grants nothing.
    internal async Task CheckCapabilities(string scope, AppManifest manifest, CancellationToken ct)
    {
        foreach (var capability in manifest.Requires?.Capabilities ?? [])
        {
            if (!await capabilities.Satisfied(scope, capability, ct))
            { throw new InvalidOperationException($"{manifest.Title} needs {capability}, which no connection in this brain provides."); }
        }
    }

    // An app that asks for nothing records no consent, as every copy installed before consent was asked does.
    private static AppRequirements? Recorded(AppRequirements requires) => AppConsent.IsEmpty(requires) ? null : requires;

    // Each binding names a slot the manifest declares and one of this brain's live connections of that slot's capability or connector,
    // resolved to the connection's canonical Neuron key ("{brain}/connection/{connector}/{id}").
    internal async Task<(Dictionary<string, string>? Canonical, string? Refusal)> ResolveBindings(
        string scope,
        AppManifest manifest,
        Dictionary<string, string>? bindings,
        CancellationToken ct)
    {
        if (bindings is not { Count: > 0 }) { return (null, null); }
        var connections = await SiloNeurons.Get<IConnectionRequests>(plain, IConnectionRequests.Key(scope)).ListConnections().WaitAsync(ct);
        var canonical = new Dictionary<string, string>(bindings.Count, StringComparer.Ordinal);
        foreach (var (slotName, id) in bindings)
        {
            if (manifest.Slots.FirstOrDefault(slot => slot.Name == slotName) is not { } slot)
            { return (null, $"This app has no connection named {slotName}."); }
            var matched = connections.FirstOrDefault(connection =>
                (string.Equals(connection.Neuron, id, StringComparison.Ordinal) || string.Equals(connection.Id, id, StringComparison.Ordinal))
                && string.Equals(connection.Status, "connected", StringComparison.Ordinal)
                && (slot.Capability is { } capability
                    ? AppCapabilities.Satisfies(connection.Provides, capability)
                    : string.Equals(connection.Kind, slot.Connector, StringComparison.Ordinal)));
            if (matched is null)
            { return (null, $"Choose a {slot.Binds} connection for {slot.Name}."); }
            canonical[slotName] = matched.Neuron;
        }
        return (canonical, null);
    }

    internal async Task<string?> Unbound(string scope, AppManifest manifest, Dictionary<string, string>? bindings, CancellationToken ct)
        => (await ResolveBindings(scope, manifest, bindings, ct)).Refusal;

    // A person, not an app or a script, who owns this brain: its Owner member in the directory.
    internal async Task<bool> IsOwner(string scope, DigitalBrain.Access.Caller? caller)
    {
        return directory is not null && caller?.Actor is DigitalBrain.Access.Actor.Person person
            && caller.Brain.Value == scope
            && (await (await directory.Identity()).Membership(scope, person.Principal))?.Role == Idn.MemberRole.Owner;
    }

    // Grants are revoked under the stamped caller that granted them (still ambient for this install).
    private async Task RollBack(string scope, string name, string appKey, string[]? types, DigitalBrain.Access.Caller? caller)
    {
        if (directory is not null && caller is not null)
        {
            var grants = await directory.Grants();
            foreach (var type in types ?? [])
            {
                try { await grants.RevokeAsOwner(appKey, type, Idn.GrantMode.Always); }
                catch (UnauthorizedAccessException) { break; }
            }
        }
        await AppIn(scope, name).Delete();
    }

    // Installing is the one consent the install view asks for: the owner grants the app every semantic type it reads, always.
    // Grants read the stamped caller: the installing person must own the brain the install names.
    internal async Task Grant(string appKey, string[]? types, DigitalBrain.Access.Caller? caller, CancellationToken ct)
    {
        if (types is not { Length: > 0 }) { return; }
        if (caller is null) { throw new UnauthorizedAccessException(OwnerOnly); }
        if (plain?.GetService(typeof(IIdentityClient)) is IIdentityClient identityClient)
        {
            var brain = caller.Brain;
            foreach (var type in types)
            {
                await identityClient.GrantAsOwner(brain.Value, Idn.Grant.Tuple($"brain:{brain.Value}", $"app:{appKey}", IntoChat.OS.Host.Primitives.AppRef.Of(brain, appKey).Key, type));
            }
            return;
        }
        if (directory is null) { throw new UnauthorizedAccessException(OwnerOnly); }
        var grants = await directory.Grants(ct);
        foreach (var type in types)
        {
            await grants.GrantAsOwner(new Idn.Grant
            {
                AppId = appKey,
                SemanticTypeId = type,
                Mode = Idn.GrantMode.Always,
                WorkspaceId = caller.Brain.Value,
            }, ct);
        }
    }

    // An update applies as before while it asks for nothing new. One that adds a requirement (to what the person
    // consented to, or to the installed manifest for a copy recorded before consent was) changes nothing until the
    // consent is the digest of the new release's requirements; then only the added types are granted.
    public async Task<AppInstallOutcome> Update(UpdateRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var name = request.Name;
        var scope = BrainScope.CurrentId();
        var key = IntoChat.OS.Host.Primitives.AppRef.Of(new DigitalBrain.BrainId(scope), name).Key;
        var target = AppIn(scope, name);
        var current = await target.Read().WaitAsync(ct);
        if (current.Origin is not { } origin)
        { throw new InvalidOperationException($"{name} was not installed from the Marketplace."); }
        if (current.Edited)
        { throw new InvalidOperationException($"{name} has your own edits; it no longer takes updates from {origin.Publisher}."); }
        if (origin.Source is AppSource.Shipped) { await catalog.Reload(origin.Publisher, origin.Name).WaitAsync(ct); }
        var listing = await marketplace.Read(origin.Publisher, origin.Name, ct) ?? throw Gone(origin.Source, origin.Publisher, origin.Name);
        if (AppVersions.Compare(listing.Version, origin.Version) <= 0 && !Unconfirmed(current.Status)) { return AppInstallOutcome.Installed(name); }
        var bundle = await Bundle(origin.Source, origin.Publisher, origin.Name, ct);
        // The installed version stays when the new one needs a capability this brain has no connection for.
        await CheckCapabilities(scope, bundle.Manifest, ct);
        var requires = bundle.Manifest.Requires ?? new AppRequirements();
        var added = AppConsent.Added(origin.Consented ?? current.Manifest.Requires, requires);
        var next = origin with { PublicationDigest = null };
        if (AppConsent.IsEmpty(added))
        {
            // Asking for no more: consent follows the release, so a release that asks for less narrows it.
            await loader.Load(scope, name, bundle, next with { Consented = origin.Consented is null ? null : Recorded(requires) }, ct);
            await RecordInstallationAsync(scope, name, bundle, next, requires, current.Connections, ct);
            return AppInstallOutcome.Installed(name);
        }
        if (request.Consent != AppConsent.Of(requires)) { return AppInstallOutcome.NeedsConsent(added, requires); }
        var caller = Caller;
        if (added.SemanticTypes is { Length: > 0 } && !await IsOwner(scope, caller)) { return AppInstallOutcome.Refused(OwnerOnly); }
        await loader.Load(scope, name, bundle, next with { Consented = Recorded(requires) }, ct);
        await Grant(key, added.SemanticTypes, caller, ct);
        await RecordInstallationAsync(scope, name, bundle, next, requires, current.Connections, ct);
        return AppInstallOutcome.Installed(name);
    }

    // The published bundle a source holds: a person's brain or the shipped catalog.
    public async Task<AppBundle> Bundle(AppSource source, string publisher, string name, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source switch
        {
            AppSource.Brain => await AppIn(source.Scope()!, name).ExportPublished().WaitAsync(ct),
            AppSource.Shipped => await catalog.Find(publisher, name) ?? throw Gone(source, publisher, name),
            _ => throw new NotSupportedException($"Unknown app source {source.GetType().Name}."),
        };
    }

    // A deploy that failed or never answered: the held program is loaded again until it is Live.
    internal static bool Unconfirmed(AppStatus status) => status is AppStatus.Deploying or AppStatus.Failed;

    private static Exception Gone(AppSource source, string publisher, string name) => source is AppSource.Shipped
        ? new InvalidOperationException($"{publisher}/{name} no longer ships.")
        : new KeyNotFoundException($"{publisher}/{name} is not in the Marketplace.");

    // An Experience bundle this installer is asked to install is accepted after its digest is verified; the installation
    // pipeline unfolds to the ledger and the activation projection mounts its scripts, screens, rules and expertise.
    [PersonOnly("Installing an Experience requires a signed-in person.")]
    public async Task<ExperienceInstallOutcome> InstallExperience(string experienceId, string approvedSha256, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(experienceId);
        var normalizedId = experienceId.Trim();
        _ = RequirePerson("Installing an Experience requires a signed-in person.");
        var bundle = await marketplace.ReadExperience(normalizedId, ct).ConfigureAwait(true)
            ?? throw new KeyNotFoundException($"Experience '{normalizedId}' is not in the Marketplace.");
        return await InstallExperience(bundle, approvedSha256, ct).ConfigureAwait(true);
    }

    /// <summary>
    /// Installs an explicit <see cref="ExperienceBundle"/> after verifying its SHA-256 digest against
    /// <paramref name="approvedSha256"/>, writing the <see cref="Installation"/> into the brain's ledger. The ledger's
    /// <see cref="InstallationChanged"/> signal drives the activation projection (scripts, screens, owner rules, expertise).
    /// </summary>
    [PersonOnly("Installing an Experience requires a signed-in person.")]
    public async Task<ExperienceInstallOutcome> InstallExperience(
        ExperienceBundle bundle,
        string approvedSha256,
        CancellationToken ct = default,
        IBehaviorHost? explicitBehaviorHost = null,
        DigitalBrain.Access.Caller? explicitCaller = null,
        Func<string, ISkill?>? explicitSkillResolver = null,
        IResonanceField? explicitResonanceField = null)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(bundle.Manifest);
        var experienceId = bundle.Manifest.ExperienceId;
        ArgumentException.ThrowIfNullOrWhiteSpace(experienceId);

        var activeCaller = explicitCaller ?? Caller;
        var scope = RequirePerson("Installing an Experience requires a signed-in person.", activeCaller);
        var computedSha = bundle.ComputeSha256();
        if (!string.Equals(bundle.Sha256, computedSha, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(bundle.Manifest.Sha256, computedSha, StringComparison.OrdinalIgnoreCase))
        {
            return ExperienceInstallOutcome.Refused(experienceId, $"Experience bundle '{experienceId}' failed SHA-256 integrity verification.");
        }

        if (string.IsNullOrWhiteSpace(approvedSha256))
        {
            return ExperienceInstallOutcome.NeedsConsent(experienceId, computedSha, bundle.RequiredContracts ?? []);
        }

        if (!string.Equals(approvedSha256.Trim(), computedSha, StringComparison.OrdinalIgnoreCase))
        {
            return ExperienceInstallOutcome.Refused(
                experienceId,
                $"SHA-256 digest mismatch for '{experienceId}': approved '{approvedSha256}', expected '{computedSha}'.");
        }

        if (directory is not null && !await IsOwner(scope, activeCaller).ConfigureAwait(true))
        {
            return ExperienceInstallOutcome.Refused(experienceId, OwnerOnly);
        }

        var ledger = plain.GetService(typeof(IInstallationStore)) as IInstallationStore;
        if (ledger is null)
        {
            return ExperienceInstallOutcome.Refused(experienceId, "The installation ledger is unavailable in this host.");
        }

        var id = CapabilityRef.Parse(experienceId);
        var cas = plain.GetService(typeof(ICapabilityCas)) as ICapabilityCas
            ?? new BrainCasStoreAdapter(plain.GetService(typeof(DigitalBrain.State.IBrainCasStore)) as DigitalBrain.State.IBrainCasStore);
        var payload = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(bundle, MarketplaceContractsJson.Default.ExperienceBundle);
        var casHash = await cas.PutAsync(scope, payload, ct).ConfigureAwait(true);
        var requirements = CapabilityRequirements.Of(manifest: null, bundle.RequiredContracts ?? [], bundle.ScreenAppKeys ?? []);
        var installation = new Installation(
            id,
            CapabilityKind.Experience,
            bundle.Manifest.Version,
            computedSha,
            casHash,
            requirements,
            new Dictionary<string, string>(StringComparer.Ordinal),
            Enabled: true,
            DateTimeOffset.UtcNow,
            Name: id.Slug,
            Title: bundle.Manifest.Title,
            Consent: computedSha);
        _ = await ledger.Write(installation, ct).ConfigureAwait(true);

        // The bundle may already have been mounted through a direct caller (ExperienceStoreNeuron passes explicit ports);
        // the projection mounts on activation as well, idempotently. Report what the bundle declares.
        return ExperienceInstallOutcome.Installed(
            experienceId,
            computedSha,
            [.. (bundle.Scripts ?? []).Where(static s => !string.IsNullOrWhiteSpace(s.ScriptId)).Select(static s => s.ScriptId)],
            [.. bundle.ScreenAppKeys ?? []],
            []);
    }

    /// <summary>
    /// Uninstalls an Experience from the current person's brain: the ledger record is removed and its
    /// <see cref="InstallationChanged"/> signal drives the projection to unmount scripts, remove owner rules and inhibit resonance.
    /// </summary>
    [PersonOnly("Uninstalling an Experience requires a signed-in person.")]
    public async Task<bool> UninstallExperience(
        string experienceId,
        InstalledExperienceRecord? record = null,
        CancellationToken ct = default,
        IBehaviorHost? explicitBehaviorHost = null,
        DigitalBrain.Access.Caller? explicitCaller = null,
        IResonanceField? explicitResonanceField = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(experienceId);
        var normalizedId = experienceId.Trim();
        _ = RequirePerson("Only you can uninstall Experiences.", explicitCaller ?? Caller);
        var ledger = plain.GetService(typeof(IInstallationStore)) as IInstallationStore;
        var removed = ledger is not null && await ledger.Remove(CapabilityRef.Parse(normalizedId), ct).ConfigureAwait(true);
        return removed || record is not null;
    }
}
