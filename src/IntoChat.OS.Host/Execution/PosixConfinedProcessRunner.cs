using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using IntoChat.OS.Boot.Contracts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Host.Execution;

public sealed class PosixConfinedProcessRunner : ConfinedProcessRunnerBase
{
    public PosixConfinedProcessRunner(ILogger<PosixConfinedProcessRunner>? logger = null)
        : base((ILogger?)logger ?? NullLogger<PosixConfinedProcessRunner>.Instance)
    {
    }

    public override ConfinedProcessSession StartSession(ConfinementSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.ExecutablePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.WorkingDirectory);

        System.IO.Directory.CreateDirectory(spec.WorkingDirectory);
        var tempDir = CreateSessionTempDirectory(spec.SandboxId, createAppDataSubdirs: false);
        try
        {
            var (psi, mode) = BuildProcessStartInfo(spec, tempDir);
            var process = Process.Start(psi)
                ?? throw new InvalidOperationException($"Failed to launch confined process '{psi.FileName}'.");

            var cgroupLease = OperatingSystem.IsLinux()
                ? LinuxCgroupV2Confiner.TryAttachProcess(process.Id, spec.SandboxId, LinuxCgroupV2Confiner.FromSpec(spec), Logger)
                : null;
            return new PosixConfinedProcessSession(process, mode, tempDir, cgroupLease, Logger);
        }
        catch
        {
            TryPurgeDirectory(tempDir, Logger);
            throw;
        }
    }

    private (ProcessStartInfo StartInfo, ConfinementMode Mode) BuildProcessStartInfo(ConfinementSpec spec, string tempDir)
    {
        File.WriteAllBytes(Path.Combine(tempDir, "seccomp.bpf"), SeccompBpfProgram.BuildSandboxFilter(RuntimeInformation.OSArchitecture));
        var (mode, fileName, arguments) = ResolvePosixLauncher(spec, tempDir);
        var psi = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = spec.WorkingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in arguments) { psi.ArgumentList.Add(arg); }
        psi.Environment.Clear();
        ChildEnvironmentPolicy.Scrub(psi);
        foreach (var (key, value) in PosixSandboxCommandBuilder.BuildCleanPosixEnvironment(spec, tempDir))
        { psi.Environment[key] = value; }
        return (psi, mode);
    }

    private (ConfinementMode Mode, string FileName, IReadOnlyList<string> Arguments) ResolvePosixLauncher(
        ConfinementSpec spec,
        string tempDir)
    {
        if (OperatingSystem.IsLinux() && File.Exists("/usr/bin/bwrap"))
        {
            return (ConfinementMode.Bubblewrap, "/usr/bin/bwrap", PosixSandboxCommandBuilder.BuildBubblewrapArguments(spec));
        }

        if (OperatingSystem.IsMacOS() && File.Exists("/usr/bin/sandbox-exec"))
        {
            return (ConfinementMode.Seatbelt, "/usr/bin/sandbox-exec", PosixSandboxCommandBuilder.BuildSeatbeltArguments(spec, tempDir));
        }

        Logger.LogWarning(
            "OS namespace confinement (bwrap/sandbox-exec) unavailable for sandbox {SandboxId}; falling back to sanitized process execution with scrubbed environment and per-session temp-dir purge.",
            spec.SandboxId);
        return (ConfinementMode.PosixSanitizedProcess, spec.ExecutablePath, spec.Arguments);
    }
}
