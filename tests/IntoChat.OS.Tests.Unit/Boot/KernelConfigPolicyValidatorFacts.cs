using IntoChat.OS.Host.Boot;

namespace IntoChat.OS.Tests.Unit.Boot;

public sealed class KernelConfigPolicyValidatorFacts
{
    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Intochat.OS.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("Could not locate Intochat.OS.slnx above test base directory.");
    }

    [Fact]
    public void CommittedSovereignLinux612ConfigAndNvidiaManifestSatisfyAllHardeningInvariants()
    {
        var root = FindRepoRoot();
        var configPath = Path.Combine(root, "eng", "os-image", "kernel", "linux-6.12-sovereign.x86_64.config");
        var manifestPath = Path.Combine(root, "eng", "os-image", "kernel", "nvidia-open.manifest.json");

        Assert.True(File.Exists(configPath), $"Missing kernel config at {configPath}");
        Assert.True(File.Exists(manifestPath), $"Missing nvidia-open manifest at {manifestPath}");

        var configViolations = KernelConfigPolicyValidator.ValidateConfigText(File.ReadAllText(configPath));
        Assert.True(
            configViolations.Count == 0,
            "Kernel config policy violations:\n" + string.Join('\n', configViolations.Select(v => $"{v.Symbol}: expected {v.Expected}, got {v.Actual ?? "<unset>"} ({v.Reason})")));

        var manifestViolations = KernelConfigPolicyValidator.ValidateManifestJson(File.ReadAllText(manifestPath));
        Assert.True(
            manifestViolations.Count == 0,
            "NVIDIA/Kernel source manifest violations:\n" + string.Join('\n', manifestViolations.Select(v => $"{v.Symbol}: expected {v.Expected}, got {v.Actual ?? "<unset>"} ({v.Reason})")));
    }

    [Theory]
    [InlineData("CONFIG_KEXEC=y", "CONFIG_KEXEC")]
    [InlineData("CONFIG_HIBERNATION=y", "CONFIG_HIBERNATION")]
    [InlineData("CONFIG_DEVMEM=y", "CONFIG_DEVMEM")]
    [InlineData("# CONFIG_MODULE_SIG_FORCE is not set", "CONFIG_MODULE_SIG_FORCE")]
    [InlineData("# CONFIG_LOCK_DOWN_KERNEL_FORCE_CONFIDENTIALITY is not set", "CONFIG_LOCK_DOWN_KERNEL_FORCE_CONFIDENTIALITY")]
    [InlineData("# CONFIG_OVERLAY_FS is not set", "CONFIG_OVERLAY_FS")]
    [InlineData("# CONFIG_KVM is not set", "CONFIG_KVM")]
    [InlineData("# CONFIG_KVM_INTEL is not set", "CONFIG_KVM_INTEL")]
    [InlineData("# CONFIG_KVM_AMD is not set", "CONFIG_KVM_AMD")]
    [InlineData("# CONFIG_VHOST_VSOCK is not set", "CONFIG_VHOST_VSOCK")]
    [InlineData("# CONFIG_TUN is not set", "CONFIG_TUN")]
    public void ValidatorRejectsWeakenedSecuritySymbols(string overrideLine, string expectedViolatedSymbol)
    {
        var root = FindRepoRoot();
        var baseline = File.ReadAllText(Path.Combine(root, "eng", "os-image", "kernel", "linux-6.12-sovereign.x86_64.config"));
        var mutated = baseline + Environment.NewLine + overrideLine + Environment.NewLine;

        var violations = KernelConfigPolicyValidator.ValidateConfigText(mutated);
        Assert.Contains(violations, v => v.Symbol == expectedViolatedSymbol);
    }

    [Fact]
    public void SovereignKernelConfigIncludesRequiredVirtualizationAndCompartmentBuiltIns()
    {
        var root = FindRepoRoot();
        var configText = File.ReadAllText(Path.Combine(root, "eng", "os-image", "kernel", "linux-6.12-sovereign.x86_64.config"));

        string[] requiredBuiltIns =
        [
            "CONFIG_OVERLAY_FS=y",
            "CONFIG_KVM=y",
            "CONFIG_KVM_INTEL=y",
            "CONFIG_KVM_AMD=y",
            "CONFIG_VHOST_VSOCK=y",
            "CONFIG_TUN=y",
            "CONFIG_SECURITY_LOCKDOWN_LSM=y",
        ];

        foreach (var symbol in requiredBuiltIns)
        {
            Assert.Contains(symbol, configText, StringComparison.Ordinal);
        }

        Assert.Empty(KernelConfigPolicyValidator.ValidateConfigText(configText));
    }

    [Fact]
    public void ValidatorRejectsNonDestroyedModuleSigningPrivateKey()
    {
        var root = FindRepoRoot();
        var manifest = File.ReadAllText(Path.Combine(root, "eng", "os-image", "kernel", "nvidia-open.manifest.json"))
            .Replace("\"destroyPrivateKeyBeforeUkiSealing\": true", "\"destroyPrivateKeyBeforeUkiSealing\": false", StringComparison.Ordinal);

        var violations = KernelConfigPolicyValidator.ValidateManifestJson(manifest);
        Assert.Contains(violations, v => v.Symbol == "nvidiaOpen.moduleSigningPolicy");
    }
}
