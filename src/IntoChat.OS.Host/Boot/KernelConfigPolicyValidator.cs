using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Host.Boot;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(KernelSourceManifest))]
[JsonSerializable(typeof(KernelTarballPin))]
[JsonSerializable(typeof(FirmwareTarballPin))]
[JsonSerializable(typeof(NvidiaOpenPin))]
[JsonSerializable(typeof(NvidiaModuleSigningPolicy))]
internal sealed partial class KernelConfigManifestJsonContext : JsonSerializerContext;

public sealed record KernelConfigViolation(string Symbol, string Expected, string? Actual, string Reason);

public sealed record KernelSourceManifest(
    int SchemaVersion,
    string Architecture,
    KernelTarballPin Kernel,
    FirmwareTarballPin LinuxFirmware,
    NvidiaOpenPin NvidiaOpen);

public sealed record KernelTarballPin(string Version, string TarballUrl, string Sha256, string ConfigFile);

public sealed record FirmwareTarballPin(string Version, string TarballUrl, string Sha256);

public sealed record NvidiaOpenPin(
    string Version,
    string TarballUrl,
    string Sha256,
    string[] KernelParameters,
    string[] SignedModules,
    NvidiaModuleSigningPolicy ModuleSigningPolicy);

public sealed record NvidiaModuleSigningPolicy(
    string Algorithm,
    bool EphemeralKeyGeneratedInBuildSandbox,
    bool DestroyPrivateKeyBeforeUkiSealing);

/// <summary>
/// Audits Sovereign OS Linux ring-0 Kconfig files and deterministic source manifests against mandatory
/// Secure Boot, DMA/memory confidentiality, ephemeral module-signing, immutable dm-verity/EROFS, and
/// zero-trust WireGuard/nftables requirements before any kernel build is admitted.
/// </summary>
public static class KernelConfigPolicyValidator
{
    private static readonly (string Symbol, string Reason)[] RequiredBuiltInSymbols =
    [
        ("CONFIG_SECURITY_LOCKDOWN_LSM", "Kernel Lockdown LSM must be compiled in."),
        ("CONFIG_SECURITY_LOCKDOWN_LSM_EARLY", "Kernel Lockdown LSM must activate during early boot."),
        ("CONFIG_LOCK_DOWN_KERNEL_FORCE_CONFIDENTIALITY", "Confidentiality lockdown prevents ring-0 RAM extraction even by UID 0."),
        ("CONFIG_MODULE_SIG", "Kernel module cryptographic signature verification is mandatory."),
        ("CONFIG_MODULE_SIG_FORCE", "Unsigned or untrusted out-of-tree kernel modules must be rejected."),
        ("CONFIG_MODULE_SIG_SHA512", "Kernel module signatures must use SHA-512."),
        ("CONFIG_STRICT_KERNEL_RWX", "Kernel W^X page permissions must be enforced."),
        ("CONFIG_STRICT_MODULE_RWX", "Module W^X page permissions must be enforced."),
        ("CONFIG_SECCOMP", "Seccomp syscall filtering is required for sandbox jails."),
        ("CONFIG_SECCOMP_FILTER", "BPF seccomp filter support is required for sandbox jails."),
        ("CONFIG_EROFS_FS", "Immutable OS-A/OS-B partitions require built-in EROFS support."),
        ("CONFIG_DM_VERITY", "Cryptographic Merkle-tree root verification requires built-in dm-verity."),
        ("CONFIG_DM_CRYPT", "LUKS2 encrypted state requires built-in dm-crypt."),
        ("CONFIG_TCG_TPM", "TPM 2.0 hardware key custody requires built-in TPM core."),
        ("CONFIG_TCG_CRB", "Modern x86_64/UEFI TPM 2.0 Command Response Buffer driver is required."),
        ("CONFIG_WIREGUARD", "Sovereign Mesh transport requires built-in WireGuard."),
        ("CONFIG_NF_TABLES", "Default-drop egress and GPU NetNS isolation require nftables."),
        ("CONFIG_NET_NS", "Offline GPU jail requires Linux network namespaces."),
        ("CONFIG_USER_NS", "Unprivileged sandbox isolation requires user namespaces."),
        ("CONFIG_OVERLAY_FS", "CoW compartment filesystems require built-in OverlayFS."),
        ("CONFIG_KVM", "Hardware-isolated compartment virtualization requires built-in KVM."),
        ("CONFIG_KVM_INTEL", "Intel VT-x virtualization support requires built-in KVM_INTEL."),
        ("CONFIG_KVM_AMD", "AMD-V virtualization support requires built-in KVM_AMD."),
        ("CONFIG_VHOST_VSOCK", "Zero-network guest-to-host compartment IPC requires vhost-vsock."),
        ("CONFIG_TUN", "Compartment rootless networking requires TUN/TAP support."),
        ("CONFIG_DRM", "Direct native Flutter DRM/KMS display requires DRM core."),
    ];

