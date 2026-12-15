using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Units;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Idn = DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;

namespace IntoChat.OS.Modules.Apps;

// The one way an app crosses brains: a listed bundle goes into the caller's brain through the
// feature loader. A person's bundle is read through ExportPublished, which is public; a feature
// comes from the shipped catalog. An app that reads data installs only for the brain's owner.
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
            // The publication (fork) path: refused before loader.Create makes the copy.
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
        return AppInstallOutcome.Installed(bundle.Name);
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
        if ((await app.Read().WaitAsync(ct)).Manifest.Title.Length == 0) { return false; }
        await app.Delete().WaitAsync(ct);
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
            return AppInstallOutcome.Installed(name);
        }
        if (request.Consent != AppConsent.Of(requires)) { return AppInstallOutcome.NeedsConsent(added, requires); }
        var caller = Caller;
        if (added.SemanticTypes is { Length: > 0 } && !await IsOwner(scope, caller)) { return AppInstallOutcome.Refused(OwnerOnly); }
        await loader.Load(scope, name, bundle, next with { Consented = Recorded(requires) }, ct);
        await Grant(key, added.SemanticTypes, caller, ct);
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

    /// <summary>
    /// Installs a Marketplace <see cref="ExperienceBundle"/> after verifying its deterministic SHA-256 digest against
    /// <paramref name="approvedSha256"/>, mounting all included C# behavior scripts on <see cref="IBehaviorHost"/>,
    /// activating included Screen apps in <see cref="IInstalledApps"/>, and seeding <see cref="ExperienceOwnerRule"/>s
    /// into <see cref="IMemory"/> under <c>scope: $"experience:{experienceId}"</c>.
    /// </summary>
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
    /// <paramref name="approvedSha256"/>.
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

        var brainId = new BrainId(scope);
        var mountedScripts = new List<string>();
        var activatedScreens = new List<string>();
        var seededRuleIds = new List<string>();

        var behaviorHost = explicitBehaviorHost ?? BehaviorHostIn(brainId);
        try
        {
            foreach (var script in bundle.Scripts ?? [])
            {
                if (string.IsNullOrWhiteSpace(script.ScriptId))
                {
                    continue;
                }

                var source = script.Source ?? string.Empty;
                var scriptSha = BehaviorScriptCompilation.ComputeSha256(source);
                if (!string.IsNullOrWhiteSpace(script.Sha256)
                    && !string.Equals(script.Sha256, scriptSha, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"Script '{script.ScriptId}' digest did not match its source.");
                }

                var mountResult = await behaviorHost.Mount(
                    script.ScriptId,
                    source,
                    scriptSha,
                    experienceId: experienceId,
                    ct: ct).WaitAsync(ct).ConfigureAwait(true);

                if (!mountResult.Succeeded)
                {
                    var errorText = mountResult.Errors.Length > 0 ? string.Join("; ", mountResult.Errors) : "Behavior mount failed.";
                    throw new InvalidOperationException($"Could not mount script '{script.ScriptId}': {errorText}");
                }

                var mountedId = mountResult.Manifest?.ScriptId ?? script.ScriptId;
                mountedScripts.Add(mountedId);

                try
                {
                    var featureText = MatchFeatureForScript(bundle.FeatureFiles, mountedId);
                    var skill = explicitSkillResolver is not null
                        ? explicitSkillResolver(mountedId)
                        : SkillIn(brainId, mountedId);
                    if (skill is not null)
                    {
                        await skill
                            .SyncInstalled(new SkillInstalledSeed(
                                Title: bundle.Manifest.Title,
                                Summary: bundle.Manifest.Summary,
                                CSharpSource: source,
                                FeatureText: featureText,
                                Sha256: scriptSha,
                                ConsentedContracts: bundle.RequiredContracts ?? []), ct)
                            .WaitAsync(ct)
                            .ConfigureAwait(true);
                    }
                }
                catch (Exception skillError) when (skillError is not OperationCanceledException)
                {
                    Warn_Skill_registry_neuron_is_optional_in(_logger, skillError);
                }
            }

            foreach (var rawScreenKey in bundle.ScreenAppKeys ?? [])
            {
                var screenKey = rawScreenKey?.Trim();
                if (string.IsNullOrWhiteSpace(screenKey))
                {
                    continue;
                }

                await ActivateExperienceScreenAsync(scope, bundle, screenKey, ct).ConfigureAwait(true);
                activatedScreens.Add(screenKey);
            }

            if (activatedScreens.Count > 0)
            {
                _ = await InstalledAppsIn(brainId)
                    .List().WaitAsync(ct).ConfigureAwait(true);
            }

            if (bundle.OwnerRules is { Length: > 0 })
            {
                var memory = MemoryIn(brainId);
                var memoryScope = $"experience:{experienceId}";
                var existingRules = await memory.ListRules(memoryScope, ct).WaitAsync(ct).ConfigureAwait(true);
                foreach (var oldRule in existingRules)
                {
                    await memory.Delete(oldRule.Id, ct).WaitAsync(ct).ConfigureAwait(true);
                }

                foreach (var rule in bundle.OwnerRules)
                {
                    if (string.IsNullOrWhiteSpace(rule.Subject) || string.IsNullOrWhiteSpace(rule.RuleText))
                    {
                        continue;
                    }

                    var importance = Math.Clamp(rule.Importance, 1, 10);
                    var savedRule = await memory.RememberRule(rule.Subject.Trim(), rule.RuleText.Trim(), scope: memoryScope, importance: importance)
                        .WaitAsync(ct).ConfigureAwait(true);
                    seededRuleIds.Add(savedRule.Id);
                }
            }

            await TrySeedExperienceResonanceAsync(brainId, experienceId, bundle, explicitResonanceField, ct).ConfigureAwait(true);
        }
        catch (Exception error) when (error is InvalidOperationException or InvalidDataException)
        {
            foreach (var scriptId in mountedScripts)
            {
                try
                {
                    await behaviorHost.Unmount(scriptId, ct).WaitAsync(ct).ConfigureAwait(true);
                }
                catch (Exception cleanupError) when (cleanupError is not OperationCanceledException)
                {
                    Warn_Failed_to_unmount_script_during_Expe(_logger, cleanupError);
                }
            }

            return ExperienceInstallOutcome.Refused(experienceId, error.Message);
        }

        return ExperienceInstallOutcome.Installed(
            experienceId,
            computedSha,
            [.. mountedScripts],
            [.. activatedScreens],
            [.. seededRuleIds]);
    }

    /// <summary>
    /// Uninstalls an Experience from the current person's brain, unmounting its behavior scripts from
    /// <see cref="IBehaviorHost"/> and removing its seeded <c>OwnerRules</c> from <see cref="IMemory"/>.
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
        var scope = RequirePerson("Only you can uninstall Experiences.", explicitCaller ?? Caller);
        var brainId = new BrainId(scope);

        var behaviorHost = explicitBehaviorHost ?? BehaviorHostIn(brainId);
        var mounted = await behaviorHost.ListMounted(ct).WaitAsync(ct).ConfigureAwait(true);
        var scriptIds = new HashSet<string>(record?.MountedScripts ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var item in mounted)
        {
            if (string.Equals(item.ExperienceId, normalizedId, StringComparison.OrdinalIgnoreCase))
            {
                scriptIds.Add(item.ScriptId);
            }
        }

        var removedAny = false;
        foreach (var scriptId in scriptIds)
        {
            if (await behaviorHost.Unmount(scriptId, ct).WaitAsync(ct).ConfigureAwait(true))
            {
                removedAny = true;
            }
        }

        try
        {
            var memory = MemoryIn(brainId);
            var memoryScope = $"experience:{normalizedId}";
            var rules = await memory.ListRules(memoryScope, ct).WaitAsync(ct).ConfigureAwait(true);
            var ruleIds = new HashSet<string>(record?.SeededRuleIds ?? [], StringComparer.Ordinal);
            foreach (var r in rules)
            {
                ruleIds.Add(r.Id);
            }
            foreach (var ruleId in ruleIds)
            {
                if (await memory.Delete(ruleId, ct).WaitAsync(ct).ConfigureAwait(true))
                {
                    removedAny = true;
                }
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Memory_neuron_is_optional_in_minimal(_logger, error);
        }

        foreach (var screenKey in record?.ActivatedScreens ?? [])
        {
            if (string.IsNullOrWhiteSpace(screenKey) || ShippedApps.Roots.Contains(screenKey))
            {
                continue;
            }

            var existing = await AppIn(scope, screenKey).Read().WaitAsync(ct).ConfigureAwait(true);
            if (existing.Origin is { Publisher: var pub } && string.Equals(pub, record?.Publisher, StringComparison.OrdinalIgnoreCase))
            {
                await AppIn(scope, screenKey).Delete().WaitAsync(ct).ConfigureAwait(true);
                removedAny = true;
            }
        }

        await TryInhibitExperienceResonanceAsync(brainId, normalizedId, scriptIds, explicitResonanceField, ct).ConfigureAwait(true);

        return removedAny || record is not null;
    }

    private IBehaviorHost BehaviorHostIn(BrainId brainId)
    {
        var id = new NeuronId(brainId, "behavior.host", IBehaviorHost.DefaultKey);
        return plain.GetService(typeof(INeuronProxies)) is INeuronProxies proxies
            ? proxies.Get<IBehaviorHost>(id)
            : SiloNeurons.Get<IBehaviorHost>(plain, id);
    }

    private IInstalledApps InstalledAppsIn(BrainId brainId)
    {
        var id = new NeuronId(brainId, "apps.installed", IInstalledApps.DefaultKey);
        return plain.GetService(typeof(INeuronProxies)) is INeuronProxies proxies
            ? proxies.Get<IInstalledApps>(id)
            : SiloNeurons.Get<IInstalledApps>(plain, id);
    }

    private IMemory MemoryIn(BrainId brainId)
    {
        var id = new NeuronId(brainId, "ai.memory", IMemory.DefaultKey);
        return plain.GetService(typeof(INeuronProxies)) is INeuronProxies proxies
            ? proxies.Get<IMemory>(id)
            : SiloNeurons.Get<IMemory>(plain, id);
    }

    private ISkill SkillIn(BrainId brainId, string skillId)
    {
        var id = new NeuronId(brainId, "workspace.skill", IScriptCursor.Name(skillId));
        return plain.GetService(typeof(INeuronProxies)) is INeuronProxies proxies
            ? proxies.Get<ISkill>(id)
            : SiloNeurons.Get<ISkill>(plain, id);
    }

    private IResonanceField ResonanceFieldIn(BrainId brainId)
    {
        var id = new NeuronId(brainId, "ai.resonance", IResonanceField.DefaultKey);
        return plain.GetService(typeof(INeuronProxies)) is INeuronProxies proxies
            ? proxies.Get<IResonanceField>(id)
            : SiloNeurons.Get<IResonanceField>(plain, id);
    }

    private static string NormalizeExperienceSlug(string experienceId)
    {
        var raw = experienceId.Trim().ToLowerInvariant();
        var sb = new System.Text.StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            sb.Append(char.IsLetterOrDigit(ch) ? ch : '-');
        }

        return sb.ToString().Trim('-');
    }

    private async Task TrySeedExperienceResonanceAsync(
        BrainId brainId,
        string experienceId,
        ExperienceBundle bundle,
        IResonanceField? explicitResonanceField,
        CancellationToken ct)
    {
        try
        {
            var resonance = explicitResonanceField ?? ResonanceFieldIn(brainId);
            if (bundle.Expertise is not null)
            {
                _ = await resonance.ImportExperienceExpertise(bundle.Expertise, experienceAnchor: $"experience:{experienceId}", ct: ct)
                    .WaitAsync(ct).ConfigureAwait(true);
            }

            if (bundle.OwnerRules is { Length: > 0 })
            {
                var slug = NormalizeExperienceSlug(experienceId);
                var ruleIndex = 0;
                foreach (var rule in bundle.OwnerRules)
                {
                    if (string.IsNullOrWhiteSpace(rule.Subject) || string.IsNullOrWhiteSpace(rule.RuleText))
                    {
                        continue;
                    }

                    ruleIndex++;
                    var knotId = $"zettel:exp-{slug}-rule-{ruleIndex}";
                    _ = await resonance.Observe(
                        new KnotObservation(
                            PrimaryKnotId: knotId,
                            Modality: DigitalBrain.Graph.KnotModality.StablePattern,
                            ContentCasSha256: null,
                            EnvironmentAnchor: $"experience:{experienceId}",
                            TiedKnotIds: [],
                            OutcomeScore: 1.15f,
                            Summary: $"{rule.Subject.Trim()}: {rule.RuleText.Trim()}"),
                        ct).WaitAsync(ct).ConfigureAwait(true);
                }
            }

            if (bundle.Scripts is { Length: > 0 })
            {
                _ = await resonance.SyncMountedSkills(ct).WaitAsync(ct).ConfigureAwait(true);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Resonance_field_neuron_is_optional_i(_logger, error);
        }
    }

    private async Task TryInhibitExperienceResonanceAsync(
        BrainId brainId,
        string experienceId,
        IReadOnlyCollection<string> scriptIds,
        IResonanceField? explicitResonanceField,
        CancellationToken ct)
    {
        try
        {
            var resonance = explicitResonanceField ?? ResonanceFieldIn(brainId);
            var slug = NormalizeExperienceSlug(experienceId);
            var candidateKnots = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 1; i <= 8; i++)
            {
                candidateKnots.Add($"zettel:exp-{slug}-rule-{i}");
            }

            foreach (var scriptId in scriptIds)
            {
                if (!string.IsNullOrWhiteSpace(scriptId))
                {
                    candidateKnots.Add($"skill:{scriptId.Trim()}");
                }
            }

            if (candidateKnots.Count > 0)
            {
                _ = await resonance.Inhibit(
                    new KnotInhibition(
                        TriggerKnotId: $"experience:uninstall:{slug}",
                        RetiredKnotIds: [.. candidateKnots],
                        Weight: -1.0f,
                        Reason: $"Experience '{experienceId}' uninstalled."),
                    ct).WaitAsync(ct).ConfigureAwait(true);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Resonance_field_neuron_is_optional_i_1(_logger, error);
        }
    }

    private static string MatchFeatureForScript(ExperienceFeatureFile[]? features, string scriptId)
    {
        if (features is not { Length: > 0 })
        {
            return string.Empty;
        }

        var baseName = scriptId.Contains('/', StringComparison.Ordinal)
            ? scriptId[(scriptId.LastIndexOf('/') + 1)..]
            : scriptId;
        var expectedFile = baseName + ".feature";
        var exact = Array.Find(features, f =>
            string.Equals(Path.GetFileName(f.Path), expectedFile, StringComparison.OrdinalIgnoreCase)
            || string.Equals(f.Path, expectedFile, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return exact.Content ?? string.Empty;
        }

        var partial = Array.Find(features, f =>
            Path.GetFileNameWithoutExtension(f.Path).Contains(baseName, StringComparison.OrdinalIgnoreCase));
        if (partial is not null)
        {
            return partial.Content ?? string.Empty;
        }

        return features[0].Content ?? string.Empty;
    }

    private async Task ActivateExperienceScreenAsync(
        string scope,
        ExperienceBundle bundle,
        string screenKey,
        CancellationToken ct)
    {
        if (await catalog.Find(ShippedApps.Publisher, screenKey).ConfigureAwait(true) is { } shippedBundle)
        {
            await loader.Load(scope, screenKey, shippedBundle, new AppOrigin(ShippedApps.Publisher, new AppSource.Shipped(), screenKey, shippedBundle.Version), ct).ConfigureAwait(true);
            return;
        }

        if (await marketplace.Read(bundle.Manifest.Publisher, screenKey, ct).ConfigureAwait(true) is { } listed)
        {
            var listedBundle = await Bundle(listed.Source, listed.Publisher, screenKey, ct).ConfigureAwait(true);
            await loader.Load(scope, screenKey, listedBundle, new AppOrigin(listed.Publisher, listed.Source, screenKey, listedBundle.Version), ct).ConfigureAwait(true);
            return;
        }

        var existing = await AppIn(scope, screenKey).Read().WaitAsync(ct).ConfigureAwait(true);
        if (existing.Manifest.Title.Length > 0)
        {
            return;
        }

        var title = string.Join(' ', screenKey.Split(['-', '_', '.'], StringSplitOptions.RemoveEmptyEntries)
            .Select(static p => char.ToUpperInvariant(p[0]) + p[1..]));
        if (string.IsNullOrWhiteSpace(title))
        {
            title = bundle.Manifest.Title;
        }

        var screenBundle = new AppBundle(
            screenKey,
            bundle.Manifest.Version,
            new AppManifest(
                title,
                bundle.Manifest.Summary,
                [],
                [],
                [],
                Icon: bundle.Manifest.Icon,
                Category: string.IsNullOrWhiteSpace(bundle.Manifest.Category) ? "Experience" : bundle.Manifest.Category),
            string.Empty,
            new Dictionary<string, string>(StringComparer.Ordinal));
        var origin = new AppOrigin(bundle.Manifest.Publisher, new AppSource.Brain(bundle.Manifest.Publisher, scope), screenKey, bundle.Manifest.Version);
        await AppIn(scope, screenKey).Import(screenBundle, origin).WaitAsync(ct).ConfigureAwait(true);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skill registry neuron is optional in minimal test hosts.")]
    private static partial void Warn_Skill_registry_neuron_is_optional_in(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to unmount script during Experience install rollback.")]
    private static partial void Warn_Failed_to_unmount_script_during_Expe(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Memory neuron is optional in minimal test hosts.")]
    private static partial void Warn_Memory_neuron_is_optional_in_minimal(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Resonance field neuron is optional in minimal test hosts during Experience install.")]
    private static partial void Warn_Resonance_field_neuron_is_optional_i(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Resonance field neuron is optional in minimal test hosts during Experience uninstall.")]
    private static partial void Warn_Resonance_field_neuron_is_optional_i_1(ILogger logger, Exception exception);
}
