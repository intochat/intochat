using System.Diagnostics.Metrics;
using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Software.Marketplace.Contracts.Marketplace;
using IntoChat.Software.Marketplace.Internal;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using IntoChat.Sdk.UI.Host.Views;
using IntoChat.Telemetry;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Marketplace.Specs;

[Binding]
public sealed class MarketplaceSteps : IDisposable
{
    private SoftwareDescriptor? _descriptor;
    private SoftwareSkillPackage? _bundle;
    private SkillSafetyScanReport? _scanReport;
    private MarketplaceCatalog? _catalog;
    private InMemoryPersistentState<MarketplaceScreenState>? _screenState;
    private MarketplaceScreen? _screen;
    private string? _lastRenderedJson;
    private readonly MeterListener _meterListener;
    private long _tabViews;
    private long _installs;
    private long _safetyScans;

    public MarketplaceSteps()
    {
        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == IntoChatTelemetry.ServiceName)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _meterListener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "intochat.marketplace.tab_views") { Interlocked.Add(ref _tabViews, measurement); }
            else if (instrument.Name == "intochat.marketplace.installs") { Interlocked.Add(ref _installs, measurement); }
            else if (instrument.Name == "intochat.marketplace.safety_scans") { Interlocked.Add(ref _safetyScans, measurement); }
        });
        _meterListener.Start();
    }

    public void Dispose() => _meterListener.Dispose();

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

    [Given("the owner opens {string}")]
    public async Task GivenOwnerOpensScreen(string screenAlias)
    {
        Assert.Equal("app.marketplace", screenAlias);
        _screenState = new InMemoryPersistentState<MarketplaceScreenState>();
        _screen = new MarketplaceScreen(_screenState);
        await _screen.On(new MarketplaceOpen("discover"));
        _lastRenderedJson = SerializeView();
    }

    [Then("the rendered view contains tabs {string}")]
    public void ThenRenderedViewContainsTabs(string expectedCsv)
    {
        Assert.NotNull(_lastRenderedJson);
        Assert.Contains("\"key\":\"tabs:store\"", _lastRenderedJson, StringComparison.Ordinal);
        foreach (var tab in expectedCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            Assert.Contains($"\"id\":\"{tab}\"", _lastRenderedJson, StringComparison.Ordinal);
        }
        Assert.Contains("assets/brands/artcraft/gridcraft.png", _lastRenderedJson, StringComparison.Ordinal);
        Assert.Contains("assets/icons/brands/github.png", _lastRenderedJson, StringComparison.Ordinal);
        Assert.True(Interlocked.Read(ref _tabViews) >= 1);
    }

    [Then("the rendered view contains 0 CodeBlock nodes and 0 MasterDetail nodes")]
    public void ThenZeroCodeBlockAndMasterDetail()
    {
        Assert.NotNull(_lastRenderedJson);
        Assert.DoesNotContain("\"kind\":\"codeBlock\"", _lastRenderedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"kind\":\"masterDetail\"", _lastRenderedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"kind\":\"emptyState\"", _lastRenderedJson, StringComparison.Ordinal);
    }

    [When("the owner switches to tab {string} and clicks Install on {string}")]
    public async Task WhenOwnerSwitchesTabAndClicksInstall(string tab, string packageId)
    {
        await _screen!.On(new MarketplaceSetTab(tab));
        await _screen.On(new MarketplaceRequestInstall(packageId));
        _lastRenderedJson = SerializeView();
    }

    [Then("{string} opens listing plain-English permissions")]
    public void ThenModalOpensListingPermissions(string modalKey)
    {
        Assert.NotNull(_lastRenderedJson);
        Assert.Contains($"\"key\":\"{modalKey}\"", _lastRenderedJson, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"btn:confirm-install\"", _lastRenderedJson, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"perm:", _lastRenderedJson, StringComparison.Ordinal);
    }

    [When("the owner clicks {string}")]
    public async Task WhenOwnerClicksControl(string controlKey)
    {
        Assert.Equal("btn:confirm-install", controlKey);
        var pending = _screenState!.State.PendingConsentId;
        Assert.False(string.IsNullOrWhiteSpace(pending));
        await _screen!.On(new MarketplaceConfirmInstall(pending!));
        _lastRenderedJson = SerializeView();
    }

    [Then("{string} appears in the {string} tab with status {string}")]
    public async Task ThenPackageAppearsInTabWithStatus(string packageId, string tab, string status)
    {
        await _screen!.On(new MarketplaceSetTab(tab));
        _lastRenderedJson = SerializeView();
        Assert.Contains($"\"key\":\"card:{packageId}\"", _lastRenderedJson, StringComparison.Ordinal);
        Assert.Contains(status, _lastRenderedJson, StringComparison.Ordinal);
        Assert.True(Interlocked.Read(ref _installs) >= 1);
    }

    [When("the owner submits an unsafe link {string}")]
    public async Task WhenOwnerSubmitsUnsafeLink(string url)
    {
        await _screen!.On(new MarketplaceOpenLinkModal());
        await _screen.On(new MarketplaceSubmitLink(url));
        _lastRenderedJson = SerializeView();
    }

    [Then("the link modal reports a safety error")]
    public void ThenLinkModalReportsSafetyError()
    {
        Assert.NotNull(_lastRenderedJson);
        Assert.Contains("\"key\":\"modal:install-link\"", _lastRenderedJson, StringComparison.Ordinal);
        Assert.Contains("Only signed https://", _lastRenderedJson, StringComparison.Ordinal);
        Assert.True(Interlocked.Read(ref _safetyScans) >= 1);
    }

    [When("the owner submits a signed link {string}")]
    public async Task WhenOwnerSubmitsSignedLink(string url)
    {
        await _screen!.On(new MarketplaceSubmitLink(url));
        _lastRenderedJson = SerializeView();
        Assert.True(Interlocked.Read(ref _safetyScans) >= 2);
    }

    private string SerializeView()
        => ViewValidation.Serialize(_screen!.Render());
}
