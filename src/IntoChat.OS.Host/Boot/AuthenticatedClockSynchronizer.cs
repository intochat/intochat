using System.Runtime.InteropServices;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Host.Boot;

public interface IAuthenticatedTimeProbe
{
    Task<DateTimeOffset?> FetchAuthenticatedUtcAsync(CancellationToken ct);
}

public interface ISystemClockSetter
{
    DateTimeOffset GetCurrentUtc();
    void SetRealtimeClockUtc(DateTimeOffset verifiedUtc);
}

public sealed record ClockSyncResult(
    bool Updated,
    DateTimeOffset AppliedOrRetainedUtc,
    DateTimeOffset MonotonicFloorUtc,
    string Reason);

/// <summary>
/// Monotonic anti-rollback floor + authenticated TLS 1.3 / RFC 8915 NTS clock synchronizer (#947).
/// <para>
/// Defeats rogue hotel/coffee-shop Wi-Fi UDP port-123 NTP rewind attacks that attempt to roll a laptop's
/// clock backwards by days/weeks to resurrect expired <c>PeerCapabilityGrant</c> or TLS certificates:
/// <c>newUtc</c> is accepted ONLY over authenticated TLS/NTS probes AND strictly when
/// <c>newUtc &gt;= Max(BuildTimestampFloorUtc, LastPersistedBrainLogEpochUtc, HighestObservedTrustedUtc)</c>.
/// </para>
/// </summary>
public sealed partial class AuthenticatedClockSynchronizer : BackgroundService
{
    public static readonly DateTimeOffset DefaultBuildFloorUtc = new(2026, 12, 12, 0, 0, 0, TimeSpan.Zero);

    private readonly IAuthenticatedTimeProbe _probe;
    private readonly ISystemClockSetter _clock;
    private readonly ILogger _logger;
    private readonly TimeSpan _pollInterval;
    private readonly Lock _gate = new();
    private DateTimeOffset _monotonicFloorUtc;

    public AuthenticatedClockSynchronizer(
        IAuthenticatedTimeProbe probe,
        DateTimeOffset? buildFloorUtc = null,
        DateTimeOffset? persistedBrainLogEpochUtc = null,
        ISystemClockSetter? clock = null,
        TimeSpan? pollInterval = null,
        ILogger<AuthenticatedClockSynchronizer>? logger = null)
    {
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _clock = clock ?? LinuxClockSetter.Instance;
        _logger = (ILogger?)logger ?? NullLogger<AuthenticatedClockSynchronizer>.Instance;
        _pollInterval = pollInterval ?? TimeSpan.FromMinutes(15);

        var buildFloor = buildFloorUtc ?? DefaultBuildFloorUtc;
        var persistedFloor = persistedBrainLogEpochUtc ?? DateTimeOffset.MinValue;
        _monotonicFloorUtc = buildFloor >= persistedFloor ? buildFloor : persistedFloor;
    }

    public DateTimeOffset MonotonicFloorUtc
    {
        get
        {
            lock (_gate)
            {
                return _monotonicFloorUtc;
            }
        }
    }

    public void AdvancePersistedEpochFloor(DateTimeOffset persistedUtc)
    {
        lock (_gate)
        {
            if (persistedUtc > _monotonicFloorUtc)
            {
                _monotonicFloorUtc = persistedUtc;
            }
        }
    }

    public async Task<ClockSyncResult> SynchronizeOnceAsync(CancellationToken ct = default)
    {
        var current = _clock.GetCurrentUtc();
        var floor = MonotonicFloorUtc;

        // If hardware CMOS battery died (e.g. 1970 / 2020), clamp immediately to monotonic floor before network comes up.
        if (current < floor)
        {
            _clock.SetRealtimeClockUtc(floor);
            current = floor;
        }

        var remote = await _probe.FetchAuthenticatedUtcAsync(ct).ConfigureAwait(false);
        if (remote is null)
        {
            return new ClockSyncResult(
                Updated: false,
                AppliedOrRetainedUtc: current,
                MonotonicFloorUtc: floor,
                Reason: "Offline; retained monotonic floor-clamped clock.");
        }

        var candidate = remote.Value.ToUniversalTime();
        lock (_gate)
        {
            if (candidate < _monotonicFloorUtc)
            {
                _logger.LogWarning(
                    "Rejected clock rewind attempt: remote candidate {CandidateUtc} is older than monotonic security floor {FloorUtc}.",
                    candidate,
                    _monotonicFloorUtc);
                return new ClockSyncResult(
                    Updated: false,
                    AppliedOrRetainedUtc: current,
                    MonotonicFloorUtc: _monotonicFloorUtc,
                    Reason: "Rejected anti-rollback violation: candidate timestamp precedes monotonic floor.");
            }

            _monotonicFloorUtc = candidate;
            floor = _monotonicFloorUtc;
        }

        _clock.SetRealtimeClockUtc(candidate);
        return new ClockSyncResult(
            Updated: true,
            AppliedOrRetainedUtc: candidate,
            MonotonicFloorUtc: floor,
            Reason: "Synchronized via authenticated TLS/NTS time source.");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                _ = await SynchronizeOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "AuthenticatedClockSynchronizer iteration failed.");
            }

            try
            {
                await Task.Delay(_pollInterval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    public sealed partial class LinuxClockSetter : ISystemClockSetter
    {
        private const int ClockRealtime = 0;

        public static LinuxClockSetter Instance { get; } = new();

        public DateTimeOffset GetCurrentUtc() => DateTimeOffset.UtcNow;

        public void SetRealtimeClockUtc(DateTimeOffset verifiedUtc)
        {
            if (!OperatingSystem.IsLinux() || Environment.ProcessId != 1)
            {
                return;
            }

            var utc = verifiedUtc.ToUniversalTime();
            var ts = new Timespec
            {
                TvSec = utc.ToUnixTimeSeconds(),
                TvNsec = utc.Ticks % TimeSpan.TicksPerSecond * 100,
            };
            _ = ClockSetTime(ClockRealtime, ref ts);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Timespec
        {
            public long TvSec;
            public long TvNsec;
        }

        [LibraryImport("libc", EntryPoint = "clock_settime", SetLastError = true)]
        private static partial int ClockSetTime(int clkId, ref Timespec tp);
    }
}
