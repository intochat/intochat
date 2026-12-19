using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Rules;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Modules.Apps.Rules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

internal sealed partial class AppInstallationCollaborator(
    IServiceProvider? services,
    IHostedAppTypes? hostedAppTypes,
    ILogger<AppNeuron> logger,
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
    private readonly AppSandboxDeployer _deployer = new(services, logger, clock, readState, appName, brainId, fullKey, isOwnerInPerson);

    public async Task<AppSnapshot> ImportAsync(AppBundle bundle, AppOrigin? origin = null, AppInstallReceipt? installation = null)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        if (bundle.Manifest is null) { throw new InvalidDataException("App manifest is required."); }
        RequireOriginWriter(origin);
        await RequireBundleForAsync("Import", bundle).ConfigureAwait(true);
        var current = readState();
        if (installation is not null)
        {
            var reused = await TryResumeInstalledAsync(current, bundle, origin, installation).ConfigureAwait(true);
            if (reused is not null) { return reused; }
        }
        return await PerformFreshImportAsync(current, bundle, origin, installation).ConfigureAwait(true);
    }

    private async Task<AppSnapshot?> TryResumeInstalledAsync(
        AppState current, AppBundle bundle, AppOrigin? origin, AppInstallReceipt installation)
    {
        await ValidateInstallationAsync("Import", bundle, origin, installation).ConfigureAwait(true);
        if (current.Manifest is null || current.Installation != installation) { return null; }
        if (current.Edited || current.Status == AppStatus.Live) { return await snapshot().ConfigureAwait(true); }
        var held = new AppBundle(appName(), current.Version, current.Manifest, current.Spec, new(current.Files, StringComparer.Ordinal));
        await checkRules("Import", [new InstalledCopyIsUnchanged(held, installation)]).ConfigureAwait(true);
        return await LandAsync(current.Clone()).ConfigureAwait(true);
    }

    private async Task<AppSnapshot> PerformFreshImportAsync(
        AppState current, AppBundle bundle, AppOrigin? origin, AppInstallReceipt? installation)
    {
        await checkRules("Import", [new AppNameIsFree(appName(), current.Manifest)]).ConfigureAwait(true);
        var manifest = bundle.Manifest.Validated();
        await ensureAgentHandleUnique(manifest.Agent?.Handle).ConfigureAwait(true);
        var next = current.Clone();
        next.BrainScopeId = brainId();
        next.PublisherSource = capturePublisher();
        next.Manifest = manifest;
        next.Spec = bundle.Spec ?? string.Empty;
        next.Files = bundle.Files ?? new Dictionary<string, string>(StringComparer.Ordinal);
        next.Settings = manifest.Settings.ToDictionary(s => s.Name, s => s.Default ?? string.Empty, StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(bundle.CompiledType)) { next.PutSetting(AppTrust.CompiledTypeSetting, bundle.CompiledType); }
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
        if (IsIdenticalLiveProgram(current, bundle.Version, spec, files))
        {
            return await HandleIdenticalReplaceAsync(current, bundle.Version, origin).ConfigureAwait(true);
        }
        return await ApplyReplacementBundleAsync(current, bundle, spec, files, origin).ConfigureAwait(true);
    }

    private static bool IsIdenticalLiveProgram(AppState current, string version, string spec, Dictionary<string, string> files)
        => version == current.Version && spec == current.Spec && files.Count == current.Files.Count
        && files.All(file => current.Files.TryGetValue(file.Key, out var held) && held == file.Value)
        && current.Status == AppStatus.Live;

    private async Task<AppSnapshot> HandleIdenticalReplaceAsync(AppState current, string version, AppOrigin? origin)
    {
        if (origin is null || (origin with { Version = version } == current.Origin && !current.Edited))
        {
            return await snapshot().ConfigureAwait(true);
        }
        var repackaged = origin.PackageDigest != current.Origin?.PackageDigest || (current.Edited && origin.PackageDigest is not null);
        var attached = current.Clone();
        Adopt(attached, origin);
        await persist(attached).ConfigureAwait(true);
        await _deployer.RecordFeatureAsync().ConfigureAwait(true);
        if (repackaged) { await DeployAsync().ConfigureAwait(true); }
        return await snapshot().ConfigureAwait(true);
    }

    private async Task<AppSnapshot> ApplyReplacementBundleAsync(
        AppState current, AppBundle bundle, string spec, Dictionary<string, string> files, AppOrigin? origin)
    {
        var manifest = bundle.Manifest.Validated();
        var next = current.Clone();
        next.Manifest = manifest;
        next.Spec = spec;
        next.Files = files;
        foreach (var setting in manifest.Settings)
        {
            if (!next.Settings.ContainsKey(setting.Name)) { next.PutSetting(setting.Name, setting.Default ?? string.Empty); }
        }
        if (!string.IsNullOrWhiteSpace(bundle.CompiledType)) { next.PutSetting(AppTrust.CompiledTypeSetting, bundle.CompiledType); }
        next.Version = bundle.Version;
        Adopt(next, origin);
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
        await _deployer.EnsureAppPrincipalAsync().ConfigureAwait(true);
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
        => checkRules(operation, [new BundleNameIsValid(bundle.Name, appName()), new BundleVersionIsSemantic(bundle.Version)]);

    public async Task RestoreAsync()
    {
        try { await RestoreProgramAsync().ConfigureAwait(true); }
        catch (Exception error)
        {
            logger.LogError(error, "Could not restore the program of app {App} against the current contracts.", fullKey());
            await RecordRestoreFailureAsync(error.Message).ConfigureAwait(true);
        }
    }

    private async Task RecordRestoreFailureAsync(string message)
    {
        try
        {
            var current = readState();
            if (current.Manifest is null) { return; }
            var next = current.Clone();
            next.Activity = [.. next.Activity.TakeLast(maxActivity - 1), "restore failed: " + message];
            await persist(next).ConfigureAwait(true);
        }
        catch (Exception recording)
        {
            logger.LogError(recording, "Could not partial record the restore failure of app {App}.", fullKey());
        }
    }

    private async Task RestoreProgramAsync()
    {
        var current = readState();
        if (current.Manifest is null) { return; }
        if (_deployer.TryExtractPackage(current) is { } package)
        {
            await _deployer.DeployPackageAsync(package, CancellationToken.None).ConfigureAwait(true);
            return;
        }
        VerifyCompiledProgramType(allowRetiredShipped: true);
    }

    public static bool HasProgram(AppState state)
        => state.Settings.TryGetValue(AppTrust.CompiledTypeSetting, out var ct) && !string.IsNullOrWhiteSpace(ct);

    public async Task DeployAsync()
    {
        await _deployer.RecordFeatureAsync().ConfigureAwait(true);
        if (_deployer.TryExtractPackage(readState()) is { } package)
        {
            await _deployer.DeployPackageAsync(package, CancellationToken.None).ConfigureAwait(true);
            return;
        }
        VerifyCompiledProgramType(allowRetiredShipped: false);
    }

    private void VerifyCompiledProgramType(bool allowRetiredShipped)
    {
        var current = readState();
        if (!current.Settings.TryGetValue(AppTrust.CompiledTypeSetting, out var typeName) || string.IsNullOrWhiteSpace(typeName))
        {
            return;
        }
        var hosted = hostedAppTypes ?? services?.GetService<IHostedAppTypes>();
        var name = appName();
        var isUneditedShipped = ShippedApps.Is(describe(current, []), name);
        if (hosted is not null && isUneditedShipped && hosted.IsHostLoaded(name)) { return; }
        if (CompiledApps.IsRegisteredCompiledType(typeName)) { return; }
        if (allowRetiredShipped && isUneditedShipped && hosted is not null && !hosted.IsHostLoaded(name) && !ShippedApps.Roots.Contains(name))
        {
            logger.LogInformation("Skipping restore of retired shipped app {App}; compiled type '{Type}' is no longer hosted.", fullKey(), typeName);
            return;
        }
        throw new InvalidOperationException($"Compiled app type '{typeName}' could not be resolved.");
    }

    public Task RemoveAppPrincipalAsync() => _deployer.RemoveAppPrincipalAsync();

    private Task ValidateInstallationAsync(string operation, AppBundle bundle, AppOrigin? origin, AppInstallReceipt installation)
    {
        if (currentCaller() is not { For.Account: var account } caller || account != installation.AccountId || caller.Brain.Value != brainId())
        {
            throw new UnauthorizedAccessException("An installation belongs to its initiating account and destination brain.");
        }
        return checkRules(operation, [new ReceiptMatchesPublication(installation, origin, bundle, appName(), account)]);
    }
}
