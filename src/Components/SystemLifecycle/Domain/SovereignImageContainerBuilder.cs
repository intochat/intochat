using System.Buffers.Binary;
using System.Text;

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
    public SovereignImagePlan Build(SovereignImageSpec spec) => BuildPlan(spec);
    private const string EfiSystemPartitionGuid = "C12A7328-F81F-11D2-BA4B-00A0C93EC93B";
    private const string LinuxRootX64Guid = "4F68BCE3-E8CD-4DB1-96E7-FBCAF984B709";
    private const string LinuxVerityX64Guid = "2C7357ED-EBD2-46D9-AEC1-23D437EC2BF5";
    private const string LinuxVarDataGuid = "4D21B016-B534-45C2-A9FB-5C16E091FD2D";

    private static readonly HashSet<string> ForbiddenBinaries = new(StringComparer.OrdinalIgnoreCase)
    {
        "sh", "bash", "dash", "ash", "zsh", "ksh", "csh", "tcsh", "fish", "busybox", "toybox",
        "sshd", "ssh", "python", "python3", "perl", "ruby", "node", "sudo", "su", "adbd", "adb",
    };

    private static readonly string[] ForbiddenExtensions = [".sh", ".py", ".ps1"];

    public static IReadOnlyList<string> ValidateRootfsEntries(IReadOnlyList<SovereignRootfsEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var violations = new List<string>();
        foreach (var entry in entries)
        {
            ValidateSingleEntry(entry, violations);
        }

        return violations;
    }

    public static SovereignImagePlan BuildPlan(SovereignImageSpec spec)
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

        var erofsPayload = SerializeRootfsDeterministic(spec.RootfsEntries);
        var verityRootHash = DmVerityMerkleTree.ComputeRootHash(erofsPayload);
        var volumeLabel = $"INTOCHAT_OS_{spec.Version.Replace('.', '_')}";
        var ukiName = $"intochat-os-{spec.Version}-{spec.Architecture}.efi";
        var partitions = BuildGptPartitions((ulong)Math.Max(erofsPayload.Length, 64 * 1024 * 1024));
        var steps = BuildSteps(spec, volumeLabel, verityRootHash, ukiName);

        return new SovereignImagePlan(
            spec.Version,
            spec.Architecture,
            volumeLabel,
            verityRootHash,
            ukiName,
            partitions,
            steps);
    }

    private static void ValidateSingleEntry(SovereignRootfsEntry entry, List<string> violations)
    {
        var normalized = entry.Path.Replace('\\', '/');
        var fileName = Path.GetFileName(normalized);
        var stem = fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileNameWithoutExtension(fileName)
            : fileName;

        if (ForbiddenBinaries.Contains(fileName) || ForbiddenBinaries.Contains(stem))
        {
            violations.Add($"{normalized}: forbidden binary '{fileName}'");
            return;
        }

        foreach (var ext in ForbiddenExtensions)
        {
            if (normalized.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            {
                violations.Add($"{normalized}: forbidden script extension '{ext}'");
                return;
            }
        }

        if (entry.Content.Length >= 2 && entry.Content[0] == (byte)'#' && entry.Content[1] == (byte)'!')
        {
            violations.Add($"{normalized}: forbidden '#!' shebang script");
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
        $"erofs:pack label={volumeLabel} entries={spec.RootfsEntries.Count}",
        $"dm-verity:format roothash={verityRootHash}",
        $"uki:build kernel={spec.KernelImagePath} initrd={spec.InitrdPath} cmdline=\"{spec.Cmdline} roothash={verityRootHash}\" out={ukiName}",
        $"gpt:assemble arch={spec.Architecture} uki={ukiName}",
    ];
}
