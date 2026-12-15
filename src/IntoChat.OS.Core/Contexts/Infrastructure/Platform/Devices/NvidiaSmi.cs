using System.Globalization;
using IntoChat.OS.Host.Execution;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Host.Devices;

public sealed partial record NvidiaGpu(string Name, long MemoryBytes)
{
    public override string ToString()
        => MemoryBytes > 0 ? $"{Name}, {MemoryBytes / NvidiaSmi.MiB} MiB" : Name;
}

/// <summary>
/// The one reading of <c>nvidia-smi</c>: which NVIDIA GPUs this machine has and how much memory each one carries.
/// The hardware probe, the AppHost's Ollama container and the preflight GPU check all ask it.
/// </summary>
public static partial class NvidiaSmi
{
    public const string FileName = "nvidia-smi";
    internal const long MiB = 1024L * 1024L;

    public static IReadOnlyList<string> Arguments { get; } = ["--query-gpu=name,memory.total", "--format=csv,noheader,nounits"];

    /// <summary>Runs <c>nvidia-smi</c> through <see cref="HostProcess"/>; no GPUs when it is missing, fails or times out.</summary>
    public static NvidiaGpu[] Query(TimeSpan? timeout = null, ILogger? logger = null)
        => logger is null
            ? Query(HostProcess.Run, timeout)
            : Query(request => HostProcess.Run(request, logger), timeout, logger);

    internal static NvidiaGpu[] Query(Func<HostProcessRequest, HostProcessResult> run, TimeSpan? timeout = null, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(run);
        var log = logger ?? NullLogger.Instance;
        try
        {
            var result = run(new HostProcessRequest(FileName, Arguments) { Timeout = timeout ?? TimeSpan.FromSeconds(2) });
            return result.ExitCode == 0 ? Parse(result.Output) : [];
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or TimeoutException)
        {
            Warn_querying_nvidia_smi_for_NVIDIA_GPUs(log, error);
            return [];
        }
    }

    /// <summary>Reads <c>name, memory</c> CSV lines; memory is in MiB, with or without a trailing <c>MiB</c> unit.</summary>
    public static NvidiaGpu[] Parse(string? output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return [];
        }

        var gpus = new List<NvidiaGpu>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var comma = line.LastIndexOf(',');
            var name = (comma >= 0 ? line[..comma] : line).Trim();
            if (name.Length == 0)
            {
                continue;
            }

            long memoryBytes = 0;
            if (comma >= 0)
            {
                var memory = line[(comma + 1)..].Trim();
                if (memory.EndsWith("MiB", StringComparison.OrdinalIgnoreCase))
                {
                    memory = memory[..^3].TrimEnd();
                }
                if (long.TryParse(memory, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mib) && mib > 0)
                {
                    memoryBytes = mib * MiB;
                }
            }
            gpus.Add(new NvidiaGpu(name, memoryBytes));
        }
        return [.. gpus];
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "querying nvidia-smi for NVIDIA GPUs")]
    private static partial void Warn_querying_nvidia_smi_for_NVIDIA_GPUs(ILogger logger, Exception exception);
}
