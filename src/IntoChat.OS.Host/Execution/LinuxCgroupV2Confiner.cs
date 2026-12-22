using System.Globalization;
using IntoChat.OS.Capabilities.Storage.Confinement;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Host.Execution;

public sealed record CgroupV2Limits(
    long MaxMemoryBytes = 1024L * 1024 * 1024,
    long MaxSwapBytes = 0,
    int MaxPids = 32,
    int CpuWeight = 100);

public sealed class LinuxCgroupV2Lease : IDisposable
{
    private readonly string _cgroupPath;
    private readonly ILogger _logger;
    private int _disposed;

    internal LinuxCgroupV2Lease(string cgroupPath, ILogger logger)
    {
        _cgroupPath = cgroupPath;
        _logger = logger;
    }

    public string CgroupPath => _cgroupPath;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            LinuxCgroupV2Confiner.TryRemoveCgroup(_cgroupPath, _logger);
        }
    }
}

public static class LinuxCgroupV2Confiner
{
    public const string DefaultCgroupRoot = "/sys/fs/cgroup";
    public const string SliceName = "intochat.slice";

    public static CgroupV2Limits FromSpec(ConfinementSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var maxMem = spec.MaxMemoryBytes > 0 ? spec.MaxMemoryBytes : 1024L * 1024 * 1024;
        var maxPids = spec.MaxProcesses > 0 ? Math.Max(spec.MaxProcesses, 16) : 32;
        return new CgroupV2Limits(maxMem, 0, maxPids, 100);
    }

    public static IReadOnlyDictionary<string, string> RenderControllerValues(CgroupV2Limits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (limits.MaxMemoryBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limits), "MaxMemoryBytes must be positive.");
        }

        if (limits.MaxSwapBytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limits), "MaxSwapBytes must be non-negative (0 enforces zero disk swap).");
        }

        if (limits.MaxPids <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limits), "MaxPids must be positive.");
        }

        var cpuWeight = Math.Clamp(limits.CpuWeight, 1, 10_000);
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["memory.max"] = limits.MaxMemoryBytes.ToString(CultureInfo.InvariantCulture),
            ["memory.swap.max"] = limits.MaxSwapBytes.ToString(CultureInfo.InvariantCulture),
            ["pids.max"] = limits.MaxPids.ToString(CultureInfo.InvariantCulture),
            ["cpu.weight"] = cpuWeight.ToString(CultureInfo.InvariantCulture),
        };
    }

    public static LinuxCgroupV2Lease? TryAttachProcess(
        int processId,
        string leafId,
        CgroupV2Limits limits,
        ILogger? logger = null,
        string cgroupRoot = DefaultCgroupRoot)
    {
        var log = logger ?? NullLogger.Instance;
        if (processId <= 0 || string.IsNullOrWhiteSpace(leafId))
        {
            return null;
        }

        if (!System.IO.Directory.Exists(cgroupRoot) || !File.Exists(Path.Combine(cgroupRoot, "cgroup.controllers")))
        {
            return null;
        }

        return AttachProcessToSlice(processId, SanitizeSegment(leafId), limits, cgroupRoot, log);
    }

    internal static void TryRemoveCgroup(string cgroupPath, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(cgroupPath) || !System.IO.Directory.Exists(cgroupPath))
        {
            return;
        }

        TryKillCgroup(cgroupPath, logger);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (TryDeleteCgroupDirectory(cgroupPath, attempt == 4, logger))
            {
                return;
            }

            ConfinedProcessRunnerBase.WaitDelayMs(15 * (attempt + 1));
        }
    }

    private static LinuxCgroupV2Lease? AttachProcessToSlice(
        int processId,
        string sanitizedLeaf,
        CgroupV2Limits limits,
        string cgroupRoot,
        ILogger log)
    {
        try
        {
            var sliceDir = PathConfinement.ResolveUnder(cgroupRoot, SliceName, refuseLinks: true);
            System.IO.Directory.CreateDirectory(sliceDir);
            TryEnableSubtreeControllers(cgroupRoot, log);
            TryEnableSubtreeControllers(sliceDir, log);

            var leafDir = PathConfinement.ResolveUnder(sliceDir, sanitizedLeaf, refuseLinks: true);
            System.IO.Directory.CreateDirectory(leafDir);
            WriteControllerLimits(leafDir, limits, log);

            var procsFile = PathConfinement.ResolveUnder(leafDir, "cgroup.procs", refuseLinks: true);
            File.WriteAllText(procsFile, processId.ToString(CultureInfo.InvariantCulture));
            return new LinuxCgroupV2Lease(leafDir, log);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            log.LogDebug(ex, "cgroup v2 attachment skipped for PID {ProcessId} (unprivileged host without delegated cgroup slice).", processId);
            return null;
        }
    }

    private static void WriteControllerLimits(string leafDir, CgroupV2Limits limits, ILogger log)
    {
        foreach (var (controllerFile, value) in RenderControllerValues(limits))
        {
            var targetFile = PathConfinement.ResolveUnder(leafDir, controllerFile, refuseLinks: true);
            if (!File.Exists(targetFile))
            {
                continue;
            }

            try
            {
                File.WriteAllText(targetFile, value);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.LogDebug(ex, "Controller '{Controller}' unavailable on cgroup '{LeafDir}'.", controllerFile, leafDir);
            }
        }
    }

    private static void TryKillCgroup(string cgroupPath, ILogger logger)
    {
        var killFile = Path.Combine(cgroupPath, "cgroup.kill");
        if (!File.Exists(killFile))
        {
            return;
        }

        try
        {
            File.WriteAllText(killFile, "1");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug(ex, "cgroup.kill write skipped for '{CgroupPath}'.", cgroupPath);
        }
    }

    private static bool TryDeleteCgroupDirectory(string cgroupPath, bool isFinalAttempt, ILogger logger)
    {
        try
        {
            if (!System.IO.Directory.Exists(cgroupPath))
            {
                return true;
            }

            System.IO.Directory.Delete(cgroupPath, recursive: false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (isFinalAttempt)
            {
                logger.LogDebug(ex, "Could not remove cgroup directory '{CgroupPath}'.", cgroupPath);
                return true;
            }

            return false;
        }
    }

    private static void TryEnableSubtreeControllers(string parentDir, ILogger logger)
    {
        var controllersFile = Path.Combine(parentDir, "cgroup.controllers");
        var subtreeFile = Path.Combine(parentDir, "cgroup.subtree_control");
        if (!File.Exists(controllersFile) || !File.Exists(subtreeFile))
        {
            return;
        }

        try
        {
            var available = File.ReadAllText(controllersFile)
                .Split([' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries);
            var desired = available
                .Where(static c => c is "memory" or "pids" or "cpu")
                .Select(static c => "+" + c)
                .ToArray();
            if (desired.Length > 0)
            {
                File.WriteAllText(subtreeFile, string.Join(' ', desired));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug(ex, "Could not enable subtree controllers on '{ParentDir}'.", parentDir);
        }
    }

    private static string SanitizeSegment(string raw)
    {
        var chars = raw.Take(48)
            .Select(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_')
            .ToArray();
        return chars.Length == 0 ? "sandbox" : new string(chars);
    }
}
