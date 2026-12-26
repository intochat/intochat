using GiTurnReceipt = IntoChat.Sdk.AI.Resonance.GiTurnReceipt;
using System.Globalization;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Resonance;

namespace IntoChat.Aspire.Screens;

public sealed record AspireObservatorySnapshot(
    double System1OffloadPercent = 0.0,
    double FractalDimension = 0.0,
    int PromotedRuleCount = 0,
    int KnotCount = 0,
    double MeanGateLatencyMs = 0.0,
    string PinVaultStatus = "Unavailable",
    int PinVaultUnlockedCount = 0,
    int PinVaultTotalCount = 0,
    int ActiveCompartments = 0,
    int ParkedCompartments = 0,
    double PoolRamUsedMb = 0.0,
    double PoolRamLimitMb = 0.0,
    double PoolCpuLimitCores = 0.0,
    bool PoolConnected = false,
    string ActiveReplica = "Unavailable",
    string ReplicaStatus = "Unavailable",
    DateTimeOffset? UpdatedAtUtc = null,
    int CompiledVennHeadCount = 0,
    int AutoRecompileCount = 0,
    int LatestAutoCompileVersion = 0,
    GiTurnReceipt[]? RecentGiReceipts = null,
    bool CiRunnersReachable = false,
    bool CiRunnersPaused = false,
    bool CiRunnersTokenUnlocked = false,
    int CiRunnersActivePods = 0,
    string CiRunnersTiersSummary = "0/0")
{
    public static readonly AspireObservatorySnapshot Empty = new();

    public string CiRunnersFormatted()
    {
        if (!CiRunnersReachable)
        {
            return CiRunnersPaused ? "ci_runners: Paused (Offline)" : "ci_runners: Offline";
        }

        var state = CiRunnersPaused ? "Paused" : $"{CiRunnersActivePods} active";
        var token = CiRunnersTokenUnlocked ? "unlocked" : "locked";
        return string.Create(CultureInfo.InvariantCulture, $"ci_runners: {state} · {CiRunnersTiersSummary} · {token}");
    }

    public string PoolLimitFormatted()
    {
        if (!PoolConnected)
        {
            return "operator_pool: Disconnected";
        }

        var ramText = PoolRamLimitMb > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{PoolRamUsedMb:0.#}/{PoolRamLimitMb:0.#} MB")
            : string.Create(CultureInfo.InvariantCulture, $"{PoolRamUsedMb:0.#} MB");
        var cpuText = PoolCpuLimitCores > 0
            ? string.Create(CultureInfo.InvariantCulture, $" · {PoolCpuLimitCores:0.#} CPU")
            : string.Empty;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"operator_pool: {ActiveCompartments} active / {ParkedCompartments} parked · {ramText}{cpuText}");
    }

    public static (string OsAStatus, string OsBStatus) ParseReplicaPair(string? replicaStatus, string? activeReplica)
    {
        if (string.IsNullOrWhiteSpace(replicaStatus)
            || string.Equals(replicaStatus.Trim(), "Unavailable", StringComparison.OrdinalIgnoreCase))
        {
            return ("Unavailable", "Unavailable");
        }

        var osA = string.Equals(activeReplica, "os-a", StringComparison.OrdinalIgnoreCase) ? "Active" : "Standby";
        var osB = string.Equals(activeReplica, "os-b", StringComparison.OrdinalIgnoreCase) ? "Active" : "Standby";
        foreach (var entry in replicaStatus.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            ApplyReplicaEntry(entry, ref osA, ref osB);
        }

        return (osA, osB);
    }

    private static void ApplyReplicaEntry(string entry, ref string osA, ref string osB)
    {
        var sep = entry.IndexOfAny([':', '=']);
        if (sep <= 0)
        {
            if (string.Equals(entry, "os-a", StringComparison.OrdinalIgnoreCase)) { osA = "Healthy"; }
            if (string.Equals(entry, "os-b", StringComparison.OrdinalIgnoreCase)) { osB = "Healthy"; }
            return;
        }

        var name = entry[..sep].Trim();
        var state = entry[(sep + 1)..].Trim();
        if (state.Length == 0) { return; }
        if (string.Equals(name, "os-a", StringComparison.OrdinalIgnoreCase)) { osA = state; }
        else if (string.Equals(name, "os-b", StringComparison.OrdinalIgnoreCase)) { osB = state; }
    }
}
