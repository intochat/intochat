using System.Runtime.InteropServices;

namespace IntoChat.ComputeFabric.Domain;

public sealed record MobileGgufBudgetDecision(
    bool Admitted,
    long ReservedSystemRamBytes,
    long MaxModelResidencyBytes,
    bool AllowWeightMlock,
    TimeSpan IdleUnloadTimeout,
    string? DenialReason);

/// <summary>
/// Tier-0 On-Device ARM64 Offline Edge memory budget guard (#988):
/// <list type="bullet">
/// <item>Reserves <c>&gt;= 3.0 GiB</c> on unified-LPDDR5X smartphones (<c>8 GiB</c>–<c>16 GiB</c> RAM) for the Linux kernel, <c>IntoChat.OS.Kernel</c>, 120Hz <c>libflutter_engine.so</c> UI, <c>relate.rl</c> (<c>&lt; 2ms</c> Cypher 25 graph mmap), and <c>SherpaOnnx</c> (<c>Silero VAD</c> + <c>Kokoro TTS</c>).</item>
/// <item>Refuses oversized 8B+ GGUF loads before <c>oom-killer</c> can fire, disables <c>--mlock</c> on GGUF weights for constrained RAM phones (keeping hardware custody keys <c>mlock()</c>ed), and auto-unloads idle LLM weights after 90s on battery while keeping <c>relate.rl</c> and <c>Silero VAD</c> hot 100% offline.</item>
/// </list>
/// </summary>
public static class MobileMemoryBudgetPolicy
{
    public const long GiB = 1024L * 1024L * 1024L;
    public const long MinimumSystemShellRelateSherpaReserveBytes = 3L * GiB;
    public const long SmartphoneUnifiedRamCeilingBytes = 16L * GiB;
    public static readonly TimeSpan BatteryIdleUnloadTimeout = TimeSpan.FromSeconds(90);
    public static readonly TimeSpan AcPowerIdleUnloadTimeout = TimeSpan.FromMinutes(10);

    public static MobileGgufBudgetDecision EvaluateTier0ModelLoad(
        long totalRamBytes,
        long modelGgufBytes,
        bool onAcPower,
        Architecture? architectureOverride = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(totalRamBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(modelGgufBytes);

        var arch = architectureOverride ?? RuntimeInformation.ProcessArchitecture;
        var isConstrainedArm64 = arch == Architecture.Arm64 && totalRamBytes <= SmartphoneUnifiedRamCeilingBytes;
        var reserveBytes = isConstrainedArm64 ? MinimumSystemShellRelateSherpaReserveBytes : 4L * GiB;
        var maxModelPool = Math.Max(0L, totalRamBytes - reserveBytes);

        // 1.2x GGUF weight + KV cache + 256 MiB runtime arena
        var projectedFootprint = (long)(modelGgufBytes * 1.2) + (256L * 1024 * 1024);
        var idleTimeout = !onAcPower && isConstrainedArm64 ? BatteryIdleUnloadTimeout : AcPowerIdleUnloadTimeout;
        var allowMlockWeights = !isConstrainedArm64 && totalRamBytes >= 32L * GiB;

        if (projectedFootprint > maxModelPool)
        {
            return new MobileGgufBudgetDecision(
                Admitted: false,
                ReservedSystemRamBytes: reserveBytes,
                MaxModelResidencyBytes: maxModelPool,
                AllowWeightMlock: false,
                IdleUnloadTimeout: idleTimeout,
                DenialReason: $"Model requires {projectedFootprint / (double)GiB:0.1} GiB, exceeding safe Tier-0 mobile budget ({maxModelPool / (double)GiB:0.1} GiB after reserving 3.0 GiB for Kernel, 120Hz Shell, RelateDB & SherpaOnnx). Route turn to Home RTX ($0) or Confidential Cloud TEE.");
        }

        return new MobileGgufBudgetDecision(
            Admitted: true,
            ReservedSystemRamBytes: reserveBytes,
            MaxModelResidencyBytes: maxModelPool,
            AllowWeightMlock: allowMlockWeights,
            IdleUnloadTimeout: idleTimeout,
            DenialReason: null);
    }

    public static IReadOnlyList<string> BuildMobileSafeLlamaServerArgs(
        string modelGgufPath,
        MobileGgufBudgetDecision budget,
        int threads = 4)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelGgufPath);
        ArgumentNullException.ThrowIfNull(budget);
        if (!budget.Admitted)
        {
            throw new InvalidOperationException(budget.DenialReason ?? "Model exceeds mobile RAM budget.");
        }

        var args = new List<string>
        {
            "--model", modelGgufPath,
            "--ctx-size", "4096",
            "--threads", Math.Max(1, threads).ToString(System.Globalization.CultureInfo.InvariantCulture),
        };

        if (budget.AllowWeightMlock)
        {
            args.Add("--mlock");
        }

        return args;
    }
}
