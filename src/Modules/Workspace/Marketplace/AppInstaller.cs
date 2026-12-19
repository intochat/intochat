using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

public sealed class AppInstaller(IServiceProvider plain, MarketplaceView marketplace, FeatureCatalog catalog, FeatureLoader loader,
    ICapabilitySatisfaction capabilities, ILogger<AppInstaller> logger, ICapabilityBroker? directory = null)
{
    private readonly ILogger _logger = logger;

    internal Caller? Caller => (plain.GetService(typeof(ICallerAmbient)) as ICallerAmbient)?.Current;

    public const string OwnerOnly = "Only the brain owner can install apps that read your data.";
    public const string ReviewInApps = "Open Apps to review what this app needs.";

    public async Task<AppInstallOutcome> Install(AppInstallRequest request, CancellationToken ct, AppSource.Brain? source = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Ref);
        var reference = request.Ref;
        var exact = reference.IsExact();
        var scope = BrainScope.CurrentId();
        var name = request.Name ?? reference.App;
        ValidateInstallTarget(name, reference, exact, request.OperationId);
        var (bundle, origin, receipt) = exact
            ? await PrepareExactInstallAsync(reference, name, scope, request.OperationId, source, ct).ConfigureAwait(true)
            : await PrepareLatestInstallAsync(reference, name, scope, ct).ConfigureAwait(true);
        return await CompleteInstallAsync(scope, name, bundle, origin, receipt, request, exact, ct).ConfigureAwait(true);
    }

    public async Task<AppInstallOutcome> Import(AppBundle bundle, string? consent, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle.Name);
        if (bundle.Manifest is null) { throw new InvalidDataException("App manifest is required."); }
        var scope = RequirePerson("Only you can import apps.");
        if (ShippedApps.Roots.Contains(bundle.Name)) { throw new UnauthorizedAccessException($"{bundle.Name} is part of IntoChat and is not replaced."); }
        var requires = bundle.Manifest.Requires ?? new AppRequirements();
        if ((consent ?? AppConsent.Of(null)) != AppConsent.Of(requires)) { return AppInstallOutcome.NeedsConsent(requires); }
        if (requires.SemanticTypes is { Length: > 0 } && !await IsOwner(scope, Caller).ConfigureAwait(true)) { return AppInstallOutcome.Refused(OwnerOnly); }
        await PrecompileAsync(bundle, ct).ConfigureAwait(true);
        await AppIn(scope, bundle.Name).Import(bundle).WaitAsync(ct).ConfigureAwait(true);
        var acc = Caller?.For?.Account ?? scope;
        await AppInstallerHelpers.RecordAppInstallationAsync(plain, scope, bundle.Name, bundle, new(acc, new AppSource.Brain(acc, scope), bundle.Name, bundle.Version), [], ct).ConfigureAwait(true);
        return AppInstallOutcome.Installed(bundle.Name);
    }

    public async Task<bool> Remove(string name, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var scope = RequirePerson("Only you can remove apps.");
        if (ShippedApps.Roots.Contains(name)) { throw new UnauthorizedAccessException($"{name} is part of IntoChat and stays installed."); }
        var app = AppIn(scope, name);
        var snapshot = await app.Read().WaitAsync(ct).ConfigureAwait(true);
        if (snapshot.Manifest.Title.Length == 0) { return false; }
        await app.Delete().WaitAsync(ct).ConfigureAwait(true);
        if (plain.GetService(typeof(IInstallationStore)) is IInstallationStore ledger && snapshot.Origin is { } origin)
        { _ = await ledger.Remove(new CapabilityRef(origin.Publisher, origin.Name), ct).ConfigureAwait(true); }
        return true;
    }

    public async Task<AppInstallOutcome> Update(UpdateRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var name = request.Name;
        var scope = BrainScope.CurrentId();
        var current = await AppIn(scope, name).Read().WaitAsync(ct).ConfigureAwait(true);
        if (current.Origin is not { } origin) { throw new InvalidOperationException($"{name} was not installed from the Marketplace."); }
        if (current.Edited) { throw new InvalidOperationException($"{name} has your own edits; it no longer takes updates from {origin.Publisher}."); }
        if (origin.Source is AppSource.Shipped) { await catalog.Reload(origin.Publisher, origin.Name).WaitAsync(ct).ConfigureAwait(true); }
        var listing = await marketplace.Read(origin.Publisher, origin.Name, ct).ConfigureAwait(true) ?? throw Gone(origin.Source, origin.Publisher, origin.Name);
        if (AppVersions.Compare(listing.Version, origin.Version) <= 0 && !Unconfirmed(current.Status)) { return AppInstallOutcome.Installed(name); }
        var bundle = await Bundle(origin.Source, origin.Publisher, origin.Name, ct).ConfigureAwait(true);
        await CheckCapabilities(scope, bundle.Manifest, ct).ConfigureAwait(true);
        return await ApplyUpdateAsync(scope, name, bundle, origin, current, request.Consent, ct).ConfigureAwait(true);
    }

    public async Task<AppBundle> Bundle(AppSource source, string publisher, string name, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source switch
        {
            AppSource.Brain => await AppIn(source.Scope()!, name).ExportPublished().WaitAsync(ct).ConfigureAwait(true),
            AppSource.Shipped => await catalog.Find(publisher, name).ConfigureAwait(true) ?? throw Gone(source, publisher, name),
            _ => throw new NotSupportedException($"Unknown app source {source.GetType().Name}."),
        };
    }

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

    [PersonOnly("Installing an Experience requires a signed-in person.")]
    public Task<ExperienceInstallOutcome> InstallExperience(ExperienceBundle bundle, string approvedSha256, CancellationToken ct = default, Caller? explicitCaller = null)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(bundle.Manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle.Manifest.ExperienceId);
        var activeCaller = explicitCaller ?? Caller;
        var scope = RequirePerson("Installing an Experience requires a signed-in person.", activeCaller);
        return AppInstallerHelpers.WriteExperienceInstallationAsync(plain, directory, scope, bundle, approvedSha256, activeCaller, OwnerOnly, ct);
    }

    [PersonOnly("Uninstalling an Experience requires a signed-in person.")]
    public async Task<bool> UninstallExperience(string experienceId, InstalledExperienceRecord? record = null, CancellationToken ct = default, Caller? explicitCaller = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(experienceId);
        _ = RequirePerson("Only you can uninstall Experiences.", explicitCaller ?? Caller);
        var removed = plain.GetService(typeof(IInstallationStore)) is IInstallationStore ledger
            && await ledger.Remove(CapabilityRef.Parse(experienceId.Trim()), ct).ConfigureAwait(true);
        return removed || record is not null;
    }

    internal async Task CheckCapabilities(string scope, AppManifest manifest, CancellationToken ct)
    {
        foreach (var capability in manifest.Requires?.Capabilities ?? [])
        {
            if (!await capabilities.Satisfied(scope, capability, ct).ConfigureAwait(true))
            { throw new InvalidOperationException($"{manifest.Title} needs {capability}, which no connection in this brain provides."); }
        }
    }

    internal Task<(Dictionary<string, string>? Canonical, string? Refusal)> ResolveBindings(string scope, AppManifest manifest, Dictionary<string, string>? bindings, CancellationToken ct)
        => AppInstallerHelpers.ResolveBindingsAsync(plain, scope, manifest, bindings, ct);

    internal async Task<string?> Unbound(string scope, AppManifest manifest, Dictionary<string, string>? bindings, CancellationToken ct)
        => (await ResolveBindings(scope, manifest, bindings, ct).ConfigureAwait(true)).Refusal;

    internal Task<bool> IsOwner(string scope, Caller? caller) => AppInstallerHelpers.IsOwnerAsync(directory, scope, caller);

    internal Task Grant(string appKey, string[]? types, Caller? caller, CancellationToken ct)
        => AppInstallerHelpers.GrantAsync(plain, directory, appKey, types, caller, OwnerOnly, ct);

    internal static bool Unconfirmed(AppStatus status) => status is AppStatus.Deploying or AppStatus.Failed;

    private async Task<AppInstallOutcome> CompleteInstallAsync(
        string scope, string name, AppBundle bundle, AppOrigin origin, AppInstallReceipt? receipt, AppInstallRequest request, bool exact, CancellationToken ct)
    {
        var caller = Caller;
        var requires = bundle.Manifest.Requires ?? new AppRequirements();
        if (request.Consent != AppConsent.Of(requires)) { return AppInstallOutcome.NeedsConsent(requires); }
        var (resolvedBindings, refusal) = await ResolveBindings(scope, bundle.Manifest, request.Bindings, ct).ConfigureAwait(true);
        if (refusal is not null) { return AppInstallOutcome.Refused(refusal); }
        if ((requires.SemanticTypes is { Length: > 0 } || resolvedBindings is { Count: > 0 }) && !await IsOwner(scope, caller).ConfigureAwait(true))
        { return AppInstallOutcome.Refused(OwnerOnly); }
        var key = IntoChat.OS.Host.Primitives.AppRef.Of(new DigitalBrain.BrainId(scope), name).Key;
        var app = AppIn(scope, name);
        var existed = exact && (await app.Read().WaitAsync(ct).ConfigureAwait(true)).Manifest.Title.Length > 0;
        var consented = origin with { Consented = AppConsent.IsEmpty(requires) ? null : requires };
        _ = exact ? await loader.Create(scope, name, bundle, consented, receipt!, ct).ConfigureAwait(true) : await loader.Load(scope, name, bundle, consented, ct).ConfigureAwait(true);
        try
        {
            await Grant(key, requires.SemanticTypes, caller, ct).ConfigureAwait(true);
            if (resolvedBindings is { Count: > 0 }) { _ = await app.Configure([], resolvedBindings).WaitAsync(ct).ConfigureAwait(true); }
        }
        catch { if (!existed) { await AppInstallerHelpers.RollBackAsync(plain, directory, scope, name, key, requires.SemanticTypes, caller).ConfigureAwait(true); } throw; }
        await AppInstallerHelpers.RecordAppInstallationAsync(plain, scope, name, bundle, origin, resolvedBindings, ct).ConfigureAwait(true);
        return AppInstallOutcome.Installed(name);
    }

    private async Task<(AppBundle, AppOrigin, AppInstallReceipt?)> PrepareExactInstallAsync(AppRef r, string name, string scope, Guid opId, AppSource.Brain? source, CancellationToken ct)
    {
        var account = Caller?.For?.Account ?? throw new UnauthorizedAccessException("Sign in to fork an app.");
        var listing = await marketplace.Read(r.Publisher, r.App, ct).ConfigureAwait(true);
        if (listing?.Source is not AppSource.Brain published || (source is not null && published != source)) { throw new KeyNotFoundException("This publication's source is unavailable."); }
        var bundle = await AppIn(published.Scope()!, r.App).ExportRelease(r.Version!, r.Digest!).WaitAsync(ct).ConfigureAwait(true);
        var release = PublishedRelease.FromBundle(bundle, r.Publisher, published, DateTimeOffset.UtcNow);
        release.EnsureMatches(r.Version!, r.Digest!);
        await CheckCapabilities(scope, bundle.Manifest, ct).ConfigureAwait(true);
        return (bundle, release.CreateOrigin(account), release.CreateInstallReceipt(opId, name, account));
    }

    private async Task<(AppBundle, AppOrigin, AppInstallReceipt?)> PrepareLatestInstallAsync(AppRef r, string name, string scope, CancellationToken ct)
    {
        await catalog.Reload(r.Publisher, r.App).WaitAsync(ct).ConfigureAwait(true);
        var listing = await marketplace.Read(r.Publisher, r.App, ct).ConfigureAwait(true) ?? throw new KeyNotFoundException($"{r.Publisher}/{r.App} is not in the Marketplace.");
        if (listing.Source.Scope() == scope) { throw new InvalidOperationException($"{name} is already yours: you published it."); }
        if ((await AppIn(scope, name).Read().WaitAsync(ct).ConfigureAwait(true)).Manifest.Title.Length > 0) { throw new InvalidOperationException($"You already have an app named {name}."); }
        var bundle = await Bundle(listing.Source, listing.Publisher, r.App, ct).ConfigureAwait(true);
        await CheckCapabilities(scope, bundle.Manifest, ct).ConfigureAwait(true);
        return (bundle, new(listing.Publisher, listing.Source, r.App, bundle.Version), null);
    }

    private async Task<AppInstallOutcome> ApplyUpdateAsync(string scope, string name, AppBundle bundle, AppOrigin origin, AppSnapshot current, string? consent, CancellationToken ct)
    {
        var key = IntoChat.OS.Host.Primitives.AppRef.Of(new DigitalBrain.BrainId(scope), name).Key;
        var requires = bundle.Manifest.Requires ?? new AppRequirements();
        var added = AppConsent.Added(origin.Consented ?? current.Manifest.Requires, requires);
        var next = origin with { PublicationDigest = null };
        if (AppConsent.IsEmpty(added))
        {
            await loader.Load(scope, name, bundle, next with { Consented = origin.Consented is null || AppConsent.IsEmpty(requires) ? null : requires }, ct).ConfigureAwait(true);
            await AppInstallerHelpers.RecordAppInstallationAsync(plain, scope, name, bundle, next, current.Connections, ct).ConfigureAwait(true);
            return AppInstallOutcome.Installed(name);
        }
        if (consent != AppConsent.Of(requires)) { return AppInstallOutcome.NeedsConsent(added, requires); }
        var caller = Caller;
        if (added.SemanticTypes is { Length: > 0 } && !await IsOwner(scope, caller).ConfigureAwait(true)) { return AppInstallOutcome.Refused(OwnerOnly); }
        await loader.Load(scope, name, bundle, next with { Consented = AppConsent.IsEmpty(requires) ? null : requires }, ct).ConfigureAwait(true);
        await Grant(key, added.SemanticTypes, caller, ct).ConfigureAwait(true);
        await AppInstallerHelpers.RecordAppInstallationAsync(plain, scope, name, bundle, next, current.Connections, ct).ConfigureAwait(true);
        return AppInstallOutcome.Installed(name);
    }

    private static void ValidateInstallTarget(string name, AppRef reference, bool exact, Guid operationId)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Any(static c => !char.IsAsciiLetterLower(c) && !char.IsAsciiDigit(c) && c != '-'))
        { throw new ArgumentException("Choose an app name using lowercase letters, digits and dashes."); }
        if (!exact && name != reference.App) { throw new ArgumentException("The latest release installs under its own name."); }
        if (exact && operationId == Guid.Empty) { throw new ArgumentException("An exact release installs with a nonempty operation ID."); }
    }

    private async Task PrecompileAsync(AppBundle bundle, CancellationToken ct)
    {
        if (plain.GetService(typeof(IBehaviorScriptCompiler)) is IBehaviorScriptCompiler compiler
            && AppPackageExtensions.TryFromFiles(bundle.Name, bundle.Version, bundle.Files, bundle.Manifest.Title, bundle.Manifest.Description, logger: _logger) is { } package)
        { _ = await compiler.CompilePackageAsync(package, ct).ConfigureAwait(true); }
    }

    private IApp AppIn(string scope, string name) => AppInstallerHelpers.AppIn(plain, scope, name);
    private string RequirePerson(string refusal, Caller? caller = null) => (caller ?? Caller) is { Actor: Actor.Person } p ? p.Brain.Value : throw new UnauthorizedAccessException(refusal);
    private static Exception Gone(AppSource source, string publisher, string name) => source is AppSource.Shipped
        ? new InvalidOperationException($"{publisher}/{name} no longer ships.") : new KeyNotFoundException($"{publisher}/{name} is not in the Marketplace.");
}