    private static readonly (string Symbol, string Reason)[] ForbiddenSymbols =
    [
        ("CONFIG_KEXEC", "kexec allows ring-0 bypass of UEFI Secure Boot into an unsigned kernel."),
        ("CONFIG_KEXEC_FILE", "kexec_file_load must be disabled to preserve measured PCR 11 integrity."),
        ("CONFIG_HIBERNATION", "Hibernation dumps decrypted RAM and key material to non-volatile storage."),
        ("CONFIG_DEVMEM", "/dev/mem allows direct physical memory access."),
        ("CONFIG_DEVKMEM", "/dev/kmem exposes kernel virtual memory."),
        ("CONFIG_DEVPORT", "/dev/port allows raw I/O port manipulation."),
        ("CONFIG_PROC_KCORE", "/proc/kcore exposes live physical RAM as an ELF core dump."),
        ("CONFIG_ACPI_CUSTOM_METHOD", "Custom runtime ACPI table injection allows ring-0 code execution."),
        ("CONFIG_MODULE_UNLOAD", "Disabling module unload hardens runtime module integrity."),
        ("CONFIG_CIFS", "Legacy SMB/CIFS kernel filesystem surface is banned."),
        ("CONFIG_NFS_FS", "Legacy NFS kernel filesystem surface is banned."),
        ("CONFIG_HAMRADIO", "Obsolete amateur radio packet drivers are banned."),
        ("CONFIG_ISDN", "Obsolete ISDN drivers are banned."),
    ];

    public static IReadOnlyList<KernelConfigViolation> ValidateConfigText(string kconfigText)
    {
        ArgumentNullException.ThrowIfNull(kconfigText);

        var symbols = ParseSymbols(kconfigText);
        var violations = new List<KernelConfigViolation>();

        foreach (var (symbol, reason) in RequiredBuiltInSymbols)
        {
            if (!symbols.TryGetValue(symbol, out var actual) || !string.Equals(actual, "y", StringComparison.Ordinal))
            {
                violations.Add(new KernelConfigViolation(symbol, "y", actual, reason));
            }
        }

        foreach (var (symbol, reason) in ForbiddenSymbols)
        {
            if (symbols.TryGetValue(symbol, out var actual)
                && !string.Equals(actual, "n", StringComparison.Ordinal))
            {
                violations.Add(new KernelConfigViolation(symbol, "n", actual, reason));
            }
        }

        return violations;
    }

