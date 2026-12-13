using IntoChat.OS.Host.Devices;

namespace IntoChat.ComputeFabric.Domain;

public sealed record ComputeBackendHealth(
    ComputeBackendKind Kind,
    bool Reachable,
    string Endpoint,
    string[] AvailableModels,
    string? Detail = null);

public sealed record ComputeWorkItem(
    string RequestId,
    ComputePriority Priority,
    string Scope,
    string ModelId,
    string[] Inputs,
    int MaxTokens = 512,
    float? Temperature = null,
    long EstimatedVramBytes = 0);

public sealed record ComputeExecutionResult(
    string RequestId,
    ComputeBackendKind ExecutedBy,
    string OutputText,
    float[][]? Embeddings,
    int PromptTokens,
    int CompletionTokens);

public interface IComputeBackend
{
    ComputeBackendKind Kind { get; }

    ValueTask<ComputeBackendHealth> ProbeAsync(CancellationToken ct = default);

    Task<ComputeExecutionResult> ExecuteAsync(ComputeWorkItem item, CancellationToken ct = default);

    IAsyncEnumerable<string> StreamTextAsync(ComputeWorkItem item, CancellationToken ct = default);
}

/// <summary>
/// Evaluates live battery percentage, AC power state, GPU core temperature, and <c>D3cold</c> sleep status
/// before admitting external <see cref="ComputePriority.PersonalPairCluster"/> (<c>P2</c>) or
/// <see cref="ComputePriority.ExternalMeshGrant"/> (<c>P3</c>) compute requests.
/// Owner <see cref="ComputePriority.OwnerInteractiveVoice"/> (<c>P0</c>) turns are NEVER blocked by lending thresholds!
/// </summary>
public sealed class ThermalBatteryGate(NvmlAndPowerTelemetryProbe? probe = null)
{
    private readonly NvmlAndPowerTelemetryProbe _probe = probe ?? new NvmlAndPowerTelemetryProbe();

    public ThermalBatterySnapshot ReadSnapshot()
    {
        var gpu = _probe.ReadGpuTelemetry();
        var power = _probe.ReadPowerSupplyTelemetry();
        return new ThermalBatterySnapshot(
            GpuName: gpu?.Name ?? "Local Accelerator",
            TotalVramBytes: gpu?.TotalVramBytes ?? 0,
            UsedVramBytes: gpu?.UsedVramBytes ?? 0,
            TemperatureCelsius: gpu?.TemperatureCelsius ?? 0,
            PowerDrawWatts: gpu?.PowerDrawWatts ?? 0,
            IsSleepingD3Cold: gpu?.IsSleepingD3Cold ?? false,
            OnAcPower: power.OnAcPower,
            BatteryPercent: power.BatteryPercent,
            IsDischarging: power.IsDischarging);
    }

    public bool CanAdmit(ComputePriority priority, GpuSharePolicy policy, out ThermalBatterySnapshot snapshot, out string? denialReason)
    {
        ArgumentNullException.ThrowIfNull(policy);
        snapshot = ReadSnapshot();

        // Owner P0 interactive/voice turns ALWAYS pass ThermalBatteryGate lending cutoffs!
        if (priority == ComputePriority.OwnerInteractiveVoice)
        {
            denialReason = null;
            return true;
        }

        if (priority == ComputePriority.PersonalPairCluster && !policy.AllowPersonalPairCluster)
        {
            denialReason = "Personal NVIDIA PAIR cluster sharing is disabled in GpuSharePolicy.";
            return false;
        }

        if (priority == ComputePriority.ExternalMeshGrant && !policy.AllowMeshFriendLending)
        {
            denialReason = "External Mesh Friend GPU lending is disabled in GpuSharePolicy.";
            return false;
        }

        if (priority is ComputePriority.PersonalPairCluster or ComputePriority.ExternalMeshGrant)
        {
            if (snapshot.IsSleepingD3Cold && !snapshot.OnAcPower)
            {
                denialReason = "Discrete GPU is sleeping in D3cold on battery power; refusing external compute wakeup.";
                return false;
            }

            if (!snapshot.OnAcPower
                && snapshot.IsDischarging
                && snapshot.BatteryPercent is { } pct
                && pct < policy.MinBatteryPercentOnUnplugged)
            {
                denialReason = $"Battery is at {pct}% while discharging (below {policy.MinBatteryPercentOnUnplugged}% cutoff).";
                return false;
            }

            if (snapshot.TemperatureCelsius > policy.MaxGpuTemperatureCelsius)
            {
                denialReason = $"GPU temperature {snapshot.TemperatureCelsius}°C exceeds thermal cutoff ({policy.MaxGpuTemperatureCelsius}°C).";
                return false;
            }

            if (snapshot.TotalVramBytes > 0)
            {
                var freeVram = Math.Max(0L, snapshot.TotalVramBytes - snapshot.UsedVramBytes);
                if (freeVram < policy.ReservedOwnerVramBytes)
                {
                    denialReason = $"Free VRAM ({freeVram / (1024 * 1024)} MiB) is below owner reserved headroom ({policy.ReservedOwnerVramBytes / (1024 * 1024)} MiB).";
                    return false;
                }
            }
        }

        denialReason = null;
        return true;
    }
}
