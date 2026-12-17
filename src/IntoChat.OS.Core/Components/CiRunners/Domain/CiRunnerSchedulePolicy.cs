using System.Globalization;
using IntoChat.ComputeFabric.Domain;

namespace IntoChat.CiRunners;

public sealed record CiRunnerScheduleDecision(
    bool ShouldPause,
    bool ShouldAutoResume,
    string? Reason);

/// <summary>
/// Pure domain scheduling policy coordinating <c>self-hosted-ci-runners</c> with <c>ComputeFabric</c>:
/// auto-pauses runner pickup when available host memory drops below <c>memory_floor_mib</c> or while an
/// interactive owner P0 voice call is active on <see cref="LocalPriorityScheduler"/>.
/// </summary>
public sealed class CiRunnerSchedulePolicy
{
    public const long DefaultMemoryFloorMiB = 4096;

    private readonly LocalPriorityScheduler? _priorityScheduler;
    private readonly long _memoryFloorMiB;
    private readonly bool _pauseDuringVoiceCall;

    public CiRunnerSchedulePolicy(
        LocalPriorityScheduler? priorityScheduler = null,
        long memoryFloorMiB = DefaultMemoryFloorMiB,
        bool pauseDuringVoiceCall = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(memoryFloorMiB, 256);
        _priorityScheduler = priorityScheduler;
        _memoryFloorMiB = memoryFloorMiB;
        _pauseDuringVoiceCall = pauseDuringVoiceCall;
    }

    public long MemoryFloorMiB => _memoryFloorMiB;

    public CiRunnerScheduleDecision Evaluate(
        long memoryAvailableMiB,
        bool currentlyPaused,
        bool pausedAutomatically,
        bool? voiceCallActiveOverride = null)
    {
        var voiceActive = voiceCallActiveOverride ?? _priorityScheduler?.IsOwnerVoiceCallActive ?? false;

        if (_pauseDuringVoiceCall && voiceActive)
        {
            return currentlyPaused
                ? new CiRunnerScheduleDecision(ShouldPause: false, ShouldAutoResume: false, Reason: "p0_voice_call_active")
                : new CiRunnerScheduleDecision(ShouldPause: true, ShouldAutoResume: false, Reason: "p0_voice_call_active");
        }

        if (memoryAvailableMiB > 0 && memoryAvailableMiB < _memoryFloorMiB)
        {
            var reason = string.Create(
                CultureInfo.InvariantCulture,
                $"memory_floor_mib ({memoryAvailableMiB} MiB < {_memoryFloorMiB} MiB)");
            return currentlyPaused
                ? new CiRunnerScheduleDecision(ShouldPause: false, ShouldAutoResume: false, Reason: reason)
                : new CiRunnerScheduleDecision(ShouldPause: true, ShouldAutoResume: false, Reason: reason);
        }

        if (currentlyPaused && pausedAutomatically)
        {
            return new CiRunnerScheduleDecision(ShouldPause: false, ShouldAutoResume: true, Reason: "resources_recovered");
        }

        return new CiRunnerScheduleDecision(ShouldPause: false, ShouldAutoResume: false, Reason: null);
    }
}
