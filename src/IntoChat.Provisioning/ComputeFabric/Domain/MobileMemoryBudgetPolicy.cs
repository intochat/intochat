using System.Runtime.InteropServices;

namespace IntoChat.ComputeFabric.Domain;

public sealed record MobileGgufBudgetDecision(
    bool Admitted,
    long ReservedSystemRamBytes,
    long MaxModelResidencyBytes,
    bool AllowWeightMlock,
    TimeSpan IdleUnloadTimeout,
    string? DenialReason);

public static class MobileMemoryBudgetPolicy
{
    public const long GiB = 1024L * 1024L * 1024L;
    public const long MinimumSystemShellRelateSherpaReserveBytes = 3L * GiB;
    public const long SmartphoneUnifiedRamCeilingBytes = 16L * GiB;
    public static readonly TimeSpan BatteryIdleUnloadTimeout = TimeSpan.FromSeconds(90);
    public static readonly TimeSpan AcPowerIdleUnloadTimeout = TimeSpan.FromMinutes(10);

    public static MobileGgufBudgetDecision EvaluateTier0ModelLoad(
        long totalRamBytes, long modelGgufBytes, bool onAcPower, Architecture? architectureOverride = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(totalRamBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(modelGgufBytes);

        var arch = architectureOverride ?? RuntimeInformation.ProcessArchitecture;
        var isConstrainedArm64 = arch == Architecture.Arm64 && totalRamBytes <= SmartphoneUnifiedRamCeilingBytes;
        var reserveBytes = isConstrainedArm64 ? MinimumSystemShellRelateSherpaReserveBytes : 4L * GiB;
        var maxModelPool = Math.Max(0L, totalRamBytes - reserveBytes);
        var projectedFootprint = (long)(modelGgufBytes * 1.2) + (256L * 1024 * 1024);
        var idleTimeout = !onAcPower && isConstrainedArm64 ? BatteryIdleUnloadTimeout : AcPowerIdleUnloadTimeout;
        var allowMlockWeights = !isConstrainedArm64 && totalRamBytes >= 32L * GiB;

        if (projectedFootprint > maxModelPool)
        {
            var msg = $"Model requires {projectedFootprint / (double)GiB:0.1} GiB, exceeding safe Tier-0 mobile budget ({maxModelPool / (double)GiB:0.1} GiB after reserving 3.0 GiB for Kernel, 120Hz Shell, RelateDB & SherpaOnnx). Route turn to Home RTX ($0) or Confidential Cloud TEE.";
            return new MobileGgufBudgetDecision(false, reserveBytes, maxModelPool, false, idleTimeout, msg);
        }

        return new MobileGgufBudgetDecision(true, reserveBytes, maxModelPool, allowMlockWeights, idleTimeout, null);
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
