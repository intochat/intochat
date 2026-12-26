using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Software.Marketplace.Contracts.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Marketplace.Specs;

[Binding]
public sealed class MarketplaceSteps
{
    private SoftwareDescriptor? _descriptor;
    private SoftwareSkillPackage? _bundle;
    private SkillSafetyScanReport? _scanReport;
    private MarketplaceCatalog? _catalog;

    [Given("the Marketplace software package descriptor")]
    public void GivenDescriptor() => _descriptor = MarketplacePackage.Descriptor;

    [Then("the marketplace package id is {string}")]
    public void ThenPackageIdIs(string expected)
    {
        Assert.NotNull(_descriptor);
        Assert.Equal(expected, _descriptor!.Id.ToString());
    }

    [Then("the marketplace isolation is HostTrusted")]
    public void ThenIsolationIsHostTrusted()
    {
        Assert.NotNull(_descriptor);
        Assert.Equal(SoftwareIsolation.HostTrusted, _descriptor!.Isolation);
    }

    [Then("the marketplace descriptor declares neuron {string}")]
    public void ThenDeclaresNeuron(string neuronName)
    {
        Assert.NotNull(_descriptor);
        Assert.Contains(_descriptor!.NeuronTypes, t => t.Name == neuronName);
    }

    [Given("a skill bundle published by {string} with script code {string}")]
    public void GivenSkillBundle(string skillId, string code)
    {
        var manifest = new SoftwareSkillManifest(
            skillId,
            "Test Skill",
            "1.0.0",
            "Test",
            skillId.Split('/')[0],
            "MIT",
            "test",
            [],
            0,
            0,
            0,
            1,
            0,
            0,
            string.Empty,
            TimeProvider.System.GetUtcNow());
        _bundle = new SoftwareSkillPackage(
            manifest,
            CompiledHeads: [],
            WeightBlobs: [],
            Expertise: null,
            Scripts: [new SoftwareBehaviorScript("Main.cs", code)],
            FeatureFiles: [],
            OwnerRules: [],
            EvalCertificate: null!,
            Sha256: string.Empty,
            PublisherSignatureBase64: string.Empty);
    }

    [When("BundlePrivacyAndSafetyScanner scans the bundle")]
    public void WhenScannerScans()
    {
        _scanReport = BundlePrivacyAndSafetyScanner.Scan(_bundle!, requireSigned: false, requireFeatureFiles: false);
    }

    [Then("the scan fails with a finding containing {string}")]
    public void ThenScanFailsWith(string expectedSubstring)
    {
        Assert.NotNull(_scanReport);
        Assert.False(_scanReport!.Passed);
        Assert.Contains(_scanReport.Findings, f => f.Contains(expectedSubstring, StringComparison.Ordinal));
    }

    [Then("no publisher namespace spoofing finding is reported")]
    public void ThenNoSpoofingFinding()
    {
        Assert.NotNull(_scanReport);
        Assert.DoesNotContain(_scanReport!.Findings, f => f.Contains("forbidden from declaring", StringComparison.Ordinal));
    }

    [Given("an in-memory MarketplaceCatalog grain")]
    public void GivenInMemoryCatalog()
    {
        var state = new InMemoryPersistentState<MarketplaceState>();
        _catalog = new MarketplaceCatalog(state, callerAmbient: OrleansCallerAmbient.Instance);
    }

    [When("listing {string} named {string} version {string} is upserted")]
    public async Task WhenListingUpserted(string publisher, string name, string version)
    {
        using var scope = OrleansCallerAmbient.Instance.Enter(Caller.OfPerson(new BrainId("alice"), "alice"));
        await _catalog!.Upsert(new MarketplaceListing(publisher, new AppSource.Shipped(), name, name, "Test", version, null));
    }

    [Then("MarketplaceCatalog lists {string}")]
    public async Task ThenCatalogLists(string fullId)
    {
        var list = await _catalog!.List();
        Assert.Contains(list, l => $"{l.Publisher}/{l.Name}" == fullId);
    }

    [When("listing {string} named {string} is removed")]
    public async Task WhenListingRemoved(string publisher, string name)
    {
        using var scope = OrleansCallerAmbient.Instance.Enter(Caller.OfPerson(new BrainId("alice"), "alice"));
        await _catalog!.Remove(publisher, name);
    }

    [Then("MarketplaceCatalog no longer lists {string}")]
    public async Task ThenCatalogNoLongerLists(string fullId)
    {
        var list = await _catalog!.List();
        Assert.DoesNotContain(list, l => $"{l.Publisher}/{l.Name}" == fullId);
    }
}
