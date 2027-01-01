using System.Text.RegularExpressions;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.AI.Manifests;

namespace IntoChat.Architecture.Tests.Unit;

public sealed partial class AiSupplyChainAndLicenseRatchetFacts
{
    private const long GiB = 1024L * 1024L * 1024L;
    private const long MiB = 1024L * 1024L;

    private static readonly HashSet<string> ZoneAAllowedLicenses = new(StringComparer.OrdinalIgnoreCase)
    {
        "MIT",
        "Apache-2.0",
        "BSD-3-Clause",
    };

    private static readonly HashSet<string> ZoneBAllowedLicenses = new(StringComparer.OrdinalIgnoreCase)
    {
        "MIT",
        "Apache-2.0",
        "BSD-3-Clause",
        "CC-BY-4.0",
        "LFM-1.0",
        "OpenRAIL-M",
    };

    private static readonly string[] BannedExtensions = [".pkl", ".pt", ".pth", ".bin", ".py"];

    [GeneratedRegex("^[0-9a-f]{64}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Sha256Regex();

    [Fact]
    public void AllDefaultManifestsAndLlamaCppSpecsPinImmutableCommitsAndValidSha256()
    {
        Assert.NotEmpty(OfficialModelCatalog.All);

        foreach (var manifest in OfficialModelCatalog.All)
        {
            Assert.NotEmpty(manifest.Artifacts);
            Assert.True(OfficialModelCatalog.TryVerifyManifest(manifest, out var error), error);

            foreach (var artifact in manifest.Artifacts)
            {
                Assert.DoesNotContain("/resolve/main/", artifact.DownloadUri.AbsoluteUri, StringComparison.OrdinalIgnoreCase);
                Assert.True(
                    Sha256Regex().IsMatch(artifact.Sha256),
                    $"{manifest.Id}/{artifact.FileName} must have a 64-hex SHA-256.");
                Assert.DoesNotContain(
                    BannedExtensions,
                    ext => artifact.FileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
            }
        }

        foreach (var spec in LlamaCppModels.Catalog.Values)
        {
            AssertPinnedAsset(spec.Id.Value, spec.Weights);
            if (spec.Mmproj is not null)
            {
                AssertPinnedAsset(spec.Id.Value, spec.Mmproj);
            }
        }

        var cudaHw = new Hardware(64L * GiB, 24L * GiB, [Accelerator.Cuda]);
        var binary = LlamaCppModels.SelectBinaryPackage(cudaHw);
        AssertPinnedAsset(binary.Version, binary.PrimaryArchive);
        if (binary.CompanionArchive is not null)
        {
            AssertPinnedAsset(binary.Version, binary.CompanionArchive);
        }
    }

    [Fact]
    public void ZoneAAndBSatisfySpdxLicensePolicyWithZeroGplOrTinyAsr()
    {
        foreach (var manifest in OfficialModelCatalog.All)
        {
            Assert.DoesNotContain("GPL", manifest.LicenseSpdx, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("tinyasr", manifest.Id.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("tinyasr", manifest.DisplayName, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("espeak", manifest.Id.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("espeak", manifest.DisplayName, StringComparison.OrdinalIgnoreCase);

            if (manifest.Id.Value.Contains("moonshine", StringComparison.OrdinalIgnoreCase))
            {
                Assert.Equal("MIT", manifest.LicenseSpdx);
            }

            var allow = manifest.Zone == DistributionZone.Bundled ? ZoneAAllowedLicenses : ZoneBAllowedLicenses;
            Assert.Contains(manifest.LicenseSpdx, allow);
        }
    }

    [Fact]
    public void CommunityUncensoredModelsAreIncludedByDefaultAndGovernedByEnterprisePolicy()
    {
        string[] requiredUncensoredIds =
        [
            "lfm3-1.7b-uncensored",
            "qwen2.5-coder-14b-uncensored",
            "minicpm5-15b-a2.5b-uncensored",
            "qwen4-35b-a3b-uncensored",
            "huihui_ai/qwen3-abliterated:14b",
        ];

        foreach (var id in requiredUncensoredIds)
        {
            var manifest = OfficialModelCatalog.Find(id);
            Assert.NotNull(manifest);
            Assert.True(manifest!.IsUncensored, $"Expected '{id}' to be tagged IsUncensored=true.");
        }

        // Open-source / community default allows all Zone A + B manifests including uncensored models.
        var communityDefault = new AiEnterprisePolicy();
        Assert.False(communityDefault.IsActive);
        Assert.Equal(OfficialModelCatalog.All.Count, OfficialModelCatalog.Filter(communityDefault).Length);

        // Enterprise PreferApacheOnly swaps LFM-1.0 models seamlessly to Apache-2.0 / MIT.
        var apacheOnly = new AiEnterprisePolicy { PreferApacheOnly = true };
        var apacheFiltered = OfficialModelCatalog.Filter(apacheOnly);
        Assert.NotEmpty(apacheFiltered);
        Assert.All(apacheFiltered, static m => Assert.True(AiEnterprisePolicy.IsLicensePermissiveEnterprise(m.LicenseSpdx)));

        var laptop16 = new HardwareCapabilityProfile(16L * GiB, 0, 128L * GiB, [Accelerator.Cpu]);
        var apacheDefaults = HardwareTierSelector.SelectDefaultManifests(laptop16, apacheOnly);
        Assert.True(AiEnterprisePolicy.IsLicensePermissiveEnterprise(apacheDefaults[ModelRole.Light].LicenseSpdx));
        Assert.DoesNotContain("lfm3", apacheDefaults[ModelRole.Light].Id.Value, StringComparison.OrdinalIgnoreCase);

        // Enterprise allowlist restricts providers, models, and commands.
        var strictEnterprise = new AiEnterprisePolicy
        {
            DisallowUncensoredModels = true,
            AllowedProviders = ["llama-cpp", "onnx-in-process"],
            AllowedModels = ["qwen3*", "gemma*", "snowflake-*", "moonshine-*", "kokoro-*"],
            AllowedCommands = ["window_open", "search_workspace"],
        };
        Assert.False(strictEnterprise.IsModelAllowed(OfficialModelCatalog.Lfm317BUncensored));
        Assert.False(strictEnterprise.IsModelAllowed(OfficialModelCatalog.Qwen3Abliterated14B));
        Assert.True(strictEnterprise.IsModelAllowed(OfficialModelCatalog.Qwen38B));
        Assert.True(strictEnterprise.IsCommandAllowed("window_open"));
        Assert.False(strictEnterprise.IsCommandAllowed("shell_exec", "rm -rf /"));
    }

    [Fact]
    public void CpuPerceptionVramReserveUnlocksPureVramFitOn16GbGpus()
    {
        Assert.Equal(1_843L * MiB, LlamaCppVramFitCalculator.DefaultDesktopReserveCpuPerceptionBytes);
        Assert.Equal(4_608L * MiB, LlamaCppVramFitCalculator.LegacyGpuVoiceReserveBytes);

        var gpu16 = new Hardware(32L * GiB, 16L * GiB, [Accelerator.Cuda]);
        var verdict14B = LlamaCppVramFitCalculator.Evaluate(LlamaCppModels.Qwen25Coder14BUncensored, 65_536, gpu16);
        var verdict15B = LlamaCppVramFitCalculator.Evaluate(LlamaCppModels.MiniCpm515BA25BUncensored, 65_536, gpu16);

        Assert.True(verdict14B.FitsPureVram, verdict14B.Summary);
        Assert.True(verdict15B.FitsPureVram, verdict15B.Summary);
        Assert.Equal(1_843L * MiB, verdict14B.OsAndVoiceReserveBytes);
    }

    [Fact]
    public void PlatformAcceleratorsAndZoneCGplIsolationObeyZeroPeerReferenceAndZeroGplLaws()
    {
        string[] acceleratorAssemblies = ["Microsoft.Software.FoundryLocal", "Apple.Software.Mlx", "Nvidia.Software.Spark"];
        foreach (var asmName in acceleratorAssemblies)
        {
            var asm = ProductionArchitecture.Assemblies.FirstOrDefault(a =>
                string.Equals(a.GetName().Name, asmName, StringComparison.OrdinalIgnoreCase));
            Assert.NotNull(asm);

            var refs = asm!.GetReferencedAssemblies().Select(static r => r.Name ?? string.Empty).ToArray();
            Assert.DoesNotContain(refs, static r => r.Contains(".Software.", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(refs, static r => string.Equals(r, "IntoChat.OS", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(refs, static r => r.Contains("TinyASR", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(refs, static r => r.Contains("espeak", StringComparison.OrdinalIgnoreCase));
        }

        // Zone C GPL isolation: Kernel, OS, Sandbox, SDK, and first-party software must never reference TinyASR/espeak/GPL assemblies.
        foreach (var asm in ProductionArchitecture.Assemblies)
        {
            var refs = asm.GetReferencedAssemblies().Select(static r => r.Name ?? string.Empty).ToArray();
            Assert.DoesNotContain(refs, static r => r.Contains("TinyASR", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(refs, static r => r.Contains("espeak", StringComparison.OrdinalIgnoreCase));
        }

        // Zero Python scripts inside Apple.Software.Mlx, Microsoft.Software.FoundryLocal, or Nvidia.Software.Spark.
        var root = ArchitectureSourceScanner.FindRepoRoot();
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(root, "software", "apple", "mlx"), "*.py", SearchOption.AllDirectories));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(root, "software", "microsoft", "foundry-local"), "*.py", SearchOption.AllDirectories));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(root, "software", "nvidia", "spark"), "*.py", SearchOption.AllDirectories));
    }

    private static void AssertPinnedAsset(string owner, LlamaCppAssetFile asset)
    {
        Assert.DoesNotContain("/resolve/main/", asset.Url.AbsoluteUri, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(asset.Sha256), $"{owner}/{asset.FileName} must not have null/empty SHA-256.");
        Assert.True(Sha256Regex().IsMatch(asset.Sha256!), $"{owner}/{asset.FileName} must have a 64-hex SHA-256.");
        Assert.DoesNotContain(BannedExtensions, ext => asset.FileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
    }
}
