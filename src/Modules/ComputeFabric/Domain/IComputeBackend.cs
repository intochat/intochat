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
            return EvaluateExternalLimits(snapshot, policy, out denialReason);
        }

        denialReason = null;
        return true;
    }

    private static bool EvaluateExternalLimits(ThermalBatterySnapshot snapshot, GpuSharePolicy policy, out string? denialReason)
    {
        if (snapshot.IsSleepingD3Cold && !snapshot.OnAcPower)
        {
            denialReason = "Discrete GPU is sleeping in D3cold on battery power; refusing external compute wakeup.";
            return false;
        }

        if (!snapshot.OnAcPower && snapshot.IsDischarging && snapshot.BatteryPercent is { } pct && pct < policy.MinBatteryPercentOnUnplugged)
        {
            denialReason = $"Battery is at {pct}% while discharging (below {policy.MinBatteryPercentOnUnplugged}% cutoff).";
            return false;
        }

        if (snapshot.TemperatureCelsius > policy.MaxGpuTemperatureCelsius)
        {
            denialReason = $"GPU temperature {snapshot.TemperatureCelsius}°C exceeds thermal cutoff ({policy.MaxGpuTemperatureCelsius}°C).";
            return false;
        }

        var freeVram = snapshot.TotalVramBytes > 0 ? Math.Max(0L, snapshot.TotalVramBytes - snapshot.UsedVramBytes) : long.MaxValue;
        if (snapshot.TotalVramBytes > 0 && freeVram < policy.ReservedOwnerVramBytes)
        {
            denialReason = $"Free VRAM ({freeVram / (1024 * 1024)} MiB) is below owner reserved headroom ({policy.ReservedOwnerVramBytes / (1024 * 1024)} MiB).";
            return false;
        }

        denialReason = null;
        return true;
    }
}