    public static IReadOnlyList<KernelConfigViolation> ValidateManifestJson(string manifestJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(manifestJson);

        var manifest = JsonSerializer.Deserialize(manifestJson, KernelConfigManifestJsonContext.Default.KernelSourceManifest)
            ?? throw new InvalidOperationException("Failed to deserialize nvidia-open.manifest.json.");

        var violations = new List<KernelConfigViolation>();

        ValidateSha256("kernel.sha256", manifest.Kernel?.Sha256, violations);
        ValidateSha256("linuxFirmware.sha256", manifest.LinuxFirmware?.Sha256, violations);
        ValidateSha256("nvidiaOpen.sha256", manifest.NvidiaOpen?.Sha256, violations);

        if (manifest.Kernel is null || !manifest.Kernel.Version.StartsWith("6.12.", StringComparison.Ordinal))
        {
            violations.Add(new KernelConfigViolation("kernel.version", "6.12.x", manifest.Kernel?.Version, "Kernel must track Linux 6.12 LTS."));
        }

        var nvidia = manifest.NvidiaOpen;
        if (nvidia is null)
        {
            violations.Add(new KernelConfigViolation("nvidiaOpen", "present", null, "nvidia-open manifest block is required."));
            return violations;
        }

        if (!nvidia.KernelParameters.Contains("nvidia-drm.modeset=1", StringComparer.Ordinal))
        {
            violations.Add(new KernelConfigViolation("nvidiaOpen.kernelParameters", "nvidia-drm.modeset=1", string.Join(",", nvidia.KernelParameters), "Atomic KMS requires nvidia-drm.modeset=1."));
        }

        foreach (var requiredModule in (string[])["nvidia.ko", "nvidia-uvm.ko", "nvidia-modeset.ko", "nvidia-drm.ko"])
        {
            if (!nvidia.SignedModules.Contains(requiredModule, StringComparer.Ordinal))
            {
                violations.Add(new KernelConfigViolation($"nvidiaOpen.signedModules[{requiredModule}]", requiredModule, null, "All four nvidia-open kernel modules must be explicitly listed for ephemeral signing."));
            }
        }

        var signing = nvidia.ModuleSigningPolicy;
        if (signing is null
            || !string.Equals(signing.Algorithm, "sha512", StringComparison.OrdinalIgnoreCase)
            || !signing.EphemeralKeyGeneratedInBuildSandbox
            || !signing.DestroyPrivateKeyBeforeUkiSealing)
        {
            violations.Add(new KernelConfigViolation(
                "nvidiaOpen.moduleSigningPolicy",
                "sha512 + ephemeralKeyGeneratedInBuildSandbox + destroyPrivateKeyBeforeUkiSealing",
                signing?.Algorithm,
                "Ephemeral kernel module signing private key must be destroyed immediately after signing nvidia*.ko before UKI sealing."));
        }

        return violations;
    }

    public static Dictionary<string, string> ParseSymbols(string kconfigText)
    {
        ArgumentNullException.ThrowIfNull(kconfigText);
        var map = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var rawLine in kconfigText.AsSpan().EnumerateLines())
        {
            var line = rawLine.Trim();
            if (line.IsEmpty)
            {
                continue;
            }

            if (line.StartsWith("# CONFIG_", StringComparison.Ordinal) && line.EndsWith(" is not set", StringComparison.Ordinal))
            {
                var symbolSpan = line.Slice(2, line.Length - 2 - " is not set".Length).Trim();
                map[symbolSpan.ToString()] = "n";
                continue;
            }

            if (line[0] == '#')
            {
                continue;
            }

            var eq = line.IndexOf('=');
            if (eq > 0 && line.StartsWith("CONFIG_", StringComparison.Ordinal))
            {
                var key = line[..eq].Trim().ToString();
                var val = line[(eq + 1)..].Trim().ToString();
                map[key] = val;
            }
        }

        return map;
    }

    private static void ValidateSha256(string field, string? digest, List<KernelConfigViolation> violations)
    {
        if (string.IsNullOrWhiteSpace(digest) || digest.Length != 64 || !digest.All(Uri.IsHexDigit))
        {
            violations.Add(new KernelConfigViolation(field, "64-hex-char SHA-256", digest, "Source tarball must be pinned by deterministic SHA-256 digest."));
        }
    }
}
