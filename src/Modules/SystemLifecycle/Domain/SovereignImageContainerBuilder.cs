using System.Buffers.Binary;
using System.Text;
using IntoChat.OS.Contracts.Platform;

namespace IntoChat.SystemLifecycle.Domain;

public sealed record SovereignRootfsEntry(
    string Path,
    byte[] Content,
    bool IsExecutable = false);

public sealed record SovereignImageSpec(
    string Version,
    string Architecture,
    string KernelImagePath,
    string InitrdPath,
    IReadOnlyList<SovereignRootfsEntry> RootfsEntries,
    string Cmdline = "root=/dev/dm-0 ro quiet");

public sealed record SovereignPartitionPlan(
    string Name,
    string TypeGuid,
    ulong SizeBytes,
    string Format);

public sealed record SovereignImagePlan(
    string Version,
    string Architecture,
    string ErofsVolumeLabel,
    string DmVerityRootHash,
    string UkiOutputName,
    IReadOnlyList<SovereignPartitionPlan> GptPartitions,
    IReadOnlyList<string> BuildSteps);

public sealed class SovereignImageContainerBuilder
{
    private const string EfiSystemPartitionGuid = "C12A7328-F81F-11D2-BA4B-00A0C93EC93B";
    private const string LinuxRootX64Guid = "4F68BCE3-E8CD-4DB1-96E7-FBCAF984B709";
    private const string LinuxVerityX64Guid = "2C7357ED-EBD2-46D9-AEC1-23D437EC2BF5";
    private const string LinuxVarDataGuid = "4D21B016-B534-45C2-A9FB-5C16E091FD2D";

    public SovereignImagePlan Build(SovereignImageSpec spec) => BuildPlan(spec);

    public static IReadOnlyList<string> ValidateRootfsEntries(IReadOnlyList<SovereignRootfsEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var violations = new List<string>();
        foreach (var entry in entries)
        {
            if (ZeroShellRootfsPolicy.InspectMemoryEntryViolation(entry.Path, entry.Content) is { } violation)
            {
                violations.Add(violation);
            }
        }

        return violations;
    }

    public static SovereignImagePlan BuildPlan(SovereignImageSpec spec)
    {
        ValidateImageSpec(spec);
        var erofsPayload = SerializeRootfsDeterministic(spec.RootfsEntries);
        var verityRootHash = DmVerityHashCalculator.ComputeRootHash(erofsPayload);
        var volumeLabel = $"INTOCHAT_OS_{spec.Version.Replace('.', '_')}";
        var ukiName = $"intochat-os-{spec.Version}-{spec.Architecture}.efi";
        var partitions = BuildGptPartitions((ulong)Math.Max(erofsPayload.Length, 64 * 1024 * 1024));
        var steps = BuildSteps(spec, volumeLabel, verityRootHash, ukiName);
        return new SovereignImagePlan(spec.Version, spec.Architecture, volumeLabel, verityRootHash, ukiName, partitions, steps);
    }

    private static void ValidateImageSpec(SovereignImageSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.Version);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.Architecture);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.KernelImagePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.InitrdPath);

        var violations = ValidateRootfsEntries(spec.RootfsEntries);
        if (violations.Count > 0)
        {
            throw new InvalidOperationException(
                $"Sovereign OS rootfs validation failed ({violations.Count} violation(s)): {string.Join("; ", violations)}");
        }
    }

    private static byte[] SerializeRootfsDeterministic(IReadOnlyList<SovereignRootfsEntry> entries)
    {
        using var ms = new MemoryStream();
        Span<byte> lenBuf = stackalloc byte[4];
        foreach (var entry in entries.OrderBy(static e => e.Path, StringComparer.Ordinal))
        {
            var pathBytes = Encoding.UTF8.GetBytes(entry.Path.Replace('\\', '/'));
            BinaryPrimitives.WriteInt32LittleEndian(lenBuf, pathBytes.Length);
            ms.Write(lenBuf);
            ms.Write(pathBytes);
            BinaryPrimitives.WriteInt32LittleEndian(lenBuf, entry.Content.Length);
            ms.Write(lenBuf);
            ms.Write(entry.Content);
        }

        return ms.ToArray();
    }

    private static IReadOnlyList<SovereignPartitionPlan> BuildGptPartitions(ulong rootSizeBytes)
    {
        const ulong efiBytes = 512UL * 1024 * 1024;
        const ulong verityBytes = 64UL * 1024 * 1024;
        const ulong varDataBytes = 4UL * 1024 * 1024 * 1024;
        return
        [
            new SovereignPartitionPlan("ESP", EfiSystemPartitionGuid, efiBytes, "vfat"),
            new SovereignPartitionPlan("ROOT_A", LinuxRootX64Guid, rootSizeBytes, "erofs"),
            new SovereignPartitionPlan("VERITY_A", LinuxVerityX64Guid, verityBytes, "dm-verity"),
            new SovereignPartitionPlan("ROOT_B", LinuxRootX64Guid, rootSizeBytes, "erofs"),
            new SovereignPartitionPlan("VERITY_B", LinuxVerityX64Guid, verityBytes, "dm-verity"),
            new SovereignPartitionPlan("VAR_DATA", LinuxVarDataGuid, varDataBytes, "ext4"),
        ];
    }

    private static IReadOnlyList<string> BuildSteps(
        SovereignImageSpec spec,
        string volumeLabel,
        string verityRootHash,
        string ukiName) =>
    [
        $"mkfs.erofs -L {volumeLabel} --entries={spec.RootfsEntries.Count}",
        $"veritysetup format --roothash={verityRootHash}",
        $"ukify build --linux={spec.KernelImagePath} --initrd={spec.InitrdPath} --cmdline=\"{spec.Cmdline} roothash={verityRootHash}\" --output={ukiName}",
        $"systemd-repart --definitions=eng/os-image/repart.d --arch={spec.Architecture} --uki={ukiName}",
    ];
}
