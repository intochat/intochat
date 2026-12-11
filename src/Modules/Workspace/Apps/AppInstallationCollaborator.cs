using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Log;
using DigitalBrain.Rules;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Modules.Apps.Rules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

internal sealed class AppInstallationCollaborator(
    IServiceProvider? services,
    IHostedAppTypes? hostedAppTypes,
    ILogger<AppNeuron>? logger,
    TimeProvider clock,
    Func<AppState> readState,
    Func<string> appName,
    Func<string> brainId,
    Func<string> fullKey,
    Func<Caller?> currentCaller,
    Func<bool> isOwnerInPerson,
    Func<AppPublisher?> capturePublisher,
    Func<string, Rule[], Task> checkRules,
    Func<string?, Task> ensureAgentHandleUnique,
    Func<CancellationToken, Task> forgetConnections,
    Func<Task> reopen,
    Action<AppState> advanceProgram,
    Action<AppState> recordVersion,
    Func<AppState, Task> persist,
    Func<Task<AppSnapshot>> snapshot,
    Func<AppState, Dictionary<string, string>, AppSnapshot> describe,
    int maxActivity)
{
    private EdgeAuthority? Edge => services?.GetService<EdgeAuthority>();

    public async Task<AppSnapshot> ImportAsync(AppBundle bundle, AppOrigin? origin = null, AppInstallReceipt? installation = null)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        if (bundle.Manifest is null) { throw new InvalidDataException("App manifest is required."); }
        RequireOriginWriter(origin);
        await RequireBundleForAsync("Import", bundle).ConfigureAwait(true);
        var files = bundle.Files ?? new Dictionary<string, string>(StringComparer.Ordinal);
        var spec = bundle.Spec ?? string.Empty;
        var current = readState();
        if (installation is not null)
        {
            await ValidateInstallationAsync("Import", bundle, origin, installation).ConfigureAwait(true);
            if (current.Manifest is not null && current.Installation == installation)
            {
                if (current.Edited || current.Status == AppStatus.Live) { return await snapshot().ConfigureAwait(true); }
                var held = new AppBundle(appName(), current.Version, current.Manifest, current.Spec, new(current.Files, StringComparer.Ordinal));
                await checkRules("Import", [new InstalledCopyIsUnchanged(held, installation)]).ConfigureAwait(true);
                return await LandAsync(current.Clone()).ConfigureAwait(true);
            }
        }
        await checkRules("Import", [new AppNameIsFree(appName(), current.Manifest)]).ConfigureAwait(true);
        var manifest = bundle.Manifest.Validated();
        await ensureAgentHandleUnique(manifest.Agent?.Handle).ConfigureAwait(true);
        var next = current.Clone();
        next.BrainScopeId = brainId();
        next.PublisherSource = capturePublisher();
        next.Manifest = manifest;
        next.Spec = spec;
        next.Files = files;
        next.Settings = manifest.Settings.ToDictionary(setting => setting.Name, setting => setting.Default ?? string.Empty, StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(bundle.CompiledType))
        {
            next.PutSetting(AppTrust.CompiledTypeSetting, bundle.CompiledType);
        }
        next.Version = bundle.Version;
        next.Installation = installation;
        Adopt(next, origin);
        await forgetConnections(CancellationToken.None).ConfigureAwait(true);
        await reopen().ConfigureAwait(true);
        return await LandAsync(next).ConfigureAwait(true);
    }

    public async Task<AppSnapshot> ReplaceAsync(AppBundle bundle, AppOrigin? origin = null)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        if (bundle.Manifest is null) { throw new InvalidDataException("App manifest is required."); }
        RequireOriginWriter(origin);
        var current = readState();
        await checkRules("Replace",
        [
            new AppExists(appName(), current.Manifest),
            new BundleNameIsValid(bundle.Name, appName()),
            new BundleVersionIsSemantic(bundle.Version),
        ]).ConfigureAwait(true);
        var files = bundle.Files ?? new Dictionary<string, string>(StringComparer.Ordinal);
        var spec = bundle.Spec ?? string.Empty;
        // A retried update at the version already held, with the same program, changes nothing.
        if (bundle.Version == current.Version && spec == current.Spec
            && files.Count == current.Files.Count
            && files.All(file => current.Files.TryGetValue(file.Key, out var held) && held == file.Value)
            && current.Status == AppStatus.Live)
        {
            if (origin is null || (origin with { Version = bundle.Version } == current.Origin && !current.Edited)) { return await snapshot().ConfigureAwait(true); }
            // The same program under a different shipped package is a different running program: it is assigned.
            var repackaged = origin.PackageDigest != current.Origin?.PackageDigest || (current.Edited && origin.PackageDigest is not null);
            var attached = current.Clone();
            Adopt(attached, origin);
            await persist(attached).ConfigureAwait(true);
            await RecordFeatureAsync().ConfigureAwait(true);
            if (repackaged) { await DeployAsync().ConfigureAwait(true); }
            return await snapshot().ConfigureAwait(true);
        }
        var manifest = bundle.Manifest.Validated();
        var next = current.Clone();
        next.Manifest = manifest;
        next.Spec = spec;
        next.Files = files;
        foreach (var setting in manifest.Settings)
        { if (!next.Settings.ContainsKey(setting.Name)) { next.PutSetting(setting.Name, setting.Default ?? string.Empty); } }
        if (!string.IsNullOrWhiteSpace(bundle.CompiledType))
        {
            next.PutSetting(AppTrust.CompiledTypeSetting, bundle.CompiledType);
        }
        next.Version = bundle.Version;
        Adopt(next, origin);
        // Settings, connections and the app's stored data stay; only the program is the bundle's.
        return await LandAsync(next).ConfigureAwait(true);
    }

    private void RequireOriginWriter(AppOrigin? origin)
    {
        if (origin is not null && CallerRules.IsApp(currentCaller(), out _))
        {
            throw new UnauthorizedAccessException("Only the kernel or a person records where an app came from.");
        }
    }

    private static void Adopt(AppState next, AppOrigin? origin)
    {
        if (origin is null) { return; }
        next.Origin = origin with { Version = next.Version };
        next.Edited = false;
    }

    private async Task<AppSnapshot> LandAsync(AppState next)
    {
        next.PublisherSource ??= capturePublisher();
        next.Status = AppStatus.Deploying;
        next.Refused = null;
        advanceProgram(next);
        recordVersion(next);
        await persist(next).ConfigureAwait(true);
        await EnsureAppPrincipalAsync().ConfigureAwait(true);
        try { await DeployAsync().ConfigureAwait(true); }
        catch (Exception failure)
        {
            var failed = readState().Clone();
            failed.Status = AppStatus.Failed;
            failed.Activity = [.. failed.Activity.TakeLast(maxActivity - 1), "deploy failed: " + failure.Message];
            await persist(failed).ConfigureAwait(true);
            throw;
        }
        var live = readState().Clone();
        live.Status = AppStatus.Live;
        await persist(live).ConfigureAwait(true);
        return await snapshot().ConfigureAwait(true);
    }

    private Task RequireBundleForAsync(string operation, AppBundle bundle)
        => checkRules(operation,
        [
            new BundleNameIsValid(bundle.Name, appName()),
            new BundleVersionIsSemantic(bundle.Version),
        ]);

    public async Task RestoreAsync()
    {
        try { await RestoreProgramAsync().ConfigureAwait(true); }
        catch (Exception error)
        {
            services?.GetService<ILogger<AppNeuron>>()?.LogError(error,
                "Could not restore the program of app {App} against the current contracts.", fullKey());
            try
            {
                var current = readState();
                if (current.Manifest is not null)
                {
                    var next = current.Clone();
                    next.Activity = [.. next.Activity.TakeLast(maxActivity - 1), "restore failed: " + error.Message];
                    await persist(next).ConfigureAwait(true);
                }
            }
            catch (Exception recording)
            {
                services?.GetService<ILogger<AppNeuron>>()?.LogError(recording, "Could not record the restore failure of app {App}.", fullKey());
            }
        }
    }

    private async Task RestoreProgramAsync()
    {
        var current = readState();
        if (current.Manifest is null) { return; }
        if (TryExtractSandboxPackage(current) is { } package)
        {
            await DeploySandboxPackageAsync(package, CancellationToken.None).ConfigureAwait(true);
            return;
        }
        VerifyCompiledProgramType(allowRetiredShipped: true);
    }

    public static bool HasProgram(AppState state)
        => state.Settings.TryGetValue(AppTrust.CompiledTypeSetting, out var ct) && !string.IsNullOrWhiteSpace(ct);

    public async Task DeployAsync()
    {
        await RecordFeatureAsync().ConfigureAwait(true);
        if (TryExtractSandboxPackage(readState()) is { } package)
        {
            await DeploySandboxPackageAsync(package, CancellationToken.None).ConfigureAwait(true);
            return;
        }
        VerifyCompiledProgramType(allowRetiredShipped: false);
    }

    private void VerifyCompiledProgramType(bool allowRetiredShipped = false)
    {
        var current = readState();
        if (!current.Settings.TryGetValue(AppTrust.CompiledTypeSetting, out var typeName)
            || string.IsNullOrWhiteSpace(typeName))
        {
            return;
        }

        var hosted = hostedAppTypes ?? services?.GetService<IHostedAppTypes>();
        var name = appName();
        var isUneditedShipped = ShippedApps.Is(describe(current, []), name);
        if (hosted is not null && isUneditedShipped && hosted.IsHostLoaded(name))
        {
            return;
        }

        var resolved = Type.GetType(typeName, throwOnError: false)
            ?? AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType(typeName, throwOnError: false))
                .FirstOrDefault(type => type is not null);
        if (resolved is not null)
        {
            return;
        }

        if (allowRetiredShipped
            && isUneditedShipped
            && hosted is not null
            && !hosted.IsHostLoaded(name)
            && !ShippedApps.Roots.Contains(name))
        {
            (logger ?? services?.GetService<ILogger<AppNeuron>>())?.LogInformation(
                "Skipping restore of retired shipped app {App}; compiled type '{Type}' is no longer hosted.",
                fullKey(),
                typeName);
            return;
        }

        throw new InvalidOperationException($"Compiled app type '{typeName}' could not be resolved.");
    }

    private AppPackage? TryExtractSandboxPackage(AppState state)
        => AppPackageExtensions.TryFromFiles(
            appName(),
            state.Version,
            state.Files,
            state.Manifest?.Title,
            state.Manifest?.Description,
            state.Publisher ?? state.Origin?.Publisher);

    private async Task DeploySandboxPackageAsync(AppPackage package, CancellationToken cancellationToken)
    {
        var compiler = services?.GetService<AppPackageCompiler>();
        var bridge = services?.GetService<ISandboxRuntimeBridge>();
        if (compiler is null || bridge is null) { return; }

        var name = appName();
        var compiled = await Task.Run(() => compiler.Compile(package), cancellationToken).ConfigureAwait(true);
        if (!compiled.Succeeded)
        {
            throw new InvalidOperationException($"Failed to compile app '{name}': {string.Join("; ", compiled.Errors)}");
        }

        var compiledPackage = compiled.EnrichedPackage ?? package;
        var settingsJson = System.Text.Json.JsonSerializer.Serialize(readState().Settings);
        var deployment = await bridge.DeployPackageAsync(
            brainId(),
            compiledPackage,
            compiled.AssemblyBytes,
            stateJson: null,
            settingsJson: settingsJson,
            cancellationToken: cancellationToken).ConfigureAwait(true);
        if (!deployment.Succeeded)
        {
            throw new InvalidOperationException(deployment.Error ?? $"Sandbox failed to deploy '{name}'.");
        }
    }

    public async Task RecordFeatureAsync()
    {
        var current = readState();
        var brain = brainId();
        if (services?.GetService<IKernel>() is not { } kernel || current.Manifest is null || brain.Length == 0) { return; }
        var feature = new Feature(appName(), current.Version, current.Origin?.Publisher ?? brain);
        await kernel.LoadFeature(brain, feature, []).ConfigureAwait(true);
    }

    private Task ValidateInstallationAsync(string operation, AppBundle bundle, AppOrigin? origin, AppInstallReceipt installation)
    {
        if (currentCaller() is not { For.Account: var account } caller || account != installation.AccountId
            || caller.Brain.Value != brainId())
        { throw new UnauthorizedAccessException("An installation belongs to its initiating account and destination brain."); }
        return checkRules(operation, [new ReceiptMatchesPublication(installation, origin, bundle, appName(), account)]);
    }

    public async Task EnsureAppPrincipalAsync()
    {
        var current = readState();
        if (services?.GetService<ICapabilityBroker>() is not { } broker || current.Manifest is not { } manifest) { return; }
        var brain = brainId();
        if (!isOwnerInPerson()) { return; }
        try
        {
            var directory = await broker.Identity().ConfigureAwait(true);
            var account = await directory.OwnerOfBrain(brain).ConfigureAwait(true);
            if (account is null) { return; }
            var principalId = AppPrincipal.Id(fullKey());
            if (await directory.Membership(brain, principalId).ConfigureAwait(true) is { Role: MemberRole.App }) { return; }
            using (Edge?.EnterInProcess())
            {
                await directory.EnsureMember(new Member
                {
                    PrincipalId = principalId,
                    AccountId = account.AccountId,
                    BrainId = brain,
                    Role = MemberRole.App,
                    DisplayName = manifest.Title,
                    JoinedAt = clock.GetUtcNow(),
                }).ConfigureAwait(true);
            }
        }
        catch (Exception error) when (error is InvalidOperationException or UnauthorizedAccessException)
        {
            var log = services?.GetService<ILoggerFactory>()?.CreateLogger<AppNeuron>() ?? global::Microsoft.Extensions.Logging.Abstractions.NullLogger<AppNeuron>.Instance;
            log.LogSwallowed(error, "ensuring optional app principal");
        }
    }

    public async Task RemoveAppPrincipalAsync()
    {
        if (services?.GetService<ICapabilityBroker>() is not { } broker) { return; }
        var brain = brainId();
        if (!isOwnerInPerson()) { return; }
        var principal = AppPrincipal.Id(fullKey());
        try
        {
            var directory = await broker.Identity().ConfigureAwait(true);
            var account = await directory.OwnerOfBrain(brain).ConfigureAwait(true);
            if (account is null) { return; }
            if (await directory.Membership(brain, principal).ConfigureAwait(true) is not { Role: MemberRole.App }) { return; }
            using (Edge?.EnterInProcess())
            {
                await directory.RemovePrincipalMember(brain, principal).ConfigureAwait(true);
            }
        }
        catch (Exception error) when (error is InvalidOperationException or UnauthorizedAccessException)
        {
            var log = services?.GetService<ILoggerFactory>()?.CreateLogger<AppNeuron>() ?? global::Microsoft.Extensions.Logging.Abstractions.NullLogger<AppNeuron>.Instance;
            log.LogSwallowed(error, "removing optional app principal");
        }
    }
}
