using IntoChat.OS.Host.Boot;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.SystemLifecycle.Domain;

public sealed class LinuxDiskPartitionLayoutProbe(string byPartLabelDir = "/dev/disk/by-partlabel") : IPartitionLayoutProbe
{
    public SovereignBootMode CurrentBootMode => HostBootAttestationProbe.ProbeCurrentHost().BootMode;

    public OsSlot ActiveSlot => HostBootAttestationProbe.ProbeCurrentHost().ActiveSlot;

    public IReadOnlyList<PartitionDescriptor> ListSystemPartitions()
    {
        if (!Directory.Exists(byPartLabelDir))
        {
            return [];
        }

        var mountedTargets = ReadMountedBlockDevices();
        var list = new List<PartitionDescriptor>();
        foreach (var label in new[] { InactiveSlotBlockWriter.SlotALabel, InactiveSlotBlockWriter.SlotBLabel, InactiveSlotBlockWriter.StatePartitionLabel })
        {
            var linkPath = Path.Combine(byPartLabelDir, label);
            if (!File.Exists(linkPath))
            {
                continue;
            }

            var resolved = ResolveRealDevicePath(linkPath);
            list.Add(new PartitionDescriptor(resolved, label, mountedTargets.Contains(resolved)));
        }

        return list;
    }

    public Stream OpenRawPartitionWrite(string devicePath)
        => new FileStream(devicePath, FileMode.Open, FileAccess.Write, FileShare.Read, 65536, useAsync: true);

    public Stream OpenRawPartitionRead(string devicePath)
        => new FileStream(devicePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, useAsync: true);

    private static string ResolveRealDevicePath(string linkPath)
        => File.ResolveLinkTarget(linkPath, returnFinalTarget: true)?.FullName ?? Path.GetFullPath(linkPath);

    private static HashSet<string> ReadMountedBlockDevices()
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (!OperatingSystem.IsLinux() || !File.Exists("/proc/mounts"))
        {
            return set;
        }

        foreach (var line in File.ReadLines("/proc/mounts"))
        {
            var space = line.IndexOf(' ', StringComparison.Ordinal);
            if (space > 0)
            {
                _ = set.Add(line[..space]);
            }
        }

        return set;
    }
}

public sealed class TrialBootCommitHostedService(
    LoaderEntryOneShotPlanner planner,
    SystemLifecycleOptions options,
    IMountSyscall? mountSyscall = null,
    IEfiVariableStore? efiVariables = null,
    Func<HostBootPosture>? postureProbe = null,
    ILogger<TrialBootCommitHostedService>? logger = null) : IHostedService
{
    private readonly LoaderEntryOneShotPlanner _planner = planner ?? throw new ArgumentNullException(nameof(planner));
    private readonly SystemLifecycleOptions _options = options ?? throw new ArgumentNullException(nameof(options));
    private readonly IMountSyscall _mount = mountSyscall ?? PosixOrFailClosedMountSyscall.Instance;
    private readonly IEfiVariableStore _efi = efiVariables ?? new LinuxEfivarfsStore();
    private readonly Func<HostBootPosture> _postureProbe = postureProbe ?? HostBootAttestationProbe.ProbeCurrentHost;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<TrialBootCommitHostedService>.Instance;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _ = TryCommitHealthyTrialSlot();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public bool TryCommitHealthyTrialSlot()
    {
        var posture = _postureProbe();
        if (posture.BootMode != SovereignBootMode.Installed || posture.ActiveSlot is not (OsSlot.SlotA or OsSlot.SlotB))
        {
            return false;
        }

        var slotChar = posture.ActiveSlot == OsSlot.SlotA ? "a" : "b";
        var linuxEfiDir = Path.Combine(_options.EspMountPath, "EFI", "Linux");
        if (!Directory.Exists(linuxEfiDir))
        {
            return false;
        }

        var assessmentCandidates = Directory.GetFiles(linuxEfiDir, $"intochat-{slotChar}+*.efi");
        if (assessmentCandidates.Length == 0)
        {
            return false;
        }

        return ExecuteAtomicCommit(posture.ActiveSlot, slotChar, linuxEfiDir, assessmentCandidates[0]);
    }

    private bool ExecuteAtomicCommit(OsSlot slot, string slotChar, string linuxEfiDir, string assessmentUkiPath)
    {
        const ulong rwFlags = InactiveSlotBlockWriter.MsRemount | InactiveSlotBlockWriter.MsNoExec | InactiveSlotBlockWriter.MsNoSuid | InactiveSlotBlockWriter.MsNoDev;
        var rc = _mount.Mount("none", _options.EspMountPath, string.Empty, rwFlags, null, out var errno);
        if (rc != 0)
        {
            _logger.LogWarning("Could not remount ESP '{Esp}' read-write to commit trial boot slot {Slot} (errno={Errno}).", _options.EspMountPath, slot, errno);
            return false;
        }

        try
        {
            var plan = _planner.CommitHealthySlot(slot);
            File.Move(assessmentUkiPath, Path.Combine(linuxEfiDir, $"intochat-{slotChar}.efi"), overwrite: true);
            WriteLoaderConfIfRequested(plan);
            _efi.WriteVariable(Guid.Parse(plan.EfiVariable.VendorGuid), plan.EfiVariable.VariableName, plan.EfiVariable.Utf16NullTerminatedValue, plan.EfiVariable.ClearVariable);
            _logger.LogInformation("Committed healthy Sovereign OS trial boot slot {Slot}.", slot);
            return true;
        }
        finally
        {
            const ulong roFlags = InactiveSlotBlockWriter.MsRemount | InactiveSlotBlockWriter.MsRdOnly | InactiveSlotBlockWriter.MsNoExec | InactiveSlotBlockWriter.MsNoSuid | InactiveSlotBlockWriter.MsNoDev;
            _ = _mount.Mount("none", _options.EspMountPath, string.Empty, roFlags, null, out _);
        }
    }

    private void WriteLoaderConfIfRequested(SlotSwitchPlan plan)
    {
        if (!plan.LoaderConf.ShouldWrite || plan.LoaderConf.Content is null)
        {
            return;
        }

        var loaderConfPath = Path.Combine(_options.EspMountPath, plan.LoaderConf.RelativePath);
        _mount.EnsureDirectory(Path.GetDirectoryName(loaderConfPath)!);
        File.WriteAllText(loaderConfPath, plan.LoaderConf.Content);
    }
}
