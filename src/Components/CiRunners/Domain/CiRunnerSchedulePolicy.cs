using System.Globalization;
using IntoChat.ComputeFabric.Domain;

namespace IntoChat.CiRunners;

public sealed record CiRunnerScheduleDecision(
    bool ShouldPause,
    bool ShouldAutoResume,
    string? Reason);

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
            return new CiRunnerScheduleDecision(!currentlyPaused, false, "p0_voice_call_active");
        }

        if (memoryAvailableMiB > 0 && memoryAvailableMiB < _memoryFloorMiB)
        {
            var reason = string.Create(CultureInfo.InvariantCulture, $"memory_floor_mib ({memoryAvailableMiB} MiB < {_memoryFloorMiB} MiB)");
            return new CiRunnerScheduleDecision(!currentlyPaused, false, reason);
        }

        return currentlyPaused && pausedAutomatically
            ? new CiRunnerScheduleDecision(false, true, "resources_recovered")
            : new CiRunnerScheduleDecision(false, false, null);
    }
}
