using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.AI.Manifests;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Assistant.Specs.Steps;

[Binding]
public sealed class SupplyChainAndHardwareTiersSteps
{
    private const long GiB = 1024L * 1024L * 1024L;

    private HardwareCapabilityProfile[] _profiles = [];
    private HardwareTier[] _tiers = [];
    private HardwareCapabilityProfile? _laptopProfile;
    private IReadOnlyDictionary<ModelRole, ModelManifest>? _communityDefaults;
    private IReadOnlyDictionary<ModelRole, ModelManifest>? _apacheDefaults;

    [Given("representative hardware profiles for 8 GB CPU, 16 GB Mac, 16 GB NPU, 12 GB VRAM, 24 GB VRAM, and DGX Spark")]
    public void GivenRepresentativeHardwareProfiles()
    {
        _profiles =
        [
            new(8L * GiB, 0, 64L * GiB, [Accelerator.Cpu]),
            new(16L * GiB, 0, 256L * GiB, [Accelerator.Metal]),
            new(16L * GiB, 0, 256L * GiB, [Accelerator.Npu]),
            new(32L * GiB, 12L * GiB, 512L * GiB, [Accelerator.Cuda]),
            new(64L * GiB, 24L * GiB, 1024L * GiB, [Accelerator.Cuda]),
            new(128L * GiB, 128L * GiB, 2048L * GiB, [Accelerator.Cuda]),
        ];
    }

    [When("HardwareTierSelector classifies each profile")]
    public void WhenHardwareTierSelectorClassifiesEachProfile()
    {
        _tiers = _profiles.Select(HardwareTierSelector.SelectTier).ToArray();
    }

    [Then("the assigned tiers are Tier0, Tier1, Tier1, Tier2, Tier3, and Tier4")]
    public void ThenAssignedTiersMatch()
    {
        Assert.Equal(
            [HardwareTier.Tier0, HardwareTier.Tier1, HardwareTier.Tier1, HardwareTier.Tier2, HardwareTier.Tier3, HardwareTier.Tier4],
            _tiers);
    }

    [Given("a 16 GB laptop hardware profile")]
    public void Given16GbLaptopProfile()
    {
        _laptopProfile = new HardwareCapabilityProfile(16L * GiB, 0, 256L * GiB, [Accelerator.Cpu]);
    }

    [When("selecting default manifests under community default and under PreferApacheOnly enterprise policy")]
    public void WhenSelectingDefaultManifestsUnderCommunityAndApachePolicy()
    {
        _communityDefaults = HardwareTierSelector.SelectDefaultManifests(_laptopProfile!, policy: new AiEnterprisePolicy());
        _apacheDefaults = HardwareTierSelector.SelectDefaultManifests(_laptopProfile!, policy: new AiEnterprisePolicy { PreferApacheOnly = true });
    }

    [Then("community default includes uncensored Light model and PreferApacheOnly swaps Light to an Apache-2.0 model")]
    public void ThenCommunityIncludesUncensoredAndApacheSwapsLight()
    {
        Assert.NotNull(_communityDefaults);
        Assert.NotNull(_apacheDefaults);
        Assert.True(_communityDefaults![ModelRole.Light].IsUncensored);
        Assert.Equal("Apache-2.0", _apacheDefaults![ModelRole.Light].LicenseSpdx);
        Assert.DoesNotContain("lfm3", _apacheDefaults[ModelRole.Light].Id.Value, StringComparison.OrdinalIgnoreCase);
        Assert.All(_apacheDefaults.Values, static m => Assert.True(AiEnterprisePolicy.IsLicensePermissiveEnterprise(m.LicenseSpdx)));
    }
}
