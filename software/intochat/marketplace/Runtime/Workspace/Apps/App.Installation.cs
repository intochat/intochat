using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Software.Marketplace.Runtime.Workspace.Apps;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Apps;

internal sealed partial class App
{
    public async Task<AppSnapshot> Import(SoftwareAppPackage bundle, AppOrigin? origin = null, AppInstallReceipt? installation = null)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        if (bundle.Manifest is null) { throw new InvalidDataException("App manifest is required."); }
        RequireOriginWriter(origin);
        await RequireBundleForAsync("Import", bundle).ConfigureAwait(true);
        if (installation is not null)
        {
            var reused = await TryResumeInstalledAsync(State, bundle, origin, installation).ConfigureAwait(true);
            if (reused is not null) { return reused; }
        }
        return await PerformFreshImportAsync(State, bundle, origin, installation).ConfigureAwait(true);
    }

    public async Task<AppSnapshot> Replace(SoftwareAppPackage bundle, AppOrigin? origin = null)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        if (bundle.Manifest is null) { throw new InvalidDataException("App manifest is required."); }
        RequireOriginWriter(origin);
        await this.Check("Replace",
            new AppExists(Name(), State.Manifest),
            new BundleNameIsValid(bundle.Name, Name()),
            new BundleVersionIsSemantic(bundle.Version)).ConfigureAwait(true);
        var files = bundle.Files ?? new Dictionary<string, string>(StringComparer.Ordinal);
        var spec = bundle.Spec ?? string.Empty;
        if (IsIdenticalLiveProgram(State, bundle.Version, spec, files))
        {
            return await HandleIdenticalReplaceAsync(State, bundle.Version, origin).ConfigureAwait(true);
        }
        return await ApplyReplacementBundleAsync(State, bundle, spec, files, origin).ConfigureAwait(true);
    }

    internal static bool HasProgram(AppState state)
        => state.Settings.TryGetValue(AppTrust.CompiledTypeSetting, out var ct) && !string.IsNullOrWhiteSpace(ct);

    private async Task<AppSnapshot?> TryResumeInstalledAsync(
        AppState current, SoftwareAppPackage bundle, AppOrigin? origin, AppInstallReceipt installation)
    {
        await ValidateInstallationAsync("Import", bundle, origin, installation).ConfigureAwait(true);
        if (current.Manifest is null || current.Installation != installation) { return null; }
        if (current.Edited || current.Status == AppStatus.Live) { return await Snapshot().ConfigureAwait(true); }
        var held = new SoftwareAppPackage(Name(), current.Version, current.Manifest, current.Spec, new(current.Files, StringComparer.Ordinal));
        await this.Check("Import", new InstalledCopyIsUnchanged(held, installation)).ConfigureAwait(true);
        return await LandAsync(current.Clone()).ConfigureAwait(true);
    }

    private async Task<AppSnapshot> PerformFreshImportAsync(
        AppState current, SoftwareAppPackage bundle, AppOrigin? origin, AppInstallReceipt? installation)
    {
        await this.Check("Import", new AppNameIsFree(Name(), current.Manifest)).ConfigureAwait(true);
        var manifest = bundle.Manifest.Validated();
        await CheckAgentHandleUniqueAsync(manifest.Agent?.Handle).ConfigureAwait(true);
        var next = current.Clone();
        next.BrainScopeId = BrainId();
        next.PublisherSource = CapturePublisher();
        next.Manifest = manifest;
        next.Spec = bundle.Spec ?? string.Empty;
        next.Files = bundle.Files ?? new Dictionary<string, string>(StringComparer.Ordinal);
        next.Settings = manifest.Settings.ToDictionary(s => s.Name, s => s.Default ?? string.Empty, StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(bundle.CompiledType)) { next.PutSetting(AppTrust.CompiledTypeSetting, bundle.CompiledType); }
        next.Version = bundle.Version;
        next.Installation = installation;
        Adopt(next, origin);
        await ForgetConnections(CancellationToken.None).ConfigureAwait(true);
        await Reopen().ConfigureAwait(true);
        return await LandAsync(next).ConfigureAwait(true);
    }

    private static bool IsIdenticalLiveProgram(AppState current, string version, string spec, Dictionary<string, string> files)
        => version == current.Version && spec == current.Spec && files.Count == current.Files.Count
        && files.All(file => current.Files.TryGetValue(file.Key, out var held) && held == file.Value)
        && current.Status == AppStatus.Live;

    private async Task<AppSnapshot> HandleIdenticalReplaceAsync(AppState current, string version, AppOrigin? origin)
    {
        if (origin is null || (origin with { Version = version } == current.Origin && !current.Edited))
        {
            return await Snapshot().ConfigureAwait(true);
        }
        var repackaged = origin.PackageDigest != current.Origin?.PackageDigest || (current.Edited && origin.PackageDigest is not null);
        var attached = current.Clone();
        Adopt(attached, origin);
        await Persist(attached).ConfigureAwait(true);
        await RecordFeatureAsync().ConfigureAwait(true);
        if (repackaged) { await DeployAsync().ConfigureAwait(true); }
        return await Snapshot().ConfigureAwait(true);
    }

    private async Task<AppSnapshot> ApplyReplacementBundleAsync(
        AppState current, SoftwareAppPackage bundle, string spec, Dictionary<string, string> files, AppOrigin? origin)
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
        if (origin is not null && CallerRules.IsApp(this.Caller, out _))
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
        next.PublisherSource ??= CapturePublisher();
        next.Status = AppStatus.Deploying;
        next.Refused = null;
        AdvanceProgram(next);
        Record(next);
        await Persist(next).ConfigureAwait(true);
        await EnsureAppPrincipalAsync().ConfigureAwait(true);
        try { await DeployAsync().ConfigureAwait(true); }
        catch (Exception failure)
        {
            var failed = State.Clone();
            failed.Status = AppStatus.Failed;
            failed.Activity = [.. failed.Activity.TakeLast(MaxActivity - 1), "deploy failed: " + failure.Message];
            await Persist(failed).ConfigureAwait(true);
            throw;
        }
        var live = State.Clone();
        live.Status = AppStatus.Live;
        await Persist(live).ConfigureAwait(true);
        return await Snapshot().ConfigureAwait(true);
    }

    private Task RequireBundleForAsync(string operation, SoftwareAppPackage bundle)
        => this.Check(operation, new BundleNameIsValid(bundle.Name, Name()), new BundleVersionIsSemantic(bundle.Version));

    private async Task RestoreAsync()
    {
        try { await RestoreProgramAsync().ConfigureAwait(true); }
        catch (Exception error) when (error is InvalidOperationException or IOException or InvalidDataException or JsonException or TimeoutException)
        {
            logger.LogError(error, "Could not restore the program of app {App} against the current contracts.", Key);
            await RecordRestoreFailureAsync(error.Message).ConfigureAwait(true);
        }
    }

    private async Task RecordRestoreFailureAsync(string message)
    {
        try
        {
            if (State.Manifest is null) { return; }
            var next = State.Clone();
            next.Activity = [.. next.Activity.TakeLast(MaxActivity - 1), "restore failed: " + message];
            await Persist(next).ConfigureAwait(true);
        }
        catch (Exception recording) when (recording is InvalidOperationException or IOException or TimeoutException or Orleans.Runtime.OrleansException)
        {
            logger.LogError(recording, "Could not partial record the restore failure of app {App}.", Key);
        }
    }

    private async Task RestoreProgramAsync()
    {
        if (State.Manifest is null) { return; }
        if (TryExtractPackage(Name(), State, logger) is { } package)
        {
            await DeployPackageAsync(package, CancellationToken.None).ConfigureAwait(true);
            return;
        }
        VerifyCompiledProgramType(allowRetiredShipped: true);
    }

    private async Task DeployAsync()
    {
        await RecordFeatureAsync().ConfigureAwait(true);
        if (TryExtractPackage(Name(), State, logger) is { } package)
        {
            await DeployPackageAsync(package, CancellationToken.None).ConfigureAwait(true);
            return;
        }
        VerifyCompiledProgramType(allowRetiredShipped: false);
    }

    private Task ValidateInstallationAsync(string operation, SoftwareAppPackage bundle, AppOrigin? origin, AppInstallReceipt installation)
    {
        if (this.Caller is not { For.Account: var account } caller || account != installation.AccountId || caller.Brain.Value != BrainId())
        {
            throw new UnauthorizedAccessException("An installation belongs to its initiating account and destination brain.");
        }
        return this.Check(operation, new ReceiptMatchesPublication(installation, origin, bundle, Name(), account));
    }
}
