using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.SystemLifecycle.Domain;

/// <summary>
/// Guard evaluated before an idle auto-restart is allowed to proceed.
/// Ensures updates never interrupt an active voice call, recording, or running tool.
/// </summary>
public interface IUpdateIdleActivityGuard
{
    bool HasActiveVoiceCall { get; }
    bool HasActiveRecording { get; }
    bool HasActiveToolRun { get; }

    bool IsSafeToAutoRestart => !HasActiveVoiceCall && !HasActiveRecording && !HasActiveToolRun;
}

/// <summary>Default idle activity guard backed by pluggable predicates.</summary>
public sealed class DelegateUpdateIdleActivityGuard(
    Func<bool>? hasActiveVoiceCall = null,
    Func<bool>? hasActiveRecording = null,
    Func<bool>? hasActiveToolRun = null) : IUpdateIdleActivityGuard
{
    public bool HasActiveVoiceCall => hasActiveVoiceCall?.Invoke() ?? false;
    public bool HasActiveRecording => hasActiveRecording?.Invoke() ?? false;
    public bool HasActiveToolRun => hasActiveToolRun?.Invoke() ?? false;
}

/// <summary>
/// Hosted background service that silently checks for and stages verified OS/desktop updates
/// (5 minutes post-boot, then every 4 hours) and optionally triggers an idle-safe restart.
/// </summary>
public sealed class BackgroundUpdateScheduler : BackgroundService
{
    public static readonly TimeSpan DefaultInitialDelay = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan DefaultCheckInterval = TimeSpan.FromHours(4);

    private readonly ISystemUpdateApplier _applier;
    private readonly SystemLifecycleOptions _options;
    private readonly IUpdateIdleActivityGuard _idleGuard;
    private readonly Func<string> _getCurrentVersion;
    private readonly Func<long> _getMinimumSecurityEpoch;
    private readonly Func<CancellationToken, Task<IReadOnlyList<Uri>>> _resolvePeerUris;
    private readonly TimeSpan _initialDelay;
    private readonly TimeSpan _checkInterval;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;

    public BackgroundUpdateScheduler(
        ISystemUpdateApplier applier,
        SystemLifecycleOptions options,
        IUpdateIdleActivityGuard? idleGuard = null,
        Func<string>? getCurrentVersion = null,
        Func<long>? getMinimumSecurityEpoch = null,
        Func<CancellationToken, Task<IReadOnlyList<Uri>>>? resolvePeerUris = null,
        TimeSpan? initialDelay = null,
        TimeSpan? checkInterval = null,
        TimeProvider? timeProvider = null,
        ILogger<BackgroundUpdateScheduler>? logger = null)
    {
        _applier = applier ?? throw new ArgumentNullException(nameof(applier));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _idleGuard = idleGuard ?? new DelegateUpdateIdleActivityGuard();
        _getCurrentVersion = getCurrentVersion ?? (() => "1.0.0");
        _getMinimumSecurityEpoch = getMinimumSecurityEpoch ?? (() => 1L);
        _resolvePeerUris = resolvePeerUris ?? (_ => Task.FromResult<IReadOnlyList<Uri>>([]));
        _initialDelay = initialDelay ?? DefaultInitialDelay;
        _checkInterval = checkInterval ?? DefaultCheckInterval;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger<BackgroundUpdateScheduler>.Instance;
    }

    public SignedOsReleaseManifest? LastStagedManifest { get; private set; }
    public DateTimeOffset? LastCheckedUtc { get; private set; }
    public bool LastAutoRestartDeferredByActivity { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.BackgroundUpdatesEnabled || _options.OfflineMode)
        {
            _logger.LogDebug("BackgroundUpdateScheduler disabled (enabled={Enabled}, offline={Offline}).",
                _options.BackgroundUpdatesEnabled, _options.OfflineMode);
            return;
        }

        try
        {
            if (_initialDelay > TimeSpan.Zero)
            {
                await Task.Delay(_initialDelay, _timeProvider, stoppingToken).ConfigureAwait(false);
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                await RunCycleAsync(stoppingToken).ConfigureAwait(false);
                await Task.Delay(_checkInterval, _timeProvider, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal graceful shutdown.
        }
    }

    /// <summary>
    /// Executes a single silent check -> stage -> optional idle-safe auto-restart cycle.
    /// Returns <see langword="true"/> if an update was staged during this cycle.
    /// </summary>
    public async Task<bool> RunCycleAsync(CancellationToken ct = default)
    {
        if (!_options.BackgroundUpdatesEnabled || _options.OfflineMode)
        {
            return false;
        }

        LastAutoRestartDeferredByActivity = false;
        LastCheckedUtc = _timeProvider.GetUtcNow();

        try
        {
            var peerUris = await _resolvePeerUris(ct).ConfigureAwait(false);
            var currentVersion = _getCurrentVersion();
            var minEpoch = _getMinimumSecurityEpoch();

            var manifest = await _applier.CheckLatestAsync(currentVersion, minEpoch, peerUris, ct).ConfigureAwait(false);
            if (manifest is null)
            {
                return false;
            }

            if (LastStagedManifest is null || !string.Equals(LastStagedManifest.Version, manifest.Version, StringComparison.OrdinalIgnoreCase))
            {
                await _applier.StageAsync(manifest, minEpoch, peerUris, ct).ConfigureAwait(false);
                LastStagedManifest = manifest;
                _logger.LogInformation("Silently staged verified update v{Version} via {Applier}.", manifest.Version, _applier.ApplierKind);
            }

            await TryAutoRestartWhenIdleAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Background update cycle skipped due to transient error.");
            return false;
        }
    }

    /// <summary>
    /// Applies the staged update only when <see cref="SystemLifecycleOptions.AutoRestartWhenIdle"/> is enabled
    /// and no voice call, recording, or tool run is active.
    /// </summary>
    public async Task<bool> TryAutoRestartWhenIdleAsync(CancellationToken ct = default)
    {
        if (!_options.AutoRestartWhenIdle || LastStagedManifest is null)
        {
            return false;
        }

        if (!_idleGuard.IsSafeToAutoRestart)
        {
            LastAutoRestartDeferredByActivity = true;
            _logger.LogDebug(
                "Deferring idle auto-restart for v{Version} (voice={Voice}, recording={Recording}, tool={Tool}).",
                LastStagedManifest.Version,
                _idleGuard.HasActiveVoiceCall,
                _idleGuard.HasActiveRecording,
                _idleGuard.HasActiveToolRun);
            return false;
        }

        LastAutoRestartDeferredByActivity = false;
        await _applier.ApplyAndRestartAsync(LastStagedManifest, ct).ConfigureAwait(false);
        return true;
    }
}
